using System;
using System.Collections.Generic;
using ArcaneGuantlet.Combat;
using ArcaneGuantlet.Entities;
using Godot;

namespace ArcaneGuantlet.Core;

/// <summary>
/// Discrete deterministic simulation event categories emitted on each 60 Hz tick.
/// Consumed by presentation/audio layers without coupling simulation to Godot Nodes.
/// </summary>
public enum SimEventKind : byte
{
    ProjectileSpawned = 0,
    ProjectileImpacted = 1,
    HeroMeleeSwing = 2,
    HeroDamaged = 3,
    HeroDefeated = 4,
    PotionTriggered = 5,
    StoneFormHit = 6,
    PickupCollected = 7,
    ImpTurretSpawned = 8,
    ShadowstepActivated = 9,
    EnemyDamaged = 10,
    EnemyKilled = 11,
    EnemyVanished = 12,
    GeneratorDamaged = 13,
    GeneratorTierDown = 14,
    GeneratorDestroyed = 15,
    BombExploded = 16,
}

/// <summary>
/// Lightweight value-type simulation event emitted during <see cref="GameSimulation.Step"/>.
/// </summary>
public readonly record struct SimEvent(
    SimEventKind Kind,
    int SourceSlot,
    int TargetSlot,
    Vector2 Position,
    Vector2 Direction,
    int Value,
    HeroClass HeroClass = HeroClass.Grokk,
    ProjectileKind ProjectileKind = ProjectileKind.TuskSpear,
    ProjectileImpactReason ImpactReason = ProjectileImpactReason.None,
    EnemyKind EnemyKind = EnemyKind.Ghoul,
    GeneratorKind GeneratorKind = GeneratorKind.BonePile);

/// <summary>
/// Deterministic simulation state for a single hero slot (0..3).
/// Pure data container with no Godot scene-tree dependencies.
/// </summary>
public sealed class SimHeroState
{
    public int SlotIndex { get; }
    public bool IsActive { get; internal set; }
    public bool IsAlive { get; internal set; }
    public HeroClass HeroClass { get; internal set; } = HeroClass.Grokk;

    /// <summary>Current world-space XZ position.</summary>
    public Vector2 Position { get; internal set; }

    /// <summary>Previous tick's world-space XZ position for render interpolation.</summary>
    public Vector2 PrevPosition { get; internal set; }

    /// <summary>Normalized XZ aim direction.</summary>
    public Vector2 AimDirection { get; internal set; } = Vector2.Right;

    public float MoveSpeed { get; internal set; } = GameSimulation.DefaultMoveSpeed;
    public float CollisionRadius { get; internal set; } = GameSimulation.DefaultCollisionRadius;

    public int Health { get; internal set; } = HeroData.DefaultMaxHealth;
    public int MaxHealth { get; internal set; } = HeroData.DefaultMaxHealth;
    public int Potions { get; internal set; } = HeroData.DefaultStartingPotions;
    public int Score { get; internal set; }
    public int Gold { get; internal set; }

    public float FireCooldown { get; internal set; }
    public float MeleeCooldown { get; internal set; }
    public float AttackPoseTimer { get; internal set; }
    public float MeleeSwingTimer { get; internal set; }
    public float MeleeSwingDuration { get; internal set; }
    public Vector2 MeleeSwingDirection { get; internal set; } = Vector2.Right;
    public float HitFlashTimer { get; internal set; }

    /// <summary>Remaining duration of Grokk's Bloodrage (+50% melee &amp; shot damage).</summary>
    public float BloodrageTimer { get; internal set; }
    public bool IsBloodrageActive => BloodrageTimer > 0.0f;

    /// <summary>Remaining duration of Nyx's Shadowstep (invisible to enemies).</summary>
    public float ShadowstepTimer { get; internal set; }
    public bool IsShadowstepActive => ShadowstepTimer > 0.0f;

    /// <summary>Consecutive seconds standing still (Vesper enters Stone Form at 1.5s).</summary>
    public float StandStillTimer { get; internal set; }

    /// <summary>True when Vesper has stood still for at least 1.5s (50% damage reduction).</summary>
    public bool IsStoneForm { get; internal set; }

    /// <summary>Visual regen shimmer timer triggered when Grokk eats food (Troll Hide).</summary>
    public float RegenShimmerTimer { get; internal set; }

    /// <summary>Deterministic walk-hop / idle-breathing cycle phase in [0, Tau).</summary>
    public float WalkTime { get; internal set; }

    public bool IsMoving { get; internal set; }
    public InputButtons LastButtons { get; internal set; }

    internal SimHeroState(int slotIndex)
    {
        SlotIndex = slotIndex;
    }
}

/// <summary>
/// Pure C# fixed-timestep (60 Hz) deterministic game simulation.
/// Contains no Godot Node inheritance or scene-tree access, keeping it ready
/// for host-authoritative networking and client-side prediction.
/// </summary>
public sealed class GameSimulation
{
    public const int TickRate = 60;
    public const float FixedDelta = 1.0f / TickRate;
    public const int MaxPlayers = 4;
    public const float DefaultMoveSpeed = 5.5f;
    public const float DefaultCollisionRadius = 0.55f;
    public const float HitFlashDuration = 0.14f;

    private const float MotionEpsilonSq = 0.0001f;

    private readonly SimHeroState[] _heroes;
    private readonly List<SimEvent> _events = new(64);
    private int _consumedPotionBlastCount;
    private int _consumedPetrifyWaveCount;

    public uint CurrentTick { get; private set; }
    public DeterministicRng Rng { get; }
    public Rect2 PlayableBounds { get; private set; }
    public bool FriendlyFireEnabled { get; set; }

    /// <summary>Hero slot currently marked by a Cursed Hex (-1 if none).</summary>
    public int HexedHeroSlot { get; internal set; } = -1;

    /// <summary>Room exit position used by fleeing Kobold Pickpockets (defaults to top-right/east edge).</summary>
    public Vector2 RoomExitPosition { get; set; }

    public IReadOnlyList<SimHeroState> Heroes => _heroes;
    public ProjectileSystem Projectiles { get; } = new();
    public PotionSystem Potions { get; } = new();
    public EnemySystem Enemies { get; } = new();
    public GeneratorSystem Generators { get; } = new();
    public TryFindNearestTurretTarget? TurretTargetProvider { get; set; }
    public IReadOnlyList<SimEvent> Events => _events;

    public GameSimulation(ulong seed, Rect2 playableBounds)
    {
        Rng = new DeterministicRng(seed);
        PlayableBounds = playableBounds.Abs();
        RoomExitPosition = ComputeDefaultExitPosition(PlayableBounds);
        TurretTargetProvider = Enemies.TryFindNearestTurretTarget;

        _heroes = new SimHeroState[MaxPlayers];
        for (int i = 0; i < MaxPlayers; i++)
        {
            _heroes[i] = new SimHeroState(i);
        }
    }

    public void SetPlayableBounds(Rect2 playableBounds)
    {
        PlayableBounds = playableBounds.Abs();
        RoomExitPosition = ComputeDefaultExitPosition(PlayableBounds);
    }

