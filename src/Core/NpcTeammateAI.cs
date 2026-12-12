using System;
using System.Collections.Generic;
using ArcaneGuantlet.Combat;
using ArcaneGuantlet.Entities;
using ArcaneGuantlet.Levels;
using Godot;

namespace ArcaneGuantlet.Core;

/// <summary>
/// Pure C# deterministic 60 Hz AI controller for host-spawned NPC player teammates.
/// Produces standard <see cref="PlayerInput"/> snapshots so NPCs obey the exact same movement,
/// combat, stamina/magic, friendly-fire, pickup, revive, and shared-screen rules as human players.
/// </summary>
public sealed class NpcTeammateAI
{
    private const float SoftLeashDistance = 6.2f;
    private const float HardLeashDistance = 8.4f;
    private const float FormationRadius = 2.6f;
    private const float ReviveSearchRange = 13.0f;
    private const float EnemyEngageRange = 12.0f;
    private const float GeneratorEngageRange = 11.0f;
    private const float PickupSearchRange = 6.8f;
    private const float ReaperAvoidRange = 4.6f;
    private const float HazardPickupAvoidRadius = 1.15f;
    private const float PotionCooldownSeconds = 4.5f;
    private const float StuckCheckInterval = 0.42f;
    private const float StuckProgressThresholdSq = 0.14f;
    private const float DetourDurationSeconds = 0.55f;

    private static readonly float[] SteeringAnglesRad =
    [
        0.0f,
        0.4887f,  // +28 deg
        -0.4887f, // -28 deg
        0.9774f,  // +56 deg
        -0.9774f, // -56 deg
        1.5359f,  // +88 deg
        -1.5359f, // -88 deg
        2.1642f,  // +124 deg
        -2.1642f, // -124 deg
    ];

    private sealed class SlotBrainState
    {
        public float PotionCooldown;
        public float StuckTimer;
        public Vector2 StuckAnchor;
        public float DetourTimer;
        public float DetourSign = 1.0f;
        public float StrafeSign = 1.0f;
        public float StrafeSwitchTimer;
        public float LastSteerAngle;
        public int LastFloor = -1;
        public bool HasAnchor;
        public int ConsecutiveStuckCount;
        public bool[]? BfsVisited;
        public int[]? BfsNext;
        public readonly Queue<Vector2I> BfsQueue = new(64);

        public void Reset(int slotIndex)
        {
            PotionCooldown = 0.0f;
            StuckTimer = 0.0f;
            StuckAnchor = Vector2.Zero;
            DetourTimer = 0.0f;
            DetourSign = (slotIndex & 1) == 0 ? 1.0f : -1.0f;
            StrafeSign = (slotIndex & 1) == 0 ? 1.0f : -1.0f;
            StrafeSwitchTimer = 1.5f + slotIndex * 0.45f;
            LastSteerAngle = 0.0f;
            LastFloor = -1;
            HasAnchor = false;
            ConsecutiveStuckCount = 0;
        }
    }

    private readonly SlotBrainState[] _brains = new SlotBrainState[GameSimulation.MaxPlayers];

    public NpcTeammateAI()
    {
        for (int i = 0; i < _brains.Length; i++)
        {
            _brains[i] = new SlotBrainState();
            _brains[i].Reset(i);
        }
    }

    public void Reset()
    {
        for (int i = 0; i < _brains.Length; i++)
        {
            _brains[i].Reset(i);
        }
    }

    public void ResetSlot(int slotIndex)
    {
        if (slotIndex >= 0 && slotIndex < _brains.Length)
        {
            _brains[slotIndex].Reset(slotIndex);
        }
    }