    private static Vector2 ComputeDefaultExitPosition(Rect2 bounds)
    {
        return new Vector2(bounds.End.X - 0.6f, bounds.Position.Y + MathF.Min(1.2f, bounds.Size.Y * 0.5f));
    }

    /// <summary>
    /// Activates and positions a hero in the specified slot (0..3) using the hero class's
    /// locked stat profile from <see cref="HeroData"/>.
    /// </summary>
    public SimHeroState SpawnHero(
        int slot,
        Vector2 startPosition,
        HeroClass heroClass = HeroClass.Grokk)
    {
        HeroProfile profile = HeroData.GetProfile(heroClass);
        return SpawnHero(slot, startPosition, heroClass, profile.MoveSpeedUnits, profile.CollisionRadius);
    }

    /// <summary>
    /// Activates and positions a hero in the specified slot (0..3) with explicit speed and radius overrides.
    /// </summary>
    public SimHeroState SpawnHero(
        int slot,
        Vector2 startPosition,
        HeroClass heroClass,
        float moveSpeed,
        float collisionRadius)
    {
        ValidateSlot(slot);

        HeroProfile profile = HeroData.GetProfile(heroClass);
        float safeSpeed = float.IsFinite(moveSpeed) ? MathF.Max(0.0f, moveSpeed) : profile.MoveSpeedUnits;
        float safeRadius = float.IsFinite(collisionRadius) ? MathF.Max(0.0f, collisionRadius) : profile.CollisionRadius;
        Vector2 clampedPos = ClampToPlayableBounds(startPosition, safeRadius);

        SimHeroState hero = _heroes[slot];
        hero.IsActive = true;
        hero.IsAlive = hero.IsActive;
        hero.HeroClass = heroClass;
        hero.MoveSpeed = safeSpeed;
        hero.CollisionRadius = safeRadius;
        hero.MaxHealth = profile.MaxHealth;
        hero.Health = profile.MaxHealth;
        hero.Potions = profile.StartingPotions;
        hero.Score = 0;
        hero.Gold = 0;
        hero.FireCooldown = 0.0f;
        hero.MeleeCooldown = 0.0f;
        hero.AttackPoseTimer = 0.0f;
        hero.MeleeSwingTimer = 0.0f;
        hero.MeleeSwingDuration = profile.MeleeSwingDuration;
        hero.MeleeSwingDirection = Vector2.Right;
        hero.HitFlashTimer = 0.0f;
        hero.BloodrageTimer = 0.0f;
        hero.ShadowstepTimer = 0.0f;
        hero.StandStillTimer = 0.0f;
        hero.IsStoneForm = false;
        hero.RegenShimmerTimer = 0.0f;
        hero.Position = clampedPos;
        hero.PrevPosition = clampedPos;
        hero.AimDirection = Vector2.Right;
        hero.WalkTime = 0.0f;
        hero.IsMoving = false;
        hero.LastButtons = InputButtons.None;

        return hero;
    }

    /// <summary>
    /// Switches an active hero's class in-place while preserving position, aim, score, and gold.
    /// </summary>
    public SimHeroState SetHeroClass(int slot, HeroClass heroClass)
    {
        ValidateSlot(slot);
        SimHeroState hero = _heroes[slot];
        HeroProfile profile = HeroData.GetProfile(heroClass);

        hero.HeroClass = heroClass;
        hero.MoveSpeed = profile.MoveSpeedUnits;
        hero.CollisionRadius = profile.CollisionRadius;
        hero.MaxHealth = profile.MaxHealth;
        hero.Health = Math.Clamp(hero.Health, 1, profile.MaxHealth);
        hero.IsAlive = hero.IsActive;
        hero.FireCooldown = 0.0f;
        hero.MeleeCooldown = 0.0f;
        hero.AttackPoseTimer = 0.0f;
        hero.MeleeSwingTimer = 0.0f;
        hero.MeleeSwingDuration = profile.MeleeSwingDuration;
        hero.BloodrageTimer = 0.0f;
        hero.ShadowstepTimer = 0.0f;
        hero.StandStillTimer = 0.0f;
        hero.IsStoneForm = false;
        hero.RegenShimmerTimer = 0.0f;
        hero.Position = ClampToPlayableBounds(hero.Position, hero.CollisionRadius);
        hero.PrevPosition = hero.Position;

        return hero;
    }

    /// <summary>
    /// Deactivates a hero slot cleanly.
    /// </summary>
    public void DespawnHero(int slot)
    {
        ValidateSlot(slot);
        SimHeroState hero = _heroes[slot];
        hero.IsActive = false;
        hero.IsAlive = false;
        hero.IsMoving = false;
        hero.FireCooldown = 0.0f;
        hero.MeleeCooldown = 0.0f;
        hero.AttackPoseTimer = 0.0f;
        hero.MeleeSwingTimer = 0.0f;
        hero.HitFlashTimer = 0.0f;
        hero.BloodrageTimer = 0.0f;
        hero.ShadowstepTimer = 0.0f;
        hero.StandStillTimer = 0.0f;
        hero.IsStoneForm = false;
        hero.RegenShimmerTimer = 0.0f;
        hero.LastButtons = InputButtons.None;
        if (HexedHeroSlot == slot)
        {
            HexedHeroSlot = -1;
        }
    }

    /// <summary>
    /// Spawns a deterministic floor pickup (Soul Vial, Gold Hoard, or Food) clamped inside playable bounds.
    /// </summary>
    public SimFloorPickup SpawnFloorPickup(FloorPickupKind kind, Vector2 position, int value = 100)
    {
        float radius = PotionConstants.DefaultPickupRadius;
        Vector2 clampedPos = ClampToPlayableBounds(position, radius);
        int resolvedValue = kind == FloorPickupKind.SoulVial
            ? Math.Max(1, value <= 0 ? 1 : value)
            : (value > 0 ? value : PotionConstants.BaseFoodHeal);
        return Potions.SpawnFloorPickup(kind, clampedPos, resolvedValue, radius);
    }

    /// <summary>
    /// Spawns a deterministic enemy of the given kind and tier (1..3) clamped inside playable bounds.
    /// </summary>
    public SimEnemyState SpawnEnemy(
        EnemyKind kind,
        int tier,
        Vector2 position,
        uint sourceGeneratorId = 0)
    {
        return Enemies.Spawn(kind, tier, position, PlayableBounds, Rng, sourceGeneratorId);
    }

    /// <summary>
    /// Spawns a deterministic 3-tier enemy generator clamped inside playable bounds.
    /// </summary>
    public SimGeneratorState SpawnGenerator(
        GeneratorKind kind,
        int tier,
        Vector2 position)
    {
        return Generators.Spawn(kind, tier, position, PlayableBounds, Rng);
    }

    /// <summary>
    /// Grants carried Soul Vials (potions) to an active hero slot.
    /// </summary>
    public void GrantPotion(int slot, int amount = 1)
    {
        ValidateSlot(slot);
        if (amount <= 0)
        {
            return;
        }

        SimHeroState hero = _heroes[slot];
        if (!hero.IsActive)
        {
            return;
        }

        hero.Potions += amount;
    }