    public PlayerInput ComputeInput(
        GameSimulation simulation,
        int slotIndex,
        IReadOnlyList<PlayerSlotConfig> slots)
    {
        if (slotIndex < 0 || slotIndex >= GameSimulation.MaxPlayers)
        {
            return PlayerInput.Empty;
        }

        if (simulation.IsRunOver
            || simulation.IsAwaitingSoloContinue
            || simulation.IsCampaignVictoryPromptActive
            || simulation.IsRunVictoryComplete)
        {
            return PlayerInput.Empty;
        }

        SimHeroState hero = simulation.Heroes[slotIndex];
        if (!hero.IsInPlay)
        {
            return PlayerInput.Empty;
        }

        SlotBrainState brain = _brains[slotIndex];
        if (brain.LastFloor != simulation.CurrentFloor)
        {
            brain.LastFloor = simulation.CurrentFloor;
            brain.StuckTimer = 0.0f;
            brain.DetourTimer = 0.0f;
            brain.HasAnchor = false;
            brain.ConsecutiveStuckCount = 0;
        }

        float dt = GameSimulation.FixedDelta;
        if (brain.PotionCooldown > 0.0f)
        {
            brain.PotionCooldown = MathF.Max(0.0f, brain.PotionCooldown - dt);
        }

        if (brain.DetourTimer > 0.0f)
        {
            brain.DetourTimer = MathF.Max(0.0f, brain.DetourTimer - dt);
        }

        brain.StrafeSwitchTimer -= dt;
        if (brain.StrafeSwitchTimer <= 0.0f)
        {
            brain.StrafeSign = -brain.StrafeSign;
            brain.StrafeSwitchTimer = 1.8f + ((slotIndex * 37 + (int)(simulation.CurrentTick % 19)) % 12) * 0.15f;
        }

        HeroProfile profile = HeroData.GetProfile(hero.HeroClass);
        DungeonMap? map = simulation.CurrentMap;
        Rect2? sharedBounds = GameSimulation.ComputeSharedScreenBounds(simulation.Heroes);

        // 1. Find human leader (or assigned NPC party leader) to stay cohesive on the shared screen.
        bool isNpcPartyLeader = simulation.HasActiveNpcPartyLeader && simulation.NpcPartyLeaderSlot == slotIndex;
        bool hasLeader = TryFindLeaderPosition(simulation, slotIndex, slots, out Vector2 leaderPos, out bool leaderIsHuman);
        float distToLeader = hasLeader ? hero.Position.DistanceTo(leaderPos) : 0.0f;

        // 2. Scan threats (closest killable enemy, closest Reaper, nearby enemy counts) & generators.
        ScanThreats(
            simulation,
            map,
            hero,
            out SimEnemyState? bestEnemy,
            out float bestEnemyDist,
            out bool bestEnemyHasLos,
            out Vector2 reaperRepel,
            out float closestReaperDist,
            out int nearbyEnemyCount,
            out bool bossNearby);

        SimGeneratorState? bestGenerator = FindBestGenerator(simulation, map, hero, out float bestGenDist, out bool bestGenHasLos);

        // Choose combat target: prioritize urgent/close enemy, otherwise generator, otherwise ranged enemy.
        bool hasCombatTarget = false;
        Vector2 targetPos = Vector2.Zero;
        float targetDist = float.MaxValue;
        float targetRadius = 0.5f;
        bool targetHasLos = false;
        bool targetIsMeleeImmune = false;
        bool targetIsGenerator = false;

        if (bestEnemy != null && (bestGenerator == null || bestEnemyDist <= 5.5f || bestEnemyDist <= bestGenDist + 1.5f))
        {
            hasCombatTarget = true;
            targetPos = bestEnemy.Position;
            targetDist = bestEnemyDist;
            targetRadius = bestEnemy.CollisionRadius;
            targetHasLos = bestEnemyHasLos;
            targetIsMeleeImmune = EnemyData.GetProfile(bestEnemy.Kind).IsMeleeImmune;
        }
        else if (bestGenerator != null)
        {
            hasCombatTarget = true;
            targetPos = bestGenerator.Position;
            targetDist = bestGenDist;
            targetRadius = bestGenerator.CollisionRadius;
            targetHasLos = bestGenHasLos;
            targetIsGenerator = true;
        }
        else if (bestEnemy != null)
        {
            hasCombatTarget = true;
            targetPos = bestEnemy.Position;
            targetDist = bestEnemyDist;
            targetRadius = bestEnemy.CollisionRadius;
            targetHasLos = bestEnemyHasLos;
            targetIsMeleeImmune = EnemyData.GetProfile(bestEnemy.Kind).IsMeleeImmune;
        }

        // 3. Determine movement goal priority:
        //    (a) Reaper emergency escape
        //    (b) Hard leash back to living human leader
        //    (c) Revive fallen teammate's Soul Stone
        //    (d) Urgent food when low HP
        //    (e) Combat positioning (hero-specific)
        //    (f) Helpful pickups (food, upgrades, amulets, keys, vials, gold)
        //    (g) Formation follow around leader
        Vector2 desiredMove = Vector2.Zero;
        bool hasPathWaypoint = false;
        bool holdPositionForRevive = false;
        bool holdPositionForStoneForm = false;

        bool hasSoulStone = TryFindRevivableSoulStone(simulation, hero.Position, hasLeader && leaderIsHuman, out Vector2 stonePos, out float stoneDist);
        Vector2 urgentFoodPos = Vector2.Zero;
        bool urgentFood = hero.Health < (int)(hero.MaxHealth * 0.45f)
            && TryFindBestPickup(simulation, hero, hasLeader ? leaderPos : hero.Position, foodOnly: true, out urgentFoodPos);

        // If any teammate is already waiting at the exit (and no living human leader is still in play,
        // or the exit is nearby), prioritize navigating straight to the active unlocked exit (or warp).
        Vector2? activeExitPos = simulation.ActiveExitTargetPosition;
        Vector2I? activeExitTile = simulation.ActiveExitTargetTile;
        bool exitWaiting = simulation.ExitedHeroCount > 0
            && map != null
            && activeExitPos.HasValue
            && activeExitTile.HasValue;
        bool mustHeadToExit = exitWaiting
            && (isNpcPartyLeader || !hasLeader || !leaderIsHuman || hero.Position.DistanceSquaredTo(activeExitPos!.Value) <= 8.5f * 8.5f);

        if (closestReaperDist < ReaperAvoidRange && reaperRepel.LengthSquared() > 0.0001f)
        {
            desiredMove = reaperRepel.Normalized();
            if (hasLeader && distToLeader > SoftLeashDistance)
            {
                desiredMove = (desiredMove + (leaderPos - hero.Position).Normalized() * 0.65f).Normalized();
            }
        }
        else if (mustHeadToExit && map != null && activeExitPos.HasValue && activeExitTile.HasValue)
        {
            desiredMove = ComputeExitNavigationMove(
                simulation,
                map,
                hero,
                brain,
                activeExitPos.Value,
                activeExitTile.Value,
                out hasPathWaypoint,
                out SimGeneratorState? blockingGenerator);

            // If an alive generator is directly blocking our only path to the exit, prioritize destroying it.
            if (blockingGenerator != null)
            {
                float blockDist = hero.Position.DistanceTo(blockingGenerator.Position);
                if (blockDist <= GeneratorEngageRange)
                {
                    hasCombatTarget = true;
                    targetPos = blockingGenerator.Position;
                    targetDist = blockDist;
                    targetRadius = blockingGenerator.CollisionRadius;
                    targetHasLos = map.HasProjectileLineOfSight(hero.Position, blockingGenerator.Position, 0.22f);
                    targetIsMeleeImmune = false;
                    targetIsGenerator = true;
                }
            }
        }
        else if (hasLeader && leaderIsHuman && distToLeader > HardLeashDistance)
        {
            desiredMove = ComputeMoveTowardTarget(simulation, map, hero, brain, leaderPos, out hasPathWaypoint);
        }
        else if (hasSoulStone && (!hasLeader || !leaderIsHuman || stoneDist <= ReviveSearchRange))
        {
            if (stoneDist <= GameSimulation.CoopReviveRadius * 0.65f)
            {
                holdPositionForRevive = true;
                desiredMove = Vector2.Zero;
            }
            else
            {
                desiredMove = ComputeMoveTowardTarget(simulation, map, hero, brain, stonePos, out hasPathWaypoint);
            }
        }
        else if (urgentFood)
        {
            desiredMove = ComputeMoveTowardTarget(simulation, map, hero, brain, urgentFoodPos, out hasPathWaypoint);
        }
        else if (hasCombatTarget && (!hasLeader || !leaderIsHuman || distToLeader <= SoftLeashDistance + 1.5f))
        {
            desiredMove = ComputeCombatMovement(
                hero,
                profile,
                brain,
                targetPos,
                targetDist,
                targetRadius,
                targetHasLos,
                targetIsMeleeImmune,
                targetIsGenerator,
                out holdPositionForStoneForm);
        }
        else if (TryFindBestPickup(simulation, hero, hasLeader ? leaderPos : hero.Position, foodOnly: false, out Vector2 pickupPos))
        {
            desiredMove = ComputeMoveTowardTarget(simulation, map, hero, brain, pickupPos, out hasPathWaypoint);
        }
        else if (hasLeader)
        {
            Vector2 formationTarget = ComputeFormationTarget(leaderPos, slotIndex);
            Vector2 toFormation = formationTarget - hero.Position;
            if (toFormation.LengthSquared() > 0.85f * 0.85f)
            {
                desiredMove = ComputeMoveTowardTarget(simulation, map, hero, brain, formationTarget, out hasPathWaypoint);
            }
        }

        // Gentle pull toward leader if getting near soft leash while fighting
        if (!holdPositionForRevive && !mustHeadToExit && hasLeader && leaderIsHuman && distToLeader > SoftLeashDistance)
        {
            Vector2 toLeader = (leaderPos - hero.Position).Normalized();
            float pullWeight = Math.Clamp((distToLeader - SoftLeashDistance) / (HardLeashDistance - SoftLeashDistance), 0.25f, 0.85f);
            desiredMove = desiredMove.LengthSquared() > 0.001f
                ? (desiredMove * (1.0f - pullWeight) + toLeader * pullWeight).Normalized()
                : toLeader;
        }

        // 4. Steer around walls, pillars, generators, and hazard pickups (Tainted Mead / Black Vial).
        Vector2 finalMove = Vector2.Zero;
        if (!holdPositionForRevive && !holdPositionForStoneForm && desiredMove.LengthSquared() > 0.001f)
        {
            UpdateStuckDetector(hero.Position, brain, dt);
            finalMove = SteerAroundObstacles(simulation, map, hero, desiredMove, sharedBounds, brain, hasPathWaypoint);
        }
        else
        {
            brain.StuckTimer = 0.0f;
            brain.HasAnchor = false;
            brain.ConsecutiveStuckCount = 0;
        }

        // 5. Aim and combat action buttons (Fire / Melee / Potion).
        Vector2 aimDir = hero.AimDirection.LengthSquared() > 0.001f ? hero.AimDirection.Normalized() : Vector2.Right;
        InputButtons buttons = InputButtons.None;

        if (hasCombatTarget)
        {
            Vector2 toTarget = targetPos - hero.Position;
            if (toTarget.LengthSquared() > 0.0001f)
            {
                aimDir = toTarget.Normalized();
            }

            bool friendlyFireBlocked = simulation.FriendlyFireEnabled
                && IsTeammateInLineOfFire(simulation, slotIndex, hero.Position, aimDir, targetDist);

            if (!friendlyFireBlocked)
            {
                float meleeReach = profile.MeleeAttackRange + targetRadius * 0.85f;
                bool canAffordMelee = hero.Stamina >= profile.MeleeStaminaCost && hero.MeleeCooldown <= 0.02f;
                bool canAffordShot = hero.Magic >= profile.ShotMagicCost && hero.FireCooldown <= 0.02f;

                bool preferMelee = !targetIsMeleeImmune && ShouldUseMelee(hero, profile, targetDist, meleeReach, targetIsGenerator);

                if (preferMelee && canAffordMelee)
                {
                    buttons |= InputButtons.Melee;
                }
                else if (canAffordShot && (targetHasLos || targetDist <= 2.4f))
                {
                    buttons |= InputButtons.Fire;
                }
                else if (!targetIsMeleeImmune && targetDist <= meleeReach && canAffordMelee)
                {
                    buttons |= InputButtons.Melee;
                }
            }
            else if (!holdPositionForRevive && finalMove.LengthSquared() < 0.01f)
            {
                // Strafe perpendicular to clear line of sight around teammate when Friendly Fire is On.
                Vector2 strafe = new(-aimDir.Y * brain.StrafeSign, aimDir.X * brain.StrafeSign);
                finalMove = SteerAroundObstacles(simulation, map, hero, strafe, sharedBounds, brain, hasPathWaypoint: false);
            }
        }
        else if (finalMove.LengthSquared() > 0.01f)
        {
            aimDir = finalMove.Normalized();
        }

        // Smart Soul Vial (Potion) usage (edge-triggered, with cooldown)
        if (hero.Potions > 0 && brain.PotionCooldown <= 0.0f && (hero.LastButtons & InputButtons.Potion) == 0)
        {
            bool shouldDrinkPotion = nearbyEnemyCount >= 4
                || (hero.Health < 180 && nearbyEnemyCount >= 2)
                || (closestReaperDist < 2.8f && hero.Health < 300)
                || (bossNearby && nearbyEnemyCount >= 2 && hero.Potions >= 2);

            if (shouldDrinkPotion)
            {
                buttons |= InputButtons.Potion;
                brain.PotionCooldown = PotionCooldownSeconds;
            }
        }

        return new PlayerInput(finalMove, aimDir, buttons).Sanitize();
    }

    private static bool TryFindLeaderPosition(
        GameSimulation simulation,
        int selfSlot,
        IReadOnlyList<PlayerSlotConfig> slots,
        out Vector2 leaderPos,
        out bool leaderIsHuman)
    {
        Vector2 selfPos = simulation.Heroes[selfSlot].Position;
        float bestHumanDistSq = float.MaxValue;
        Vector2 bestHumanPos = Vector2.Zero;
        bool foundHuman = false;

        float bestAnyDistSq = float.MaxValue;
        Vector2 bestAnyPos = Vector2.Zero;
        bool foundAny = false;

        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            if (i == selfSlot)
            {
                continue;
            }

            SimHeroState other = simulation.Heroes[i];
            if (!other.IsInPlay)
            {
                continue;
            }

            bool isNpc = i < slots.Count && slots[i].IsNpc;
            float distSq = selfPos.DistanceSquaredTo(other.Position);

            if (!isNpc)
            {
                if (distSq < bestHumanDistSq)
                {
                    bestHumanDistSq = distSq;
                    bestHumanPos = other.Position;
                    foundHuman = true;
                }
            }
            else if (distSq < bestAnyDistSq)
            {
                bestAnyDistSq = distSq;
                bestAnyPos = other.Position;
                foundAny = true;
            }
        }

        if (foundHuman)
        {
            leaderPos = bestHumanPos;
            leaderIsHuman = true;
            return true;
        }

        // When no human hero is in play, respect the simulation's designated NPC party leader
        // instead of mutual nearest-NPC following (which can cause NPCs to stall around each other).
        if (simulation.HasActiveNpcPartyLeader)
        {
            int npcLeaderSlot = simulation.NpcPartyLeaderSlot;
            if (npcLeaderSlot == selfSlot)
            {
                leaderPos = Vector2.Zero;
                leaderIsHuman = false;
                return false;
            }

            leaderPos = simulation.Heroes[npcLeaderSlot].Position;
            leaderIsHuman = false;
            return true;
        }