    /// <summary>
    /// Finds the nearest active, living, non-Shadowstep hero from <paramref name="fromPos"/>.
    /// Prioritizes <paramref name="preferredSlot"/>, then <see cref="HexedHeroSlot"/> (Cursed Hex aggro override),
    /// then the nearest visible hero. Returns -1 when no visible living hero exists.
    /// </summary>
    public int FindNearestVisibleHero(Vector2 fromPos, int? preferredSlot = null)
    {
        if (preferredSlot.HasValue)
        {
            int pref = preferredSlot.Value;
            if (pref >= 0 && pref < MaxPlayers)
            {
                SimHeroState preferred = _heroes[pref];
                if (preferred.IsActive && preferred.IsAlive && !preferred.IsShadowstepActive)
                {
                    return pref;
                }
            }
        }

        if (HexedHeroSlot >= 0 && HexedHeroSlot < MaxPlayers)
        {
            SimHeroState hexed = _heroes[HexedHeroSlot];
            if (hexed.IsActive && hexed.IsAlive && !hexed.IsShadowstepActive)
            {
                return HexedHeroSlot;
            }
        }

        return FindNearestVisibleHeroIgnoringHex(fromPos);
    }

    /// <summary>
    /// Finds the nearest active, living, non-Shadowstep hero from <paramref name="fromPos"/>
    /// without applying the Cursed Hex override (used by free-floating Cursed Hex runes).
    /// </summary>
    public int FindNearestVisibleHeroIgnoringHex(Vector2 fromPos)
    {
        return FindNearestVisibleHeroExcluding(fromPos, excludedSlot: -1);
    }

    /// <summary>
    /// Finds the nearest active, living, non-Shadowstep hero from <paramref name="fromPos"/>
    /// excluding <paramref name="excludedSlot"/> (used when Cursed Hex jumps off Nyx on Shadowstep).
    /// </summary>
    public int FindNearestVisibleHeroExcluding(Vector2 fromPos, int excludedSlot)
    {
        int bestSlot = -1;
        float bestDistSq = float.PositiveInfinity;

        for (int i = 0; i < MaxPlayers; i++)
        {
            if (i == excludedSlot)
            {
                continue;
            }

            SimHeroState candidate = _heroes[i];
            if (!candidate.IsActive || !candidate.IsAlive || candidate.IsShadowstepActive)
            {
                continue;
            }

            float distSq = fromPos.DistanceSquaredTo(candidate.Position);
            if (bestSlot < 0 || distSq < bestDistSq)
            {
                bestDistSq = distSq;
                bestSlot = i;
            }
        }

        return bestSlot;
    }

    /// <summary>
    /// Computes a hero's deterministic ranged damage against enemies and generators
    /// (including Grokk's +50% Bloodrage bonus when active).
    /// </summary>
    public static int GetHeroShotDamage(SimHeroState hero, HeroProfile profile)
    {
        int baseDmg = profile.ShotDamage;
        return hero.IsBloodrageActive
            ? Math.Max(1, (int)MathF.Round(baseDmg * PotionConstants.BloodrageDamageMultiplier))
            : baseDmg;
    }

    /// <summary>
    /// Computes a hero's deterministic melee damage against enemies and generators
    /// (including Grokk's +50% Bloodrage bonus when active).
    /// </summary>
    public static int GetHeroMeleeDamage(SimHeroState hero, HeroProfile profile)
    {
        int baseDmg = profile.MeleeDamage;
        return hero.IsBloodrageActive
            ? Math.Max(1, (int)MathF.Round(baseDmg * PotionConstants.BloodrageDamageMultiplier))
            : baseDmg;
    }

    /// <summary>
    /// Applies deterministic damage to an active living hero with armor mitigation (unless ignored)
    /// and triggers hit-flash and simulation events.
    /// </summary>
    public int ApplyDamageToHero(int slot, int rawDamage, bool ignoreArmor = false, int sourceSlot = -1)
    {
        if (slot < 0 || slot >= MaxPlayers || rawDamage <= 0)
        {
            return 0;
        }

        SimHeroState hero = _heroes[slot];
        if (!hero.IsActive || !hero.IsAlive)
        {
            return 0;
        }

        HeroProfile profile = HeroData.GetProfile(hero.HeroClass);
        int afterArmor = ignoreArmor
            ? rawDamage
            : Math.Max(1, (int)MathF.Round(rawDamage * profile.ArmorDamageMultiplier));

        int finalDamage = afterArmor;
        bool stoneFormTriggered = !ignoreArmor && hero.HeroClass == HeroClass.Vesper && hero.IsStoneForm;
        if (stoneFormTriggered)
        {
            finalDamage = Math.Max(1, (int)MathF.Round(afterArmor * PotionConstants.StoneFormDamageMultiplier));
        }

        hero.Health = Math.Max(0, hero.Health - finalDamage);
        hero.HitFlashTimer = HitFlashDuration;

        if (stoneFormTriggered)
        {
            _events.Add(new SimEvent(
                SimEventKind.StoneFormHit,
                SourceSlot: sourceSlot,
                TargetSlot: slot,
                Position: hero.Position,
                Direction: hero.AimDirection,
                Value: finalDamage,
                HeroClass: hero.HeroClass));
        }

        _events.Add(new SimEvent(
            SimEventKind.HeroDamaged,
            SourceSlot: sourceSlot,
            TargetSlot: slot,
            Position: hero.Position,
            Direction: hero.AimDirection,
            Value: finalDamage,
            HeroClass: hero.HeroClass));

        if (hero.Health <= 0)
        {
            hero.IsAlive = false;
            hero.IsMoving = false;
            if (HexedHeroSlot == slot)
            {
                HexedHeroSlot = -1;
            }

            _events.Add(new SimEvent(
                SimEventKind.HeroDefeated,
                SourceSlot: sourceSlot,
                TargetSlot: slot,
                Position: hero.Position,
                Direction: hero.AimDirection,
                Value: 0,
                HeroClass: hero.HeroClass));
        }

        return finalDamage;
    }