        if (foundAny)
        {
            leaderPos = bestAnyPos;
            leaderIsHuman = false;
            return true;
        }

        leaderPos = Vector2.Zero;
        leaderIsHuman = false;
        return false;
    }

    private static Vector2 ComputeFormationTarget(Vector2 leaderPos, int slotIndex)
    {
        float angle = slotIndex switch
        {
            1 => 2.356f,  // ~135 deg
            2 => -2.356f, // ~-135 deg
            3 => 0.785f,  // ~45 deg
            _ => 0.0f,
        };

        return leaderPos + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * FormationRadius;
    }

    private static void ScanThreats(
        GameSimulation simulation,
        DungeonMap? map,
        SimHeroState hero,
        out SimEnemyState? bestEnemy,
        out float bestEnemyDist,
        out bool bestEnemyHasLos,
        out Vector2 reaperRepel,
        out float closestReaperDist,
        out int nearbyEnemyCount,
        out bool bossNearby)
    {
        bestEnemy = null;
        bestEnemyDist = float.MaxValue;
        bestEnemyHasLos = false;
        reaperRepel = Vector2.Zero;
        closestReaperDist = float.MaxValue;
        nearbyEnemyCount = 0;
        bossNearby = false;

        float bestScore = float.MaxValue;
        IReadOnlyList<SimEnemyState> enemies = simulation.Enemies.Enemies;
        for (int i = 0; i < enemies.Count; i++)
        {
            SimEnemyState enemy = enemies[i];
            if (!enemy.IsAlive || enemy.IsInvisible)
            {
                continue;
            }

            float dist = hero.Position.DistanceTo(enemy.Position);
            if (dist <= 5.5f)
            {
                nearbyEnemyCount++;
            }

            EnemyProfile ep = EnemyData.GetProfile(enemy.Kind);
            if (enemy.Kind == EnemyKind.BoneDragon && dist <= 12.0f)
            {
                bossNearby = true;
            }

            if (ep.IsUnkillable)
            {
                if (dist < closestReaperDist)
                {
                    closestReaperDist = dist;
                }

                if (dist < ReaperAvoidRange)
                {
                    Vector2 away = hero.Position - enemy.Position;
                    if (away.LengthSquared() > 0.0001f)
                    {
                        reaperRepel += away.Normalized() * (ReaperAvoidRange - dist);
                    }
                }

                continue;
            }

            if (dist > EnemyEngageRange)
            {
                continue;
            }

            bool hasLos = map == null || map.HasProjectileLineOfSight(hero.Position, enemy.Position, 0.18f);
            float score = dist + (hasLos ? 0.0f : 3.2f);
            if (enemy.Kind == EnemyKind.BoneDragon)
            {
                score -= 1.2f;
            }

            if (score < bestScore)
            {
                bestScore = score;
                bestEnemy = enemy;
                bestEnemyDist = dist;
                bestEnemyHasLos = hasLos;
            }
        }
    }

    private static SimGeneratorState? FindBestGenerator(
        GameSimulation simulation,
        DungeonMap? map,
        SimHeroState hero,
        out float bestDist,
        out bool bestHasLos)
    {
        SimGeneratorState? best = null;
        bestDist = float.MaxValue;
        bestHasLos = false;
        float bestScore = float.MaxValue;

        IReadOnlyList<SimGeneratorState> generators = simulation.Generators.Generators;
        for (int i = 0; i < generators.Count; i++)
        {
            SimGeneratorState gen = generators[i];
            if (!gen.IsAlive)
            {
                continue;
            }

            float dist = hero.Position.DistanceTo(gen.Position);
            if (dist > GeneratorEngageRange)
            {
                continue;
            }

            bool hasLos = map == null || map.HasProjectileLineOfSight(hero.Position, gen.Position, 0.22f);
            float score = dist + (hasLos ? 0.0f : 3.0f);
            if (score < bestScore)
            {
                bestScore = score;
                best = gen;
                bestDist = dist;
                bestHasLos = hasLos;
            }
        }

        return best;
    }

    private static bool TryFindRevivableSoulStone(
        GameSimulation simulation,
        Vector2 selfPos,
        bool hasLivingHuman,
        out Vector2 stonePos,
        out float stoneDist)
    {
        stonePos = Vector2.Zero;
        stoneDist = float.MaxValue;
        float maxDist = hasLivingHuman ? ReviveSearchRange : 22.0f;

        IReadOnlyList<SimSoulStone> stones = simulation.SoulStones;
        for (int i = 0; i < stones.Count; i++)
        {
            SimSoulStone stone = stones[i];
            if (!stone.IsActive || stone.IsDisconnectedHold)
            {
                continue;
            }

            float dist = selfPos.DistanceTo(stone.Position);
            if (dist <= maxDist && dist < stoneDist)
            {
                stoneDist = dist;
                stonePos = stone.Position;
            }
        }

        return stoneDist < float.MaxValue;
    }

    private static bool TryFindBestPickup(
        GameSimulation simulation,
        SimHeroState hero,
        Vector2 anchorPos,
        bool foodOnly,
        out Vector2 bestPos)
    {
        bestPos = Vector2.Zero;
        float bestPriorityScore = float.MinValue;
        bool needsHealth = hero.Health < (int)(hero.MaxHealth * 0.78f);

        IReadOnlyList<SimFloorPickup> pickups = simulation.Potions.FloorPickups;
        for (int i = 0; i < pickups.Count; i++)
        {
            SimFloorPickup pickup = pickups[i];
            if (!pickup.IsActive)
            {
                continue;
            }

            if (pickup.DropperSlot == hero.SlotIndex && pickup.DropperGraceTimer > 0.0f)
            {
                continue;
            }

            float weight = GetPickupDesirability(pickup.Kind, hero, needsHealth, foodOnly);
            if (weight <= 0.0f)
            {
                continue;
            }

            float dist = hero.Position.DistanceTo(pickup.Position);
            if (dist > PickupSearchRange)
            {
                continue;
            }

            // Don't wander too far from the leader anchor for loot
            if (anchorPos.DistanceSquaredTo(pickup.Position) > (SoftLeashDistance + 1.2f) * (SoftLeashDistance + 1.2f))
            {
                continue;
            }

            float score = weight - dist * 0.95f;
            if (score > bestPriorityScore)
            {
                bestPriorityScore = score;
                bestPos = pickup.Position;
            }
        }

        return bestPriorityScore > float.MinValue;
    }

    private static float GetPickupDesirability(
        FloorPickupKind kind,
        SimHeroState hero,
        bool needsHealth,
        bool foodOnly)
    {
        switch (kind)
        {
            case FloorPickupKind.RoastHaunch:
            case FloorPickupKind.MeadFlask:
                if (!needsHealth)
                {
                    return 0.0f;
                }

                return hero.Health < hero.MaxHealth * 0.45f ? 14.0f : 8.5f;

            case FloorPickupKind.TaintedMead:
            case FloorPickupKind.BlackVial:
                return 0.0f;

            default:
                if (foodOnly)
                {
                    return 0.0f;
                }

                break;
        }

        return kind switch
        {
            FloorPickupKind.SoulAnkh => hero.HasSoulAnkh ? 0.0f : 11.0f,
            FloorPickupKind.UpgradeIronbarkDraught
                or FloorPickupKind.UpgradeArcaneDraught
                or FloorPickupKind.UpgradeOgresDraught
                or FloorPickupKind.UpgradeQuicksilverDraught
                or FloorPickupKind.UpgradeBerserkersDraught
                or FloorPickupKind.UpgradeMulesSatchel => 9.5f,
            FloorPickupKind.AmuletShadowCloak
                or FloorPickupKind.AmuletAegisWard
                or FloorPickupKind.AmuletStenchCharm
                or FloorPickupKind.AmuletMirrorRune
                or FloorPickupKind.AmuletBlinkStone
                or FloorPickupKind.AmuletInfernoSigil => 8.0f,
            FloorPickupKind.BoneKey => hero.HasInventorySpace ? 7.5f : 0.0f,
            FloorPickupKind.SoulVial => hero.HasInventorySpace ? 7.0f : 0.0f,
            FloorPickupKind.GoldHoard => 4.2f,
            FloorPickupKind.CursedChest => hero.Health > 260 ? 3.5f : 0.0f,
            _ => 0.0f,
        };
    }

    private static Vector2 ComputeCombatMovement(
        SimHeroState hero,
        HeroProfile profile,
        SlotBrainState brain,
        Vector2 targetPos,
        float targetDist,
        float targetRadius,
        bool targetHasLos,
        bool targetIsMeleeImmune,
        bool targetIsGenerator,
        out bool holdPositionForStoneForm)
    {
        holdPositionForStoneForm = false;
        Vector2 toTarget = targetPos - hero.Position;
        if (toTarget.LengthSquared() <= 0.0001f)
        {
            return Vector2.Zero;
        }

        Vector2 dirToTarget = toTarget.Normalized();
        Vector2 strafeDir = new(-dirToTarget.Y * brain.StrafeSign, dirToTarget.X * brain.StrafeSign);

        if (!targetHasLos)
        {
            // Close in to establish line of sight around corners.
            return dirToTarget;
        }

        float preferredMin;
        float preferredMax;

        switch (hero.HeroClass)
        {
            case HeroClass.Grokk:
                if (!targetIsMeleeImmune && hero.Stamina >= profile.MeleeStaminaCost)
                {
                    preferredMin = MathF.Max(0.8f, profile.MeleeRange * 0.55f + targetRadius * 0.5f);
                    preferredMax = profile.MeleeAttackRange * 0.88f + targetRadius * 0.7f;
                }
                else
                {
                    preferredMin = 3.2f;
                    preferredMax = 6.0f;
                }
                break;

            case HeroClass.Vesper:
                preferredMin = 3.4f;
                preferredMax = 6.8f;
                if (targetDist >= preferredMin && targetDist <= preferredMax && !targetIsGenerator)
                {
                    // Standing still triggers Vesper's Stone Form (-50% damage, +30% regen).
                    holdPositionForStoneForm = true;
                    return Vector2.Zero;
                }
                break;

            case HeroClass.Malachar:
                preferredMin = 4.8f;
                preferredMax = 8.4f;
                break;

            case HeroClass.Nyx:
                preferredMin = 3.4f;
                preferredMax = 7.0f;
                break;

            case HeroClass.Mythic:
                preferredMin = 4.6f;
                preferredMax = 8.2f;
                break;

            default:
                preferredMin = 3.5f;
                preferredMax = 6.5f;
                break;
        }

        if (targetDist < preferredMin)
        {
            // Kite backward while strafing slightly
            return (-dirToTarget * 0.82f + strafeDir * 0.57f).Normalized();
        }

        if (targetDist > preferredMax)
        {
            return (dirToTarget * 0.88f + strafeDir * 0.35f).Normalized();
        }

        // In ideal combat band: strafe to dodge projectiles
        return strafeDir;
    }

    private static bool ShouldUseMelee(
        SimHeroState hero,
        HeroProfile profile,
        float targetDist,
        float meleeReach,
        bool targetIsGenerator)
    {
        if (hero.HeroClass == HeroClass.Grokk)
        {
            return targetDist <= meleeReach;
        }

        if (hero.HeroClass == HeroClass.Nyx && profile.IsMeleeDash)
        {
            // Nyx can dash-melee into close/mid enemies when healthy.
            float dashReach = meleeReach + profile.MeleeDashDistance * 0.65f;
            return !targetIsGenerator && hero.Health > 220 && targetDist <= dashReach && targetDist >= 1.2f;
        }

        if (hero.HeroClass == HeroClass.Malachar)
        {
            // Malachar avoids melee unless very close or out of magic.
            return targetDist <= meleeReach * 0.78f && hero.Magic < profile.ShotMagicCost;
        }

        if (hero.HeroClass == HeroClass.Mythic)
        {
            // Mythic uses Wing Gust to knock back enemies crowding close (not generators).
            return !targetIsGenerator && targetDist <= meleeReach * 0.92f;
        }

        return targetDist <= meleeReach * 0.90f;
    }

    private static bool IsTeammateInLineOfFire(
        GameSimulation simulation,
        int selfSlot,
        Vector2 origin,
        Vector2 aimDir,
        float targetDist)
    {
        float checkDist = MathF.Min(targetDist, 9.5f);
        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            if (i == selfSlot)
            {
                continue;
            }

            SimHeroState ally = simulation.Heroes[i];
            if (!ally.IsInPlay)
            {
                continue;
            }

            Vector2 toAlly = ally.Position - origin;
            float along = toAlly.Dot(aimDir);
            if (along <= 0.0f || along >= checkDist)
            {
                continue;
            }

            float perpSq = toAlly.LengthSquared() - along * along;
            float safeWidth = ally.CollisionRadius + 0.45f;
            if (perpSq < safeWidth * safeWidth)
            {
                return true;
            }
        }

        return false;
    }

    private static void UpdateStuckDetector(Vector2 currentPos, SlotBrainState brain, float dt)
    {
        if (!brain.HasAnchor)
        {
            brain.StuckAnchor = currentPos;
            brain.StuckTimer = 0.0f;
            brain.HasAnchor = true;
            return;
        }

        brain.StuckTimer += dt;
        if (brain.StuckTimer >= StuckCheckInterval)
        {
            float movedSq = currentPos.DistanceSquaredTo(brain.StuckAnchor);
            if (movedSq < StuckProgressThresholdSq)
            {
                brain.ConsecutiveStuckCount = Math.Min(brain.ConsecutiveStuckCount + 1, 12);
                brain.DetourSign = -brain.DetourSign;
                brain.DetourTimer = DetourDurationSeconds;
            }
            else
            {
                brain.ConsecutiveStuckCount = 0;
            }

            brain.StuckAnchor = currentPos;
            brain.StuckTimer = 0.0f;
        }
    }

    private static Vector2 SteerAroundObstacles(
        GameSimulation simulation,
        DungeonMap? map,
        SimHeroState hero,
        Vector2 desiredDir,
        Rect2? sharedBounds,
        SlotBrainState brain,
        bool hasPathWaypoint)
    {
        Vector2 normalizedDesired = desiredDir.Normalized();
        Vector2 baseDir = normalizedDesired;
        if (brain.DetourTimer > 0.0f)
        {
            // When following a valid BFS path waypoint, only apply a detour rotation if the
            // direct waypoint direction is actually obstructed — otherwise detouring in a corridor
            // turns the NPC into the wall and causes back-and-forth oscillation.
            float directClearance = hasPathWaypoint
                ? EvaluateDirectionClearance(simulation, map, hero, normalizedDesired, sharedBounds)
                : 0.0f;
            if (!hasPathWaypoint || directClearance < 0.45f)
            {
                float detourAngle = hasPathWaypoint ? 0.72f : 1.15f;
                baseDir = Rotate(baseDir, brain.DetourSign * detourAngle);
            }
        }

        float bestScore = float.MinValue;
        Vector2 bestDir = baseDir;
        float bestAngle = 0.0f;

        for (int i = 0; i < SteeringAnglesRad.Length; i++)
        {
            float angle = SteeringAnglesRad[i];
            Vector2 cand = angle == 0.0f ? baseDir : Rotate(baseDir, angle);

            float clearance = EvaluateDirectionClearance(simulation, map, hero, cand, sharedBounds);
            if (clearance <= 0.0f)
            {
                continue;
            }

            float align = cand.Dot(normalizedDesired);
            float reversePenalty = align < -0.15f ? -1.4f : 0.0f;
            float continuityBonus = 1.0f - MathF.Min(1.0f, MathF.Abs(angle - brain.LastSteerAngle) / MathF.PI);
            float score = align * 2.4f + clearance * 1.6f + continuityBonus * 0.25f + reversePenalty;

            if (score > bestScore)
            {
                bestScore = score;
                bestDir = cand;
                bestAngle = angle;
            }
        }

        brain.LastSteerAngle = bestAngle;
        return bestScore > float.MinValue ? bestDir : Vector2.Zero;
    }

    private static float EvaluateDirectionClearance(
        GameSimulation simulation,
        DungeonMap? map,
        SimHeroState hero,
        Vector2 dir,
        Rect2? sharedBounds)
    {
        float probe1Dist = MathF.Max(0.58f, hero.CollisionRadius * 1.4f);
        float probe2Dist = MathF.Max(1.25f, hero.CollisionRadius * 3.0f);
        Vector2 probe1 = hero.Position + dir * probe1Dist;
        Vector2 probe2 = hero.Position + dir * probe2Dist;

        if (!IsPointClearForNpc(simulation, map, hero, probe1, sharedBounds))
        {
            return 0.0f;
        }

        float score = 0.6f;
        if (IsPointClearForNpc(simulation, map, hero, probe2, sharedBounds))
        {
            score += 0.4f;
        }

        // Penalize stepping near hazardous pickups (Tainted Mead / Black Vial)
        IReadOnlyList<SimFloorPickup> pickups = simulation.Potions.FloorPickups;
        for (int i = 0; i < pickups.Count; i++)
        {
            SimFloorPickup p = pickups[i];
            if (!p.IsActive || (p.Kind != FloorPickupKind.TaintedMead && p.Kind != FloorPickupKind.BlackVial))
            {
                continue;
            }

            if (probe1.DistanceSquaredTo(p.Position) < HazardPickupAvoidRadius * HazardPickupAvoidRadius)
            {
                score -= 0.85f;
                break;
            }
        }

        IReadOnlyList<SimFloorHazard> floorHazards = simulation.FloorHazards;
        for (int h = 0; h < floorHazards.Count; h++)
        {
            SimFloorHazard hazard = floorHazards[h];
            if (hazard.IsDestroyed)
            {
                continue;
            }

            float avoidRadius = hazard.Kind == BiomeHazardKind.ArcaneRune && hazard.IsArmed
                ? GameSimulation.ArcaneRuneBlastRadius + 0.35f
                : hazard.Radius + 0.55f;
            if (probe1.DistanceSquaredTo(hazard.Position) < avoidRadius * avoidRadius)
            {
                score -= 0.92f;
                break;
            }
        }

        return MathF.Max(0.05f, score);
    }

    private static bool IsPointClearForNpc(
        GameSimulation simulation,
        DungeonMap? map,
        SimHeroState hero,
        Vector2 point,
        Rect2? sharedBounds)
    {
        if (sharedBounds.HasValue)
        {
            Rect2 b = sharedBounds.Value;
            float margin = hero.CollisionRadius;
            if (point.X < b.Position.X + margin || point.X > b.End.X - margin
                || point.Y < b.Position.Y + margin || point.Y > b.End.Y - margin)
            {
                return false;
            }
        }

        if (map != null && !map.IsWalkableWorldPosition(point, hero.CollisionRadius, hero.IgnoresInteriorWalls))
        {
            if (hero.Keys > 0)
            {
                Vector2I cell = map.WorldToGrid(point);
                if (map.InBounds(cell.X, cell.Y))
                {
                    DungeonTile tile = map.GetTile(cell.X, cell.Y);
                    if (tile.Kind == DungeonTileKind.LockedDoor && !tile.IsOpen && !tile.IsOuterPerimeter)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        IReadOnlyList<SimGeneratorState> generators = simulation.Generators.Generators;
        for (int i = 0; i < generators.Count; i++)
        {
            SimGeneratorState gen = generators[i];
            if (!gen.IsAlive)
            {
                continue;
            }

            float minDist = gen.CollisionRadius + hero.CollisionRadius + 0.1f;
            if (point.DistanceSquaredTo(gen.Position) < minDist * minDist)
            {
                return false;
            }
        }

        return true;
    }

    private static Vector2 ComputeExitNavigationMove(
        GameSimulation simulation,
        DungeonMap map,
        SimHeroState hero,
        SlotBrainState brain,
        Vector2 exitWorld,
        Vector2I exitTile,
        out bool hasPathWaypoint,
        out SimGeneratorState? blockingGenerator)
    {
        blockingGenerator = null;

        // 1. Direct unobstructed line to exit (when nearby) avoids unnecessary grid detours.
        if (hero.Position.DistanceSquaredTo(exitWorld) <= 6.5f * 6.5f
            && HasClearDirectPath(simulation, map, hero, exitWorld, checkGenerators: true))
        {
            hasPathWaypoint = true;
            Vector2 direct = exitWorld - hero.Position;
            return direct.LengthSquared() > 0.001f ? direct.Normalized() : Vector2.Zero;
        }

        // 2. BFS avoiding alive generators and locked doors.
        if (TryFindNextStepTowardTile(
                simulation,
                map,
                hero,
                brain,
                exitTile,
                avoidGenerators: true,
                allowLockedDoors: false,
                out Vector2 waypoint))
        {
            hasPathWaypoint = true;
            Vector2 toWp = waypoint - hero.Position;
            return toWp.LengthSquared() > 0.001f ? toWp.Normalized() : Vector2.Zero;
        }

        // 3. Fallback: BFS allowing tiles occupied by alive generators so we can walk up and destroy them.
        if (TryFindNextStepTowardTile(
                simulation,
                map,
                hero,
                brain,
                exitTile,
                avoidGenerators: false,
                allowLockedDoors: false,
                out waypoint))
        {
            hasPathWaypoint = true;
            blockingGenerator = FindGeneratorNearPoint(simulation, waypoint, 1.8f);
            Vector2 toWp = waypoint - hero.Position;
            return toWp.LengthSquared() > 0.001f ? toWp.Normalized() : Vector2.Zero;
        }

        // 4. Fallback: if we carry a Bone Key, allow routing through a locked door so bumping it unlocks it.
        if (hero.Keys > 0
            && TryFindNextStepTowardTile(
                simulation,
                map,
                hero,
                brain,
                exitTile,
                avoidGenerators: false,
                allowLockedDoors: true,
                out waypoint))
        {
            hasPathWaypoint = true;
            Vector2 toWp = waypoint - hero.Position;
            return toWp.LengthSquared() > 0.001f ? toWp.Normalized() : Vector2.Zero;
        }

        // 5. Fallback: trapped behind a locked door with 0 keys — seek any reachable Bone Key on the floor.
        if (hero.Keys == 0 && TryFindReachableBoneKey(simulation, map, hero, brain, out Vector2 keyWaypoint))
        {
            hasPathWaypoint = true;
            Vector2 toKey = keyWaypoint - hero.Position;
            return toKey.LengthSquared() > 0.001f ? toKey.Normalized() : Vector2.Zero;
        }

        hasPathWaypoint = false;
        Vector2 fallback = exitWorld - hero.Position;
        return fallback.LengthSquared() > 0.001f ? fallback.Normalized() : Vector2.Zero;
    }

    private static Vector2 ComputeMoveTowardTarget(
        GameSimulation simulation,
        DungeonMap? map,
        SimHeroState hero,
        SlotBrainState brain,
        Vector2 targetWorld,
        out bool hasPathWaypoint)
    {
        Vector2 toTarget = targetWorld - hero.Position;
        if (toTarget.LengthSquared() <= 0.04f)
        {
            hasPathWaypoint = false;
            return Vector2.Zero;
        }

        if (map == null || HasClearDirectPath(simulation, map, hero, targetWorld, checkGenerators: true))
        {
            hasPathWaypoint = false;
            return toTarget.Normalized();
        }

        Vector2I targetTile = map.WorldToGrid(targetWorld);
        if (TryFindNextStepTowardTile(
                simulation,
                map,
                hero,
                brain,
                targetTile,
                avoidGenerators: true,
                allowLockedDoors: false,
                out Vector2 waypoint)
            || TryFindNextStepTowardTile(
                simulation,
                map,
                hero,
                brain,
                targetTile,
                avoidGenerators: false,
                allowLockedDoors: hero.Keys > 0,
                out waypoint))
        {
            hasPathWaypoint = true;
            Vector2 toWp = waypoint - hero.Position;
            return toWp.LengthSquared() > 0.001f ? toWp.Normalized() : toTarget.Normalized();
        }

        hasPathWaypoint = false;
        return toTarget.Normalized();
    }

    private static bool HasClearDirectPath(
        GameSimulation simulation,
        DungeonMap map,
        SimHeroState hero,
        Vector2 targetWorld,
        bool checkGenerators)
    {
        Vector2 delta = targetWorld - hero.Position;
        float dist = delta.Length();
        if (dist <= 0.25f)
        {
            return true;
        }

        int steps = Math.Clamp((int)MathF.Ceiling(dist / 0.55f), 1, 28);
        for (int s = 1; s <= steps; s++)
        {
            float t = (float)s / steps;
            Vector2 sample = hero.Position + delta * t;
            if (!map.IsWalkableWorldPosition(sample, hero.CollisionRadius, hero.IgnoresInteriorWalls))
            {
                return false;
            }

            if (checkGenerators && !hero.IgnoresInteriorWalls && FindGeneratorNearPoint(simulation, sample, hero.CollisionRadius + 0.1f) != null)
            {
                return false;
            }
        }

        return true;
    }

    private static SimGeneratorState? FindGeneratorNearPoint(GameSimulation simulation, Vector2 point, float extraRadius)
    {
        IReadOnlyList<SimGeneratorState> generators = simulation.Generators.Generators;
        for (int i = 0; i < generators.Count; i++)
        {
            SimGeneratorState gen = generators[i];
            if (!gen.IsAlive)
            {
                continue;
            }

            float minDist = gen.CollisionRadius + extraRadius;
            if (point.DistanceSquaredTo(gen.Position) < minDist * minDist)
            {
                return gen;
            }
        }

        return null;
    }

    private static bool TryFindReachableBoneKey(
        GameSimulation simulation,
        DungeonMap map,
        SimHeroState hero,
        SlotBrainState brain,
        out Vector2 keyWaypoint)
    {
        keyWaypoint = Vector2.Zero;
        float bestDistSq = float.MaxValue;
        Vector2 bestKeyPos = Vector2.Zero;
        bool foundKey = false;

        IReadOnlyList<SimFloorPickup> pickups = simulation.Potions.FloorPickups;
        for (int i = 0; i < pickups.Count; i++)
        {
            SimFloorPickup p = pickups[i];
            if (!p.IsActive || p.Kind != FloorPickupKind.BoneKey)
            {
                continue;
            }

            float distSq = hero.Position.DistanceSquaredTo(p.Position);
            if (distSq < bestDistSq)
            {
                bestDistSq = distSq;
                bestKeyPos = p.Position;
                foundKey = true;
            }
        }

        if (!foundKey)
        {
            return false;
        }

        Vector2I keyTile = map.WorldToGrid(bestKeyPos);
        return TryFindNextStepTowardTile(
            simulation,
            map,
            hero,
            brain,
            keyTile,
            avoidGenerators: false,
            allowLockedDoors: false,
            out keyWaypoint);
    }

    private static bool TryFindNextStepTowardTile(
        GameSimulation simulation,
        DungeonMap map,
        SimHeroState hero,
        SlotBrainState brain,
        Vector2I targetTile,
        bool avoidGenerators,
        bool allowLockedDoors,
        out Vector2 nextWaypoint)
    {
        nextWaypoint = map.GridToWorld(targetTile.X, targetTile.Y);
        Vector2I startTile = map.WorldToGrid(hero.Position);
        if (startTile == targetTile)
        {
            return true;
        }

        if (!map.InBounds(startTile.X, startTile.Y) || !map.InBounds(targetTile.X, targetTile.Y))
        {
            return false;
        }

        int width = map.Width;
        int height = map.Height;
        int total = width * height;
        if (total <= 0 || total > 16384)
        {
            return false;
        }

        if (brain.BfsVisited == null || brain.BfsVisited.Length < total)
        {
            brain.BfsVisited = new bool[total];
            brain.BfsNext = new int[total];
        }

        bool[] visited = brain.BfsVisited;
        int[] nextTowardGoal = brain.BfsNext!;
        Array.Clear(visited, 0, total);
        Array.Fill(nextTowardGoal, -1, 0, total);

        Queue<Vector2I> queue = brain.BfsQueue;
        queue.Clear();

        // Mark alive generator tiles as visited (blocked) when avoidGenerators is requested.
        if (avoidGenerators && !hero.IgnoresInteriorWalls)
        {
            IReadOnlyList<SimGeneratorState> generators = simulation.Generators.Generators;
            for (int g = 0; g < generators.Count; g++)
            {
                SimGeneratorState gen = generators[g];
                if (!gen.IsAlive)
                {
                    continue;
                }

                Vector2I genTile = map.WorldToGrid(gen.Position);
                if (map.InBounds(genTile.X, genTile.Y) && genTile != startTile && genTile != targetTile)
                {
                    visited[genTile.Y * width + genTile.X] = true;
                }
            }
        }

        // BFS backwards from targetTile to startTile so we get the next steps directly without reconstructing the full list.
        int targetIdx = targetTile.Y * width + targetTile.X;
        visited[targetIdx] = true;
        queue.Enqueue(targetTile);

        int startIdx = startTile.Y * width + startTile.X;
        ReadOnlySpan<int> dx = [1, -1, 0, 0];
        ReadOnlySpan<int> dz = [0, 0, 1, -1];

        while (queue.Count > 0)
        {
            Vector2I cur = queue.Dequeue();
            int curIdx = cur.Y * width + cur.X;
            if (curIdx == startIdx)
            {
                int step1Idx = nextTowardGoal[startIdx];
                if (step1Idx < 0)
                {
                    return true;
                }

                Vector2 step1World = map.GridToWorld(step1Idx % width, step1Idx / width);

                // String-pull 1 tile ahead when directly walkable for smoother cornering.
                int step2Idx = nextTowardGoal[step1Idx];
                if (step2Idx >= 0)
                {
                    Vector2 step2World = map.GridToWorld(step2Idx % width, step2Idx / width);
                    if (HasClearDirectPath(simulation, map, hero, step2World, checkGenerators: avoidGenerators))
                    {
                        nextWaypoint = step2World;
                        return true;
                    }
                }

                // If slightly stuck clipping a wall corner in a tight doorway, center in current tile first.
                if (brain.ConsecutiveStuckCount >= 1)
                {
                    Vector2 currentCenter = map.GridToWorld(startTile.X, startTile.Y);
                    if (hero.Position.DistanceSquaredTo(currentCenter) > 0.25f * 0.25f)
                    {
                        nextWaypoint = currentCenter.Lerp(step1World, 0.35f);
                        return true;
                    }
                }

                nextWaypoint = step1World;
                return true;
            }

            for (int d = 0; d < 4; d++)
            {
                int nx = cur.X + dx[d];
                int nz = cur.Y + dz[d];
                if (!map.InBounds(nx, nz))
                {
                    continue;
                }

                int nIdx = nz * width + nx;
                if (visited[nIdx])
                {
                    continue;
                }

                if (nIdx != startIdx && map.IsTileSolidForHero(nx, nz, hero.IgnoresInteriorWalls))
                {
                    if (!allowLockedDoors)
                    {
                        continue;
                    }

                    DungeonTile tile = map.GetTile(nx, nz);
                    if (tile.Kind != DungeonTileKind.LockedDoor || tile.IsOuterPerimeter)
                    {
                        continue;
                    }
                }

                visited[nIdx] = true;
                nextTowardGoal[nIdx] = curIdx;
                queue.Enqueue(new Vector2I(nx, nz));
            }
        }

        return false;
    }

    private static Vector2 Rotate(Vector2 v, float radians)
    {
        float cos = MathF.Cos(radians);
        float sin = MathF.Sin(radians);
        return new Vector2(v.X * cos - v.Y * sin, v.X * sin + v.Y * cos);
    }
}