    /// <summary>
    /// Advances the simulation by exactly one deterministic 60 Hz tick.
    /// </summary>
    public void Step(ReadOnlySpan<PlayerInput> inputs)
    {
        _events.Clear();
        Projectiles.ClearTickEvents();
        Potions.ClearTickEvents();
        _consumedPotionBlastCount = 0;
        _consumedPetrifyWaveCount = 0;

        for (int i = 0; i < MaxPlayers; i++)
        {
            SimHeroState hero = _heroes[i];
            if (!hero.IsActive)
            {
                continue;
            }

            hero.PrevPosition = hero.Position;
            hero.FireCooldown = MathF.Max(0.0f, hero.FireCooldown - FixedDelta);
            hero.MeleeCooldown = MathF.Max(0.0f, hero.MeleeCooldown - FixedDelta);
            hero.AttackPoseTimer = MathF.Max(0.0f, hero.AttackPoseTimer - FixedDelta);
            hero.MeleeSwingTimer = MathF.Max(0.0f, hero.MeleeSwingTimer - FixedDelta);
            hero.HitFlashTimer = MathF.Max(0.0f, hero.HitFlashTimer - FixedDelta);
            hero.BloodrageTimer = MathF.Max(0.0f, hero.BloodrageTimer - FixedDelta);
            hero.ShadowstepTimer = MathF.Max(0.0f, hero.ShadowstepTimer - FixedDelta);
            hero.RegenShimmerTimer = MathF.Max(0.0f, hero.RegenShimmerTimer - FixedDelta);

            if (!hero.IsAlive)
            {
                hero.IsMoving = false;
                hero.StandStillTimer = 0.0f;
                hero.IsStoneForm = false;
                hero.BloodrageTimer = 0.0f;
                hero.ShadowstepTimer = 0.0f;
                hero.RegenShimmerTimer = 0.0f;
                hero.LastButtons = InputButtons.None;
                continue;
            }

            PlayerInput rawInput = i < inputs.Length ? inputs[i] : PlayerInput.Empty;
            PlayerInput input = rawInput.Sanitize();

            float moveLenSq = input.Move.LengthSquared();
            hero.IsMoving = moveLenSq > MotionEpsilonSq;
            if (hero.IsMoving)
            {
                Vector2 nextPosition = hero.Position + input.Move * (hero.MoveSpeed * FixedDelta);
                nextPosition = ResolveHeroGeneratorPushout(nextPosition, hero.CollisionRadius);
                hero.Position = ClampToPlayableBounds(nextPosition, hero.CollisionRadius);
                hero.WalkTime = (hero.WalkTime + FixedDelta * 12.0f * MathF.Sqrt(moveLenSq)) % Mathf.Tau;
                hero.StandStillTimer = 0.0f;
                hero.IsStoneForm = false;
            }
            else
            {
                hero.WalkTime = (hero.WalkTime + FixedDelta * 3.0f) % Mathf.Tau;
                if (hero.HeroClass == HeroClass.Vesper)
                {
                    hero.StandStillTimer += FixedDelta;
                    if (hero.StandStillTimer >= PotionConstants.StoneFormStandThreshold)
                    {
                        hero.IsStoneForm = true;
                    }
                }
                else
                {
                    hero.StandStillTimer = 0.0f;
                    hero.IsStoneForm = false;
                }
            }

            if (input.Aim.LengthSquared() > MotionEpsilonSq)
            {
                hero.AimDirection = input.Aim;
            }

            HeroProfile profile = HeroData.GetProfile(hero.HeroClass);

            bool potionPressed = input.UsePotion && (hero.LastButtons & InputButtons.Potion) == 0;
            if (potionPressed && hero.Potions > 0)
            {
                hero.Potions--;
                TriggerClassPotionInternal(hero.HeroClass, hero.SlotIndex, hero.Position, isShotVial: false);
            }

            if (input.IsFiring && hero.FireCooldown <= 0.0f)
            {
                ExecuteHeroFire(hero, profile);
            }

            if (input.IsMelee && hero.MeleeCooldown <= 0.0f)
            {
                ExecuteHeroMelee(hero, profile);
            }

            hero.LastButtons = input.Buttons;
        }

        // Resolve drunk potions immediately before turrets/generators/enemies act so panic potions
        // kill or freeze nearby threats on this exact tick.
        ResolvePotionBlastsAndPetrify();

        ResolveFloorPickups();
        Potions.StepImpTurrets(FixedDelta, Projectiles, TurretTargetProvider);
        Generators.Step(FixedDelta, Enemies, PlayableBounds, Rng);
        Enemies.Step(FixedDelta, this);

        Projectiles.Step(FixedDelta, PlayableBounds);
        ResolveLobbedBombImpacts();
        ResolveProjectileFloorPickupCollisions();
        ResolvePotionBlastsAndPetrify();
        ResolveProjectileEnemyAndGeneratorCollisions();
        ResolveProjectileHeroCollisions();
        ForwardProjectileImpactEvents();

        Enemies.PruneDead();
        Generators.PruneDestroyed();
        Projectiles.PruneInactive();
        Potions.PruneInactive();

        CurrentTick++;
    }

    private void TriggerClassPotionInternal(HeroClass heroClass, int casterSlot, Vector2 origin, bool isShotVial)
    {
        PotionTriggerResult result = Potions.TriggerClassPotion(heroClass, casterSlot, origin, isShotVial);

        SimHeroState? caster = casterSlot >= 0 && casterSlot < MaxPlayers ? _heroes[casterSlot] : null;
        if (caster != null && caster.IsActive && caster.IsAlive)
        {
            if (heroClass == HeroClass.Grokk)
            {
                caster.BloodrageTimer = MathF.Max(caster.BloodrageTimer, result.EffectDuration);
            }
            else if (heroClass == HeroClass.Nyx)
            {
                caster.ShadowstepTimer = MathF.Max(caster.ShadowstepTimer, result.EffectDuration);
                Enemies.OnHeroShadowstepActivated(casterSlot, this);
                _events.Add(new SimEvent(
                    SimEventKind.ShadowstepActivated,
                    SourceSlot: casterSlot,
                    TargetSlot: isShotVial ? 1 : 0,
                    Position: result.Origin,
                    Direction: caster.AimDirection,
                    Value: (int)MathF.Round(result.EffectDuration * 1000.0f),
                    HeroClass: heroClass));
            }
        }

        if (heroClass == HeroClass.Malachar && result.SpawnedTurretId != 0)
        {
            _events.Add(new SimEvent(
                SimEventKind.ImpTurretSpawned,
                SourceSlot: casterSlot,
                TargetSlot: (int)result.SpawnedTurretId,
                Position: result.Origin,
                Direction: Vector2.Right,
                Value: (int)MathF.Round(result.EffectDuration * 1000.0f),
                HeroClass: heroClass));
        }

        _events.Add(new SimEvent(
            SimEventKind.PotionTriggered,
            SourceSlot: casterSlot,
            TargetSlot: isShotVial ? 1 : 0,
            Position: result.Origin,
            Direction: Vector2.Zero,
            Value: result.MagicDamage,
            HeroClass: heroClass));
    }

    private void ExecuteHeroFire(SimHeroState hero, HeroProfile profile)
    {
        Vector2 aimDir = NormalizeSafe(hero.AimDirection);
        Vector2 spawnOrigin = ComputeProjectileSpawnOrigin(hero, profile, aimDir);
        int shotDamage = GetHeroShotDamage(hero, profile);

        Projectiles.Spawn(new ProjectileSpawnRequest(
            Kind: profile.ProjectileKind,
            OwnerKind: ProjectileOwnerKind.Hero,
            OwnerSlot: hero.SlotIndex,
            Origin: spawnOrigin,
            Direction: aimDir,
            Speed: profile.ShotSpeed,
            Radius: profile.ShotRadius,
            Damage: shotDamage,
            Lifetime: profile.ShotLifetime,
            AppliesVenom: hero.HeroClass == HeroClass.Nyx));

        hero.FireCooldown = profile.ShotCooldown;
        float poseDuration = MathF.Min(0.18f, profile.ShotCooldown * 0.65f);
        hero.AttackPoseTimer = MathF.Max(hero.AttackPoseTimer, poseDuration);

        _events.Add(new SimEvent(
            SimEventKind.ProjectileSpawned,
            SourceSlot: hero.SlotIndex,
            TargetSlot: -1,
            Position: spawnOrigin,
            Direction: aimDir,
            Value: shotDamage,
            HeroClass: hero.HeroClass,
            ProjectileKind: profile.ProjectileKind));
    }

    private void ExecuteHeroMelee(SimHeroState hero, HeroProfile profile)
    {
        Vector2 swingDir = NormalizeSafe(hero.AimDirection);
        int meleeDamage = GetHeroMeleeDamage(hero, profile);

        hero.MeleeCooldown = profile.MeleeCooldown;
        hero.MeleeSwingDuration = profile.MeleeSwingDuration;
        hero.MeleeSwingTimer = profile.MeleeSwingDuration;
        hero.MeleeSwingDirection = swingDir;
        hero.AttackPoseTimer = MathF.Max(hero.AttackPoseTimer, profile.MeleeSwingDuration);

        _events.Add(new SimEvent(
            SimEventKind.HeroMeleeSwing,
            SourceSlot: hero.SlotIndex,
            TargetSlot: -1,
            Position: hero.Position,
            Direction: swingDir,
            Value: meleeDamage,
            HeroClass: hero.HeroClass));

        // Hero melee vs enemies (Bloodrage +50% applies; Wraith & Reaper are melee-immune).
        IReadOnlyList<SimEnemyState> enemies = Enemies.Enemies;
        for (int e = 0; e < enemies.Count; e++)
        {
            SimEnemyState enemy = enemies[e];
            if (!enemy.IsAlive)
            {
                continue;
            }

            if (IsInsideMeleeArc(hero.Position, swingDir, profile.MeleeRange, profile.MeleeArcCos, enemy.Position, enemy.CollisionRadius))
            {
                int dealt = Enemies.ApplyDamage(
                    enemy,
                    meleeDamage,
                    isMelee: true,
                    isPotion: false,
                    appliesVenom: false,
                    sourceSlot: hero.SlotIndex,
                    out bool wasKilled,
                    out int scoreReward);

                if (dealt > 0)
                {
                    OnEnemyDamagedInternal(enemy, hero.SlotIndex, dealt, wasKilled, scoreReward);
                }
            }
        }

        // Hero melee vs generators (Bloodrage +50% applies so Grokk is the generator breaker).
        IReadOnlyList<SimGeneratorState> generators = Generators.Generators;
        for (int g = 0; g < generators.Count; g++)
        {
            SimGeneratorState gen = generators[g];
            if (!gen.IsAlive)
            {
                continue;
            }

            if (IsInsideMeleeArc(hero.Position, swingDir, profile.MeleeRange, profile.MeleeArcCos, gen.Position, gen.CollisionRadius))
            {
                ApplyGeneratorHitInternal(gen, meleeDamage, hero.SlotIndex);
            }
        }

        if (!FriendlyFireEnabled)
        {
            return;
        }

        for (int targetSlot = 0; targetSlot < MaxPlayers; targetSlot++)
        {
            if (targetSlot == hero.SlotIndex)
            {
                continue;
            }

            SimHeroState target = _heroes[targetSlot];
            if (!target.IsActive || !target.IsAlive)
            {
                continue;
            }

            if (IsInsideMeleeArc(hero.Position, swingDir, profile.MeleeRange, profile.MeleeArcCos, target.Position, target.CollisionRadius))
            {
                // Friendly Fire rule: Bloodrage bonus affects enemies only, never teammates.
                ApplyDamageToHero(targetSlot, profile.MeleeDamage, ignoreArmor: false, sourceSlot: hero.SlotIndex);
            }
        }
    }

    private void ResolveFloorPickups()
    {
        IReadOnlyList<SimFloorPickup> pickups = Potions.FloorPickups;
        float impFetchRangeSq = PotionConstants.ImpFetchRange * PotionConstants.ImpFetchRange;

        for (int i = 0; i < pickups.Count; i++)
        {
            SimFloorPickup pickup = pickups[i];
            if (!pickup.IsActive)
            {
                continue;
            }

            // Malachar's Imp Fetch: auto-collects Gold Hoards only within 1 tile (2.0 units).
            // Explicitly NEVER grabs Soul Vials, Food, or non-gold pickups.
            if (PotionSystem.CanImpFetch(pickup.Kind))
            {
                int fetchSlot = -1;
                float bestDistSq = impFetchRangeSq;
                for (int h = 0; h < MaxPlayers; h++)
                {
                    SimHeroState hero = _heroes[h];
                    if (!hero.IsActive || !hero.IsAlive || hero.HeroClass != HeroClass.Malachar)
                    {
                        continue;
                    }

                    float distSq = hero.Position.DistanceSquaredTo(pickup.Position);
                    if (distSq <= bestDistSq)
                    {
                        if (fetchSlot < 0 || distSq < bestDistSq)
                        {
                            bestDistSq = distSq;
                            fetchSlot = h;
                        }
                    }
                }

                if (fetchSlot >= 0)
                {
                    CollectFloorPickup(_heroes[fetchSlot], pickup);
                    continue;
                }
            }

            // Standard walk-over collection in deterministic slot order.
            for (int h = 0; h < MaxPlayers; h++)
            {
                SimHeroState hero = _heroes[h];
                if (!hero.IsActive || !hero.IsAlive)
                {
                    continue;
                }

                float collectRadius = hero.CollisionRadius + pickup.Radius;
                if (hero.Position.DistanceSquaredTo(pickup.Position) <= collectRadius * collectRadius)
                {
                    CollectFloorPickup(hero, pickup);
                    break;
                }
            }
        }
    }

    private void CollectFloorPickup(SimHeroState hero, SimFloorPickup pickup)
    {
        int appliedValue = pickup.Value;

        switch (pickup.Kind)
        {
            case FloorPickupKind.GoldHoard:
                hero.Gold += pickup.Value;
                hero.Score += pickup.Value;
                break;

            case FloorPickupKind.SoulVial:
                hero.Potions += 1;
                appliedValue = 1;
                break;

            case FloorPickupKind.Food:
                int baseHeal = pickup.Value > 0 ? pickup.Value : PotionConstants.BaseFoodHeal;
                int heal = hero.HeroClass == HeroClass.Grokk
                    ? (int)MathF.Round(baseHeal * PotionConstants.TrollHideFoodHealMultiplier)
                    : baseHeal;
                hero.Health = Math.Min(hero.MaxHealth, hero.Health + heal);
                if (hero.HeroClass == HeroClass.Grokk)
                {
                    hero.RegenShimmerTimer = PotionConstants.RegenShimmerDuration;
                }

                appliedValue = heal;
                break;
        }

        Potions.DeactivateFloorPickup(pickup);
        _events.Add(new SimEvent(
            SimEventKind.PickupCollected,
            SourceSlot: (int)pickup.Kind,
            TargetSlot: hero.SlotIndex,
            Position: pickup.Position,
            Direction: Vector2.Zero,
            Value: appliedValue,
            HeroClass: hero.HeroClass));
    }

    private void ResolveProjectileFloorPickupCollisions()
    {
        IReadOnlyList<SimProjectile> projectiles = Projectiles.Projectiles;
        IReadOnlyList<SimFloorPickup> pickups = Potions.FloorPickups;

        for (int p = 0; p < projectiles.Count; p++)
        {
            SimProjectile proj = projectiles[p];
            if (!proj.IsActive || proj.OwnerKind != ProjectileOwnerKind.Hero)
            {
                continue;
            }

            for (int i = 0; i < pickups.Count; i++)
            {
                SimFloorPickup pickup = pickups[i];
                if (!pickup.IsActive || pickup.Kind != FloorPickupKind.SoulVial)
                {
                    continue;
                }

                float hitRadius = proj.Radius + pickup.Radius;
                if (proj.Position.DistanceSquaredTo(pickup.Position) <= hitRadius * hitRadius)
                {
                    Vector2 vialPos = pickup.Position;
                    Potions.DeactivateFloorPickup(pickup);
                    Projectiles.Deactivate(proj, ProjectileImpactReason.TargetHit, targetSlot: -1);

                    HeroClass shooterClass = proj.OwnerSlot >= 0 && proj.OwnerSlot < MaxPlayers
                        ? _heroes[proj.OwnerSlot].HeroClass
                        : HeroClass.Grokk;
                    TriggerClassPotionInternal(shooterClass, proj.OwnerSlot, vialPos, isShotVial: true);
                    break;
                }
            }
        }
    }

    internal void OnEnemyDamagedInternal(
        SimEnemyState enemy,
        int sourceSlot,
        int damageDealt,
        bool wasKilled,
        int scoreReward)
    {
        if (damageDealt > 0)
        {
            _events.Add(new SimEvent(
                SimEventKind.EnemyDamaged,
                SourceSlot: sourceSlot,
                TargetSlot: (int)enemy.Id,
                Position: enemy.Position,
                Direction: enemy.FacingDirection,
                Value: damageDealt,
                EnemyKind: enemy.Kind));
        }

        if (wasKilled)
        {
            AwardScoreToSlot(sourceSlot, scoreReward);
            if (enemy.Kind == EnemyKind.KoboldPickpocket)
            {
                if (enemy.StolenPotions > 0)
                {
                    SpawnFloorPickup(
                        FloorPickupKind.SoulVial,
                        enemy.Position + new Vector2(-0.45f, 0.0f),
                        value: enemy.StolenPotions);
                }

                Vector2 goldDropPos = enemy.StolenPotions > 0
                    ? enemy.Position + new Vector2(0.45f, 0.0f)
                    : enemy.Position;
                SpawnFloorPickup(
                    FloorPickupKind.GoldHoard,
                    goldDropPos,
                    value: enemy.StolenGold + 200);
            }

            _events.Add(new SimEvent(
                SimEventKind.EnemyKilled,
                SourceSlot: sourceSlot,
                TargetSlot: (int)enemy.Id,
                Position: enemy.Position,
                Direction: enemy.FacingDirection,
                Value: scoreReward,
                EnemyKind: enemy.Kind));
        }
    }

    internal void EmitStoneFormBounceInternal(int heroSlot, Vector2 bouncePos)
    {
        if (heroSlot < 0 || heroSlot >= MaxPlayers)
        {
            return;
        }

        SimHeroState hero = _heroes[heroSlot];
        if (!hero.IsActive || !hero.IsAlive)
        {
            return;
        }

        _events.Add(new SimEvent(
            SimEventKind.StoneFormHit,
            SourceSlot: -1,
            TargetSlot: heroSlot,
            Position: bouncePos,
            Direction: hero.AimDirection,
            Value: 0,
            HeroClass: hero.HeroClass));
    }

    internal void OnEnemyVanishedInternal(SimEnemyState enemy)
    {
        _events.Add(new SimEvent(
            SimEventKind.EnemyVanished,
            SourceSlot: -1,
            TargetSlot: (int)enemy.Id,
            Position: enemy.Position,
            Direction: enemy.FacingDirection,
            Value: 0,
            EnemyKind: enemy.Kind));
    }

    private void ApplyGeneratorHitInternal(SimGeneratorState generator, int damage, int sourceSlot)
    {
        GeneratorHitOutcome outcome = Generators.ApplyDamage(generator, damage, out int scoreReward);
        switch (outcome)
        {
            case GeneratorHitOutcome.Damaged:
                _events.Add(new SimEvent(
                    SimEventKind.GeneratorDamaged,
                    SourceSlot: sourceSlot,
                    TargetSlot: (int)generator.Id,
                    Position: generator.Position,
                    Direction: Vector2.Zero,
                    Value: damage,
                    GeneratorKind: generator.Kind));
                break;

            case GeneratorHitOutcome.TierDown:
                _events.Add(new SimEvent(
                    SimEventKind.GeneratorTierDown,
                    SourceSlot: sourceSlot,
                    TargetSlot: (int)generator.Id,
                    Position: generator.Position,
                    Direction: Vector2.Zero,
                    Value: generator.Tier,
                    GeneratorKind: generator.Kind));
                break;

            case GeneratorHitOutcome.Destroyed:
                AwardScoreToSlot(sourceSlot, scoreReward);
                _events.Add(new SimEvent(
                    SimEventKind.GeneratorDestroyed,
                    SourceSlot: sourceSlot,
                    TargetSlot: (int)generator.Id,
                    Position: generator.Position,
                    Direction: Vector2.Zero,
                    Value: scoreReward,
                    GeneratorKind: generator.Kind));
                break;
        }
    }

    private void ResolvePotionBlastsAndPetrify()
    {
        IReadOnlyList<PotionTriggerResult> blasts = Potions.TickPotionBlasts;
        if (_consumedPotionBlastCount < blasts.Count)
        {
            IReadOnlyList<SimEnemyState> enemies = Enemies.Enemies;
            IReadOnlyList<SimGeneratorState> generators = Generators.Generators;

            for (int b = _consumedPotionBlastCount; b < blasts.Count; b++)
            {
                PotionTriggerResult blast = blasts[b];

                for (int e = 0; e < enemies.Count; e++)
                {
                    SimEnemyState enemy = enemies[e];
                    if (!enemy.IsAlive)
                    {
                        continue;
                    }

                    // Potions kill all active Reapers immediately (for 1000 * Tier score)
                    // and deal MagicDamage to all other active enemies (including invisible Shades).
                    int dealt = Enemies.ApplyDamage(
                        enemy,
                        blast.MagicDamage,
                        isMelee: false,
                        isPotion: true,
                        appliesVenom: false,
                        sourceSlot: blast.CasterSlot,
                        out bool wasKilled,
                        out int scoreReward);

                    if (dealt > 0)
                    {
                        OnEnemyDamagedInternal(enemy, blast.CasterSlot, dealt, wasKilled, scoreReward);
                    }
                }

                // Potion magic blasts also damage generators (single-tier knockdown per blast).
                for (int g = 0; g < generators.Count; g++)
                {
                    SimGeneratorState gen = generators[g];
                    if (!gen.IsAlive)
                    {
                        continue;
                    }

                    ApplyGeneratorHitInternal(gen, blast.MagicDamage, blast.CasterSlot);
                }
            }

            _consumedPotionBlastCount = blasts.Count;
        }

        // Vesper's Petrify freezes all surviving non-Reaper core enemies; generators are unaffected.
        IReadOnlyList<PetrifyWave> petrifyWaves = Potions.TickPetrifyWaves;
        for (int w = _consumedPetrifyWaveCount; w < petrifyWaves.Count; w++)
        {
            Enemies.ApplyPetrifyWave(petrifyWaves[w]);
        }

        _consumedPetrifyWaveCount = petrifyWaves.Count;
    }

    private void ResolveLobbedBombImpacts()
    {
        IReadOnlyList<ProjectileEvent> projEvents = Projectiles.Events;
        IReadOnlyList<SimProjectile> projectiles = Projectiles.Projectiles;
        float splashRadius = EnemyData.GoblinBomber.BombSplashRadius;

        for (int i = 0; i < projEvents.Count; i++)
        {
            ProjectileEvent pe = projEvents[i];
            if (pe.EventKind != ProjectileEventKind.Impacted || pe.Kind != ProjectileKind.GoblinBomb)
            {
                continue;
            }

            if (pe.ImpactReason != ProjectileImpactReason.GroundImpact && pe.ImpactReason != ProjectileImpactReason.Wall)
            {
                continue;
            }

            int bombDamage = EnemyData.GoblinBomber.BaseRangedDamage;
            for (int p = 0; p < projectiles.Count; p++)
            {
                if (projectiles[p].Id == pe.ProjectileId)
                {
                    bombDamage = projectiles[p].Damage;
                    break;
                }
            }

            for (int h = 0; h < MaxPlayers; h++)
            {
                SimHeroState hero = _heroes[h];
                if (!hero.IsActive || !hero.IsAlive)
                {
                    continue;
                }

                float hitDist = splashRadius + hero.CollisionRadius;
                if (pe.Position.DistanceSquaredTo(hero.Position) <= hitDist * hitDist)
                {
                    ApplyDamageToHero(h, bombDamage, ignoreArmor: false, sourceSlot: -1);
                }
            }

            _events.Add(new SimEvent(
                SimEventKind.BombExploded,
                SourceSlot: -1,
                TargetSlot: -1,
                Position: pe.Position,
                Direction: Vector2.Zero,
                Value: bombDamage,
                ProjectileKind: ProjectileKind.GoblinBomb,
                EnemyKind: EnemyKind.GoblinBomber));
        }
    }

    private void ResolveProjectileEnemyAndGeneratorCollisions()
    {
        IReadOnlyList<SimProjectile> projectiles = Projectiles.Projectiles;
        IReadOnlyList<SimEnemyState> enemies = Enemies.Enemies;
        IReadOnlyList<SimGeneratorState> generators = Generators.Generators;

        for (int p = 0; p < projectiles.Count; p++)
        {
            SimProjectile proj = projectiles[p];
            if (!proj.IsActive)
            {
                continue;
            }

            if (proj.OwnerKind != ProjectileOwnerKind.Hero && proj.OwnerKind != ProjectileOwnerKind.ImpTurret)
            {
                continue;
            }

            bool hitSomething = false;

            for (int e = 0; e < enemies.Count; e++)
            {
                SimEnemyState enemy = enemies[e];
                if (!enemy.IsAlive)
                {
                    continue;
                }

                // Cultist Shade while invisible: hero shots and Imp Turret bolts pass right through.
                if (enemy.IsInvisible)
                {
                    continue;
                }

                // The Reaper and unkillable hazards (Cursed Hex, Corrosive Slime) are immune to shots.
                if (enemy.Kind == EnemyKind.Reaper || EnemyData.GetProfile(enemy.Kind).IsUnkillable)
                {
                    continue;
                }

                float hitRadius = proj.Radius + enemy.CollisionRadius;
                if (proj.Position.DistanceSquaredTo(enemy.Position) <= hitRadius * hitRadius)
                {
                    int dealt = Enemies.ApplyDamage(
                        enemy,
                        proj.Damage,
                        isMelee: false,
                        isPotion: false,
                        appliesVenom: proj.AppliesVenom,
                        sourceSlot: proj.OwnerSlot,
                        out bool wasKilled,
                        out int scoreReward);

                    if (dealt > 0)
                    {
                        OnEnemyDamagedInternal(enemy, proj.OwnerSlot, dealt, wasKilled, scoreReward);
                    }

                    Projectiles.Deactivate(proj, ProjectileImpactReason.TargetHit, targetSlot: (int)enemy.Id);
                    hitSomething = true;
                    break;
                }
            }

            if (hitSomething)
            {
                continue;
            }

            for (int g = 0; g < generators.Count; g++)
            {
                SimGeneratorState gen = generators[g];
                if (!gen.IsAlive)
                {
                    continue;
                }

                float hitRadius = proj.Radius + gen.CollisionRadius;
                if (proj.Position.DistanceSquaredTo(gen.Position) <= hitRadius * hitRadius)
                {
                    ApplyGeneratorHitInternal(gen, proj.Damage, proj.OwnerSlot);
                    Projectiles.Deactivate(proj, ProjectileImpactReason.TargetHit, targetSlot: (int)gen.Id);
                    break;
                }
            }
        }
    }

    private Vector2 ResolveHeroGeneratorPushout(Vector2 heroPos, float heroRadius)
    {
        IReadOnlyList<SimGeneratorState> generators = Generators.Generators;
        Vector2 resolved = heroPos;

        for (int g = 0; g < generators.Count; g++)
        {
            SimGeneratorState gen = generators[g];
            if (!gen.IsAlive)
            {
                continue;
            }

            float minDist = heroRadius + gen.CollisionRadius;
            Vector2 delta = resolved - gen.Position;
            float distSq = delta.LengthSquared();
            if (distSq >= minDist * minDist)
            {
                continue;
            }

            if (distSq <= MotionEpsilonSq)
            {
                resolved = gen.Position + new Vector2(minDist, 0.0f);
            }
            else
            {
                float dist = MathF.Sqrt(distSq);
                resolved = gen.Position + (delta / dist) * minDist;
            }
        }

        return resolved;
    }

    private void AwardScoreToSlot(int slot, int points)
    {
        if (points <= 0 || slot < 0 || slot >= MaxPlayers)
        {
            return;
        }

        SimHeroState hero = _heroes[slot];
        if (hero.IsActive)
        {
            hero.Score += points;
        }
    }

    private void ResolveProjectileHeroCollisions()
    {
        IReadOnlyList<SimProjectile> projectiles = Projectiles.Projectiles;
        for (int p = 0; p < projectiles.Count; p++)
        {
            SimProjectile proj = projectiles[p];
            if (!proj.IsActive)
            {
                continue;
            }

            if (proj.OwnerKind == ProjectileOwnerKind.ImpTurret || proj.IsLobbed)
            {
                continue;
            }

            if (proj.OwnerKind == ProjectileOwnerKind.Hero && !FriendlyFireEnabled)
            {
                continue;
            }

            for (int h = 0; h < MaxPlayers; h++)
            {
                if (proj.OwnerKind == ProjectileOwnerKind.Hero && proj.OwnerSlot == h)
                {
                    continue;
                }

                SimHeroState target = _heroes[h];
                if (!target.IsActive || !target.IsAlive)
                {
                    continue;
                }

                float hitRadius = proj.Radius + target.CollisionRadius;
                if (proj.Position.DistanceSquaredTo(target.Position) <= hitRadius * hitRadius)
                {
                    // Friendly Fire rule: Bloodrage bonus & Venom Blades never apply to teammates.
                    int damageToHero = proj.OwnerKind == ProjectileOwnerKind.Hero
                        && proj.OwnerSlot >= 0
                        && proj.OwnerSlot < MaxPlayers
                        ? HeroData.GetProfile(_heroes[proj.OwnerSlot].HeroClass).ShotDamage
                        : proj.Damage;

                    ApplyDamageToHero(h, damageToHero, ignoreArmor: false, sourceSlot: proj.OwnerSlot);
                    Projectiles.Deactivate(proj, ProjectileImpactReason.TargetHit, targetSlot: h);
                    break;
                }
            }
        }
    }

    private void ForwardProjectileImpactEvents()
    {
        IReadOnlyList<ProjectileEvent> projEvents = Projectiles.Events;
        for (int i = 0; i < projEvents.Count; i++)
        {
            ProjectileEvent pe = projEvents[i];
            if (pe.EventKind != ProjectileEventKind.Impacted)
            {
                continue;
            }

            HeroClass heroClass = pe.OwnerKind == ProjectileOwnerKind.Hero
                && pe.OwnerSlot >= 0
                && pe.OwnerSlot < MaxPlayers
                ? _heroes[pe.OwnerSlot].HeroClass
                : HeroClass.Grokk;

            _events.Add(new SimEvent(
                SimEventKind.ProjectileImpacted,
                SourceSlot: pe.OwnerSlot,
                TargetSlot: pe.TargetSlot,
                Position: pe.Position,
                Direction: pe.Direction,
                Value: 0,
                HeroClass: heroClass,
                ProjectileKind: pe.Kind,
                ImpactReason: pe.ImpactReason));
        }
    }

    private Vector2 ComputeProjectileSpawnOrigin(SimHeroState hero, HeroProfile profile, Vector2 aimDir)
    {
        Vector2 origin = hero.Position + aimDir * (hero.CollisionRadius + 0.32f);

        // Malachar's shoulder imp spits his Imp-Fire Bolts from his trailing shoulder side.
        if (hero.HeroClass == HeroClass.Malachar)
        {
            float impSideX = aimDir.X >= 0.0f ? -0.34f : 0.34f;
            origin += new Vector2(impSideX, -0.10f);
        }

        float clampMargin = MathF.Max(0.10f, profile.ShotRadius + 0.01f);
        return ClampToPlayableBounds(origin, clampMargin);
    }

    /// <summary>
    /// Deterministic melee cone test shared by hero melee swings (usable for heroes, enemies, and generators).
    /// Accounts for target collision radius in both range and angular spread.
    /// </summary>
    public static bool IsInsideMeleeArc(
        Vector2 origin,
        Vector2 forwardDir,
        float range,
        float arcCosThreshold,
        Vector2 targetPosition,
        float targetRadius)
    {
        if (!float.IsFinite(forwardDir.X) || !float.IsFinite(forwardDir.Y))
        {
            return false;
        }

        float fwdLenSq = forwardDir.LengthSquared();
        if (fwdLenSq <= 0.0001f)
        {
            return false;
        }

        Vector2 safeForward = forwardDir / MathF.Sqrt(fwdLenSq);
        float safeRadius = MathF.Max(0.0f, targetRadius);

        Vector2 toTarget = targetPosition - origin;
        float distSq = toTarget.LengthSquared();
        float maxRange = MathF.Max(0.0f, range) + safeRadius;
        if (distSq > maxRange * maxRange)
        {
            return false;
        }

        // Point-blank or overlapping target circle always hits regardless of angle.
        float dist = MathF.Sqrt(distSq);
        if (dist <= safeRadius || dist <= 0.0001f)
        {
            return true;
        }

        Vector2 dirToTarget = toTarget / dist;
        float dot = Math.Clamp(dirToTarget.Dot(safeForward), -1.0f, 1.0f);
        float halfAngle = MathF.Acos(Math.Clamp(arcCosThreshold, -1.0f, 1.0f));
        float angularSlack = MathF.Asin(Math.Clamp(safeRadius / dist, 0.0f, 1.0f));
        return MathF.Acos(dot) <= halfAngle + angularSlack;
    }

    private Vector2 ClampToPlayableBounds(Vector2 position, float radius)
    {
        float x = float.IsFinite(position.X) ? position.X : 0.0f;
        float z = float.IsFinite(position.Y) ? position.Y : 0.0f;

        float minX = PlayableBounds.Position.X + radius;
        float maxX = PlayableBounds.End.X - radius;
        float clampedX = minX > maxX
            ? PlayableBounds.Position.X + PlayableBounds.Size.X * 0.5f
            : Math.Clamp(x, minX, maxX);

        float minZ = PlayableBounds.Position.Y + radius;
        float maxZ = PlayableBounds.End.Y - radius;
        float clampedZ = minZ > maxZ
            ? PlayableBounds.Position.Y + PlayableBounds.Size.Y * 0.5f
            : Math.Clamp(z, minZ, maxZ);

        return new Vector2(clampedX, clampedZ);
    }

    private static Vector2 NormalizeSafe(Vector2 value)
    {
        float x = float.IsFinite(value.X) ? value.X : 0.0f;
        float y = float.IsFinite(value.Y) ? value.Y : 0.0f;
        float lenSq = x * x + y * y;
        if (lenSq <= MotionEpsilonSq)
        {
            return Vector2.Right;
        }

        float invLen = 1.0f / MathF.Sqrt(lenSq);
        return new Vector2(x * invLen, y * invLen);
    }

    private static void ValidateSlot(int slot)
    {
        if (slot < 0 || slot >= MaxPlayers)
        {
            throw new ArgumentOutOfRangeException(
                nameof(slot),
                slot,
                $"Hero slot must be in [0, {MaxPlayers - 1}].");
        }
    }
}
