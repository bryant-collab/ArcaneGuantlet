using System;
using System.Collections.Generic;
using ArcaneGuantlet.Combat;
using ArcaneGuantlet.Entities;
using ArcaneGuantlet.Levels;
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
    PickupDestroyed = 17,
    PickupDropped = 18,
    CursedChestTriggered = 19,
    HeroRevived = 20,
    SoulStoneDropped = 21,
    SoloContinuePrompted = 22,
    RunOver = 23,
    AegisWardBlocked = 24,
    FloorLoaded = 25,
    DoorUnlocked = 26,
    WallCracked = 27,
    WallBroken = 28,
    SecretWallRevealed = 29,
    HeroTeleported = 30,
    BossDefeated = 31,
    FloorTransitioned = 32,
    ExitWarpTriggered = 33,
    TreasureRoomEntered = 34,
    TreasureRoomEnded = 35,
    CampaignVictory = 36,
    EndlessLoopStarted = 37,
    HazardTriggered = 38,
    HazardDestroyed = 39,
    HazardExploded = 40,
    HeroReachedExit = 41,
    SanctuaryBloomActivated = 42,
    AllyResourceTransferred = 43,
}

/// <summary>
/// Deterministic runtime state for a biome-specific floor splotch / hazard.
/// </summary>
public sealed class SimFloorHazard
{
    public int Index { get; }
    public BiomeHazardKind Kind { get; }
    public Vector2 Position { get; }
    public float Radius { get; }
    public bool IsDestroyed { get; internal set; }
    public bool IsArmed { get; internal set; }
    public float ArmTimer { get; internal set; }
    public int TriggeredBySlot { get; internal set; } = -1;

    internal SimFloorHazard(int index, BiomeHazardKind kind, Vector2 position, float radius)
    {
        Index = index;
        Kind = kind;
        Position = position;
        Radius = radius;
    }
}

/// <summary>
/// Deterministic simulation state for a fallen co-op hero's Soul Stone.
/// A living teammate stands within <see cref="GameSimulation.CoopReviveRadius"/> for
/// <see cref="GameSimulation.CoopReviveTicks"/> (3.0s) uninterrupted to revive the fallen hero,
/// or revives instantly if carrying a Soul Ankh.
/// </summary>
public sealed class SimSoulStone
{
    public int OwnerSlot { get; }
    public Vector2 Position { get; internal set; }
    public int ReviveTicks { get; internal set; }
    public int RequiredReviveTicks { get; internal set; } = GameSimulation.CoopReviveTicks;
    public float ReviveProgress => Math.Clamp((float)ReviveTicks / Math.Max(1, RequiredReviveTicks), 0.0f, 1.0f);
    public int ReviverSlot { get; internal set; } = -1;
    public bool IsActive { get; internal set; }

    /// <summary>
    /// True when this Soul Stone represents an unexpectedly disconnected online player
    /// whose slot/hero/score are held for 60 seconds for reconnection.
    /// </summary>
    public bool IsDisconnectedHold { get; internal set; }

    internal SimSoulStone(int ownerSlot)
    {
        OwnerSlot = ownerSlot;
    }

    internal void Clear()
    {
        ReviveTicks = 0;
        RequiredReviveTicks = GameSimulation.CoopReviveTicks;
        ReviverSlot = -1;
        IsActive = false;
        IsDisconnectedHold = false;
    }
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
    public const int BaseCarryCapacity = 10;
    public const float DefaultAmuletDuration = PotionConstants.DefaultAmuletDuration;

    public int SlotIndex { get; }
    public bool IsActive { get; internal set; }
    public bool IsNpc { get; internal set; }
    public bool IsAlive { get; internal set; }
    /// <summary>True when this hero has entered the floor exit and is waiting off-map for teammates.</summary>
    public bool HasReachedExit { get; internal set; }
    /// <summary>True when this hero is active, alive, and currently on the floor (not waiting at the exit).</summary>
    public bool IsInPlay => IsActive && IsAlive && !HasReachedExit;
    public bool IsDisconnectedHold { get; internal set; }
    public int DisconnectedSavedHealth { get; internal set; }
    public HeroClass HeroClass { get; internal set; } = HeroClass.Grokk;

    /// <summary>Current world-space XZ position.</summary>
    public Vector2 Position { get; internal set; }

    /// <summary>Previous tick's world-space XZ position for render interpolation.</summary>
    public Vector2 PrevPosition { get; internal set; }

    /// <summary>Normalized XZ aim direction.</summary>
    public Vector2 AimDirection { get; internal set; } = Vector2.Right;

    /// <summary>Current tick's XZ movement input direction (zero when stationary).</summary>
    public Vector2 MoveDirection { get; internal set; } = Vector2.Zero;

    public float MoveSpeed { get; internal set; } = GameSimulation.DefaultMoveSpeed;
    public float CollisionRadius { get; internal set; } = GameSimulation.DefaultCollisionRadius;

    public int Health { get; internal set; } = HeroData.DefaultMaxHealth;
    public int MaxHealth { get; internal set; } = HeroData.DefaultMaxHealth;
    public int HealthDrainTicks { get; internal set; }
    public float Magic { get; internal set; } = HeroData.DefaultMaxMagic;
    public float MaxMagic { get; internal set; } = HeroData.DefaultMaxMagic;
    public float MagicRegenDelay { get; internal set; }
    public float Stamina { get; internal set; } = HeroData.DefaultMaxStamina;
    public float MaxStamina { get; internal set; } = HeroData.DefaultMaxStamina;
    public float StaminaRegenDelay { get; internal set; }
    public int Potions { get; internal set; } = HeroData.DefaultStartingPotions;
    public int Keys { get; internal set; }
    public int BonusCarryCapacity { get; internal set; }
    public StatBoostLoadout StatBoosts { get; } = new();
    public int CarryCapacity => BaseCarryCapacity + BonusCarryCapacity + StatBoosts.CarryCapacityBonus;
    public int CarriedItemCount => Potions + Keys;
    public bool HasInventorySpace => CarriedItemCount < CarryCapacity;
    public int Score { get; internal set; }
    public int Gold { get; internal set; }

    public float FireCooldown { get; internal set; }
    public float ShoulderImpCooldown { get; internal set; }
    /// <summary>Current world-space XZ position of Malachar's shoulder imp familiar.</summary>
    public Vector2 ShoulderImpPosition { get; internal set; }
    /// <summary>Previous tick's world-space XZ position of Malachar's shoulder imp for render interpolation.</summary>
    public Vector2 PrevShoulderImpPosition { get; internal set; }
    /// <summary>True while Malachar's imp is flying off-shoulder to fetch loot or returning to perch.</summary>
    public bool IsShoulderImpDetached { get; internal set; }
    /// <summary>Floor pickup ID currently targeted by Malachar's imp (0 when returning or perched).</summary>
    public uint ShoulderImpTargetPickupId { get; internal set; }
    public float MeleeCooldown { get; internal set; }
    public float AttackPoseTimer { get; internal set; }
    public float MeleeSwingTimer { get; internal set; }
    public float MeleeSwingDuration { get; internal set; }
    public Vector2 MeleeSwingDirection { get; internal set; } = Vector2.Right;
    public float MeleeDashRemainingDistance { get; internal set; }
    public bool IsMeleeDashing => MeleeDashRemainingDistance > 0.0f;
    internal int ActiveMeleeDamage { get; set; }
    internal HashSet<uint> MeleeHitEnemyIds { get; } = new();
    internal HashSet<uint> MeleeHitGeneratorIds { get; } = new();
    internal HashSet<Vector2I> MeleeHitTiles { get; } = new();
    internal int MeleeHitHeroMask { get; set; }
    public float HitFlashTimer { get; internal set; }

    /// <summary>Brief post-revive invulnerability window so revived heroes are not instantly re-killed.</summary>
    public float PostReviveInvulnTimer { get; internal set; }
    public bool IsPostReviveInvulnerable => PostReviveInvulnTimer > 0.0f;

    /// <summary>Remaining duration of Grokk's Bloodrage (+50% melee &amp; shot damage, +50% movement speed).</summary>
    public float BloodrageTimer { get; internal set; }
    public bool IsBloodrageActive => BloodrageTimer > 0.0f;

    /// <summary>Remaining duration of Nyx's Shadowstep (invisible to enemies).</summary>
    public float ShadowstepTimer { get; internal set; }
    public bool IsShadowstepActive => ShadowstepTimer > 0.0f;

    /// <summary>Remaining duration of Mythic's Sanctuary Bloom health-drain pause.</summary>
    public float SanctuaryDrainPauseTimer { get; internal set; }
    public bool IsSanctuaryDrainPaused => SanctuaryDrainPauseTimer > 0.0f;

    /// <summary>True when this hero is currently covered by a living Mythic's Fae Aura.</summary>
    public bool IsInFaeAura { get; internal set; }

    // Permanent stat upgrade stacks (cleared on death, even if revived).
    public int IronbarkStacks { get; internal set; }
    public int ArcaneStacks { get; internal set; }
    public int OgresStacks { get; internal set; }
    public int QuicksilverStacks { get; internal set; }
    public int BerserkersStacks { get; internal set; }
    public int MulesSatchelStacks { get; internal set; }

    // Timed amulet timers (~15s each, cleared on death).
    public float ShadowCloakTimer { get; internal set; }
    public bool IsShadowCloakActive => ShadowCloakTimer > 0.0f;
    public float AegisWardTimer { get; internal set; }
    public bool IsAegisWardActive => AegisWardTimer > 0.0f;
    public float StenchCharmTimer { get; internal set; }
    public bool IsStenchCharmActive => StenchCharmTimer > 0.0f;
    public float MirrorRuneTimer { get; internal set; }
    public bool IsMirrorRuneActive => MirrorRuneTimer > 0.0f;
    public float BlinkStoneTimer { get; internal set; }
    public bool IsBlinkStoneActive => BlinkStoneTimer > 0.0f;
    public float InfernoSigilTimer { get; internal set; }
    public bool IsInfernoSigilActive => InfernoSigilTimer > 0.0f;

    /// <summary>True when either Nyx's Shadowstep or the Shadow Cloak amulet hides this hero from enemies.</summary>
    public bool IsInvisibleToEnemies => IsShadowstepActive || IsShadowCloakActive;

    /// <summary>True while Blink Stone is active, allowing passage through interior obstacles/walls.</summary>
    public bool IgnoresInteriorWalls => IsBlinkStoneActive;

    /// <summary>Rare revival relic (max 1 carried, separate from 10-slot Key/Vial inventory).</summary>
    public bool HasSoulAnkh { get; internal set; }

    /// <summary>Number of co-op Soul Stone revives used by this hero in the current level.</summary>
    public int LevelReviveCount { get; internal set; }

    /// <summary>Remaining cooldown before this hero can trigger a dungeon teleporter pad again.</summary>
    public float TeleporterCooldown { get; internal set; }

    /// <summary>True while the hero remains on an arrival teleporter pad and must step off to re-arm it.</summary>
    public bool IsOnTeleporterPad { get; internal set; }

    /// <summary>Remaining seconds of reversed movement controls from stepping on a Fungal Spore Mushroom.</summary>
    public float ConfusedTimer { get; internal set; }
    public bool IsConfused => ConfusedTimer > 0.0f;

    /// <summary>Per-hero burn tick cooldown when standing in Volcanic Lava Splotches.</summary>
    internal float LavaTickCooldown { get; set; }

    internal void ClearPermanentUpgrades()
    {
        IronbarkStacks = 0;
        ArcaneStacks = 0;
        OgresStacks = 0;
        QuicksilverStacks = 0;
        BerserkersStacks = 0;
        MulesSatchelStacks = 0;
        BonusCarryCapacity = 0;
    }

    internal void ClearTimedAmulets()
    {
        ShadowCloakTimer = 0.0f;
        AegisWardTimer = 0.0f;
        StenchCharmTimer = 0.0f;
        MirrorRuneTimer = 0.0f;
        BlinkStoneTimer = 0.0f;
        InfernoSigilTimer = 0.0f;
    }

    internal void RefillResources()
    {
        Magic = MaxMagic;
        MagicRegenDelay = 0.0f;
        Stamina = MaxStamina;
        StaminaRegenDelay = 0.0f;
    }

    internal void ClearMeleeSwingHits()
    {
        ActiveMeleeDamage = 0;
        MeleeDashRemainingDistance = 0.0f;
        MeleeHitEnemyIds.Clear();
        MeleeHitGeneratorIds.Clear();
        MeleeHitTiles.Clear();
        MeleeHitHeroMask = 0;
    }

    /// <summary>Consecutive seconds standing still (Vesper enters Stone Form at 0.5s).</summary>
    public float StandStillTimer { get; internal set; }

    /// <summary>True when Vesper has stood still for at least 0.5s (50% damage reduction and +30% magic/stamina regen while not attacking).</summary>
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
    public const int MaxPlayers = 5;
    public const float DefaultMoveSpeed = 5.5f;
    public const float DefaultCollisionRadius = 0.55f;
    public const float HitFlashDuration = 0.14f;
    public const int HealthDrainIntervalTicks = TickRate;
    public const int ReviveHealth = 300;
    public const float CoopReviveDuration = 3.0f;
    public const int CoopReviveTicks = 3 * TickRate;
    public const int MythicReviveTicks = (int)(1.5f * TickRate);
    public const float MythicFaeAuraBaseRadius = 2.25f;
    public const float MythicFaeAuraBaseDrainReduction = 0.25f;
    public const float MythicFaeAuraMaxDrainReduction = 0.75f;
    public const float CoopReviveRadius = 1.15f;
    public const int CoopReviveBaseScoreCost = 1000;
    public const int CoopReviveEscalationCost = 500;
    public const int SoloContinueBaseScoreCost = 1000;
    public const int MirrorRuneBounceCount = 3;
    public const int CampaignFinalFloor = 20;
    public const float TreasureRoomDuration = 25.0f;
    public const float FloorTriggerRadius = 0.85f;
    public const float TeleporterCooldownSeconds = 5.0f;
    public const float SharedScreenHalfExtentX = 11.5f;
    public const float SharedScreenHalfExtentZ = 7.5f;
    public const float CameraBoundsMargin = 3.0f;
    public const float CameraFovDegrees = 38.0f;
    public const float CameraAspectRatio = 16.0f / 9.0f;
    public const float EnemyAttackScreenNdcMargin = 0.90f;
    public const float DefaultCameraFocusOffsetZ = 2.0f;
    public static readonly Vector3 DefaultCameraOffset = new(0.0f, 12.5f, 10.5f);
    public static readonly Vector3 DefaultCameraLookAtOffset = new(0.0f, 0.6f, 0.0f);

    private static readonly float CameraForwardY;
    private static readonly float CameraForwardZ;
    private static readonly float CameraUpY;
    private static readonly float CameraUpZ;
    private static readonly float CameraTanHalfFovY;
    private static readonly float CameraTanHalfFovX;

    static GameSimulation()
    {
        Vector3 forward = (DefaultCameraLookAtOffset - DefaultCameraOffset).Normalized();
        CameraForwardY = forward.Y;
        CameraForwardZ = forward.Z;
        // Right is (1, 0, 0), so Up = Cross(Right, Forward) = (0, -Forward.Z, Forward.Y).
        CameraUpY = -forward.Z;
        CameraUpZ = forward.Y;
        CameraTanHalfFovY = MathF.Tan(Mathf.DegToRad(CameraFovDegrees * 0.5f));
        CameraTanHalfFovX = CameraTanHalfFovY * CameraAspectRatio;
    }

    private const float MotionEpsilonSq = 0.0001f;

    private readonly SimHeroState[] _heroes;
    private readonly SimSoulStone[] _soulStones;
    private readonly List<SimEvent> _events = new(64);
    private int _consumedPotionBlastCount;
    private int _consumedPetrifyWaveCount;

    public uint CurrentTick { get; private set; }
    public ulong RunSeed { get; private set; }
    public int CurrentFloor { get; private set; } = 1;
    public int DungeonMutationVersion { get; private set; }
    public DungeonMap? CurrentMap { get; private set; }
    public DeterministicRng Rng { get; }
    public Rect2 PlayableBounds { get; private set; }
    public bool FriendlyFireEnabled { get; set; }
    public GameDifficulty Difficulty { get; set; } = GameplaySettingsStore.DefaultDifficulty;
    public float CustomSpawnRate { get; set; } = GameplaySettingsStore.DefaultCustomSpawnRate;
    public bool IsHardcore => Difficulty == GameDifficulty.Hardcore;
    public bool HealthDrainEnabled { get; set; } = true;
    public bool IsRunOver { get; private set; }
    public bool IsAwaitingSoloContinue { get; private set; }
    public int SoloContinueCount { get; private set; }
    public int NextSoloContinueCost => SoloContinueBaseScoreCost * (1 << Math.Min(SoloContinueCount, 20));
    public bool IsInTreasureRoom { get; private set; }
    public float TreasureRoomTimer { get; private set; }
    public int TreasureReturnFloor { get; private set; }
    /// <summary>Remaining global cooldown before any hero can trigger a dungeon teleporter pad again.</summary>
    public float TeleporterCooldown { get; private set; }
    public bool IsCampaignVictoryPromptActive { get; private set; }
    public StatBoostMilestoneTier PendingMilestoneShopTiers { get; private set; }
    public int PendingMilestoneFloor { get; private set; }

    public bool TryConsumePendingMilestoneShop(out StatBoostMilestoneTier tiers, out int floorNumber)
    {
        tiers = PendingMilestoneShopTiers;
        floorNumber = PendingMilestoneFloor;
        PendingMilestoneShopTiers = StatBoostMilestoneTier.None;
        PendingMilestoneFloor = 0;
        return tiers != StatBoostMilestoneTier.None;
    }

    public void ClearPendingMilestoneShop()
    {
        PendingMilestoneShopTiers = StatBoostMilestoneTier.None;
        PendingMilestoneFloor = 0;
    }
    public bool IsCampaignCompleted { get; private set; }
    public bool IsEndlessLoop { get; private set; }
    public bool IsRunVictoryComplete { get; private set; }
    public bool DebugGodModeEnabled { get; private set; }

    /// <summary>
    /// Enables or disables debug god mode (invincible, no health drain, infinite magic and stamina)
    /// for human-controlled heroes.
    /// </summary>
    public void SetDebugGodMode(bool enabled)
    {
        DebugGodModeEnabled = enabled;
        if (!enabled)
        {
            return;
        }

        for (int i = 0; i < MaxPlayers; i++)
        {
            SimHeroState hero = _heroes[i];
            if (!hero.IsActive || !hero.IsAlive || hero.IsNpc)
            {
                continue;
            }

            hero.Health = Math.Max(hero.Health, hero.MaxHealth);
            hero.HealthDrainTicks = 0;
            hero.Magic = hero.MaxMagic;
            hero.MagicRegenDelay = 0.0f;
            hero.Stamina = hero.MaxStamina;
            hero.StaminaRegenDelay = 0.0f;
        }
    }

    public int ActivePlayerCount
    {
        get
        {
            int count = 0;
            for (int i = 0; i < MaxPlayers; i++)
            {
                if (_heroes[i].IsActive)
                {
                    count++;
                }
            }

            return count;
        }
    }

    public bool IsCoopMode => ActivePlayerCount > 1;

    public int LivingHeroCount
    {
        get
        {
            int count = 0;
            for (int i = 0; i < MaxPlayers; i++)
            {
                if (_heroes[i].IsActive && _heroes[i].IsAlive)
                {
                    count++;
                }
            }

            return count;
        }
    }

    public int ExitedHeroCount
    {
        get
        {
            int count = 0;
            for (int i = 0; i < MaxPlayers; i++)
            {
                if (_heroes[i].IsActive && _heroes[i].IsAlive && _heroes[i].HasReachedExit)
                {
                    count++;
                }
            }

            return count;
        }
    }

    public int InPlayHeroCount
    {
        get
        {
            int count = 0;
            for (int i = 0; i < MaxPlayers; i++)
            {
                if (_heroes[i].IsInPlay)
                {
                    count++;
                }
            }

            return count;
        }
    }

    private int _pendingExitWarpTargetFloor;

    /// <summary>
    /// Designated NPC party leader slot (-1 when a human hero is in play or no NPC is in play).
    /// Controls shared-screen camera focus when only NPC teammates remain in play (for example,
    /// after human players enter the floor exit gate).
    /// </summary>
    public int NpcPartyLeaderSlot { get; private set; } = -1;

    /// <summary>True when an in-play NPC teammate is currently assigned as the party leader.</summary>
    public bool HasActiveNpcPartyLeader =>
        NpcPartyLeaderSlot >= 0
        && NpcPartyLeaderSlot < MaxPlayers
        && _heroes[NpcPartyLeaderSlot].IsInPlay
        && _heroes[NpcPartyLeaderSlot].IsNpc;

    /// <summary>
    /// World position of the currently reachable floor exit (prefers the pending ExitWarp when a teammate
    /// already entered it, otherwise the unlocked ExitStairs), or null if no exit is currently open.
    /// </summary>
    public Vector2? ActiveExitTargetPosition
    {
        get
        {
            if (CurrentMap == null)
            {
                return null;
            }

            if (_pendingExitWarpTargetFloor > 0 && CurrentMap.ExitWarpPosition.HasValue)
            {
                return CurrentMap.ExitWarpPosition.Value;
            }

            return !CurrentMap.IsExitLocked ? CurrentMap.ExitPosition : null;
        }
    }

    /// <summary>
    /// Grid tile of the currently reachable floor exit (prefers the pending ExitWarp when a teammate
    /// already entered it, otherwise the unlocked ExitStairs), or null if no exit is currently open.
    /// </summary>
    public Vector2I? ActiveExitTargetTile
    {
        get
        {
            if (CurrentMap == null)
            {
                return null;
            }

            if (_pendingExitWarpTargetFloor > 0 && CurrentMap.ExitWarpTile.HasValue)
            {
                return CurrentMap.ExitWarpTile.Value;
            }

            return !CurrentMap.IsExitLocked ? CurrentMap.ExitTile : null;
        }
    }

    /// <summary>Hero slot currently marked by a Cursed Hex (-1 if none).</summary>
    public int HexedHeroSlot { get; internal set; } = -1;

    /// <summary>Room exit position used by fleeing Kobold Pickpockets (defaults to top-right/east edge).</summary>
    public Vector2 RoomExitPosition { get; set; }

    public IReadOnlyList<SimHeroState> Heroes => _heroes;
    public IReadOnlyList<SimSoulStone> SoulStones => _soulStones;
    public IReadOnlyList<SimFloorHazard> FloorHazards => _floorHazards;
    public ProjectileSystem Projectiles { get; } = new();
    public PotionSystem Potions { get; } = new();
    public EnemySystem Enemies { get; } = new();
    public GeneratorSystem Generators { get; } = new();
    public TryFindNearestTurretTarget? TurretTargetProvider { get; set; }
    public IReadOnlyList<SimEvent> Events => _events;

    public const float MushroomConfuseDuration = 2.75f;
    public const float LavaTickInterval = 0.45f;
    public const int LavaHeroDamage = 8;
    public const int LavaEnemyDamage = 12;
    public const float ArcaneRuneArmDuration = 0.55f;
    public const float ArcaneRuneBlastRadius = 2.65f;
    public const int ArcaneRuneHeroDamage = 24;
    public const int ArcaneRuneEnemyDamage = 55;

    private readonly List<SimFloorHazard> _floorHazards = new(16);
    private float _lavaEnemyTickTimer;

    public GameSimulation(ulong seed, Rect2 playableBounds)
    {
        RunSeed = seed;
        Rng = new DeterministicRng(seed);
        PlayableBounds = playableBounds.Abs();
        RoomExitPosition = ComputeDefaultExitPosition(PlayableBounds);
        TurretTargetProvider = Enemies.TryFindNearestTurretTarget;

        _heroes = new SimHeroState[MaxPlayers];
        _soulStones = new SimSoulStone[MaxPlayers];
        for (int i = 0; i < MaxPlayers; i++)
        {
            _heroes[i] = new SimHeroState(i);
            _soulStones[i] = new SimSoulStone(i);
        }
    }

    public void SetPlayableBounds(Rect2 playableBounds)
    {
        PlayableBounds = playableBounds.Abs();
        RoomExitPosition = ComputeDefaultExitPosition(PlayableBounds);
    }

    /// <summary>
    /// Deterministically generates and loads the specified dungeon floor using <see cref="RunSeed"/>.
    /// </summary>
    public DungeonMap LoadFloor(int floorNumber, bool preserveHeroState = true)
    {
        int playerCount = Math.Max(1, ActivePlayerCount);
        DungeonMap map = DungeonGenerator.GenerateFloor(RunSeed, floorNumber, playerCount);
        LoadDungeonMap(map, preserveHeroState);
        return map;
    }

    /// <summary>
    /// Replaces the active dungeon floor with <paramref name="map"/>, clearing transient entities,
    /// repositioning active living heroes to the start room, spawning floor generators/enemies/pickups,
    /// and emitting <see cref="SimEventKind.FloorLoaded"/>.
    /// </summary>
    public void LoadDungeonMap(DungeonMap map, bool preserveHeroState = true)
    {
        ArgumentNullException.ThrowIfNull(map);

        Projectiles.ClearAll();
        Potions.ClearAll();
        Enemies.ClearAll();
        Generators.ClearAll();
        _consumedPotionBlastCount = 0;
        _consumedPetrifyWaveCount = 0;

        for (int i = 0; i < MaxPlayers; i++)
        {
            _soulStones[i].Clear();
        }

        HexedHeroSlot = -1;
        _pendingExitWarpTargetFloor = 0;
        ResetLevelReviveCounters();

        CurrentMap = map;
        CurrentFloor = map.FloorNumber;
        DungeonMutationVersion = 0;
        PopulateFloorHazardsFromMap(map);
        SetPlayableBounds(map.PlayableBounds);
        RoomExitPosition = map.ExitPosition;

        IsCampaignVictoryPromptActive = false;
        IsRunVictoryComplete = false;
        TeleporterCooldown = 0.0f;

        if (map.IsTreasureRoom)
        {
            IsInTreasureRoom = true;
            if (TreasureRoomTimer <= 0.0f)
            {
                TreasureRoomTimer = TreasureRoomDuration;
            }

            if (TreasureReturnFloor <= 0)
            {
                TreasureReturnFloor = map.FloorNumber + 1;
            }
        }
        else
        {
            IsInTreasureRoom = false;
            TreasureRoomTimer = 0.0f;
            TreasureReturnFloor = 0;
        }

        if (!preserveHeroState)
        {
            IsCampaignCompleted = false;
            IsEndlessLoop = false;
        }

        bool anyHeroAlive = false;
        for (int slot = 0; slot < MaxPlayers; slot++)
        {
            SimHeroState hero = _heroes[slot];
            if (!hero.IsActive)
            {
                continue;
            }

            if (!preserveHeroState)
            {
                HeroProfile profile = HeroData.GetProfile(hero.HeroClass);
                hero.MaxHealth = profile.MaxHealth;
                hero.Health = profile.MaxHealth;
                hero.MaxMagic = profile.MaxMagic;
                hero.MaxStamina = profile.MaxStamina;
                hero.RefillResources();
                hero.IsAlive = true;
                hero.HealthDrainTicks = 0;
                hero.Keys = 0;
                hero.ClearPermanentUpgrades();
                hero.ClearTimedAmulets();
                hero.HasSoulAnkh = false;
                hero.Potions = Math.Min(profile.StartingPotions, hero.CarryCapacity);
                hero.FireCooldown = 0.0f;
                hero.ShoulderImpCooldown = 0.0f;
                hero.MeleeCooldown = 0.0f;
                hero.AttackPoseTimer = 0.0f;
                hero.MeleeSwingTimer = 0.0f;
                hero.ClearMeleeSwingHits();
                hero.HitFlashTimer = 0.0f;
                hero.PostReviveInvulnTimer = 0.0f;
                hero.BloodrageTimer = 0.0f;
                hero.ShadowstepTimer = 0.0f;
                hero.SanctuaryDrainPauseTimer = 0.0f;
                hero.StandStillTimer = 0.0f;
                hero.IsStoneForm = false;
                hero.RegenShimmerTimer = 0.0f;
                hero.IsMoving = false;
                hero.LastButtons = InputButtons.None;
            }

            Vector2 spawnPos = map.HeroSpawns[slot];
            if (!map.IsWalkableWorldPosition(spawnPos, hero.CollisionRadius))
            {
                spawnPos = map.FindNearestWalkablePosition(spawnPos, hero.CollisionRadius);
            }

            hero.Position = spawnPos;
            hero.PrevPosition = spawnPos;
            hero.HasReachedExit = false;
            ResetShoulderImpToPerch(hero);
            hero.MeleeSwingTimer = 0.0f;
            hero.ClearMeleeSwingHits();
            hero.TeleporterCooldown = 0.0f;
            hero.IsOnTeleporterPad = false;
            hero.ConfusedTimer = 0.0f;
            hero.LavaTickCooldown = 0.0f;

            if (hero.IsAlive)
            {
                if (preserveHeroState)
                {
                    hero.RefillResources();
                }

                anyHeroAlive = true;
            }
            else if (IsCoopMode && (!IsHardcore || hero.IsDisconnectedHold))
            {
                // Keep fallen co-op teammates revivable on the new floor by placing their Soul Stone at their spawn.
                SimSoulStone stone = _soulStones[slot];
                stone.Position = spawnPos;
                stone.ReviveTicks = 0;
                stone.ReviverSlot = -1;
                stone.IsActive = true;
                stone.IsDisconnectedHold = hero.IsDisconnectedHold;
            }
        }

        if (!preserveHeroState || anyHeroAlive)
        {
            IsRunOver = false;
            IsAwaitingSoloContinue = false;
        }

        for (int i = 0; i < map.GeneratorSpawns.Count; i++)
        {
            DungeonGeneratorSpawn gen = map.GeneratorSpawns[i];
            SpawnGenerator(gen.Kind, gen.Tier, gen.Position);
        }

        for (int i = 0; i < map.EnemySpawns.Count; i++)
        {
            DungeonEnemySpawn enemy = map.EnemySpawns[i];
            SpawnEnemy(enemy.Kind, enemy.Tier, enemy.Position);
        }

        for (int i = 0; i < map.PickupSpawns.Count; i++)
        {
            DungeonPickupSpawn pickup = map.PickupSpawns[i];
            if (IsHardcore && pickup.Kind == FloorPickupKind.SoulAnkh)
            {
                continue;
            }

            SpawnFloorPickup(pickup.Kind, pickup.Position, pickup.Value);
        }

        _events.Add(new SimEvent(
            SimEventKind.FloorLoaded,
            SourceSlot: -1,
            TargetSlot: -1,
            Position: map.HeroSpawns[0],
            Direction: Vector2.Zero,
            Value: map.FloorNumber));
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
        HeroClass heroClass = HeroClass.Grokk,
        bool isNpc = false)
    {
        HeroProfile profile = HeroData.GetProfile(heroClass);
        return SpawnHero(slot, startPosition, heroClass, profile.MoveSpeedUnits, profile.CollisionRadius, isNpc);
    }

    /// <summary>
    /// Activates and positions a hero in the specified slot (0..3) with explicit speed and radius overrides.
    /// </summary>
    public SimHeroState SpawnHero(
        int slot,
        Vector2 startPosition,
        HeroClass heroClass,
        float moveSpeed,
        float collisionRadius,
        bool isNpc = false)
    {
        ValidateSlot(slot);

        HeroProfile profile = HeroData.GetProfile(heroClass);
        float safeSpeed = float.IsFinite(moveSpeed) ? MathF.Max(0.0f, moveSpeed) : profile.MoveSpeedUnits;
        float safeRadius = float.IsFinite(collisionRadius) ? MathF.Max(0.0f, collisionRadius) : profile.CollisionRadius;
        Vector2 clampedPos = ClampToPlayableBounds(startPosition, safeRadius);

        SimHeroState hero = _heroes[slot];
        hero.IsActive = true;
        hero.IsNpc = isNpc;
        hero.IsAlive = hero.IsActive;
        hero.HasReachedExit = false;
        hero.HeroClass = heroClass;
        hero.MoveSpeed = safeSpeed;
        hero.CollisionRadius = safeRadius;
        hero.MaxHealth = profile.MaxHealth + hero.StatBoosts.MaxHealthBonus;
        hero.Health = hero.MaxHealth;
        hero.HealthDrainTicks = 0;
        hero.MaxMagic = profile.MaxMagic * hero.StatBoosts.MaxMagicAndStaminaMultiplier;
        hero.MaxStamina = profile.MaxStamina * hero.StatBoosts.MaxMagicAndStaminaMultiplier;
        hero.RefillResources();
        hero.Keys = 0;
        hero.ClearPermanentUpgrades();
        hero.ClearTimedAmulets();
        hero.HasSoulAnkh = false;
        hero.LevelReviveCount = 0;
        hero.TeleporterCooldown = 0.0f;
        hero.IsOnTeleporterPad = false;
        hero.Potions = Math.Min(profile.StartingPotions, hero.CarryCapacity);
        hero.Score = 0;
        hero.Gold = 0;
        hero.FireCooldown = 0.0f;
        hero.ShoulderImpCooldown = 0.0f;
        hero.MeleeCooldown = 0.0f;
        hero.AttackPoseTimer = 0.0f;
        hero.MeleeSwingTimer = 0.0f;
        hero.ClearMeleeSwingHits();
        hero.MeleeSwingDuration = profile.MeleeSwingDuration;
        hero.MeleeSwingDirection = Vector2.Right;
        hero.HitFlashTimer = 0.0f;
        hero.PostReviveInvulnTimer = 0.0f;
        hero.BloodrageTimer = 0.0f;
        hero.ShadowstepTimer = 0.0f;
        hero.SanctuaryDrainPauseTimer = 0.0f;
        hero.StandStillTimer = 0.0f;
        hero.IsStoneForm = false;
        hero.RegenShimmerTimer = 0.0f;
        hero.Position = clampedPos;
        hero.PrevPosition = clampedPos;
        hero.AimDirection = Vector2.Right;
        ResetShoulderImpToPerch(hero);
        hero.WalkTime = 0.0f;
        hero.IsMoving = false;
        hero.LastButtons = InputButtons.None;

        _soulStones[slot].Clear();
        IsRunOver = false;
        IsAwaitingSoloContinue = false;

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
        hero.MaxHealth = profile.MaxHealth + hero.StatBoosts.MaxHealthBonus;
        hero.Health = Math.Clamp(hero.Health, 1, hero.MaxHealth);
        hero.MaxMagic = profile.MaxMagic * hero.StatBoosts.MaxMagicAndStaminaMultiplier;
        hero.MaxStamina = profile.MaxStamina * hero.StatBoosts.MaxMagicAndStaminaMultiplier;
        hero.RefillResources();
        hero.IsAlive = hero.IsActive;
        hero.FireCooldown = 0.0f;
        hero.ShoulderImpCooldown = 0.0f;
        hero.MeleeCooldown = 0.0f;
        hero.AttackPoseTimer = 0.0f;
        hero.MeleeSwingTimer = 0.0f;
        hero.ClearMeleeSwingHits();
        hero.MeleeSwingDuration = profile.MeleeSwingDuration;
        hero.BloodrageTimer = 0.0f;
        hero.ShadowstepTimer = 0.0f;
        hero.SanctuaryDrainPauseTimer = 0.0f;
        hero.StandStillTimer = 0.0f;
        hero.IsStoneForm = false;
        hero.RegenShimmerTimer = 0.0f;
        hero.Position = ClampToPlayableBounds(hero.Position, hero.CollisionRadius);
        hero.PrevPosition = hero.Position;
        ResetShoulderImpToPerch(hero);

        return hero;
    }

    /// <summary>
    /// Updates whether the hero in <paramref name="slot"/> is controlled by an NPC teammate.
    /// </summary>
    public void SetHeroIsNpc(int slot, bool isNpc)
    {
        ValidateSlot(slot);
        _heroes[slot].IsNpc = isNpc;
        UpdateNpcPartyLeader();
    }

    /// <summary>
    /// Copies a player's persistent stat boosts into the hero slot and refreshes derived pools.
    /// </summary>
    public void SetHeroStatBoosts(int slot, StatBoostLoadout? loadout, bool refillHealthToNewMax = false)
    {
        ValidateSlot(slot);
        SimHeroState hero = _heroes[slot];
        int oldMaxHealth = hero.MaxHealth;
        float oldMaxMagic = hero.MaxMagic;
        float oldMaxStamina = hero.MaxStamina;

        hero.StatBoosts.CopyFrom(loadout);
        HeroProfile profile = HeroData.GetProfile(hero.HeroClass);

        hero.MaxHealth = profile.MaxHealth + hero.StatBoosts.MaxHealthBonus;
        if (refillHealthToNewMax)
        {
            hero.Health = hero.MaxHealth;
        }
        else if (hero.MaxHealth > oldMaxHealth && hero.IsAlive)
        {
            hero.Health = Math.Min(hero.MaxHealth, hero.Health + (hero.MaxHealth - oldMaxHealth));
        }
        else
        {
            hero.Health = Math.Min(hero.Health, hero.MaxHealth);
        }

        hero.MaxMagic = profile.MaxMagic * hero.StatBoosts.MaxMagicAndStaminaMultiplier;
        if (hero.MaxMagic > oldMaxMagic)
        {
            hero.Magic = MathF.Min(hero.MaxMagic, hero.Magic + (hero.MaxMagic - oldMaxMagic));
        }
        else
        {
            hero.Magic = MathF.Min(hero.Magic, hero.MaxMagic);
        }

        hero.MaxStamina = profile.MaxStamina * hero.StatBoosts.MaxMagicAndStaminaMultiplier;
        if (hero.MaxStamina > oldMaxStamina)
        {
            hero.Stamina = MathF.Min(hero.MaxStamina, hero.Stamina + (hero.MaxStamina - oldMaxStamina));
        }
        else
        {
            hero.Stamina = MathF.Min(hero.Stamina, hero.MaxStamina);
        }
    }

    /// <summary>
    /// Authoritatively validates and applies a stat boost purchase using the hero's live run score.
    /// </summary>
    public bool TryPurchaseStatBoost(
        int slot,
        StatBoostId boostId,
        StatBoostMilestoneTier allowedTiers,
        out int newRank,
        out int costPaid,
        out int remainingScore,
        out string error,
        bool isMultiplayer = false)
    {
        newRank = 0;
        costPaid = 0;
        remainingScore = 0;
        error = string.Empty;

        if (slot < 0 || slot >= MaxPlayers)
        {
            error = "Invalid player slot.";
            return false;
        }

        SimHeroState hero = _heroes[slot];
        remainingScore = hero.Score;
        if (!hero.IsActive)
        {
            error = "Player slot is not active.";
            return false;
        }

        if (!StatBoostCatalog.IsValidId(boostId))
        {
            error = "Unknown stat boost.";
            return false;
        }

        StatBoostDefinition def = StatBoostCatalog.Get(boostId);
        if ((allowedTiers & def.Tier) == 0)
        {
            error = "That stat boost is not available at this milestone.";
            return false;
        }

        if (def.RequiredHero.HasValue && def.RequiredHero.Value != hero.HeroClass)
        {
            error = "That stat boost is exclusive to another hero.";
            return false;
        }

        int currentRank = hero.StatBoosts.GetRank(boostId);
        if (currentRank >= def.MaxRank)
        {
            newRank = currentRank;
            error = "Stat boost is already at maximum rank.";
            return false;
        }

        int cost = def.GetCostForNextRank(currentRank, isMultiplayer);
        if (hero.Score < cost)
        {
            newRank = currentRank;
            error = $"Need {cost:N0} score (you have {hero.Score:N0}).";
            return false;
        }

        hero.Score -= cost;
        hero.StatBoosts.TryIncrementRank(boostId, out newRank);
        SetHeroStatBoosts(slot, hero.StatBoosts, refillHealthToNewMax: false);

        costPaid = cost;
        remainingScore = hero.Score;
        return true;
    }

    /// <summary>
    /// Applies an authoritative stat boost rank update on a client after host confirmation.
    /// </summary>
    public void ApplyRemoteStatBoostPurchase(int slot, StatBoostId boostId, int newRank, int newScore)
    {
        if (slot < 0 || slot >= MaxPlayers || !StatBoostCatalog.IsValidId(boostId))
        {
            return;
        }

        SimHeroState hero = _heroes[slot];
        hero.Score = Math.Max(0, newScore);
        hero.StatBoosts.SetRank(boostId, newRank);
        SetHeroStatBoosts(slot, hero.StatBoosts, refillHealthToNewMax: false);
    }

    /// <summary>
    /// Deactivates a hero slot cleanly.
    /// </summary>
    public void DespawnHero(int slot)
    {
        ValidateSlot(slot);
        SimHeroState hero = _heroes[slot];
        hero.IsActive = false;
        hero.IsNpc = false;
        hero.IsAlive = false;
        hero.HasReachedExit = false;
        hero.IsDisconnectedHold = false;
        hero.DisconnectedSavedHealth = 0;
        hero.IsMoving = false;
        hero.HealthDrainTicks = 0;
        hero.Magic = 0.0f;
        hero.MagicRegenDelay = 0.0f;
        hero.Stamina = 0.0f;
        hero.StaminaRegenDelay = 0.0f;
        hero.ClearPermanentUpgrades();
        hero.ClearTimedAmulets();
        hero.HasSoulAnkh = false;
        hero.LevelReviveCount = 0;
        hero.TeleporterCooldown = 0.0f;
        hero.IsOnTeleporterPad = false;
        hero.FireCooldown = 0.0f;
        hero.ShoulderImpCooldown = 0.0f;
        ResetShoulderImpToPerch(hero);
        hero.MeleeCooldown = 0.0f;
        hero.AttackPoseTimer = 0.0f;
        hero.MeleeSwingTimer = 0.0f;
        hero.ClearMeleeSwingHits();
        hero.HitFlashTimer = 0.0f;
        hero.PostReviveInvulnTimer = 0.0f;
        hero.BloodrageTimer = 0.0f;
        hero.ShadowstepTimer = 0.0f;
        hero.SanctuaryDrainPauseTimer = 0.0f;
        hero.StandStillTimer = 0.0f;
        hero.IsStoneForm = false;
        hero.RegenShimmerTimer = 0.0f;
        hero.LastButtons = InputButtons.None;
        _soulStones[slot].Clear();
        if (HexedHeroSlot == slot)
        {
            HexedHeroSlot = -1;
        }
    }

    /// <summary>
    /// Finds a walkable spawn position next to a living hero (for mid-run online drop-in),
    /// falling back to the map's hero spawn or arena center.
    /// </summary>
    public Vector2 FindDropInSpawnPosition(float collisionRadius)
    {
        float safeRadius = MathF.Max(0.25f, collisionRadius);
        Vector2 anchor = CurrentMap != null ? CurrentMap.HeroSpawns[0] : PlayableBounds.GetCenter();
        bool foundLiving = false;

        Rect2? sharedScreenBounds = ComputeSharedScreenBounds(_heroes);

        for (int i = 0; i < MaxPlayers; i++)
        {
            SimHeroState hero = _heroes[i];
            if (hero.IsInPlay)
            {
                anchor = hero.Position;
                foundLiving = true;
                break;
            }
        }

        if (foundLiving)
        {
            const int candidateDirections = 8;
            const float offsetDist = 1.35f;
            for (int d = 0; d < candidateDirections; d++)
            {
                float angle = (Mathf.Tau * d) / candidateDirections;
                Vector2 candidate = anchor + new Vector2(MathF.Cos(angle) * offsetDist, MathF.Sin(angle) * offsetDist);
                candidate = ClampToPlayableBounds(ResolveHeroGeneratorPushout(candidate, safeRadius), safeRadius);
                if (CurrentMap == null || CurrentMap.IsWalkableWorldPosition(candidate, safeRadius, ignoresInteriorWalls: false))
                {
                    return candidate;
                }
            }
        }

        return EnsureWalkableHeroPosition(anchor, safeRadius);
    }

    /// <summary>
    /// Mid-run co-op drop-in: spawns a hero in <paramref name="slot"/> next to a living player
    /// with starting health and 0 score.
    /// </summary>
    public SimHeroState AddDropInHero(int slot, HeroClass heroClass, Vector2? spawnPos = null)
    {
        ValidateSlot(slot);
        HeroProfile profile = HeroData.GetProfile(heroClass);
        Vector2 pos = spawnPos ?? FindDropInSpawnPosition(profile.CollisionRadius);
        SimHeroState hero = SpawnHero(slot, pos, heroClass);
        hero.IsDisconnectedHold = false;
        hero.DisconnectedSavedHealth = 0;
        hero.Score = 0;
        hero.Gold = 0;
        Enemies.RescaleForPlayerCount(Math.Max(1, ActivePlayerCount));
        return hero;
    }

    /// <summary>
    /// Graceful online leave: drops all carried items (Soul Vials, Bone Keys, Soul Ankh)
    /// onto the floor at the hero's position and deactivates the slot.
    /// </summary>
    public void RemoveHeroAndDropItems(int slot)
    {
        ValidateSlot(slot);
        SimHeroState hero = _heroes[slot];
        if (!hero.IsActive)
        {
            return;
        }

        SpillHeroItemsInternal(hero, hero.Potions, hero.Keys);
        if (hero.HasSoulAnkh)
        {
            hero.HasSoulAnkh = false;
            Vector2 ankhPos = ComputeSpillPosition(hero.Position, 0, 1, PotionConstants.DefaultPickupRadius);
            Potions.SpawnFloorPickup(FloorPickupKind.SoulAnkh, ankhPos, value: 1, radius: PotionConstants.DefaultPickupRadius);
        }

        DespawnHero(slot);
        Enemies.RescaleForPlayerCount(Math.Max(1, ActivePlayerCount));

        bool anyActive = false;
        bool anyAlive = false;
        Vector2 lastActivePos = PlayableBounds.GetCenter();
        for (int i = 0; i < MaxPlayers; i++)
        {
            SimHeroState remaining = _heroes[i];
            if (!remaining.IsActive)
            {
                continue;
            }

            anyActive = true;
            lastActivePos = remaining.Position;
            if (remaining.IsAlive)
            {
                anyAlive = true;
                break;
            }
        }

        if (anyActive && !anyAlive && !IsRunOver)
        {
            IsRunOver = true;
            _events.Add(new SimEvent(
                SimEventKind.RunOver,
                SourceSlot: -1,
                TargetSlot: slot,
                Position: lastActivePos,
                Direction: Vector2.Zero,
                Value: 0));
        }
        else if (anyAlive)
        {
            TryCompletePendingFloorExit(slot);
        }
    }

    /// <summary>
    /// Unexpected online client disconnect: converts the hero into a held Soul Stone at their position,
    /// preserving their slot, hero class, permanent upgrades, and score for the 60-second reconnection window.
    /// </summary>
    public void ConvertHeroToDisconnectedSoulStone(int slot)
    {
        ValidateSlot(slot);
        SimHeroState hero = _heroes[slot];
        if (!hero.IsActive)
        {
            return;
        }

        Vector2 safePos = EnsureWalkableHeroPosition(
            ResolveHeroGeneratorPushout(hero.Position, hero.CollisionRadius),
            hero.CollisionRadius);

        hero.DisconnectedSavedHealth = hero.IsAlive ? Math.Max(ReviveHealth, hero.Health) : 0;
        hero.IsAlive = false;
        hero.HasReachedExit = false;
        hero.IsDisconnectedHold = true;
        hero.Position = safePos;
        hero.PrevPosition = safePos;
        ClearHeroTransientStateOnDisconnect(hero);

        SimSoulStone stone = _soulStones[slot];
        stone.Position = safePos;
        stone.ReviveTicks = 0;
        stone.ReviverSlot = -1;
        stone.IsActive = true;
        stone.IsDisconnectedHold = true;

        _events.Add(new SimEvent(
            SimEventKind.SoulStoneDropped,
            SourceSlot: -1,
            TargetSlot: slot,
            Position: safePos,
            Direction: Vector2.Zero,
            Value: 0,
            HeroClass: hero.HeroClass));

        TryCompletePendingFloorExit(slot);
    }

    /// <summary>
    /// Reconnects a client who returned within the 60-second Soul Stone hold window,
    /// reclaiming their slot, hero class, and score.
    /// </summary>
    public bool ReconnectHeldHero(int slot)
    {
        ValidateSlot(slot);
        SimHeroState hero = _heroes[slot];
        if (!hero.IsActive || !hero.IsDisconnectedHold)
        {
            return false;
        }

        SimSoulStone stone = _soulStones[slot];
        Vector2 restorePos = stone.IsActive ? stone.Position : FindDropInSpawnPosition(hero.CollisionRadius);
        restorePos = EnsureWalkableHeroPosition(
            ResolveHeroGeneratorPushout(restorePos, hero.CollisionRadius),
            hero.CollisionRadius);

        hero.IsDisconnectedHold = false;
        if (hero.DisconnectedSavedHealth > 0)
        {
            hero.IsAlive = true;
            hero.Health = Math.Clamp(hero.DisconnectedSavedHealth, 1, hero.MaxHealth);
            hero.RefillResources();
            hero.Position = restorePos;
            hero.PrevPosition = restorePos;
            ResetShoulderImpToPerch(hero);
            stone.Clear();

            _events.Add(new SimEvent(
                SimEventKind.HeroRevived,
                SourceSlot: -1,
                TargetSlot: slot,
                Position: restorePos,
                Direction: hero.AimDirection,
                Value: 0,
                HeroClass: hero.HeroClass));
        }
        else if (!IsHardcore)
        {
            // Hero was already dead before disconnecting: keep Soul Stone active and revivable by teammates.
            stone.IsDisconnectedHold = false;
            stone.Position = restorePos;
            stone.IsActive = true;
        }
        else
        {
            stone.Clear();
        }

        hero.DisconnectedSavedHealth = 0;
        return true;
    }

    /// <summary>
    /// Called when a disconnected player's 60-second reconnection hold expires.
    /// Drops any remaining carried items, clears the Soul Stone, and frees the slot.
    /// </summary>
    public void ExpireDisconnectedHero(int slot)
    {
        ValidateSlot(slot);
        RemoveHeroAndDropItems(slot);
    }

    /// <summary>
    /// Captures all current floor dungeon mutations (opened doors, broken cracked walls,
    /// revealed secret walls, unlocked boss exit) into <paramref name="target"/>.
    /// </summary>
    public void CaptureDungeonMutations(ArcaneGuantlet.Net.DungeonMutationState target)
    {
        ArgumentNullException.ThrowIfNull(target);
        target.Clear();
        target.Version = DungeonMutationVersion;
        CurrentMap?.CaptureMutations(target);
    }

    /// <summary>
    /// Applies host dungeon mutations to the local <see cref="CurrentMap"/>.
    /// Returns true if any tile or exit state changed.
    /// </summary>
    public bool ApplyDungeonMutations(ArcaneGuantlet.Net.DungeonMutationState mutations)
    {
        ArgumentNullException.ThrowIfNull(mutations);
        if (CurrentMap == null)
        {
            return false;
        }

        bool changed = CurrentMap.ApplyMutations(mutations);
        if (mutations.Version > DungeonMutationVersion)
        {
            DungeonMutationVersion = mutations.Version;
        }

        return changed;
    }

    /// <summary>
    /// Client-only floor load: sets <see cref="CurrentMap"/> and bounds from the deterministic map
    /// without spawning host entities (enemies/generators/pickups arrive via <see cref="ArcaneGuantlet.Net.WorldSnapshot"/>).
    /// </summary>
    public void LoadClientDungeonMap(
        DungeonMap map,
        int treasureReturnFloor = 0,
        float treasureTimer = 0.0f,
        ArcaneGuantlet.Net.DungeonMutationState? mutations = null)
    {
        ArgumentNullException.ThrowIfNull(map);

        Projectiles.ClearAll();
        Potions.ClearAll();
        Enemies.ClearAll();
        Generators.ClearAll();
        _events.Clear();

        for (int i = 0; i < MaxPlayers; i++)
        {
            _soulStones[i].Clear();
        }

        HexedHeroSlot = -1;
        CurrentMap = map;
        CurrentFloor = map.FloorNumber;
        DungeonMutationVersion = 0;
        PopulateFloorHazardsFromMap(map);
        SetPlayableBounds(map.PlayableBounds);
        RoomExitPosition = map.ExitPosition;

        IsInTreasureRoom = map.IsTreasureRoom;
        TreasureRoomTimer = map.IsTreasureRoom ? MathF.Max(0.0f, treasureTimer) : 0.0f;
        TreasureReturnFloor = map.IsTreasureRoom ? treasureReturnFloor : 0;
        TeleporterCooldown = 0.0f;

        if (mutations != null)
        {
            ApplyDungeonMutations(mutations);
        }

        for (int slot = 0; slot < MaxPlayers; slot++)
        {
            SimHeroState hero = _heroes[slot];
            if (!hero.IsActive)
            {
                continue;
            }

            Vector2 spawnPos = map.HeroSpawns[slot];
            if (!map.IsWalkableWorldPosition(spawnPos, hero.CollisionRadius))
            {
                spawnPos = map.FindNearestWalkablePosition(spawnPos, hero.CollisionRadius);
            }

            hero.Position = spawnPos;
            hero.PrevPosition = spawnPos;
            hero.HasReachedExit = false;
            ResetShoulderImpToPerch(hero);
        }

        NpcPartyLeaderSlot = -1;
        UpdateNpcPartyLeader();
    }

    /// <summary>
    /// Assigns or refreshes the sticky <see cref="NpcPartyLeaderSlot"/> when only NPC heroes remain
    /// in play (e.g. after human players enter the level exit gate or fall as Soul Stones).
    /// Clears leadership immediately as soon as any human hero is in play.
    /// </summary>
    public void UpdateNpcPartyLeader()
    {
        int npcInPlayCount = 0;
        for (int i = 0; i < MaxPlayers; i++)
        {
            SimHeroState hero = _heroes[i];
            if (!hero.IsInPlay)
            {
                continue;
            }

            if (!hero.IsNpc)
            {
                NpcPartyLeaderSlot = -1;
                return;
            }

            npcInPlayCount++;
        }

        if (npcInPlayCount == 0)
        {
            NpcPartyLeaderSlot = -1;
            return;
        }

        // Keep the current NPC party leader sticky while they remain in play to avoid camera ping-ponging.
        if (NpcPartyLeaderSlot >= 0
            && NpcPartyLeaderSlot < MaxPlayers
            && _heroes[NpcPartyLeaderSlot].IsInPlay
            && _heroes[NpcPartyLeaderSlot].IsNpc)
        {
            return;
        }

        int chosenSlot = -1;

        // 1. If a teammate is waiting at the exit and an exit is open, pick the in-play NPC closest to it
        //    so they can finish exiting quickly and hand screen control cleanly to the next NPC.
        if (ExitedHeroCount > 0 && ActiveExitTargetPosition.HasValue)
        {
            Vector2 exitPos = ActiveExitTargetPosition.Value;
            float bestDistSq = float.MaxValue;
            for (int i = 0; i < MaxPlayers; i++)
            {
                SimHeroState hero = _heroes[i];
                if (!hero.IsInPlay || !hero.IsNpc)
                {
                    continue;
                }

                float distSq = hero.Position.DistanceSquaredTo(exitPos);
                if (distSq < bestDistSq)
                {
                    bestDistSq = distSq;
                    chosenSlot = i;
                }
            }
        }

        // 2. Otherwise, if a fallen teammate's Soul Stone can be revived, pick the NPC closest to a Soul Stone.
        if (chosenSlot < 0)
        {
            float bestStoneDistSq = float.MaxValue;
            for (int i = 0; i < MaxPlayers; i++)
            {
                SimHeroState hero = _heroes[i];
                if (!hero.IsInPlay || !hero.IsNpc)
                {
                    continue;
                }

                for (int s = 0; s < _soulStones.Length; s++)
                {
                    SimSoulStone stone = _soulStones[s];
                    if (!stone.IsActive || stone.IsDisconnectedHold)
                    {
                        continue;
                    }

                    float distSq = hero.Position.DistanceSquaredTo(stone.Position);
                    if (distSq < bestStoneDistSq)
                    {
                        bestStoneDistSq = distSq;
                        chosenSlot = i;
                    }
                }
            }
        }

        // 3. Fallback: deterministic lowest in-play NPC slot.
        if (chosenSlot < 0)
        {
            for (int i = 0; i < MaxPlayers; i++)
            {
                if (_heroes[i].IsInPlay && _heroes[i].IsNpc)
                {
                    chosenSlot = i;
                    break;
                }
            }
        }

        NpcPartyLeaderSlot = chosenSlot;
    }

    /// <summary>
    /// Computes the shared-screen movement bounding box around the living heroes' centroid
    /// when more than one hero is active in co-op; returns null in solo play or when only
    /// NPC teammates remain in play (so the assigned NPC party leader controls the screen
    /// without deadlocking separated NPCs).
    /// </summary>
    public static Rect2? ComputeSharedScreenBounds(IReadOnlyList<SimHeroState> heroes)
    {
        int activeCount = 0;
        int livingCount = 0;
        int humanInPlayCount = 0;
        Vector2 centroidSum = Vector2.Zero;

        for (int i = 0; i < heroes.Count; i++)
        {
            SimHeroState h = heroes[i];
            if (!h.IsActive)
            {
                continue;
            }

            activeCount++;
            if (h.IsInPlay)
            {
                centroidSum += h.Position;
                livingCount++;
                if (!h.IsNpc)
                {
                    humanInPlayCount++;
                }
            }
        }

        if (activeCount <= 1 || livingCount <= 1 || humanInPlayCount == 0)
        {
            return null;
        }

        Vector2 centroid = centroidSum / livingCount;
        return new Rect2(
            centroid.X - SharedScreenHalfExtentX,
            centroid.Y - SharedScreenHalfExtentZ,
            SharedScreenHalfExtentX * 2.0f,
            SharedScreenHalfExtentZ * 2.0f);
    }

    /// <summary>
    /// Deterministically computes the shared camera focus point (living-hero centroid, or the assigned
    /// NPC party leader when only NPCs remain in play, clamped to <see cref="PlayableBounds"/> with
    /// <see cref="CameraBoundsMargin"/>), matching <see cref="SharedCamera"/>.
    /// Returns false when no active hero is alive.
    /// </summary>
    public bool TryComputeCameraFocus(out Vector2 focus)
    {
        Vector2 centroid;
        if (HasActiveNpcPartyLeader)
        {
            centroid = _heroes[NpcPartyLeaderSlot].Position;
        }
        else
        {
            int livingCount = 0;
            Vector2 centroidSum = Vector2.Zero;

            for (int i = 0; i < _heroes.Length; i++)
            {
                SimHeroState hero = _heroes[i];
                if (hero.IsInPlay)
                {
                    centroidSum += hero.Position;
                    livingCount++;
                }
            }

            if (livingCount == 0)
            {
                focus = Vector2.Zero;
                return false;
            }

            centroid = centroidSum / livingCount;
        }
        float minX = PlayableBounds.Position.X + CameraBoundsMargin;
        float maxX = PlayableBounds.End.X - CameraBoundsMargin;
        float clampedX = minX > maxX
            ? PlayableBounds.Position.X + PlayableBounds.Size.X * 0.5f
            : Math.Clamp(centroid.X, minX, maxX);

        float minZ = PlayableBounds.Position.Y + CameraBoundsMargin;
        float maxZ = PlayableBounds.End.Y - CameraBoundsMargin;
        float targetZ = centroid.Y + DefaultCameraFocusOffsetZ;
        float clampedZ = minZ > maxZ
            ? PlayableBounds.Position.Y + PlayableBounds.Size.Y * 0.5f
            : Math.Clamp(targetZ, minZ, maxZ);

        focus = new Vector2(clampedX, clampedZ);
        return true;
    }

    /// <summary>
    /// Returns true when the ground-plane world position <paramref name="worldPos"/> lies inside the
    /// deterministic perspective camera frustum for <paramref name="cameraFocus"/> (inset by <paramref name="ndcMargin"/>).
    /// </summary>
    public static bool IsPositionOnScreen(
        Vector2 worldPos,
        Vector2 cameraFocus,
        float ndcMargin = EnemyAttackScreenNdcMargin)
    {
        float dx = worldPos.X - cameraFocus.X;
        float dy = -DefaultCameraOffset.Y;
        float dz = worldPos.Y - (cameraFocus.Y + DefaultCameraOffset.Z);

        float depth = dy * CameraForwardY + dz * CameraForwardZ;
        if (depth <= 0.01f)
        {
            return false;
        }

        float camY = dy * CameraUpY + dz * CameraUpZ;
        float maxX = depth * CameraTanHalfFovX * ndcMargin;
        float maxY = depth * CameraTanHalfFovY * ndcMargin;

        return MathF.Abs(dx) <= maxX && MathF.Abs(camY) <= maxY;
    }

    /// <summary>
    /// Returns true when <paramref name="worldPos"/> is visible on screen for the current living heroes.
    /// </summary>
    public bool IsPositionOnScreen(Vector2 worldPos, float ndcMargin = EnemyAttackScreenNdcMargin)
    {
        return TryComputeCameraFocus(out Vector2 focus) && IsPositionOnScreen(worldPos, focus, ndcMargin);
    }

    /// <summary>
    /// Client-only visual/HUD state sync from an interpolated host <see cref="ArcaneGuantlet.Net.WorldSnapshot"/>.
    /// Does not execute host AI/combat logic; optionally overrides the local hero's position/aim
    /// with client-predicted values for zero-latency feel.
    /// </summary>
    public bool ApplyClientSnapshot(
        ArcaneGuantlet.Net.WorldSnapshot snapshot,
        int localSlot,
        Vector2? predictedLocalPos = null,
        Vector2? predictedLocalAim = null,
        float? predictedWalkTime = null,
        bool? predictedIsMoving = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        CurrentTick = snapshot.HostTick;
        CurrentFloor = snapshot.FloorNumber;
        IsInTreasureRoom = snapshot.IsTreasureRoom;
        TreasureRoomTimer = snapshot.TreasureTimer;
        FriendlyFireEnabled = (snapshot.Flags & ArcaneGuantlet.Net.WorldSnapshotFlags.FriendlyFire) != 0;
        IsRunOver = (snapshot.Flags & ArcaneGuantlet.Net.WorldSnapshotFlags.MatchOver) != 0;
        IsCampaignVictoryPromptActive = (snapshot.Flags & ArcaneGuantlet.Net.WorldSnapshotFlags.CampaignVictoryPrompt) != 0;
        IsRunVictoryComplete = (snapshot.Flags & ArcaneGuantlet.Net.WorldSnapshotFlags.RunVictoryComplete) != 0;

        int hexedSlot = -1;
        for (int i = 0; i < MaxPlayers; i++)
        {
            ArcaneGuantlet.Net.HeroSnapshot hs = snapshot.Heroes[i];
            SimHeroState hero = _heroes[i];

            hero.IsActive = hs.IsOccupied;
            if (!hs.IsOccupied)
            {
                hero.IsNpc = false;
                hero.IsAlive = false;
                hero.HasReachedExit = false;
                hero.IsDisconnectedHold = false;
                hero.IsMoving = false;
                continue;
            }

            HeroProfile profile = HeroData.GetProfile(hs.HeroClass);
            hero.HeroClass = hs.HeroClass;
            hero.MoveSpeed = profile.MoveSpeedUnits;
            hero.CollisionRadius = profile.CollisionRadius;
            hero.IsAlive = hs.IsAlive;
            hero.HasReachedExit = hs.HasReachedExit;
            hero.IsDisconnectedHold = !hs.IsConnected && hs.DisconnectHoldSeconds > 0.0f;
            hero.Health = hs.Health;
            hero.MaxHealth = hs.MaxHealth;
            hero.Magic = hs.Magic;
            hero.MaxMagic = hs.MaxMagic;
            hero.Stamina = hs.Stamina;
            hero.MaxStamina = hs.MaxStamina;
            hero.Score = hs.Score;
            hero.Gold = hs.Gold;
            hero.Keys = hs.Keys;
            hero.Potions = hs.Potions;
            hero.BonusCarryCapacity = hs.BonusCarryCapacity;
            hero.HasSoulAnkh = hs.HasSoulAnkh;
            hero.AttackPoseTimer = hs.AttackPoseTimer;
            hero.MeleeSwingTimer = hs.MeleeSwingTimer;
            hero.MeleeSwingDuration = hs.MeleeSwingDuration;
            hero.MeleeSwingDirection = hs.MeleeSwingDirection;
            hero.ClearMeleeSwingHits();
            hero.BloodrageTimer = hs.BloodrageTimer;
            hero.ShadowstepTimer = hs.ShadowstepTimer;
            hero.SanctuaryDrainPauseTimer = hs.SanctuaryDrainPauseTimer;
            hero.RegenShimmerTimer = hs.RegenShimmerTimer;
            hero.IsStoneForm = hs.IsStoneForm;
            hero.ShadowCloakTimer = hs.ShadowCloakTimer;
            hero.AegisWardTimer = hs.AegisWardTimer;
            hero.StenchCharmTimer = hs.StenchCharmTimer;
            hero.MirrorRuneTimer = hs.MirrorRuneTimer;
            hero.BlinkStoneTimer = hs.BlinkStoneTimer;
            hero.InfernoSigilTimer = hs.InfernoSigilTimer;
            hero.IronbarkStacks = hs.IronbarkStacks;
            hero.ArcaneStacks = hs.ArcaneStacks;
            hero.OgresStacks = hs.OgresStacks;
            hero.QuicksilverStacks = hs.QuicksilverStacks;
            hero.BerserkersStacks = hs.BerserkersStacks;
            hero.MulesSatchelStacks = hs.MulesSatchelStacks;

            if (hs.IsHexed)
            {
                hexedSlot = i;
            }

            if (i == localSlot && hs.IsAlive && !hs.HasReachedExit && predictedLocalPos.HasValue)
            {
                hero.Position = predictedLocalPos.Value;
                hero.PrevPosition = predictedLocalPos.Value;
                hero.AimDirection = predictedLocalAim ?? hs.AimDirection;
                hero.WalkTime = predictedWalkTime ?? hs.WalkTime;
                hero.IsMoving = predictedIsMoving ?? hs.IsMoving;
            }
            else
            {
                hero.Position = hs.Position;
                hero.PrevPosition = hs.Position;
                hero.AimDirection = hs.AimDirection;
                hero.WalkTime = hs.WalkTime;
                hero.IsMoving = hs.IsMoving;
            }

            if (hs.IsShoulderImpDetached && hs.HeroClass == HeroClass.Malachar && hs.IsAlive && !hs.HasReachedExit)
            {
                hero.PrevShoulderImpPosition = hero.IsShoulderImpDetached
                    ? hero.ShoulderImpPosition
                    : hs.ShoulderImpPosition;
                hero.ShoulderImpPosition = hs.ShoulderImpPosition;
                hero.IsShoulderImpDetached = true;
            }
            else
            {
                ResetShoulderImpToPerch(hero);
            }
        }

        HexedHeroSlot = hexedSlot;

        Enemies.ApplyClientSnapshot(snapshot.Enemies);
        Generators.ApplyClientSnapshot(snapshot.Generators);
        Projectiles.ApplyClientSnapshot(snapshot.Projectiles);
        Potions.ApplyClientSnapshot(snapshot.ImpTurrets, snapshot.Pickups);

        for (int i = 0; i < MaxPlayers; i++)
        {
            ArcaneGuantlet.Net.SoulStoneSnapshot ss = snapshot.SoulStones[i];
            SimSoulStone stone = _soulStones[i];
            stone.IsActive = ss.IsActive;
            stone.IsDisconnectedHold = ss.IsDisconnectedHold;
            stone.Position = ss.Position;
            stone.ReviveTicks = (int)MathF.Round(Math.Clamp(ss.ReviveProgress, 0.0f, 1.0f) * CoopReviveTicks);
            stone.ReviverSlot = ss.ReviveProgress > 0.0f ? 0 : -1;
        }

        bool dungeonMutated = false;
        if (snapshot.DungeonMutationVersion > DungeonMutationVersion || snapshot.DungeonMutations.Version > DungeonMutationVersion)
        {
            dungeonMutated = ApplyDungeonMutations(snapshot.DungeonMutations);
        }

        UpdateNpcPartyLeader();

        return dungeonMutated;
    }

    /// <summary>
    /// Returns true ONLY for shootable floor pickups (Mead Flask, Tainted Mead, Soul Vial, Black Vial).
    /// </summary>
    public static bool IsShootablePickup(FloorPickupKind kind)
    {
        return PotionSystem.IsShootablePickup(kind);
    }

    /// <summary>
    /// Spawns a deterministic floor pickup clamped inside playable bounds.
    /// Pass <paramref name="value"/> &lt;= 0 to use <see cref="PotionSystem.GetDefaultPickupValue(FloorPickupKind)"/>.
    /// </summary>
    public SimFloorPickup SpawnFloorPickup(FloorPickupKind kind, Vector2 position, int value = 0)
    {
        float radius = PotionConstants.DefaultPickupRadius;
        Vector2 clampedPos = ClampToPlayableBounds(position, radius);
        return Potions.SpawnFloorPickup(kind, clampedPos, value, radius);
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
        return Enemies.Spawn(kind, tier, position, PlayableBounds, Rng, sourceGeneratorId, Math.Max(1, ActivePlayerCount));
    }

    /// <summary>
    /// Spawns a deterministic 3-tier enemy generator clamped inside playable bounds.
    /// </summary>
    public SimGeneratorState SpawnGenerator(
        GeneratorKind kind,
        int tier,
        Vector2 position)
    {
        return Generators.Spawn(kind, tier, position, PlayableBounds, Rng, Math.Max(1, ActivePlayerCount));
    }

    /// <summary>
    /// Grants carried Soul Vials (potions) to an active hero slot, respecting <see cref="SimHeroState.CarryCapacity"/>.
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

        int availableSpace = Math.Max(0, hero.CarryCapacity - hero.CarriedItemCount);
        if (availableSpace <= 0)
        {
            return;
        }

        hero.Potions += Math.Min(amount, availableSpace);
    }

    /// <summary>
    /// Grants carried Bone Keys to an active hero slot, respecting <see cref="SimHeroState.CarryCapacity"/>.
    /// Returns the number of keys actually granted.
    /// </summary>
    public int GrantKey(int slot, int amount = 1)
    {
        ValidateSlot(slot);
        if (amount <= 0)
        {
            return 0;
        }

        SimHeroState hero = _heroes[slot];
        if (!hero.IsActive)
        {
            return 0;
        }

        int availableSpace = Math.Max(0, hero.CarryCapacity - hero.CarriedItemCount);
        if (availableSpace <= 0)
        {
            return 0;
        }

        int granted = Math.Min(amount, availableSpace);
        hero.Keys += granted;
        return granted;
    }

    /// <summary>
    /// Consumes one carried Bone Key for an active living hero (used by Phase 5 dungeon doors).
    /// When a human hero unlocks a door, keys held by active living NPC teammates are drawn
    /// first before consuming the human hero's own keys.
    /// Returns true if a key was consumed.
    /// </summary>
    public bool TryConsumeKey(int slot)
    {
        ValidateSlot(slot);
        SimHeroState hero = _heroes[slot];
        if (!hero.IsInPlay)
        {
            return false;
        }

        if (!hero.IsNpc)
        {
            SimHeroState? donorNpc = null;
            for (int i = 0; i < MaxPlayers; i++)
            {
                SimHeroState candidate = _heroes[i];
                if (!candidate.IsActive || !candidate.IsAlive || !candidate.IsNpc || candidate.Keys <= 0)
                {
                    continue;
                }

                if (donorNpc == null || candidate.Keys > donorNpc.Keys)
                {
                    donorNpc = candidate;
                }
            }

            if (donorNpc != null)
            {
                donorNpc.Keys--;
                return true;
            }
        }

        if (hero.Keys <= 0)
        {
            return false;
        }

        hero.Keys--;
        return true;
    }

    /// <summary>
    /// Drops a carried item, permanent upgrade, or Soul Ankh relic onto the floor slightly ahead of the hero.
    /// When <paramref name="preferredKind"/> is specified (e.g. hovering a toolbar slot), only that item type
    /// is dropped. Otherwise falls back to Soul Vial then Bone Key.
    /// The dropper gets a short auto-pickup grace window so they do not immediately re-collect it,
    /// while teammates can grab it and anyone (including the dropper) can shoot a dropped Soul Vial immediately.
    /// </summary>
    public bool TryDropCarriedItem(int slot, FloorPickupKind? preferredKind = null)
    {
        ValidateSlot(slot);
        SimHeroState hero = _heroes[slot];
        if (!hero.IsInPlay)
        {
            return false;
        }

        FloorPickupKind droppedKind;
        bool spillExcessAfterDrop = false;
        if (preferredKind.HasValue)
        {
            switch (preferredKind.Value)
            {
                case FloorPickupKind.SoulVial when hero.Potions > 0:
                    droppedKind = FloorPickupKind.SoulVial;
                    hero.Potions--;
                    break;
                case FloorPickupKind.BoneKey when hero.Keys > 0:
                    droppedKind = FloorPickupKind.BoneKey;
                    hero.Keys--;
                    break;
                case FloorPickupKind.UpgradeIronbarkDraught when hero.IronbarkStacks > 0:
                    droppedKind = FloorPickupKind.UpgradeIronbarkDraught;
                    hero.IronbarkStacks--;
                    break;
                case FloorPickupKind.UpgradeArcaneDraught when hero.ArcaneStacks > 0:
                    droppedKind = FloorPickupKind.UpgradeArcaneDraught;
                    hero.ArcaneStacks--;
                    break;
                case FloorPickupKind.UpgradeOgresDraught when hero.OgresStacks > 0:
                    droppedKind = FloorPickupKind.UpgradeOgresDraught;
                    hero.OgresStacks--;
                    break;
                case FloorPickupKind.UpgradeQuicksilverDraught when hero.QuicksilverStacks > 0:
                    droppedKind = FloorPickupKind.UpgradeQuicksilverDraught;
                    hero.QuicksilverStacks--;
                    break;
                case FloorPickupKind.UpgradeBerserkersDraught when hero.BerserkersStacks > 0:
                    droppedKind = FloorPickupKind.UpgradeBerserkersDraught;
                    hero.BerserkersStacks--;
                    break;
                case FloorPickupKind.UpgradeMulesSatchel when hero.MulesSatchelStacks > 0:
                    droppedKind = FloorPickupKind.UpgradeMulesSatchel;
                    hero.MulesSatchelStacks--;
                    hero.BonusCarryCapacity = hero.MulesSatchelStacks * 5;
                    spillExcessAfterDrop = true;
                    break;
                case FloorPickupKind.SoulAnkh when hero.HasSoulAnkh:
                    droppedKind = FloorPickupKind.SoulAnkh;
                    hero.HasSoulAnkh = false;
                    break;
                default:
                    return false;
            }
        }
        else if (hero.Potions > 0)
        {
            droppedKind = FloorPickupKind.SoulVial;
            hero.Potions--;
        }
        else if (hero.Keys > 0)
        {
            droppedKind = FloorPickupKind.BoneKey;
            hero.Keys--;
        }
        else
        {
            return false;
        }

        Vector2 aimDir = NormalizeSafe(hero.AimDirection);
        float radius = PotionConstants.DefaultPickupRadius;
        Vector2 rawPos = hero.Position + aimDir * PotionConstants.DropOffsetDistance;
        Vector2 pushedPos = ResolveHeroGeneratorPushout(rawPos, radius);
        Vector2 spawnPos = ClampToPlayableBounds(pushedPos, radius);
        if (CurrentMap != null && !CurrentMap.IsWalkableWorldPosition(spawnPos, radius))
        {
            spawnPos = CurrentMap.FindNearestWalkablePosition(spawnPos, radius);
        }

        Potions.SpawnFloorPickup(
            droppedKind,
            spawnPos,
            value: 1,
            radius: radius,
            dropperSlot: slot,
            dropperGraceTimer: PotionConstants.DroppedPickupGraceDuration);

        if (spillExcessAfterDrop)
        {
            SpillExcessInventoryInternal(hero);
        }

        _events.Add(new SimEvent(
            SimEventKind.PickupDropped,
            SourceSlot: (int)droppedKind,
            TargetSlot: slot,
            Position: spawnPos,
            Direction: aimDir,
            Value: 1,
            HeroClass: hero.HeroClass));

        return true;
    }

    private static FloorPickupKind? MapDropTargetToPickupKind(DropTargetKind target)
    {
        return target switch
        {
            DropTargetKind.SoulVial => FloorPickupKind.SoulVial,
            DropTargetKind.BoneKey => FloorPickupKind.BoneKey,
            DropTargetKind.IronbarkDraught => FloorPickupKind.UpgradeIronbarkDraught,
            DropTargetKind.ArcaneDraught => FloorPickupKind.UpgradeArcaneDraught,
            DropTargetKind.OgresDraught => FloorPickupKind.UpgradeOgresDraught,
            DropTargetKind.QuicksilverDraught => FloorPickupKind.UpgradeQuicksilverDraught,
            DropTargetKind.BerserkersDraught => FloorPickupKind.UpgradeBerserkersDraught,
            DropTargetKind.MulesSatchel => FloorPickupKind.UpgradeMulesSatchel,
            DropTargetKind.SoulAnkh => FloorPickupKind.SoulAnkh,
            _ => null,
        };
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
                if (preferred.IsInPlay && !preferred.IsInvisibleToEnemies)
                {
                    return pref;
                }
            }
        }

        if (HexedHeroSlot >= 0 && HexedHeroSlot < MaxPlayers)
        {
            SimHeroState hexed = _heroes[HexedHeroSlot];
            if (hexed.IsInPlay && !hexed.IsInvisibleToEnemies)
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
            if (!candidate.IsInPlay || candidate.IsInvisibleToEnemies)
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
    /// (including Ogre's Draught stacks and Grokk's +50% Bloodrage bonus when active).
    /// </summary>
    public static int GetHeroShotDamage(SimHeroState hero, HeroProfile profile)
    {
        float multiplier = (1.0f + 0.20f * hero.OgresStacks) * hero.StatBoosts.RangedDamageMultiplier;
        if (hero.IsBloodrageActive)
        {
            float bloodrageMult = PotionConstants.BloodrageDamageMultiplier + hero.StatBoosts.GrokkBloodrageDamageBonus;
            multiplier *= bloodrageMult;
        }

        return Math.Max(1, (int)MathF.Round(profile.ShotDamage * multiplier));
    }

    /// <summary>
    /// Computes a hero's deterministic melee damage against enemies and generators
    /// (including Berserker's Draught stacks, permanent stat boosts, and Grokk's Bloodrage bonus when active).
    /// </summary>
    public static int GetHeroMeleeDamage(SimHeroState hero, HeroProfile profile)
    {
        float multiplier = (1.0f + 0.20f * hero.BerserkersStacks) * hero.StatBoosts.MeleeDamageMultiplier;
        if (hero.IsBloodrageActive)
        {
            float bloodrageMult = PotionConstants.BloodrageDamageMultiplier + hero.StatBoosts.GrokkBloodrageDamageBonus;
            multiplier *= bloodrageMult;
        }

        return Math.Max(1, (int)MathF.Round(profile.MeleeDamage * multiplier));
    }

    /// <summary>
    /// Computes a hero's deterministic movement speed in world units/sec
    /// (including permanent stat boosts and Grokk's +50% Bloodrage bonus when active).
    /// </summary>
    public static float GetHeroMoveSpeed(SimHeroState hero)
    {
        float baseSpeed = hero.MoveSpeed * hero.StatBoosts.MoveSpeedMultiplier;
        return hero.IsBloodrageActive
            ? baseSpeed * PotionConstants.BloodrageMoveSpeedMultiplier
            : baseSpeed;
    }

    /// <summary>
    /// Applies deterministic damage to an active living hero with Aegis Ward immunity,
    /// armor + Ironbark Draught mitigation (unless ignored), Stone Form mitigation,
    /// Soul Stone revive interruption, hit-flash, and simulation events.
    /// </summary>
    public int ApplyDamageToHero(int slot, int rawDamage, bool ignoreArmor = false, int sourceSlot = -1)
    {
        if (slot < 0 || slot >= MaxPlayers || rawDamage <= 0)
        {
            return 0;
        }

        SimHeroState hero = _heroes[slot];
        if (!hero.IsInPlay)
        {
            return 0;
        }

        if (DebugGodModeEnabled && !hero.IsNpc)
        {
            return 0;
        }

        // Post-revive grace period blocks incoming combat damage without emitting Aegis Ward events.
        if (hero.IsPostReviveInvulnerable)
        {
            return 0;
        }

        // Aegis Ward blocks all incoming damage (health drain in Step still applies).
        if (hero.IsAegisWardActive)
        {
            _events.Add(new SimEvent(
                SimEventKind.AegisWardBlocked,
                SourceSlot: sourceSlot,
                TargetSlot: slot,
                Position: hero.Position,
                Direction: hero.AimDirection,
                Value: rawDamage,
                HeroClass: hero.HeroClass));
            return 0;
        }

        HeroProfile profile = HeroData.GetProfile(hero.HeroClass);
        float armorMultiplier = MathF.Max(
            0.15f,
            profile.ArmorDamageMultiplier
            * MathF.Pow(0.90f, hero.IronbarkStacks)
            * hero.StatBoosts.ArmorDamageMultiplier);
        int afterArmor = ignoreArmor
            ? rawDamage
            : Math.Max(1, (int)MathF.Round(rawDamage * armorMultiplier));

        int finalDamage = afterArmor;
        bool stoneFormTriggered = !ignoreArmor && hero.HeroClass == HeroClass.Vesper && hero.IsStoneForm;
        if (stoneFormTriggered)
        {
            float stoneFormMult = MathF.Max(0.15f, PotionConstants.StoneFormDamageMultiplier - hero.StatBoosts.VesperStoneFormDamageReductionBonus);
            finalDamage = Math.Max(1, (int)MathF.Round(afterArmor * stoneFormMult));
        }

        hero.Health = Math.Max(0, hero.Health - finalDamage);
        hero.HitFlashTimer = HitFlashDuration;

        // Taking damage sets back any active co-op Soul Stone revival channel by 1.0s instead of wiping all progress.
        if (finalDamage > 0)
        {
            for (int s = 0; s < MaxPlayers; s++)
            {
                SimSoulStone stone = _soulStones[s];
                if (stone.IsActive && stone.ReviverSlot == slot)
                {
                    stone.ReviveTicks = Math.Max(0, stone.ReviveTicks - TickRate);
                }
            }
        }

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
            HandleHeroDefeatedInternal(hero, sourceSlot);
        }

        return finalDamage;
    }

    /// <summary>
    /// Accepts the Solo Arcade Continue prompt, paying escalating score to revive on the spot
    /// with 300 HP and no permanent upgrades.
    /// </summary>
    public bool TryAcceptSoloContinue()
    {
        if (IsHardcore || !IsAwaitingSoloContinue || IsRunOver)
        {
            return false;
        }

        SimHeroState? hero = FindActiveSoloHero();
        int cost = NextSoloContinueCost;
        if (hero == null || hero.Score < cost)
        {
            return false;
        }

        hero.Score -= cost;
        SoloContinueCount++;
        IsAwaitingSoloContinue = false;

        Vector2 safeRevivePos = EnsureWalkableHeroPosition(
            ResolveHeroGeneratorPushout(hero.Position, hero.CollisionRadius),
            hero.CollisionRadius);

        hero.IsAlive = true;
        hero.Health = Math.Min(hero.MaxHealth, ReviveHealth);
        hero.HealthDrainTicks = 0;
        hero.RefillResources();
        hero.Position = safeRevivePos;
        hero.PrevPosition = safeRevivePos;
        ResetShoulderImpToPerch(hero);
        hero.TeleporterCooldown = 0.0f;
        hero.IsOnTeleporterPad = false;
        SpillExcessInventoryInternal(hero);

        _events.Add(new SimEvent(
            SimEventKind.HeroRevived,
            SourceSlot: -1,
            TargetSlot: hero.SlotIndex,
            Position: hero.Position,
            Direction: hero.AimDirection,
            Value: cost,
            HeroClass: hero.HeroClass));

        return true;
    }

    /// <summary>
    /// Declines the Solo Arcade Continue prompt and ends the run immediately.
    /// </summary>
    public void DeclineSoloContinue()
    {
        if (!IsAwaitingSoloContinue)
        {
            return;
        }

        IsAwaitingSoloContinue = false;
        IsRunOver = true;

        SimHeroState? hero = FindActiveSoloHero();
        _events.Add(new SimEvent(
            SimEventKind.RunOver,
            SourceSlot: -1,
            TargetSlot: hero?.SlotIndex ?? -1,
            Position: hero?.Position ?? PlayableBounds.GetCenter(),
            Direction: Vector2.Zero,
            Value: NextSoloContinueCost,
            HeroClass: hero?.HeroClass ?? HeroClass.Grokk));
    }

    /// <summary>
    /// Continues the run into the optional Endless Loop (Floor 21+) after clearing Floor 20.
    /// </summary>
    public bool TryContinueEndlessLoop()
    {
        if (!IsCampaignVictoryPromptActive)
        {
            return false;
        }

        IsCampaignVictoryPromptActive = false;
        IsEndlessLoop = true;
        IsRunVictoryComplete = false;

        int nextFloor = CampaignFinalFloor + 1;
        _events.Add(new SimEvent(
            SimEventKind.EndlessLoopStarted,
            SourceSlot: -1,
            TargetSlot: -1,
            Position: CurrentMap?.ExitPosition ?? Vector2.Zero,
            Direction: Vector2.Zero,
            Value: nextFloor));

        LoadFloor(nextFloor, preserveHeroState: true);
        return true;
    }

    /// <summary>
    /// Concludes the run with campaign victory after clearing Floor 20.
    /// </summary>
    public bool FinishCampaignVictory()
    {
        if (!IsCampaignVictoryPromptActive)
        {
            return false;
        }

        IsCampaignVictoryPromptActive = false;
        IsRunVictoryComplete = true;
        return true;
    }

    /// <summary>
    /// Resets per-level co-op Soul Stone revive escalation counters for all heroes (for floor transitions).
    /// </summary>
    public void ResetLevelReviveCounters()
    {
        for (int i = 0; i < MaxPlayers; i++)
        {
            _heroes[i].LevelReviveCount = 0;
        }
    }

    private SimHeroState? FindActiveSoloHero()
    {
        for (int i = 0; i < MaxPlayers; i++)
        {
            if (_heroes[i].IsActive)
            {
                return _heroes[i];
            }
        }

        return null;
    }

    private void ClearHeroTransientStateOnDeath(SimHeroState hero)
    {
        hero.ClearPermanentUpgrades();
        ClearHeroTransientStateOnDisconnect(hero);
    }

    private void ClearHeroTransientStateOnDisconnect(SimHeroState hero)
    {
        hero.ClearTimedAmulets();
        hero.HealthDrainTicks = 0;
        hero.MagicRegenDelay = 0.0f;
        hero.StaminaRegenDelay = 0.0f;
        hero.FireCooldown = 0.0f;
        hero.ShoulderImpCooldown = 0.0f;
        ResetShoulderImpToPerch(hero);
        hero.MeleeCooldown = 0.0f;
        hero.AttackPoseTimer = 0.0f;
        hero.MeleeSwingTimer = 0.0f;
        hero.ClearMeleeSwingHits();
        hero.HitFlashTimer = 0.0f;
        hero.PostReviveInvulnTimer = 0.0f;
        hero.BloodrageTimer = 0.0f;
        hero.ShadowstepTimer = 0.0f;
        hero.SanctuaryDrainPauseTimer = 0.0f;
        hero.StandStillTimer = 0.0f;
        hero.IsStoneForm = false;
        hero.RegenShimmerTimer = 0.0f;
        hero.TeleporterCooldown = 0.0f;
        hero.IsOnTeleporterPad = false;
        hero.ConfusedTimer = 0.0f;
        hero.LavaTickCooldown = 0.0f;
        hero.IsMoving = false;
        hero.LastButtons = InputButtons.None;

        Enemies.OnHeroShadowstepActivated(hero.SlotIndex, this);
        if (HexedHeroSlot == hero.SlotIndex)
        {
            HexedHeroSlot = -1;
        }
    }

    private void SpillHeroItemsInternal(SimHeroState hero, int potionsToSpill, int keysToSpill)
    {
        int actualPotions = Math.Clamp(potionsToSpill, 0, hero.Potions);
        int actualKeys = Math.Clamp(keysToSpill, 0, hero.Keys);
        int totalItems = actualPotions + actualKeys;
        if (totalItems <= 0)
        {
            return;
        }

        hero.Potions -= actualPotions;
        hero.Keys -= actualKeys;

        float radius = PotionConstants.DefaultPickupRadius;
        int itemIndex = 0;

        for (int p = 0; p < actualPotions; p++)
        {
            Vector2 pos = ComputeSpillPosition(hero.Position, itemIndex++, totalItems, radius);
            Potions.SpawnFloorPickup(FloorPickupKind.SoulVial, pos, value: 1, radius: radius);
        }

        for (int k = 0; k < actualKeys; k++)
        {
            Vector2 pos = ComputeSpillPosition(hero.Position, itemIndex++, totalItems, radius);
            Potions.SpawnFloorPickup(FloorPickupKind.BoneKey, pos, value: 1, radius: radius);
        }
    }

    private void SpillExcessInventoryInternal(SimHeroState hero)
    {
        int excess = hero.CarriedItemCount - hero.CarryCapacity;
        if (excess <= 0)
        {
            return;
        }

        int spillPotions = Math.Min(hero.Potions, excess);
        int remaining = excess - spillPotions;
        int spillKeys = Math.Min(hero.Keys, remaining);
        SpillHeroItemsInternal(hero, spillPotions, spillKeys);
    }

    private Vector2 ComputeSpillPosition(Vector2 origin, int index, int totalCount, float pickupRadius)
    {
        float ringRadius = 0.78f + (index / 8) * 0.42f;
        int ringSlots = Math.Min(8, Math.Max(1, totalCount));
        float angle = (Mathf.Tau * (index % ringSlots)) / ringSlots;
        Vector2 rawPos = origin + new Vector2(MathF.Cos(angle) * ringRadius, MathF.Sin(angle) * ringRadius);
        Vector2 pushed = ResolveHeroGeneratorPushout(rawPos, pickupRadius);
        Vector2 clamped = ClampToPlayableBounds(pushed, pickupRadius);
        if (CurrentMap != null && !CurrentMap.IsWalkableWorldPosition(clamped, pickupRadius))
        {
            return CurrentMap.FindNearestWalkablePosition(clamped, pickupRadius);
        }

        return clamped;
    }

    private void HandleHeroDefeatedInternal(SimHeroState hero, int sourceSlot)
    {
        // Soul Ankh: free auto-revive on death (disabled in Hardcore; permanent upgrades are still cleared per Core Rule 4).
        if (!IsHardcore && hero.HasSoulAnkh)
        {
            hero.HasSoulAnkh = false;
            ClearHeroTransientStateOnDeath(hero);
            Vector2 safeRevivePos = EnsureWalkableHeroPosition(
                ResolveHeroGeneratorPushout(hero.Position, hero.CollisionRadius),
                hero.CollisionRadius);
            hero.Position = safeRevivePos;
            hero.PrevPosition = safeRevivePos;
            ResetShoulderImpToPerch(hero);
            SpillExcessInventoryInternal(hero);
            hero.IsAlive = true;
            hero.Health = Math.Min(hero.MaxHealth, ReviveHealth);
            hero.RefillResources();

            _events.Add(new SimEvent(
                SimEventKind.HeroRevived,
                SourceSlot: -1,
                TargetSlot: hero.SlotIndex,
                Position: safeRevivePos,
                Direction: hero.AimDirection,
                Value: 0,
                HeroClass: hero.HeroClass));
            return;
        }

        hero.Health = 0;
        hero.Magic = 0.0f;
        hero.Stamina = 0.0f;
        hero.IsAlive = false;
        ClearHeroTransientStateOnDeath(hero);

        _events.Add(new SimEvent(
            SimEventKind.HeroDefeated,
            SourceSlot: sourceSlot,
            TargetSlot: hero.SlotIndex,
            Position: hero.Position,
            Direction: hero.AimDirection,
            Value: 0,
            HeroClass: hero.HeroClass));

        if (IsCoopMode)
        {
            // Ensure fallen hero & Soul Stone never land inside an interior wall (e.g. dying during Blink Stone).
            Vector2 safeStonePos = EnsureWalkableHeroPosition(
                ResolveHeroGeneratorPushout(hero.Position, hero.CollisionRadius),
                hero.CollisionRadius);
            hero.Position = safeStonePos;
            hero.PrevPosition = safeStonePos;

            // Co-op death: spill all carried keys & vials and drop a Soul Stone (unless Hardcore).
            SpillHeroItemsInternal(hero, hero.Potions, hero.Keys);

            if (!IsHardcore)
            {
                SimSoulStone stone = _soulStones[hero.SlotIndex];
                stone.Position = safeStonePos;
                stone.ReviveTicks = 0;
                stone.ReviverSlot = -1;
                stone.IsActive = true;

                _events.Add(new SimEvent(
                    SimEventKind.SoulStoneDropped,
                    SourceSlot: sourceSlot,
                    TargetSlot: hero.SlotIndex,
                    Position: safeStonePos,
                    Direction: Vector2.Zero,
                    Value: 0,
                    HeroClass: hero.HeroClass));
            }
            else
            {
                _soulStones[hero.SlotIndex].Clear();
            }

            bool anyHeroAlive = false;
            for (int i = 0; i < MaxPlayers; i++)
            {
                if (_heroes[i].IsActive && _heroes[i].IsAlive)
                {
                    anyHeroAlive = true;
                    break;
                }
            }

            if (!anyHeroAlive)
            {
                IsRunOver = true;
                _events.Add(new SimEvent(
                    SimEventKind.RunOver,
                    SourceSlot: sourceSlot,
                    TargetSlot: hero.SlotIndex,
                    Position: hero.Position,
                    Direction: Vector2.Zero,
                    Value: 0,
                    HeroClass: hero.HeroClass));
            }
            else
            {
                // If all remaining living players are already waiting at the exit, advance immediately
                // so the run cannot soft-lock with nobody left in play to revive this Soul Stone.
                TryCompletePendingFloorExit(hero.SlotIndex);
            }
        }
        else
        {
            // Solo death: Arcade Continue if not Hardcore and score covers escalating cost; otherwise Run Over.
            int continueCost = NextSoloContinueCost;
            if (!IsHardcore && hero.Score >= continueCost)
            {
                IsAwaitingSoloContinue = true;
                _events.Add(new SimEvent(
                    SimEventKind.SoloContinuePrompted,
                    SourceSlot: -1,
                    TargetSlot: hero.SlotIndex,
                    Position: hero.Position,
                    Direction: Vector2.Zero,
                    Value: continueCost,
                    HeroClass: hero.HeroClass));
            }
            else
            {
                IsAwaitingSoloContinue = false;
                IsRunOver = true;
                _events.Add(new SimEvent(
                    SimEventKind.RunOver,
                    SourceSlot: sourceSlot,
                    TargetSlot: hero.SlotIndex,
                    Position: hero.Position,
                    Direction: Vector2.Zero,
                    Value: continueCost,
                    HeroClass: hero.HeroClass));
            }
        }
    }

    private void StepSoulStones()
    {
        if (IsHardcore)
        {
            return;
        }

        float reviveRadiusSq = CoopReviveRadius * CoopReviveRadius;
        int livingHeroCount = 0;
        for (int h = 0; h < MaxPlayers; h++)
        {
            if (_heroes[h].IsActive && _heroes[h].IsAlive)
            {
                livingHeroCount++;
            }
        }

        int requiredReviveTicks = MultiplayerBalance.GetCoopReviveTicks(livingHeroCount);

        for (int s = 0; s < MaxPlayers; s++)
        {
            SimSoulStone stone = _soulStones[s];
            if (!stone.IsActive || stone.IsDisconnectedHold)
            {
                continue;
            }

            stone.RequiredReviveTicks = requiredReviveTicks;

            SimHeroState fallenHero = _heroes[stone.OwnerSlot];
            if (!fallenHero.IsActive || fallenHero.IsAlive)
            {
                stone.Clear();
                continue;
            }

            SimHeroState? ankhReviver = null;
            SimHeroState? existingReviver = null;
            SimHeroState? firstReviver = null;

            for (int h = 0; h < MaxPlayers; h++)
            {
                if (h == stone.OwnerSlot)
                {
                    continue;
                }

                SimHeroState candidate = _heroes[h];
                if (!candidate.IsInPlay)
                {
                    continue;
                }

                if (candidate.Position.DistanceSquaredTo(stone.Position) > reviveRadiusSq)
                {
                    continue;
                }

                if (candidate.HasSoulAnkh && ankhReviver == null)
                {
                    ankhReviver = candidate;
                }

                if (h == stone.ReviverSlot)
                {
                    existingReviver = candidate;
                }

                firstReviver ??= candidate;
            }

            SimHeroState? reviver = ankhReviver ?? existingReviver ?? firstReviver;
            if (reviver == null)
            {
                stone.ReviveTicks = 0;
                stone.ReviverSlot = -1;
                continue;
            }

            // Teammate carrying a Soul Ankh revives immediately for free!
            if (reviver.HasSoulAnkh)
            {
                reviver.HasSoulAnkh = false;
                ReviveHeroFromSoulStone(fallenHero, stone, reviver.SlotIndex, scoreCostPaid: 0);
                continue;
            }

            int effectiveRequiredTicks = reviver.HeroClass == HeroClass.Mythic
                ? Math.Min(requiredReviveTicks, MythicReviveTicks)
                : requiredReviveTicks;
            stone.RequiredReviveTicks = effectiveRequiredTicks;

            if (stone.ReviverSlot != reviver.SlotIndex)
            {
                stone.ReviverSlot = reviver.SlotIndex;
                stone.ReviveTicks = 0;
            }

            stone.ReviveTicks++;
            if (stone.ReviveTicks >= effectiveRequiredTicks)
            {
                int cost = CoopReviveBaseScoreCost + CoopReviveEscalationCost * fallenHero.LevelReviveCount;
                int paid = Math.Min(fallenHero.Score, cost);
                fallenHero.Score = Math.Max(0, fallenHero.Score - cost);
                fallenHero.LevelReviveCount++;
                ReviveHeroFromSoulStone(fallenHero, stone, reviver.SlotIndex, paid);
            }
        }
    }

    private void ReviveHeroFromSoulStone(
        SimHeroState fallenHero,
        SimSoulStone stone,
        int reviverSlot,
        int scoreCostPaid)
    {
        Vector2 revivePos = ClampToPlayableBounds(
            ResolveHeroGeneratorPushout(stone.Position, fallenHero.CollisionRadius),
            fallenHero.CollisionRadius);
        if (CurrentMap != null && !CurrentMap.IsWalkableWorldPosition(revivePos, fallenHero.CollisionRadius))
        {
            revivePos = CurrentMap.FindNearestWalkablePosition(revivePos, fallenHero.CollisionRadius);
        }

        fallenHero.ClearPermanentUpgrades();
        fallenHero.ClearTimedAmulets();
        fallenHero.IsAlive = true;
        fallenHero.HasReachedExit = false;
        fallenHero.Health = Math.Min(fallenHero.MaxHealth, ReviveHealth);
        fallenHero.HealthDrainTicks = 0;
        fallenHero.RefillResources();
        fallenHero.Position = revivePos;
        fallenHero.PrevPosition = revivePos;
        ResetShoulderImpToPerch(fallenHero);
        fallenHero.TeleporterCooldown = 0.0f;
        fallenHero.IsOnTeleporterPad = false;
        fallenHero.FireCooldown = 0.0f;
        fallenHero.ShoulderImpCooldown = 0.0f;
        fallenHero.MeleeCooldown = 0.0f;
        fallenHero.AttackPoseTimer = 0.0f;
        fallenHero.MeleeSwingTimer = 0.0f;
        fallenHero.ClearMeleeSwingHits();
        fallenHero.HitFlashTimer = 0.0f;
        fallenHero.PostReviveInvulnTimer = MultiplayerBalance.PostReviveInvulnerabilityDuration;
        fallenHero.BloodrageTimer = 0.0f;
        fallenHero.ShadowstepTimer = 0.0f;
        fallenHero.StandStillTimer = 0.0f;
        fallenHero.IsStoneForm = false;
        fallenHero.RegenShimmerTimer = 0.0f;
        fallenHero.IsMoving = false;
        fallenHero.LastButtons = InputButtons.None;

        stone.Clear();

        _events.Add(new SimEvent(
            SimEventKind.HeroRevived,
            SourceSlot: reviverSlot,
            TargetSlot: fallenHero.SlotIndex,
            Position: revivePos,
            Direction: fallenHero.AimDirection,
            Value: scoreCostPaid,
            HeroClass: fallenHero.HeroClass));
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

        if (IsAwaitingSoloContinue || IsRunOver || IsCampaignVictoryPromptActive || IsRunVictoryComplete)
        {
            for (int i = 0; i < MaxPlayers; i++)
            {
                if (_heroes[i].IsActive)
                {
                    _heroes[i].PrevPosition = _heroes[i].Position;
                    _heroes[i].PrevShoulderImpPosition = _heroes[i].ShoulderImpPosition;
                }
            }

            return;
        }

        if (IsInTreasureRoom)
        {
            TreasureRoomTimer = MathF.Max(0.0f, TreasureRoomTimer - FixedDelta);
            if (TreasureRoomTimer <= 0.0f)
            {
                EndTreasureRoomAndAdvance(triggerSlot: -1);
                CurrentTick++;
                return;
            }
        }

        if (TeleporterCooldown > 0.0f)
        {
            TeleporterCooldown = MathF.Max(0.0f, TeleporterCooldown - FixedDelta);
        }

        UpdateNpcPartyLeader();
        Rect2? sharedScreenBounds = ComputeSharedScreenBounds(_heroes);

        for (int i = 0; i < MaxPlayers; i++)
        {
            SimHeroState hero = _heroes[i];
            if (!hero.IsActive)
            {
                continue;
            }

            hero.PrevPosition = hero.Position;
            hero.PrevShoulderImpPosition = hero.ShoulderImpPosition;

            // Original Gauntlet exit rule: heroes who reached the exit are removed from play
            // (no movement, combat, health drain, or timer decay) until the final player exits.
            if (hero.HasReachedExit)
            {
                hero.IsMoving = false;
                hero.MoveDirection = Vector2.Zero;
                hero.LastButtons = InputButtons.None;
                continue;
            }

            bool wasBlinkStoneActive = hero.IsBlinkStoneActive;

            hero.FireCooldown = MathF.Max(0.0f, hero.FireCooldown - FixedDelta);
            hero.ShoulderImpCooldown = MathF.Max(0.0f, hero.ShoulderImpCooldown - FixedDelta);
            hero.MeleeCooldown = MathF.Max(0.0f, hero.MeleeCooldown - FixedDelta);
            hero.AttackPoseTimer = MathF.Max(0.0f, hero.AttackPoseTimer - FixedDelta);
            hero.MeleeSwingTimer = MathF.Max(0.0f, hero.MeleeSwingTimer - FixedDelta);
            if (hero.MeleeSwingTimer <= 0.0f)
            {
                hero.ClearMeleeSwingHits();
            }
            hero.HitFlashTimer = MathF.Max(0.0f, hero.HitFlashTimer - FixedDelta);
            hero.PostReviveInvulnTimer = MathF.Max(0.0f, hero.PostReviveInvulnTimer - FixedDelta);
            hero.BloodrageTimer = MathF.Max(0.0f, hero.BloodrageTimer - FixedDelta);
            hero.ShadowstepTimer = MathF.Max(0.0f, hero.ShadowstepTimer - FixedDelta);
            hero.RegenShimmerTimer = MathF.Max(0.0f, hero.RegenShimmerTimer - FixedDelta);
            hero.ShadowCloakTimer = MathF.Max(0.0f, hero.ShadowCloakTimer - FixedDelta);
            hero.AegisWardTimer = MathF.Max(0.0f, hero.AegisWardTimer - FixedDelta);
            hero.StenchCharmTimer = MathF.Max(0.0f, hero.StenchCharmTimer - FixedDelta);
            hero.MirrorRuneTimer = MathF.Max(0.0f, hero.MirrorRuneTimer - FixedDelta);
            hero.BlinkStoneTimer = MathF.Max(0.0f, hero.BlinkStoneTimer - FixedDelta);
            hero.InfernoSigilTimer = MathF.Max(0.0f, hero.InfernoSigilTimer - FixedDelta);
            hero.SanctuaryDrainPauseTimer = MathF.Max(0.0f, hero.SanctuaryDrainPauseTimer - FixedDelta);
            hero.TeleporterCooldown = MathF.Max(0.0f, hero.TeleporterCooldown - FixedDelta);

            if (!hero.IsAlive)
            {
                hero.IsMoving = false;
                hero.HealthDrainTicks = 0;
                hero.Magic = 0.0f;
                hero.MagicRegenDelay = 0.0f;
                hero.Stamina = 0.0f;
                hero.StaminaRegenDelay = 0.0f;
                hero.StandStillTimer = 0.0f;
                hero.IsStoneForm = false;
                hero.BloodrageTimer = 0.0f;
                hero.ShadowstepTimer = 0.0f;
                hero.SanctuaryDrainPauseTimer = 0.0f;
                hero.IsInFaeAura = false;
                hero.RegenShimmerTimer = 0.0f;
                hero.ClearTimedAmulets();
                hero.LastButtons = InputButtons.None;
                continue;
            }

            // If Blink Stone just expired, immediately push hero out of any overlapped generator or interior wall.
            if (wasBlinkStoneActive && !hero.IsBlinkStoneActive)
            {
                Vector2 pushedOut = ResolveHeroGeneratorPushout(hero.Position, hero.CollisionRadius);
                pushedOut = ClampToPlayableBounds(pushedOut, hero.CollisionRadius);
                if (CurrentMap != null
                    && !CurrentMap.IsWalkableWorldPosition(pushedOut, hero.CollisionRadius, ignoresInteriorWalls: false))
                {
                    pushedOut = CurrentMap.FindNearestWalkablePosition(pushedOut, hero.CollisionRadius);
                }

                hero.Position = pushedOut;
            }

            float faeDrainReduction = GetActiveFaeAuraDrainReductionForHero(hero);
            hero.IsInFaeAura = faeDrainReduction > 0.0f;

            bool isGodModeHero = DebugGodModeEnabled && !hero.IsNpc;

            if (HealthDrainEnabled && !IsInTreasureRoom && !hero.IsSanctuaryDrainPaused && !isGodModeHero)
            {
                float drainRateScale = MathF.Max(1.0f - MythicFaeAuraMaxDrainReduction, 1.0f - faeDrainReduction);
                int effectiveDrainIntervalTicks = Math.Max(1, (int)MathF.Round(HealthDrainIntervalTicks / drainRateScale));
                hero.HealthDrainTicks++;
                while (hero.HealthDrainTicks >= effectiveDrainIntervalTicks && hero.IsAlive)
                {
                    hero.HealthDrainTicks -= effectiveDrainIntervalTicks;
                    hero.Health = Math.Max(0, hero.Health - 1);
                    if (hero.Health <= 0)
                    {
                        HandleHeroDefeatedInternal(hero, sourceSlot: -1);
                    }
                }

                if (!hero.IsAlive)
                {
                    continue;
                }
            }

            if (hero.ConfusedTimer > 0.0f)
            {
                hero.ConfusedTimer = MathF.Max(0.0f, hero.ConfusedTimer - FixedDelta);
            }

            if (hero.LavaTickCooldown > 0.0f)
            {
                hero.LavaTickCooldown = MathF.Max(0.0f, hero.LavaTickCooldown - FixedDelta);
            }

            PlayerInput rawInput = i < inputs.Length ? inputs[i] : PlayerInput.Empty;
            PlayerInput input = rawInput.Sanitize();
            Vector2 moveInput = hero.IsConfused ? -input.Move : input.Move;
            HeroProfile profile = HeroData.GetProfile(hero.HeroClass);

            float moveLenSq = moveInput.LengthSquared();
            if (hero.IsMeleeDashing)
            {
                StepHeroMeleeDash(hero, profile, sharedScreenBounds);
            }
            else if (moveLenSq > MotionEpsilonSq)
            {
                hero.IsMoving = true;
                hero.MoveDirection = moveInput;
                float effectiveMoveSpeed = GetHeroMoveSpeed(hero);
                Vector2 desiredPosition = hero.Position + moveInput * (effectiveMoveSpeed * FixedDelta);
                hero.Position = ResolveHeroMovementPosition(hero, desiredPosition, sharedScreenBounds);
                float walkSpeedScale = hero.IsBloodrageActive ? PotionConstants.BloodrageMoveSpeedMultiplier : 1.0f;
                float moveCycleRate = profile.IsAlwaysFlying ? 14.5f : 12.0f;
                hero.WalkTime = (hero.WalkTime + FixedDelta * moveCycleRate * walkSpeedScale * MathF.Sqrt(moveLenSq)) % Mathf.Tau;
                hero.StandStillTimer = 0.0f;
                hero.IsStoneForm = false;
            }
            else
            {
                hero.IsMoving = false;
                hero.MoveDirection = Vector2.Zero;
                float idleCycleRate = profile.IsAlwaysFlying ? 8.5f : 3.0f;
                hero.WalkTime = (hero.WalkTime + FixedDelta * idleCycleRate) % Mathf.Tau;
                if (hero.HeroClass == HeroClass.Vesper)
                {
                    hero.StandStillTimer += FixedDelta;
                    float stoneFormDelay = PotionConstants.StoneFormStandThreshold * hero.StatBoosts.VesperStoneFormActivationScale;
                    if (hero.StandStillTimer >= stoneFormDelay)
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

            if (CurrentMap != null && TryTriggerHeroTeleporter(hero))
            {
                sharedScreenBounds = ComputeSharedScreenBounds(_heroes);
            }

            if (input.Aim.LengthSquared() > MotionEpsilonSq)
            {
                hero.AimDirection = input.Aim;
            }

            // Regenerate Magic & Stamina after their brief post-attack pause.
            // Vesper's Stone Form grants +30% Magic/Stamina regen while not attacking.
            bool isAttacking = input.IsFiring
                || input.IsMelee
                || hero.IsMeleeDashing
                || hero.AttackPoseTimer > 0.0f
                || hero.MeleeSwingTimer > 0.0f
                || hero.FireCooldown > 0.0f
                || hero.MeleeCooldown > 0.0f;
            float stoneFormRegenMult = hero.HeroClass == HeroClass.Vesper
                && hero.IsStoneForm
                && !isAttacking
                ? PotionConstants.StoneFormRegenMultiplier + hero.StatBoosts.VesperStoneFormRegenBonus
                : 1.0f;
            float resourceRegenMultiplier = stoneFormRegenMult * hero.StatBoosts.MagicAndStaminaRegenMultiplier;

            if (isGodModeHero)
            {
                hero.Magic = hero.MaxMagic;
                hero.MagicRegenDelay = 0.0f;
                hero.Stamina = hero.MaxStamina;
                hero.StaminaRegenDelay = 0.0f;
            }
            else
            {
                if (hero.MagicRegenDelay > 0.0f)
                {
                    hero.MagicRegenDelay = MathF.Max(0.0f, hero.MagicRegenDelay - FixedDelta);
                }
                else if (hero.Magic < hero.MaxMagic)
                {
                    hero.Magic = MathF.Min(
                        hero.MaxMagic,
                        hero.Magic + profile.MagicRegenPerSecond * resourceRegenMultiplier * FixedDelta);
                }

                if (hero.StaminaRegenDelay > 0.0f)
                {
                    hero.StaminaRegenDelay = MathF.Max(0.0f, hero.StaminaRegenDelay - FixedDelta);
                }
                else if (hero.Stamina < hero.MaxStamina)
                {
                    hero.Stamina = MathF.Min(
                        hero.MaxStamina,
                        hero.Stamina + profile.StaminaRegenPerSecond * resourceRegenMultiplier * FixedDelta);
                }
            }

            bool potionPressed = input.UsePotion && (hero.LastButtons & InputButtons.Potion) == 0;
            if (potionPressed && hero.Potions > 0)
            {
                hero.Potions--;
                TriggerClassPotionInternal(hero.HeroClass, hero.SlotIndex, hero.Position, isShotVial: false);
            }

            bool dropPressed = input.DropItem && (hero.LastButtons & InputButtons.Drop) == 0;
            if (dropPressed)
            {
                TryDropCarriedItem(hero.SlotIndex, MapDropTargetToPickupKind(input.DropTarget));
            }

            if (input.IsFiring && hero.FireCooldown <= 0.0f && hero.Magic >= profile.ShotMagicCost)
            {
                ExecuteHeroFire(hero, profile);
            }

            if (input.IsMelee && hero.MeleeCooldown <= 0.0f && !hero.IsMeleeDashing && hero.Stamina >= profile.MeleeStaminaCost)
            {
                ExecuteHeroMelee(hero, profile, sharedScreenBounds);
            }
            else if (!profile.IsMeleeDash && hero.MeleeSwingTimer > 0.0f && hero.ActiveMeleeDamage > 0)
            {
                ApplyHeroMeleeHits(hero, profile);
            }

            hero.LastButtons = input.Buttons;
        }

        // Resolve drunk potions immediately before turrets/generators/enemies act so panic potions
        // kill or freeze nearby threats on this exact tick.
        ResolvePotionBlastsAndPetrify();

        Potions.StepFloorPickups(FixedDelta);
        ResolveFloorPickups();
        StepFloorHazards();
        StepSoulStones();
        Potions.StepImpTurrets(FixedDelta, Projectiles, TurretTargetProvider);
        StepMalacharShoulderImp();
        Generators.Step(FixedDelta, Enemies, PlayableBounds, Rng, CurrentMap, _heroes, Math.Max(1, ActivePlayerCount), Difficulty, CustomSpawnRate);
        Enemies.Step(FixedDelta, this);

        Projectiles.Step(FixedDelta, PlayableBounds, CurrentMap);
        ResolveProjectileDungeonTileHits();
        ResolveLobbedBombImpacts();
        ResolveSplashProjectileWallImpacts();
        ResolveProjectileFloorPickupCollisions();
        ResolveProjectileFloorHazardCollisions();
        ResolvePotionBlastsAndPetrify();
        ResolveProjectileEnemyAndGeneratorCollisions();
        ResolveProjectileHeroCollisions();
        ForwardProjectileImpactEvents();

        Enemies.PruneDead();
        Generators.PruneDestroyed();
        Projectiles.PruneInactive();
        Potions.PruneInactive();

        if (TryResolveFloorTransitions())
        {
            CurrentTick++;
            return;
        }

        CurrentTick++;
    }

    /// <summary>
    /// Returns the world-unit radius of Mythic's Fae Aura, scaled by her Level 20 Fae Aura Mastery boost.
    /// </summary>
    public static float GetMythicFaeAuraRadius(SimHeroState mythicHero)
    {
        return MythicFaeAuraBaseRadius * mythicHero.StatBoosts.MythicFaeAuraRadiusMultiplier;
    }

    /// <summary>
    /// Returns the fractional health-drain reduction (0.25..0.75) provided by a living Mythic's Fae Aura.
    /// </summary>
    public static float GetMythicFaeAuraDrainReduction(SimHeroState mythicHero)
    {
        return MathF.Min(
            MythicFaeAuraMaxDrainReduction,
            MythicFaeAuraBaseDrainReduction + mythicHero.StatBoosts.MythicFaeAuraDrainReductionBonus);
    }

    /// <summary>
    /// Computes the strongest active Fae Aura health-drain reduction covering <paramref name="hero"/>
    /// from herself (if Mythic) or any living Mythic teammate within her Fae Aura radius.
    /// </summary>
    public float GetActiveFaeAuraDrainReductionForHero(SimHeroState hero)
    {
        if (!hero.IsInPlay)
        {
            return 0.0f;
        }

        float bestReduction = 0.0f;
        for (int m = 0; m < MaxPlayers; m++)
        {
            SimHeroState source = _heroes[m];
            if (!source.IsInPlay || source.HeroClass != HeroClass.Mythic)
            {
                continue;
            }

            if (source.SlotIndex == hero.SlotIndex)
            {
                bestReduction = MathF.Max(bestReduction, GetMythicFaeAuraDrainReduction(source));
                continue;
            }

            float radius = GetMythicFaeAuraRadius(source);
            if (hero.Position.DistanceSquaredTo(source.Position) <= radius * radius)
            {
                bestReduction = MathF.Max(bestReduction, GetMythicFaeAuraDrainReduction(source));
            }
        }

        return bestReduction;
    }

    private void TriggerClassPotionInternal(HeroClass heroClass, int casterSlot, Vector2 origin, bool isShotVial)
    {
        SimHeroState? caster = casterSlot >= 0 && casterSlot < MaxPlayers ? _heroes[casterSlot] : null;
        float magicDamageMultiplier = caster != null && caster.IsActive
            ? (1.0f + 0.20f * caster.ArcaneStacks) * caster.StatBoosts.PotionBlastPowerMultiplier
            : 1.0f;
        float durationMultiplier = caster != null && caster.IsActive
            ? caster.StatBoosts.GetPotionDurationMultiplier(heroClass)
            : 1.0f;
        float turretPowerMultiplier = caster != null && caster.IsActive && heroClass == HeroClass.Malachar
            ? caster.StatBoosts.MalacharImpMasteryMultiplier
            : 1.0f;

        PotionTriggerResult result = Potions.TriggerClassPotion(
            heroClass,
            casterSlot,
            origin,
            isShotVial,
            magicDamageMultiplier,
            durationMultiplier,
            turretPowerMultiplier);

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

        if (heroClass == HeroClass.Mythic)
        {
            float healMult = caster != null && caster.IsActive
                ? caster.StatBoosts.MythicSanctuaryHealMultiplier
                : 1.0f;
            int baseHeal = isShotVial ? PotionConstants.SanctuaryBloomHealShot : PotionConstants.SanctuaryBloomHealDrunk;
            int healAmount = Math.Max(1, (int)MathF.Round(baseHeal * healMult));
            for (int h = 0; h < MaxPlayers; h++)
            {
                SimHeroState ally = _heroes[h];
                if (!ally.IsInPlay)
                {
                    continue;
                }

                ally.Health = Math.Min(ally.MaxHealth, ally.Health + healAmount);
                ally.SanctuaryDrainPauseTimer = MathF.Max(ally.SanctuaryDrainPauseTimer, result.EffectDuration);
                ally.RegenShimmerTimer = MathF.Max(ally.RegenShimmerTimer, PotionConstants.RegenShimmerDuration);
            }

            _events.Add(new SimEvent(
                SimEventKind.SanctuaryBloomActivated,
                SourceSlot: casterSlot,
                TargetSlot: isShotVial ? 1 : 0,
                Position: result.Origin,
                Direction: Vector2.Zero,
                Value: healAmount,
                HeroClass: heroClass));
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
        float shotSpeedMult = MathF.Min(2.2f, 1.0f + 0.15f * hero.QuicksilverStacks);
        float cooldownMult = MathF.Max(0.25f, 1.0f / ((1.0f + 0.12f * hero.QuicksilverStacks) * hero.StatBoosts.RangedAttackSpeedMultiplier));
        float effectiveCooldown = profile.ShotCooldown * cooldownMult;
        float splashRadius = profile.ShotSplashRadius > 0.0f
            ? profile.ShotSplashRadius * hero.StatBoosts.MalacharFireballSplashRadiusMultiplier
            : 0.0f;
        float splashFraction = profile.ShotSplashDamageFraction > 0.0f
            ? MathF.Min(1.0f, profile.ShotSplashDamageFraction + hero.StatBoosts.MalacharFireballSplashDamageBonus)
            : 0.0f;

        float allyTransferAmount = profile.ProjectileKind == ProjectileKind.StarlightBolt
            ? profile.ShotMagicCost * hero.StatBoosts.MythicStarlightTransferMultiplier
            : 0.0f;

        Projectiles.Spawn(new ProjectileSpawnRequest(
            Kind: profile.ProjectileKind,
            OwnerKind: ProjectileOwnerKind.Hero,
            OwnerSlot: hero.SlotIndex,
            Origin: spawnOrigin,
            Direction: aimDir,
            Speed: profile.ShotSpeed * shotSpeedMult,
            Radius: profile.ShotRadius,
            Damage: shotDamage,
            Lifetime: profile.ShotLifetime,
            AppliesVenom: hero.HeroClass == HeroClass.Nyx,
            RemainingBounces: hero.IsMirrorRuneActive ? MirrorRuneBounceCount : 0,
            PiercesEnemies: hero.IsInfernoSigilActive,
            SplashRadius: splashRadius,
            SplashDamageFraction: splashFraction,
            AllyResourceTransferAmount: allyTransferAmount));

        if (!(DebugGodModeEnabled && !hero.IsNpc))
        {
            hero.Magic = MathF.Max(0.0f, hero.Magic - profile.ShotMagicCost);
            hero.MagicRegenDelay = HeroData.ResourceRegenDelaySeconds;
        }
        hero.FireCooldown = effectiveCooldown;
        float poseDuration = MathF.Min(0.18f, effectiveCooldown * 0.65f);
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

    private Vector2 ResolveHeroMovementPosition(
        SimHeroState hero,
        Vector2 desiredPosition,
        Rect2? sharedScreenBounds)
    {
        Vector2 nextPosition = desiredPosition;
        if (!hero.IgnoresInteriorWalls)
        {
            nextPosition = ResolveHeroGeneratorPushout(nextPosition, hero.CollisionRadius);
        }

        if (CurrentMap != null)
        {
            nextPosition = CurrentMap.ResolveCircleCollision(
                nextPosition,
                hero.CollisionRadius,
                hero.IgnoresInteriorWalls,
                out Vector2I? touchedDoor,
                out Vector2I? touchedSecret);

            if (touchedDoor.HasValue)
            {
                DungeonTile doorTile = CurrentMap.GetTile(touchedDoor.Value.X, touchedDoor.Value.Y);
                if (!doorTile.IsOpen && doorTile.DoorGroupId > 0 && TryConsumeKey(hero.SlotIndex))
                {
                    CurrentMap.UnlockDoorGroup(doorTile.DoorGroupId);
                    DungeonMutationVersion++;
                    _events.Add(new SimEvent(
                        SimEventKind.DoorUnlocked,
                        SourceSlot: hero.SlotIndex,
                        TargetSlot: -1,
                        Position: CurrentMap.GridToWorld(touchedDoor.Value.X, touchedDoor.Value.Y),
                        Direction: Vector2.Zero,
                        Value: doorTile.DoorGroupId,
                        HeroClass: hero.HeroClass));
                }
            }

            if (touchedSecret.HasValue)
            {
                if (CurrentMap.RevealSecretWall(touchedSecret.Value.X, touchedSecret.Value.Y))
                {
                    DungeonMutationVersion++;
                    _events.Add(new SimEvent(
                        SimEventKind.SecretWallRevealed,
                        SourceSlot: hero.SlotIndex,
                        TargetSlot: -1,
                        Position: CurrentMap.GridToWorld(touchedSecret.Value.X, touchedSecret.Value.Y),
                        Direction: Vector2.Zero,
                        Value: 0,
                        HeroClass: hero.HeroClass));
                }
            }
        }

        nextPosition = ClampToPlayableBounds(nextPosition, hero.CollisionRadius);
        if (sharedScreenBounds.HasValue)
        {
            Vector2 clampedToScreen = ClampToRectBounds(nextPosition, sharedScreenBounds.Value, hero.CollisionRadius);
            if (clampedToScreen != nextPosition)
            {
                nextPosition = clampedToScreen;
                if (CurrentMap != null && !hero.IgnoresInteriorWalls)
                {
                    nextPosition = CurrentMap.ResolveCircleCollision(
                        nextPosition,
                        hero.CollisionRadius,
                        ignoresInteriorWalls: false,
                        out _,
                        out _);
                    nextPosition = ClampToPlayableBounds(nextPosition, hero.CollisionRadius);
                }
            }
        }

        return nextPosition;
    }

    private void ExecuteHeroMelee(SimHeroState hero, HeroProfile profile, Rect2? sharedScreenBounds)
    {
        Vector2 swingDir = NormalizeSafe(hero.AimDirection);
        int meleeDamage = GetHeroMeleeDamage(hero, profile);

        float meleeSpeedMult = hero.StatBoosts.MeleeAttackSpeedMultiplier;
        float effectiveMeleeCooldown = MathF.Max(0.08f, profile.MeleeCooldown / meleeSpeedMult);
        float effectiveSwingDuration = MathF.Max(0.06f, profile.MeleeSwingDuration / meleeSpeedMult);

        hero.ClearMeleeSwingHits();
        hero.ActiveMeleeDamage = meleeDamage;
        if (!(DebugGodModeEnabled && !hero.IsNpc))
        {
            hero.Stamina = MathF.Max(0.0f, hero.Stamina - profile.MeleeStaminaCost);
            hero.StaminaRegenDelay = HeroData.ResourceRegenDelaySeconds;
        }
        hero.MeleeCooldown = effectiveMeleeCooldown;
        hero.MeleeSwingDuration = effectiveSwingDuration;
        hero.MeleeSwingTimer = effectiveSwingDuration;
        hero.MeleeSwingDirection = swingDir;
        hero.AttackPoseTimer = MathF.Max(hero.AttackPoseTimer, effectiveSwingDuration);

        _events.Add(new SimEvent(
            SimEventKind.HeroMeleeSwing,
            SourceSlot: hero.SlotIndex,
            TargetSlot: -1,
            Position: hero.Position,
            Direction: swingDir,
            Value: meleeDamage,
            HeroClass: hero.HeroClass));

        if (profile.IsMeleeDash)
        {
            hero.MeleeDashRemainingDistance = profile.MeleeDashDistance * hero.StatBoosts.NyxShadowDashDistanceMultiplier;
            StepHeroMeleeDash(hero, profile, sharedScreenBounds);
            if (CurrentMap != null && TryTriggerHeroTeleporter(hero))
            {
                sharedScreenBounds = ComputeSharedScreenBounds(_heroes);
            }
        }
        else
        {
            ApplyHeroMeleeHits(hero, profile);
        }
    }

    private void StepHeroMeleeDash(SimHeroState hero, HeroProfile profile, Rect2? sharedScreenBounds)
    {
        Vector2 dashDir = NormalizeSafe(hero.MeleeSwingDirection);
        float dashTotalDist = profile.MeleeDashDistance * hero.StatBoosts.NyxShadowDashDistanceMultiplier;
        float dashSpeed = dashTotalDist / MathF.Max(FixedDelta, hero.MeleeSwingDuration);
        float desiredStep = hero.MeleeSwingTimer <= FixedDelta + 0.0005f
            ? hero.MeleeDashRemainingDistance
            : MathF.Min(hero.MeleeDashRemainingDistance, dashSpeed * FixedDelta);

        Vector2 segmentStart = hero.Position;
        Vector2 desiredPosition = segmentStart + dashDir * desiredStep;
        Vector2 resolvedPosition = ResolveHeroMovementPosition(hero, desiredPosition, sharedScreenBounds);

        hero.Position = resolvedPosition;
        hero.IsMoving = true;
        hero.MoveDirection = dashDir;
        hero.StandStillTimer = 0.0f;
        hero.IsStoneForm = false;

        hero.MeleeDashRemainingDistance = MathF.Max(0.0f, hero.MeleeDashRemainingDistance - desiredStep);
        float forwardProgress = (resolvedPosition - segmentStart).Dot(dashDir);
        if (hero.MeleeDashRemainingDistance <= 0.001f || forwardProgress < desiredStep * 0.25f)
        {
            hero.MeleeDashRemainingDistance = 0.0f;
        }

        ApplyHeroDashHits(hero, profile, segmentStart, resolvedPosition, dashDir);
    }

    private void ApplyHeroDashHits(
        SimHeroState hero,
        HeroProfile profile,
        Vector2 segmentStart,
        Vector2 segmentEnd,
        Vector2 dashDir)
    {
        int meleeDamage = hero.ActiveMeleeDamage;
        if (meleeDamage <= 0)
        {
            return;
        }

        float entityHitRadius = (hero.CollisionRadius + 0.15f) * hero.StatBoosts.MeleeRadiusMultiplier;
        float obstacleHitRadius = (hero.CollisionRadius + 0.25f) * hero.StatBoosts.MeleeRadiusMultiplier;
        int venomDamage = Math.Max(1, (int)MathF.Round(VenomConstants.Damage * hero.StatBoosts.NyxVenomPotencyMultiplier));
        float venomDelay = VenomConstants.DelaySeconds / hero.StatBoosts.NyxVenomSpeedMultiplier;

        // Hero melee dash vs enemies (Wraith & Reaper remain melee-immune).
        IReadOnlyList<SimEnemyState> enemies = Enemies.Enemies;
        for (int e = 0; e < enemies.Count; e++)
        {
            SimEnemyState enemy = enemies[e];
            if (!enemy.IsAlive || hero.MeleeHitEnemyIds.Contains(enemy.Id))
            {
                continue;
            }

            if (IsInsideDashPath(segmentStart, segmentEnd, dashDir, entityHitRadius, enemy.Position, enemy.CollisionRadius))
            {
                hero.MeleeHitEnemyIds.Add(enemy.Id);
                int dealt = Enemies.ApplyDamage(
                    enemy,
                    meleeDamage,
                    isMelee: true,
                    isPotion: false,
                    appliesVenom: hero.HeroClass == HeroClass.Nyx,
                    sourceSlot: hero.SlotIndex,
                    out bool wasKilled,
                    out int scoreReward,
                    venomDamage: venomDamage,
                    venomDelaySeconds: venomDelay);

                if (dealt > 0)
                {
                    OnEnemyDamagedInternal(enemy, hero.SlotIndex, dealt, wasKilled, scoreReward);
                }
            }
        }

        // Hero melee dash vs generators.
        IReadOnlyList<SimGeneratorState> generators = Generators.Generators;
        for (int g = 0; g < generators.Count; g++)
        {
            SimGeneratorState gen = generators[g];
            if (!gen.IsAlive || hero.MeleeHitGeneratorIds.Contains(gen.Id))
            {
                continue;
            }

            if (IsInsideDashPath(segmentStart, segmentEnd, dashDir, obstacleHitRadius, gen.Position, gen.CollisionRadius))
            {
                hero.MeleeHitGeneratorIds.Add(gen.Id);
                ApplyGeneratorHitInternal(gen, meleeDamage, hero.SlotIndex);
            }
        }

        // Hero melee dash vs breakable Cracked Walls and hidden Secret Walls.
        if (CurrentMap != null)
        {
            float reach = obstacleHitRadius + DungeonMap.TileSize * 0.5f;
            float minX = MathF.Min(segmentStart.X, segmentEnd.X) - reach;
            float maxX = MathF.Max(segmentStart.X, segmentEnd.X) + reach;
            float minZ = MathF.Min(segmentStart.Y, segmentEnd.Y) - reach;
            float maxZ = MathF.Max(segmentStart.Y, segmentEnd.Y) + reach;
            Vector2I minCell = CurrentMap.WorldToGrid(new Vector2(minX, minZ));
            Vector2I maxCell = CurrentMap.WorldToGrid(new Vector2(maxX, maxZ));
            for (int gz = minCell.Y; gz <= maxCell.Y; gz++)
            {
                for (int gx = minCell.X; gx <= maxCell.X; gx++)
                {
                    if (!CurrentMap.InBounds(gx, gz))
                    {
                        continue;
                    }

                    Vector2I cell = new(gx, gz);
                    if (hero.MeleeHitTiles.Contains(cell))
                    {
                        continue;
                    }

                    DungeonTile tile = CurrentMap.GetTile(gx, gz);
                    if (tile.IsOpen || (tile.Kind != DungeonTileKind.CrackedWall && tile.Kind != DungeonTileKind.SecretWall))
                    {
                        continue;
                    }

                    Vector2 tileWorldPos = CurrentMap.GridToWorld(gx, gz);
                    if (IsInsideDashPath(segmentStart, segmentEnd, dashDir, obstacleHitRadius, tileWorldPos, DungeonMap.TileSize * 0.5f))
                    {
                        hero.MeleeHitTiles.Add(cell);
                        ApplyDungeonTileDamage(cell, meleeDamage, hero.SlotIndex);
                    }
                }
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

            int slotBit = 1 << targetSlot;
            if ((hero.MeleeHitHeroMask & slotBit) != 0)
            {
                continue;
            }

            SimHeroState target = _heroes[targetSlot];
            if (!target.IsInPlay)
            {
                continue;
            }

            if (IsInsideDashPath(segmentStart, segmentEnd, dashDir, entityHitRadius, target.Position, target.CollisionRadius))
            {
                hero.MeleeHitHeroMask |= slotBit;
                ApplyDamageToHero(targetSlot, profile.MeleeDamage, ignoreArmor: false, sourceSlot: hero.SlotIndex);
            }
        }
    }

    private void ApplyHeroMeleeHits(SimHeroState hero, HeroProfile profile)
    {
        Vector2 swingDir = NormalizeSafe(hero.MeleeSwingDirection);
        int meleeDamage = hero.ActiveMeleeDamage;
        if (meleeDamage <= 0)
        {
            return;
        }

        // Match the visual melee slash arc's full outer reach and swept angular coverage.
        float attackRange = profile.MeleeAttackRange * hero.StatBoosts.MeleeRadiusMultiplier;
        float effectiveHalfAngle = hero.HeroClass switch
        {
            HeroClass.Grokk => MathF.Min(MathF.PI, profile.MeleeEffectiveArcHalfAngleRadians * hero.StatBoosts.GrokkCleaveArcWidthMultiplier),
            HeroClass.Mythic => MathF.Min(MathF.PI, profile.MeleeEffectiveArcHalfAngleRadians * (1.0f + 0.05f * hero.StatBoosts.GetRank(StatBoostId.MythicWingGustForce))),
            _ => profile.MeleeEffectiveArcHalfAngleRadians,
        };
        float knockbackDistance = profile.MeleeKnockbackDistance > 0.0f
            ? profile.MeleeKnockbackDistance * hero.StatBoosts.MythicWingGustForceMultiplier
            : 0.0f;
        float arcCos = MathF.Cos(effectiveHalfAngle);
        int venomDamage = Math.Max(1, (int)MathF.Round(VenomConstants.Damage * hero.StatBoosts.NyxVenomPotencyMultiplier));
        float venomDelay = VenomConstants.DelaySeconds / hero.StatBoosts.NyxVenomSpeedMultiplier;

        // Hero melee vs enemies (Bloodrage applies; Wraith & Reaper are melee-immune).
        IReadOnlyList<SimEnemyState> enemies = Enemies.Enemies;
        for (int e = 0; e < enemies.Count; e++)
        {
            SimEnemyState enemy = enemies[e];
            if (!enemy.IsAlive || hero.MeleeHitEnemyIds.Contains(enemy.Id))
            {
                continue;
            }

            if (IsInsideMeleeArc(hero.Position, swingDir, attackRange, arcCos, enemy.Position, enemy.CollisionRadius))
            {
                hero.MeleeHitEnemyIds.Add(enemy.Id);
                int dealt = Enemies.ApplyDamage(
                    enemy,
                    meleeDamage,
                    isMelee: true,
                    isPotion: false,
                    appliesVenom: hero.HeroClass == HeroClass.Nyx,
                    sourceSlot: hero.SlotIndex,
                    out bool wasKilled,
                    out int scoreReward,
                    venomDamage: venomDamage,
                    venomDelaySeconds: venomDelay);

                if (dealt > 0)
                {
                    OnEnemyDamagedInternal(enemy, hero.SlotIndex, dealt, wasKilled, scoreReward);
                }

                // Mythic's Wing Gust knocks back non-boss, non-slime enemies (even melee-immune Wraiths/Reapers get pushed slightly or skip Reaper).
                if (knockbackDistance > 0.0f
                    && enemy.IsAlive
                    && enemy.Kind is not (EnemyKind.BoneDragon or EnemyKind.CorrosiveSlime or EnemyKind.Reaper))
                {
                    Vector2 pushDir = enemy.Position - hero.Position;
                    pushDir = pushDir.LengthSquared() > MotionEpsilonSq ? pushDir.Normalized() : swingDir;
                    Vector2 targetPos = enemy.Position + pushDir * knockbackDistance;
                    if (CurrentMap != null)
                    {
                        targetPos = CurrentMap.SweepEnemyCircleCollision(
                            enemy.Position,
                            targetPos,
                            enemy.CollisionRadius);
                    }
                    else
                    {
                        targetPos = ClampToPlayableBounds(targetPos, enemy.CollisionRadius);
                    }
                    enemy.Position = targetPos;
                }
            }
        }

        // Hero melee vs generators (Bloodrage +50% applies so Grokk is the generator breaker).
        IReadOnlyList<SimGeneratorState> generators = Generators.Generators;
        for (int g = 0; g < generators.Count; g++)
        {
            SimGeneratorState gen = generators[g];
            if (!gen.IsAlive || hero.MeleeHitGeneratorIds.Contains(gen.Id))
            {
                continue;
            }

            if (IsInsideMeleeArc(hero.Position, swingDir, attackRange, arcCos, gen.Position, gen.CollisionRadius))
            {
                hero.MeleeHitGeneratorIds.Add(gen.Id);
                ApplyGeneratorHitInternal(gen, meleeDamage, hero.SlotIndex);
            }
        }

        // Hero melee vs breakable Cracked Walls and hidden Secret Walls.
        if (CurrentMap != null)
        {
            float reach = attackRange + DungeonMap.TileSize * 0.5f;
            Vector2I minCell = CurrentMap.WorldToGrid(new Vector2(hero.Position.X - reach, hero.Position.Y - reach));
            Vector2I maxCell = CurrentMap.WorldToGrid(new Vector2(hero.Position.X + reach, hero.Position.Y + reach));
            for (int gz = minCell.Y; gz <= maxCell.Y; gz++)
            {
                for (int gx = minCell.X; gx <= maxCell.X; gx++)
                {
                    if (!CurrentMap.InBounds(gx, gz))
                    {
                        continue;
                    }

                    Vector2I cell = new(gx, gz);
                    if (hero.MeleeHitTiles.Contains(cell))
                    {
                        continue;
                    }

                    DungeonTile tile = CurrentMap.GetTile(gx, gz);
                    if (tile.IsOpen || (tile.Kind != DungeonTileKind.CrackedWall && tile.Kind != DungeonTileKind.SecretWall))
                    {
                        continue;
                    }

                    Vector2 tileWorldPos = CurrentMap.GridToWorld(gx, gz);
                    if (IsInsideMeleeArc(hero.Position, swingDir, attackRange, arcCos, tileWorldPos, DungeonMap.TileSize * 0.5f))
                    {
                        hero.MeleeHitTiles.Add(cell);
                        ApplyDungeonTileDamage(cell, meleeDamage, hero.SlotIndex);
                    }
                }
            }
        }

        // Allow melee swings to clear Spore Mushrooms / Scattered Bones harmlessly, or arm Arcane Runes.
        for (int h = 0; h < _floorHazards.Count; h++)
        {
            SimFloorHazard hazard = _floorHazards[h];
            if (hazard.IsDestroyed || hazard.Kind == BiomeHazardKind.LavaPool)
            {
                continue;
            }

            if (IsInsideMeleeArc(hero.Position, swingDir, attackRange, arcCos, hazard.Position, hazard.Radius))
            {
                ApplyHeroAttackToFloorHazard(hazard, hero.SlotIndex);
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

            int slotBit = 1 << targetSlot;
            if ((hero.MeleeHitHeroMask & slotBit) != 0)
            {
                continue;
            }

            SimHeroState target = _heroes[targetSlot];
            if (!target.IsInPlay)
            {
                continue;
            }

            if (IsInsideMeleeArc(hero.Position, swingDir, attackRange, arcCos, target.Position, target.CollisionRadius))
            {
                hero.MeleeHitHeroMask |= slotBit;
                // Friendly Fire rule: Bloodrage bonus affects enemies only, never teammates.
                ApplyDamageToHero(targetSlot, profile.MeleeDamage, ignoreArmor: false, sourceSlot: hero.SlotIndex);
            }
        }
    }

    private void ResolveFloorPickups()
    {
        IReadOnlyList<SimFloorPickup> pickups = Potions.FloorPickups;

        for (int i = 0; i < pickups.Count; i++)
        {
            SimFloorPickup pickup = pickups[i];
            if (!pickup.IsActive)
            {
                continue;
            }

            // Standard walk-over collection in deterministic slot order.
            // (Malachar's Imp Fetch physically flies to lootable pickups in StepMalacharShoulderImp.)
            bool requiresInventorySpace = pickup.Kind == FloorPickupKind.SoulVial
                || pickup.Kind == FloorPickupKind.BoneKey;
            for (int h = 0; h < MaxPlayers; h++)
            {
                SimHeroState hero = _heroes[h];
                if (!hero.IsInPlay)
                {
                    continue;
                }

                if (pickup.DropperGraceTimer > 0.0f && pickup.DropperSlot == hero.SlotIndex)
                {
                    continue;
                }

                if (requiresInventorySpace && !hero.HasInventorySpace)
                {
                    continue;
                }

                // Leave healing food on the floor if this hero is already at full health so teammates can use it.
                if ((pickup.Kind == FloorPickupKind.RoastHaunch || pickup.Kind == FloorPickupKind.MeadFlask)
                    && hero.Health >= hero.MaxHealth)
                {
                    continue;
                }

                // Soul Ankh is max 1 carried per hero; leave it on the floor for a teammate if already carrying one.
                if (pickup.Kind == FloorPickupKind.SoulAnkh && hero.HasSoulAnkh)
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
        bool triggerCursedChest = false;

        switch (pickup.Kind)
        {
            case FloorPickupKind.GoldHoard:
                hero.Gold += pickup.Value;
                hero.Score += pickup.Value;
                break;

            case FloorPickupKind.SoulVial:
                hero.Potions += 1;
                if (pickup.DropperSlot < 0)
                {
                    hero.RefillResources();
                }

                appliedValue = 1;
                break;

            case FloorPickupKind.BoneKey:
                hero.Keys += 1;
                appliedValue = 1;
                break;

            case FloorPickupKind.RoastHaunch:
            case FloorPickupKind.MeadFlask:
                int baseHeal = pickup.Value > 0 ? pickup.Value : PotionConstants.BaseFoodHeal;
                appliedValue = ApplyFoodHeal(hero, baseHeal);
                break;

            case FloorPickupKind.TaintedMead:
                int taintedDamage = pickup.Value > 0 ? pickup.Value : PotionConstants.TaintedMeadDamage;
                appliedValue = ApplyDamageToHero(hero.SlotIndex, taintedDamage, ignoreArmor: true, sourceSlot: -1);
                break;

            case FloorPickupKind.BlackVial:
                int vialDamage = pickup.Value > 0 ? pickup.Value : PotionConstants.BlackVialDamage;
                appliedValue = ApplyDamageToHero(hero.SlotIndex, vialDamage, ignoreArmor: true, sourceSlot: -1);
                break;

            case FloorPickupKind.CursedChest:
                int chestReward = pickup.Value > 0 ? pickup.Value : PotionConstants.CursedChestDefaultScore;
                hero.Gold += chestReward;
                hero.Score += chestReward;
                appliedValue = chestReward;
                triggerCursedChest = true;
                break;

            case FloorPickupKind.UpgradeIronbarkDraught:
                hero.IronbarkStacks++;
                appliedValue = hero.IronbarkStacks;
                break;

            case FloorPickupKind.UpgradeArcaneDraught:
                hero.ArcaneStacks++;
                appliedValue = hero.ArcaneStacks;
                break;

            case FloorPickupKind.UpgradeOgresDraught:
                hero.OgresStacks++;
                appliedValue = hero.OgresStacks;
                break;

            case FloorPickupKind.UpgradeQuicksilverDraught:
                hero.QuicksilverStacks++;
                appliedValue = hero.QuicksilverStacks;
                break;

            case FloorPickupKind.UpgradeBerserkersDraught:
                hero.BerserkersStacks++;
                appliedValue = hero.BerserkersStacks;
                break;

            case FloorPickupKind.UpgradeMulesSatchel:
                hero.MulesSatchelStacks++;
                hero.BonusCarryCapacity = hero.MulesSatchelStacks * 5;
                appliedValue = hero.CarryCapacity;
                break;

            case FloorPickupKind.AmuletShadowCloak:
                hero.ShadowCloakTimer = SimHeroState.DefaultAmuletDuration;
                Enemies.OnHeroShadowstepActivated(hero.SlotIndex, this);
                appliedValue = (int)MathF.Round(SimHeroState.DefaultAmuletDuration * 1000.0f);
                break;

            case FloorPickupKind.AmuletAegisWard:
                hero.AegisWardTimer = SimHeroState.DefaultAmuletDuration;
                appliedValue = (int)MathF.Round(SimHeroState.DefaultAmuletDuration * 1000.0f);
                break;

            case FloorPickupKind.AmuletStenchCharm:
                hero.StenchCharmTimer = SimHeroState.DefaultAmuletDuration;
                appliedValue = (int)MathF.Round(SimHeroState.DefaultAmuletDuration * 1000.0f);
                break;

            case FloorPickupKind.AmuletMirrorRune:
                hero.MirrorRuneTimer = SimHeroState.DefaultAmuletDuration;
                appliedValue = (int)MathF.Round(SimHeroState.DefaultAmuletDuration * 1000.0f);
                break;

            case FloorPickupKind.AmuletBlinkStone:
                hero.BlinkStoneTimer = SimHeroState.DefaultAmuletDuration;
                appliedValue = (int)MathF.Round(SimHeroState.DefaultAmuletDuration * 1000.0f);
                break;

            case FloorPickupKind.AmuletInfernoSigil:
                hero.InfernoSigilTimer = SimHeroState.DefaultAmuletDuration;
                appliedValue = (int)MathF.Round(SimHeroState.DefaultAmuletDuration * 1000.0f);
                break;

            case FloorPickupKind.SoulAnkh:
                hero.HasSoulAnkh = true;
                appliedValue = 1;
                break;
        }

        Vector2 pickupPos = pickup.Position;
        Potions.DeactivateFloorPickup(pickup);
        _events.Add(new SimEvent(
            SimEventKind.PickupCollected,
            SourceSlot: (int)pickup.Kind,
            TargetSlot: hero.SlotIndex,
            Position: pickupPos,
            Direction: Vector2.Zero,
            Value: appliedValue,
            HeroClass: hero.HeroClass));

        if (triggerCursedChest)
        {
            TriggerCursedChestOutcome(hero, pickupPos);
        }
    }

    private void TriggerCursedChestOutcome(SimHeroState hero, Vector2 chestPos)
    {
        bool spawnAmbush = Rng.NextInt(0, 2) == 0;
        if (spawnAmbush)
        {
            int enemyCount = Rng.NextInt(2, 4);
            EnemyKind ambushKind = Rng.NextInt(0, 2) == 0 ? EnemyKind.Ghoul : EnemyKind.Wraith;
            float enemyRadius = EnemyData.GetProfile(ambushKind).CollisionRadius;
            float minHeroDist = hero.CollisionRadius + enemyRadius + 0.5f;
            Vector2 arenaCenter = PlayableBounds.GetCenter();
            float baseAngle = Rng.NextFloat(0.0f, Mathf.Tau);
            const float spawnRadius = 1.65f;

            for (int i = 0; i < enemyCount; i++)
            {
                float angle = baseAngle + (Mathf.Tau * i) / enemyCount;
                Vector2 offset = new(MathF.Cos(angle) * spawnRadius, MathF.Sin(angle) * spawnRadius);
                Vector2 spawnPos = ClampToPlayableBounds(chestPos + offset, enemyRadius);
                if (spawnPos.DistanceTo(hero.Position) < minHeroDist)
                {
                    Vector2 towardCenter = arenaCenter - hero.Position;
                    Vector2 safeDir = towardCenter.LengthSquared() > MotionEpsilonSq
                        ? towardCenter.Normalized()
                        : new Vector2(MathF.Cos(angle), MathF.Sin(angle));
                    float spreadAngle = (i - (enemyCount - 1) * 0.5f) * 0.45f;
                    float cosA = MathF.Cos(spreadAngle);
                    float sinA = MathF.Sin(spreadAngle);
                    Vector2 rotatedDir = new(
                        safeDir.X * cosA - safeDir.Y * sinA,
                        safeDir.X * sinA + safeDir.Y * cosA);
                    spawnPos = ClampToPlayableBounds(hero.Position + rotatedDir * (minHeroDist + 0.25f), enemyRadius);
                }

                if (CurrentMap != null && !CurrentMap.IsWalkableWorldPosition(spawnPos, enemyRadius))
                {
                    spawnPos = CurrentMap.FindNearestWalkablePosition(spawnPos, enemyRadius);
                }

                SpawnEnemy(ambushKind, tier: 1, spawnPos);
            }

            _events.Add(new SimEvent(
                SimEventKind.CursedChestTriggered,
                SourceSlot: hero.SlotIndex,
                TargetSlot: hero.SlotIndex,
                Position: chestPos,
                Direction: Vector2.Zero,
                Value: enemyCount,
                HeroClass: hero.HeroClass,
                EnemyKind: ambushKind));
        }
        else
        {
            ApplyDamageToHero(hero.SlotIndex, PotionConstants.CursedChestTrapDamage, ignoreArmor: false, sourceSlot: -1);
            _events.Add(new SimEvent(
                SimEventKind.CursedChestTriggered,
                SourceSlot: hero.SlotIndex,
                TargetSlot: hero.SlotIndex,
                Position: chestPos,
                Direction: Vector2.Zero,
                Value: 0,
                HeroClass: hero.HeroClass));
        }
    }

    private void ResolveProjectileFloorPickupCollisions()
    {
        IReadOnlyList<SimProjectile> projectiles = Projectiles.Projectiles;
        IReadOnlyList<SimFloorPickup> pickups = Potions.FloorPickups;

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

            for (int i = 0; i < pickups.Count; i++)
            {
                SimFloorPickup pickup = pickups[i];
                if (!pickup.IsActive || !PotionSystem.IsShootablePickup(pickup.Kind))
                {
                    continue;
                }

                float hitRadius = proj.Radius + pickup.Radius;
                if (proj.Position.DistanceSquaredTo(pickup.Position) <= hitRadius * hitRadius)
                {
                    Vector2 pickupPos = pickup.Position;
                    FloorPickupKind hitKind = pickup.Kind;
                    Potions.DeactivateFloorPickup(pickup);
                    Projectiles.Deactivate(proj, ProjectileImpactReason.TargetHit, targetSlot: -1);
                    ApplyProjectileSplashDamage(proj, proj.Position);

                    HeroClass shooterClass = proj.OwnerSlot >= 0 && proj.OwnerSlot < MaxPlayers
                        ? _heroes[proj.OwnerSlot].HeroClass
                        : (proj.OwnerKind == ProjectileOwnerKind.ImpTurret ? HeroClass.Malachar : HeroClass.Grokk);

                    if (hitKind == FloorPickupKind.SoulVial || hitKind == FloorPickupKind.BlackVial)
                    {
                        TriggerClassPotionInternal(shooterClass, proj.OwnerSlot, pickupPos, isShotVial: true);
                    }
                    else
                    {
                        _events.Add(new SimEvent(
                            SimEventKind.PickupDestroyed,
                            SourceSlot: proj.OwnerSlot,
                            TargetSlot: (int)hitKind,
                            Position: pickupPos,
                            Direction: Vector2.Zero,
                            Value: 0,
                            HeroClass: shooterClass));
                    }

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
            if (enemy.Kind == EnemyKind.BoneDragon && IsCoopMode && scoreReward > 0)
            {
                int killerBonus = scoreReward / 2;
                AwardScoreToSlot(sourceSlot, killerBonus);

                int livingCount = 0;
                for (int i = 0; i < MaxPlayers; i++)
                {
                    if (_heroes[i].IsActive && _heroes[i].IsAlive)
                    {
                        livingCount++;
                    }
                }

                int sharedPool = scoreReward - killerBonus;
                if (livingCount > 0 && sharedPool > 0)
                {
                    int perHeroShare = Math.Max(1, sharedPool / livingCount);
                    for (int i = 0; i < MaxPlayers; i++)
                    {
                        if (_heroes[i].IsActive && _heroes[i].IsAlive)
                        {
                            AwardScoreToSlot(i, perHeroShare);
                        }
                    }
                }
            }
            else
            {
                AwardScoreToSlot(sourceSlot, scoreReward);
            }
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

            if (enemy.Kind == EnemyKind.BoneDragon
                && CurrentMap != null
                && CurrentMap.IsBossFloor
                && CurrentMap.IsExitLocked)
            {
                bool anyLivingBoss = false;
                IReadOnlyList<SimEnemyState> activeEnemies = Enemies.Enemies;
                for (int i = 0; i < activeEnemies.Count; i++)
                {
                    SimEnemyState candidate = activeEnemies[i];
                    if (candidate.Id != enemy.Id && candidate.IsAlive && candidate.Kind == EnemyKind.BoneDragon)
                    {
                        anyLivingBoss = true;
                        break;
                    }
                }

                if (!anyLivingBoss)
                {
                    CurrentMap.UnlockExit();
                    DungeonMutationVersion++;
                    _events.Add(new SimEvent(
                        SimEventKind.BossDefeated,
                        SourceSlot: sourceSlot,
                        TargetSlot: -1,
                        Position: enemy.Position,
                        Direction: Vector2.Zero,
                        Value: CurrentFloor,
                        EnemyKind: EnemyKind.BoneDragon));
                }
            }
        }
    }

    internal void EmitStoneFormBounceInternal(int heroSlot, Vector2 bouncePos)
    {
        if (heroSlot < 0 || heroSlot >= MaxPlayers)
        {
            return;
        }

        SimHeroState hero = _heroes[heroSlot];
        if (!hero.IsInPlay)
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
        GeneratorHitOutcome outcome = Generators.ApplyDamage(generator, damage, out int scoreReward, Math.Max(1, ActivePlayerCount));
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
                float blastRadius = PotionSystem.ComputeBlastRadius(blast.IsShotVial);

                for (int e = 0; e < enemies.Count; e++)
                {
                    SimEnemyState enemy = enemies[e];
                    if (!enemy.IsAlive)
                    {
                        continue;
                    }

                    float enemyReach = blastRadius + enemy.CollisionRadius;
                    if (blast.Origin.DistanceSquaredTo(enemy.Position) > enemyReach * enemyReach)
                    {
                        continue;
                    }

                    // Potions kill all active on-screen Reapers immediately (for 1000 * Tier score)
                    // and deal MagicDamage to all other active on-screen enemies (including invisible Shades).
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

                // Potion magic blasts also damage on-screen generators (single-tier knockdown per blast).
                for (int g = 0; g < generators.Count; g++)
                {
                    SimGeneratorState gen = generators[g];
                    if (!gen.IsAlive)
                    {
                        continue;
                    }

                    float genReach = blastRadius + gen.CollisionRadius;
                    if (blast.Origin.DistanceSquaredTo(gen.Position) > genReach * genReach)
                    {
                        continue;
                    }

                    ApplyGeneratorHitInternal(gen, blast.MagicDamage, blast.CasterSlot);
                }

                // Potion blasts also damage Cracked Walls and reveal Secret Walls within blast radius.
                if (CurrentMap != null)
                {
                    float wallBlastRadius = blast.IsShotVial ? 6.5f : 9.5f;
                    float checkRadius = wallBlastRadius + DungeonMap.TileSize * 0.5f;
                    float checkRadiusSq = checkRadius * checkRadius;
                    Vector2I minCell = CurrentMap.WorldToGrid(new Vector2(blast.Origin.X - checkRadius, blast.Origin.Y - checkRadius));
                    Vector2I maxCell = CurrentMap.WorldToGrid(new Vector2(blast.Origin.X + checkRadius, blast.Origin.Y + checkRadius));

                    for (int gz = minCell.Y; gz <= maxCell.Y; gz++)
                    {
                        for (int gx = minCell.X; gx <= maxCell.X; gx++)
                        {
                            if (!CurrentMap.InBounds(gx, gz))
                            {
                                continue;
                            }

                            DungeonTile tile = CurrentMap.GetTile(gx, gz);
                            if (tile.IsOpen || (tile.Kind != DungeonTileKind.CrackedWall && tile.Kind != DungeonTileKind.SecretWall))
                            {
                                continue;
                            }

                            Vector2 tilePos = CurrentMap.GridToWorld(gx, gz);
                            if (blast.Origin.DistanceSquaredTo(tilePos) <= checkRadiusSq)
                            {
                                ApplyDungeonTileDamage(new Vector2I(gx, gz), blast.MagicDamage, blast.CasterSlot);
                            }
                        }
                    }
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

    private Vector2 EnsureWalkableHeroPosition(Vector2 pos, float radius)
    {
        Vector2 clamped = ClampToPlayableBounds(pos, radius);
        if (CurrentMap != null && !CurrentMap.IsWalkableWorldPosition(clamped, radius, ignoresInteriorWalls: false))
        {
            return CurrentMap.FindNearestWalkablePosition(clamped, radius);
        }

        return clamped;
    }

    private bool TryResolveFloorTransitions()
    {
        if (CurrentMap == null)
        {
            return false;
        }

        float triggerRadiusSq = FloorTriggerRadius * FloorTriggerRadius;

        for (int slot = 0; slot < MaxPlayers; slot++)
        {
            SimHeroState hero = _heroes[slot];
            if (!hero.IsInPlay)
            {
                continue;
            }

            // 1. ExitStairs — Original Gauntlet rule: entering the exit removes this player from play
            //    until every remaining living player reaches the exit, then the whole group advances.
            if (!CurrentMap.IsExitLocked
                && hero.Position.DistanceSquaredTo(CurrentMap.ExitPosition) <= triggerRadiusSq)
            {
                MarkHeroReachedExit(hero, CurrentMap.ExitPosition);
                if (InPlayHeroCount == 0)
                {
                    CompleteFloorExit(slot, CurrentMap.ExitPosition);
                    return true;
                }

                continue;
            }

            // 2. ExitWarp — same Gauntlet per-player exit rule, remembering the warp destination.
            if (!IsInTreasureRoom
                && CurrentMap.ExitWarpPosition.HasValue
                && hero.Position.DistanceSquaredTo(CurrentMap.ExitWarpPosition.Value) <= triggerRadiusSq
                && DungeonGenerator.CanWarpSafelyToFloor(CurrentFloor, CurrentMap.ExitWarpTargetFloor))
            {
                Vector2 warpPos = CurrentMap.ExitWarpPosition.Value;
                _pendingExitWarpTargetFloor = CurrentMap.ExitWarpTargetFloor;
                MarkHeroReachedExit(hero, warpPos);
                if (InPlayHeroCount == 0)
                {
                    CompleteFloorExit(slot, warpPos);
                    return true;
                }

                continue;
            }

            // 3. TreasurePortal — pulls the whole party into the bonus Treasure Room immediately.
            if (!IsInTreasureRoom
                && CurrentMap.TreasurePortalPosition.HasValue
                && hero.Position.DistanceSquaredTo(CurrentMap.TreasurePortalPosition.Value) <= triggerRadiusSq)
            {
                Vector2 portalPos = CurrentMap.TreasurePortalPosition.Value;
                int sourceFloor = CurrentFloor;
                HeroClass heroClass = hero.HeroClass;
                IsInTreasureRoom = true;
                TreasureRoomTimer = TreasureRoomDuration;
                TreasureReturnFloor = sourceFloor + 1;
                _events.Add(new SimEvent(
                    SimEventKind.TreasureRoomEntered,
                    SourceSlot: slot,
                    TargetSlot: -1,
                    Position: portalPos,
                    Direction: Vector2.Zero,
                    Value: sourceFloor,
                    HeroClass: heroClass));
                LoadDungeonMap(DungeonGenerator.GenerateTreasureRoom(RunSeed, sourceFloor, Math.Max(1, ActivePlayerCount)), preserveHeroState: true);
                return true;
            }
        }

        return false;
    }

    private static int ApplyFoodHeal(SimHeroState hero, int baseHeal = PotionConstants.BaseFoodHeal)
    {
        float trollFoodMult = PotionConstants.TrollHideFoodHealMultiplier + hero.StatBoosts.GrokkFoodHealMultiplierBonus;
        int heal = hero.HeroClass == HeroClass.Grokk
            ? (int)MathF.Round(baseHeal * trollFoodMult)
            : baseHeal;
        int previousHealth = hero.Health;
        hero.Health = Math.Min(hero.MaxHealth, hero.Health + heal);
        if (hero.HeroClass == HeroClass.Grokk && hero.Health > previousHealth)
        {
            hero.RegenShimmerTimer = PotionConstants.RegenShimmerDuration;
        }

        return heal;
    }

    private void MarkHeroReachedExit(SimHeroState hero, Vector2 exitPos)
    {
        hero.HasReachedExit = true;
        hero.IsMoving = false;
        hero.MoveDirection = Vector2.Zero;
        hero.MeleeSwingTimer = 0.0f;
        hero.ClearMeleeSwingHits();
        hero.AttackPoseTimer = 0.0f;
        hero.StandStillTimer = 0.0f;
        hero.IsStoneForm = false;
        hero.LastButtons = InputButtons.None;
        ResetShoulderImpToPerch(hero);
        ApplyFoodHeal(hero);

        if (HexedHeroSlot == hero.SlotIndex)
        {
            HexedHeroSlot = -1;
        }

        _events.Add(new SimEvent(
            SimEventKind.HeroReachedExit,
            SourceSlot: hero.SlotIndex,
            TargetSlot: LivingHeroCount,
            Position: exitPos,
            Direction: Vector2.Zero,
            Value: ExitedHeroCount,
            HeroClass: hero.HeroClass));

        UpdateNpcPartyLeader();
    }

    private void TryCompletePendingFloorExit(int triggerSlot)
    {
        if (CurrentMap == null || IsRunOver || IsCampaignVictoryPromptActive || IsRunVictoryComplete)
        {
            return;
        }

        if (InPlayHeroCount == 0 && ExitedHeroCount > 0)
        {
            Vector2 exitPos = _pendingExitWarpTargetFloor > 0 && CurrentMap.ExitWarpPosition.HasValue
                ? CurrentMap.ExitWarpPosition.Value
                : CurrentMap.ExitPosition;
            CompleteFloorExit(triggerSlot, exitPos);
        }
    }

    private void CompleteFloorExit(int finalSlot, Vector2 exitPos)
    {
        if (CurrentMap == null)
        {
            return;
        }

        HeroClass heroClass = finalSlot >= 0 && finalSlot < MaxPlayers
            ? _heroes[finalSlot].HeroClass
            : HeroClass.Grokk;

        if (IsInTreasureRoom)
        {
            EndTreasureRoomAndAdvance(finalSlot);
            return;
        }

        if (_pendingExitWarpTargetFloor > 0
            && DungeonGenerator.CanWarpSafelyToFloor(CurrentFloor, _pendingExitWarpTargetFloor))
        {
            int previousFloor = CurrentFloor;
            int targetFloor = _pendingExitWarpTargetFloor;
            _pendingExitWarpTargetFloor = 0;
            _events.Add(new SimEvent(
                SimEventKind.ExitWarpTriggered,
                SourceSlot: finalSlot,
                TargetSlot: -1,
                Position: exitPos,
                Direction: Vector2.Zero,
                Value: targetFloor,
                HeroClass: heroClass));
            LoadFloor(targetFloor, preserveHeroState: true);
            StatBoostMilestoneTier crossedWarp = StatBoostCatalog.GetCrossedFloorMilestones(previousFloor, targetFloor);
            if (crossedWarp != StatBoostMilestoneTier.None)
            {
                PendingMilestoneShopTiers = crossedWarp;
                PendingMilestoneFloor = targetFloor;
            }
            _events.Add(new SimEvent(
                SimEventKind.FloorTransitioned,
                SourceSlot: finalSlot,
                TargetSlot: -1,
                Position: exitPos,
                Direction: Vector2.Zero,
                Value: targetFloor,
                HeroClass: heroClass));
            return;
        }

        if (CurrentFloor == CampaignFinalFloor && !IsEndlessLoop)
        {
            IsCampaignVictoryPromptActive = true;
            IsCampaignCompleted = true;
            _events.Add(new SimEvent(
                SimEventKind.CampaignVictory,
                SourceSlot: finalSlot,
                TargetSlot: -1,
                Position: CurrentMap.ExitPosition,
                Direction: Vector2.Zero,
                Value: CurrentFloor,
                HeroClass: heroClass));
            return;
        }

        int prevFloor = CurrentFloor;
        int nextFloor = CurrentFloor + 1;
        LoadFloor(nextFloor, preserveHeroState: true);
        StatBoostMilestoneTier crossedNext = StatBoostCatalog.GetCrossedFloorMilestones(prevFloor, nextFloor);
        if (crossedNext != StatBoostMilestoneTier.None)
        {
            PendingMilestoneShopTiers = crossedNext;
            PendingMilestoneFloor = nextFloor;
        }
        _events.Add(new SimEvent(
            SimEventKind.FloorTransitioned,
            SourceSlot: finalSlot,
            TargetSlot: -1,
            Position: exitPos,
            Direction: Vector2.Zero,
            Value: nextFloor,
            HeroClass: heroClass));
    }

    private void EndTreasureRoomAndAdvance(int triggerSlot)
    {
        Vector2 exitPos = CurrentMap?.ExitPosition ?? Vector2.Zero;
        int returnFloor = Math.Max(1, TreasureReturnFloor);
        HeroClass heroClass = triggerSlot >= 0 && triggerSlot < MaxPlayers
            ? _heroes[triggerSlot].HeroClass
            : HeroClass.Grokk;

        IsInTreasureRoom = false;
        TreasureRoomTimer = 0.0f;

        _events.Add(new SimEvent(
            SimEventKind.TreasureRoomEnded,
            SourceSlot: triggerSlot,
            TargetSlot: -1,
            Position: exitPos,
            Direction: Vector2.Zero,
            Value: returnFloor,
            HeroClass: heroClass));

        LoadFloor(returnFloor, preserveHeroState: true);
        StatBoostMilestoneTier crossedTreasure = StatBoostCatalog.GetCrossedFloorMilestones(Math.Max(1, returnFloor - 1), returnFloor);
        if (crossedTreasure != StatBoostMilestoneTier.None)
        {
            PendingMilestoneShopTiers = crossedTreasure;
            PendingMilestoneFloor = returnFloor;
        }

        _events.Add(new SimEvent(
            SimEventKind.FloorTransitioned,
            SourceSlot: triggerSlot,
            TargetSlot: -1,
            Position: exitPos,
            Direction: Vector2.Zero,
            Value: returnFloor,
            HeroClass: heroClass));
    }

    private bool TryTriggerHeroTeleporter(SimHeroState hero)
    {
        if (CurrentMap == null || hero.IsNpc)
        {
            hero.IsOnTeleporterPad = false;
            return false;
        }

        Vector2I heroTile = CurrentMap.WorldToGrid(hero.Position);
        DungeonTile tile = CurrentMap.GetTile(heroTile.X, heroTile.Y);
        bool withinPadArea = tile.Kind == DungeonTileKind.Teleporter
            && hero.Position.DistanceSquaredTo(CurrentMap.GridToWorld(heroTile.X, heroTile.Y)) <= 0.85f * 0.85f;

        if (!withinPadArea)
        {
            hero.IsOnTeleporterPad = false;
            return false;
        }

        // Prevent ping-ponging while standing on an arrival pad: require stepping off first.
        if (hero.IsOnTeleporterPad)
        {
            hero.TeleporterCooldown = MathF.Max(hero.TeleporterCooldown, 0.25f);
            return false;
        }

        if (TeleporterCooldown > 0.0f || hero.TeleporterCooldown > 0.0f)
        {
            return false;
        }

        Vector2 padCenter = CurrentMap.GridToWorld(heroTile.X, heroTile.Y);
        if (hero.Position.DistanceSquaredTo(padCenter) > 0.75f * 0.75f)
        {
            return false;
        }

        if (!CurrentMap.TryGetTeleporterDestination(heroTile, out Vector2 destPos, out _, out int pairId))
        {
            return false;
        }

        Vector2 travelDir = NormalizeSafe(destPos - hero.Position);
        hero.Position = destPos;
        hero.PrevPosition = destPos;
        ResetShoulderImpToPerch(hero);
        hero.MeleeDashRemainingDistance = 0.0f;
        TeleporterCooldown = TeleporterCooldownSeconds;
        hero.TeleporterCooldown = TeleporterCooldownSeconds;
        hero.IsOnTeleporterPad = true;

        _events.Add(new SimEvent(
            SimEventKind.HeroTeleported,
            SourceSlot: hero.SlotIndex,
            TargetSlot: -1,
            Position: destPos,
            Direction: travelDir,
            Value: pairId,
            HeroClass: hero.HeroClass));

        // Shared-screen co-op rule: pull every living teammate who is not already right next to
        // destPos with unobstructed line-of-sight so the party can never be split across walls.
        const float alreadyAtDestDistSq = 2.5f * 2.5f;
        int pullIndex = 0;
        for (int otherSlot = 0; otherSlot < MaxPlayers; otherSlot++)
        {
            if (otherSlot == hero.SlotIndex)
            {
                continue;
            }

            SimHeroState other = _heroes[otherSlot];
            if (!other.IsInPlay)
            {
                continue;
            }

            other.TeleporterCooldown = TeleporterCooldownSeconds;

            bool alreadyWithArriver = other.Position.DistanceSquaredTo(destPos) <= alreadyAtDestDistSq
                && CurrentMap.HasProjectileLineOfSight(other.Position, destPos, radius: 0.20f);
            if (!alreadyWithArriver)
            {
                Vector2 pulledPos = FindSafeTeleporterArrivalPosition(destPos, other.CollisionRadius, pullIndex);
                pullIndex++;
                Vector2 otherDir = NormalizeSafe(pulledPos - other.Position);
                other.Position = pulledPos;
                other.PrevPosition = pulledPos;
                ResetShoulderImpToPerch(other);
                other.MeleeDashRemainingDistance = 0.0f;
                Vector2I pulledTile = CurrentMap.WorldToGrid(pulledPos);
                other.IsOnTeleporterPad = CurrentMap.GetTile(pulledTile.X, pulledTile.Y).Kind == DungeonTileKind.Teleporter;

                _events.Add(new SimEvent(
                    SimEventKind.HeroTeleported,
                    SourceSlot: otherSlot,
                    TargetSlot: -1,
                    Position: pulledPos,
                    Direction: otherDir,
                    Value: pairId,
                    HeroClass: other.HeroClass));
            }
        }

        return true;
    }

    private Vector2 FindSafeTeleporterArrivalPosition(Vector2 destPos, float collisionRadius, int pullIndex)
    {
        if (CurrentMap == null)
        {
            return ClampToPlayableBounds(destPos, collisionRadius);
        }

        const int candidateDirections = 8;
        float losRadius = MathF.Min(collisionRadius * 0.5f, 0.25f);
        ReadOnlySpan<float> candidateRadii = [1.10f, 0.65f];

        for (int rIdx = 0; rIdx < candidateRadii.Length; rIdx++)
        {
            float dist = candidateRadii[rIdx];
            for (int step = 0; step < candidateDirections; step++)
            {
                int dirIdx = (pullIndex * 2 + step) % candidateDirections;
                float angle = (Mathf.Tau * dirIdx) / candidateDirections;
                Vector2 candidate = destPos + new Vector2(MathF.Cos(angle) * dist, MathF.Sin(angle) * dist);
                if (!PlayableBounds.HasPoint(candidate))
                {
                    continue;
                }

                if (!CurrentMap.IsWalkableWorldPosition(candidate, collisionRadius, ignoresInteriorWalls: false))
                {
                    continue;
                }

                if (!CurrentMap.HasProjectileLineOfSight(destPos, candidate, losRadius))
                {
                    continue;
                }

                Vector2 afterGen = ResolveHeroGeneratorPushout(candidate, collisionRadius);
                if (afterGen.DistanceSquaredTo(candidate) > 0.0001f)
                {
                    continue;
                }

                return candidate;
            }
        }

        // Tight niche fallback: landing directly on the teleporter pad guarantees the teammate
        // stays in the exact same room on the same side of every wall.
        return destPos;
    }

    private void ApplyDungeonTileDamage(Vector2I tileCoord, int damage, int sourceSlot)
    {
        if (CurrentMap == null || !CurrentMap.InBounds(tileCoord.X, tileCoord.Y))
        {
            return;
        }

        DungeonTile tile = CurrentMap.GetTile(tileCoord.X, tileCoord.Y);
        if (tile.IsOpen)
        {
            return;
        }

        Vector2 tileWorldPos = CurrentMap.GridToWorld(tileCoord.X, tileCoord.Y);
        HeroClass heroClass = sourceSlot >= 0 && sourceSlot < MaxPlayers
            ? _heroes[sourceSlot].HeroClass
            : HeroClass.Grokk;

        if (tile.Kind == DungeonTileKind.CrackedWall)
        {
            if (CurrentMap.DamageCrackedWall(tileCoord.X, tileCoord.Y, Math.Max(1, damage), out bool broken))
            {
                if (broken)
                {
                    DungeonMutationVersion++;
                    _events.Add(new SimEvent(
                        SimEventKind.WallBroken,
                        SourceSlot: sourceSlot,
                        TargetSlot: -1,
                        Position: tileWorldPos,
                        Direction: Vector2.Zero,
                        Value: 0,
                        HeroClass: heroClass));
                }
                else
                {
                    int remainingHp = CurrentMap.GetTile(tileCoord.X, tileCoord.Y).HitPoints;
                    _events.Add(new SimEvent(
                        SimEventKind.WallCracked,
                        SourceSlot: sourceSlot,
                        TargetSlot: -1,
                        Position: tileWorldPos,
                        Direction: Vector2.Zero,
                        Value: remainingHp,
                        HeroClass: heroClass));
                }
            }
        }
        else if (tile.Kind == DungeonTileKind.SecretWall)
        {
            if (CurrentMap.RevealSecretWall(tileCoord.X, tileCoord.Y))
            {
                DungeonMutationVersion++;
                _events.Add(new SimEvent(
                    SimEventKind.SecretWallRevealed,
                    SourceSlot: sourceSlot,
                    TargetSlot: -1,
                    Position: tileWorldPos,
                    Direction: Vector2.Zero,
                    Value: 0,
                    HeroClass: heroClass));
            }
        }
    }

    private void ResolveProjectileDungeonTileHits()
    {
        if (CurrentMap == null)
        {
            return;
        }

        IReadOnlyList<ProjectileTileHit> tileHits = Projectiles.TickTileHits;
        for (int i = 0; i < tileHits.Count; i++)
        {
            ProjectileTileHit hit = tileHits[i];
            ApplyDungeonTileDamage(hit.Tile, hit.Damage, hit.OwnerSlot);
        }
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
                if (!hero.IsInPlay)
                {
                    continue;
                }

                float hitDist = splashRadius + hero.CollisionRadius;
                if (pe.Position.DistanceSquaredTo(hero.Position) <= hitDist * hitDist
                    && (CurrentMap == null || CurrentMap.HasProjectileLineOfSight(pe.Position, hero.Position, 0.05f)))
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

    private void ResolveSplashProjectileWallImpacts()
    {
        IReadOnlyList<ProjectileEvent> projEvents = Projectiles.Events;
        IReadOnlyList<SimProjectile> projectiles = Projectiles.Projectiles;

        for (int i = 0; i < projEvents.Count; i++)
        {
            ProjectileEvent pe = projEvents[i];
            if (pe.EventKind != ProjectileEventKind.Impacted || pe.ImpactReason != ProjectileImpactReason.Wall)
            {
                continue;
            }

            if (pe.OwnerKind != ProjectileOwnerKind.Hero && pe.OwnerKind != ProjectileOwnerKind.ImpTurret)
            {
                continue;
            }

            for (int p = 0; p < projectiles.Count; p++)
            {
                SimProjectile proj = projectiles[p];
                if (proj.Id == pe.ProjectileId)
                {
                    ApplyProjectileSplashDamage(proj, pe.Position);
                    break;
                }
            }
        }
    }

    private void ApplyProjectileSplashDamage(SimProjectile proj, Vector2 impactPos, uint excludeEnemyId = 0)
    {
        if (proj.SplashRadius <= 0.0f || proj.SplashDamageFraction <= 0.0f || proj.Damage <= 0)
        {
            return;
        }

        int splashDamage = Math.Max(1, (int)MathF.Round(proj.Damage * proj.SplashDamageFraction, MidpointRounding.AwayFromZero));
        float splashRadius = proj.SplashRadius;
        IReadOnlyList<SimEnemyState> enemies = Enemies.Enemies;

        for (int e = 0; e < enemies.Count; e++)
        {
            SimEnemyState enemy = enemies[e];
            if (!enemy.IsAlive || enemy.Id == excludeEnemyId)
            {
                continue;
            }

            if (enemy.IsInvisible)
            {
                continue;
            }

            if (enemy.Kind == EnemyKind.Reaper || EnemyData.GetProfile(enemy.Kind).IsUnkillable)
            {
                continue;
            }

            float hitDist = splashRadius + enemy.CollisionRadius;
            if (impactPos.DistanceSquaredTo(enemy.Position) > hitDist * hitDist)
            {
                continue;
            }

            if (CurrentMap != null && !CurrentMap.HasProjectileLineOfSight(impactPos, enemy.Position, 0.05f))
            {
                continue;
            }

            int dealt = Enemies.ApplyDamage(
                enemy,
                splashDamage,
                isMelee: false,
                isPotion: false,
                appliesVenom: false,
                sourceSlot: proj.OwnerSlot,
                out bool wasKilled,
                out int scoreReward);

            if (dealt > 0)
            {
                OnEnemyDamagedInternal(enemy, proj.OwnerSlot, dealt, wasKilled, scoreReward);
            }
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

                // Inferno Sigil piercing shots damage each enemy at most once.
                if (proj.PiercesEnemies && proj.HasHitEnemy(enemy.Id))
                {
                    continue;
                }

                float hitRadius = proj.Radius + enemy.CollisionRadius;
                if (proj.Position.DistanceSquaredTo(enemy.Position) <= hitRadius * hitRadius)
                {
                    int projVenomDamage = VenomConstants.Damage;
                    float projVenomDelay = VenomConstants.DelaySeconds;
                    if (proj.AppliesVenom && proj.OwnerSlot >= 0 && proj.OwnerSlot < MaxPlayers)
                    {
                        StatBoostLoadout ownerBoosts = _heroes[proj.OwnerSlot].StatBoosts;
                        projVenomDamage = Math.Max(1, (int)MathF.Round(VenomConstants.Damage * ownerBoosts.NyxVenomPotencyMultiplier));
                        projVenomDelay = VenomConstants.DelaySeconds / ownerBoosts.NyxVenomSpeedMultiplier;
                    }

                    int dealt = Enemies.ApplyDamage(
                        enemy,
                        proj.Damage,
                        isMelee: false,
                        isPotion: false,
                        appliesVenom: proj.AppliesVenom,
                        sourceSlot: proj.OwnerSlot,
                        out bool wasKilled,
                        out int scoreReward,
                        venomDamage: projVenomDamage,
                        venomDelaySeconds: projVenomDelay);

                    if (dealt > 0)
                    {
                        OnEnemyDamagedInternal(enemy, proj.OwnerSlot, dealt, wasKilled, scoreReward);
                    }

                    ApplyProjectileSplashDamage(proj, proj.Position, excludeEnemyId: enemy.Id);

                    if (proj.PiercesEnemies)
                    {
                        proj.TryRegisterEnemyHit(enemy.Id);
                    }
                    else
                    {
                        Projectiles.Deactivate(proj, ProjectileImpactReason.TargetHit, targetSlot: (int)enemy.Id);
                        hitSomething = true;
                        break;
                    }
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
                    ApplyProjectileSplashDamage(proj, proj.Position);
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

            bool isStarlightTransfer = proj.OwnerKind == ProjectileOwnerKind.Hero
                && proj.Kind == ProjectileKind.StarlightBolt
                && proj.AllyResourceTransferAmount > 0.0f;

            if (proj.OwnerKind == ProjectileOwnerKind.Hero && !FriendlyFireEnabled && !isStarlightTransfer)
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
                if (!target.IsInPlay)
                {
                    continue;
                }

                float hitRadius = proj.Radius + target.CollisionRadius;
                if (proj.Position.DistanceSquaredTo(target.Position) <= hitRadius * hitRadius)
                {
                    if (isStarlightTransfer)
                    {
                        bool magicFull = target.Magic >= target.MaxMagic - 0.01f;
                        bool staminaFull = target.Stamina >= target.MaxStamina - 0.01f;
                        if (magicFull && staminaFull)
                        {
                            // Pass straight through full-resource teammates so hallways aren't body-blocked.
                            continue;
                        }

                        float magicPct = target.MaxMagic > 0.0f ? target.Magic / target.MaxMagic : 1.0f;
                        float staminaPct = target.MaxStamina > 0.0f ? target.Stamina / target.MaxStamina : 1.0f;
                        int restoredResourceKind;
                        if (magicPct <= staminaPct && !magicFull)
                        {
                            target.Magic = MathF.Min(target.MaxMagic, target.Magic + proj.AllyResourceTransferAmount);
                            restoredResourceKind = 0; // Magic
                        }
                        else
                        {
                            target.Stamina = MathF.Min(target.MaxStamina, target.Stamina + proj.AllyResourceTransferAmount);
                            restoredResourceKind = 1; // Stamina
                        }

                        target.RegenShimmerTimer = MathF.Max(target.RegenShimmerTimer, 0.35f);
                        _events.Add(new SimEvent(
                            SimEventKind.AllyResourceTransferred,
                            SourceSlot: proj.OwnerSlot,
                            TargetSlot: h,
                            Position: target.Position,
                            Direction: Vector2.Zero,
                            Value: restoredResourceKind,
                            HeroClass: HeroClass.Mythic,
                            ProjectileKind: ProjectileKind.StarlightBolt));

                        Projectiles.Deactivate(proj, ProjectileImpactReason.TargetHit, targetSlot: h);
                        break;
                    }

                    // Friendly Fire rule: Bloodrage bonus & Venom Blades never apply to teammates.
                    int damageToHero = proj.OwnerKind == ProjectileOwnerKind.Hero
                        && proj.OwnerSlot >= 0
                        && proj.OwnerSlot < MaxPlayers
                        ? HeroData.GetProfile(_heroes[proj.OwnerSlot].HeroClass).ShotDamage
                        : proj.Damage;

                    ApplyDamageToHero(h, damageToHero, ignoreArmor: false, sourceSlot: proj.OwnerSlot);
                    Projectiles.Deactivate(proj, ProjectileImpactReason.TargetHit, targetSlot: h);
                    ApplyProjectileSplashDamage(proj, proj.Position);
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
                : (pe.OwnerKind == ProjectileOwnerKind.ImpTurret ? HeroClass.Malachar : HeroClass.Grokk);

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

    private void StepMalacharShoulderImp()
    {
        for (int i = 0; i < MaxPlayers; i++)
        {
            SimHeroState hero = _heroes[i];
            if (!hero.IsInPlay || hero.HeroClass != HeroClass.Malachar)
            {
                continue;
            }

            float impMastery = hero.StatBoosts.MalacharImpMasteryMultiplier;
            float leashRange = PotionConstants.ImpFetchLeashRange * impMastery;
            float leashRangeSq = leashRange * leashRange;

            Vector2 perchPos = ComputeShoulderImpPerchPosition(hero);

            // Validate current loot target (handles another hero looting it first, full inventory, wall/door obstruction, or hero moving too far away).
            SimFloorPickup? targetPickup = null;
            if (hero.ShoulderImpTargetPickupId != 0)
            {
                SimFloorPickup? candidate = FindActiveImpFetchPickupById(hero, hero.ShoulderImpTargetPickupId);
                if (candidate != null
                    && hero.Position.DistanceSquaredTo(candidate.Position) <= leashRangeSq
                    && HasImpFetchLineOfSight(hero.Position, candidate.Position)
                    && (!hero.IsShoulderImpDetached || HasImpFetchLineOfSight(hero.ShoulderImpPosition, candidate.Position)))
                {
                    targetPickup = candidate;
                }
                else
                {
                    hero.ShoulderImpTargetPickupId = 0;
                }
            }

            // Only acquire a new loot target when perched on Malachar's shoulder so the imp must return after each item.
            if (targetPickup == null
                && !hero.IsShoulderImpDetached
                && TryFindImpFetchTarget(hero, out SimFloorPickup? nextTarget))
            {
                targetPickup = nextTarget;
                hero.ShoulderImpTargetPickupId = targetPickup!.Id;
            }

            // Move the imp: fly toward target loot, return to Malachar's shoulder perch, or stay perched.
            if (targetPickup != null)
            {
                hero.IsShoulderImpDetached = true;
                Vector2 toLoot = targetPickup.Position - hero.ShoulderImpPosition;
                float dist = toLoot.Length();
                float stepDist = PotionConstants.ShoulderImpMoveSpeed * FixedDelta;

                if (dist <= stepDist + PotionConstants.ShoulderImpPickupRadius)
                {
                    if (dist <= stepDist)
                    {
                        hero.ShoulderImpPosition = targetPickup.Position;
                    }
                    else if (dist > 0.0001f)
                    {
                        hero.ShoulderImpPosition += (toLoot / dist) * stepDist;
                    }

                    CollectFloorPickup(hero, targetPickup);
                    hero.ShoulderImpTargetPickupId = 0;
                }
                else if (dist > 0.0001f)
                {
                    hero.ShoulderImpPosition += (toLoot / dist) * stepDist;
                }
            }
            else if (hero.IsShoulderImpDetached)
            {
                Vector2 toPerch = perchPos - hero.ShoulderImpPosition;
                float dist = toPerch.Length();
                float returnSpeed = MathF.Max(PotionConstants.ShoulderImpMoveSpeed, hero.MoveSpeed * 1.6f);
                float stepDist = returnSpeed * FixedDelta;

                if (dist <= stepDist + PotionConstants.ShoulderImpPerchSnapRadius)
                {
                    hero.ShoulderImpPosition = perchPos;
                    hero.IsShoulderImpDetached = false;
                }
                else if (dist > 0.0001f)
                {
                    hero.ShoulderImpPosition += (toPerch / dist) * stepDist;
                }
            }
            else
            {
                hero.ShoulderImpPosition = perchPos;
            }

            // Fire green fel bolts only while perched on Malachar's shoulder (not while out fetching gold).
            if (hero.IsShoulderImpDetached || hero.ShoulderImpCooldown > 0.0f)
            {
                continue;
            }

            Vector2 impOrigin = ComputeShoulderImpFireOrigin(hero);
            if (!TryFindRandomOnScreenShoulderImpTarget(impOrigin, out Vector2 targetPos))
            {
                continue;
            }

            Vector2 toTarget = targetPos - impOrigin;
            if (toTarget.LengthSquared() <= 0.000001f)
            {
                continue;
            }

            Vector2 fireDir = NormalizeSafe(toTarget);
            Vector2 spawnOrigin = impOrigin + fireDir * 0.24f;
            float clampMargin = MathF.Max(0.10f, PotionConstants.ShoulderImpShotRadius + 0.01f);
            spawnOrigin = ClampToPlayableBounds(spawnOrigin, clampMargin);
            if (CurrentMap != null
                && !CurrentMap.IsWalkableWorldPosition(spawnOrigin, PotionConstants.ShoulderImpShotRadius, ignoresInteriorWalls: false))
            {
                spawnOrigin = impOrigin;
            }

            int heroShotDamage = GetHeroShotDamage(hero, HeroData.Malachar);
            int impDamage = Math.Max(
                1,
                (int)MathF.Round(heroShotDamage * PotionConstants.ShoulderImpDamageFraction * impMastery, MidpointRounding.AwayFromZero));

            Projectiles.Spawn(new ProjectileSpawnRequest(
                Kind: ProjectileKind.ImpFelBolt,
                OwnerKind: ProjectileOwnerKind.ImpTurret,
                OwnerSlot: hero.SlotIndex,
                Origin: spawnOrigin,
                Direction: fireDir,
                Speed: PotionConstants.ShoulderImpShotSpeed,
                Radius: PotionConstants.ShoulderImpShotRadius,
                Damage: impDamage,
                Lifetime: PotionConstants.ShoulderImpShotLifetime,
                AppliesVenom: false,
                InitialHeight: PotionConstants.ShoulderImpSpawnHeight,
                SplashRadius: 0.0f,
                SplashDamageFraction: 0.0f));

            hero.ShoulderImpCooldown = MathF.Max(0.25f, PotionConstants.ShoulderImpFireInterval / impMastery);

            _events.Add(new SimEvent(
                SimEventKind.ProjectileSpawned,
                SourceSlot: hero.SlotIndex,
                TargetSlot: -1,
                Position: spawnOrigin,
                Direction: fireDir,
                Value: impDamage,
                HeroClass: HeroClass.Malachar,
                ProjectileKind: ProjectileKind.ImpFelBolt));
        }
    }

    private SimFloorPickup? FindActiveImpFetchPickupById(SimHeroState hero, uint pickupId)
    {
        IReadOnlyList<SimFloorPickup> pickups = Potions.FloorPickups;
        for (int i = 0; i < pickups.Count; i++)
        {
            SimFloorPickup pickup = pickups[i];
            if (pickup.Id == pickupId && CanHeroImpFetchPickup(hero, pickup))
            {
                return pickup;
            }
        }

        return null;
    }

    private bool CanHeroImpFetchPickup(SimHeroState hero, SimFloorPickup pickup)
    {
        if (!pickup.IsActive || !PotionSystem.CanImpFetch(pickup.Kind))
        {
            return false;
        }

        if (pickup.DropperGraceTimer > 0.0f && pickup.DropperSlot == hero.SlotIndex)
        {
            return false;
        }

        bool requiresInventorySpace = pickup.Kind == FloorPickupKind.SoulVial
            || pickup.Kind == FloorPickupKind.BoneKey;
        if (requiresInventorySpace && !hero.HasInventorySpace)
        {
            return false;
        }

        if (pickup.Kind == FloorPickupKind.SoulAnkh && hero.HasSoulAnkh)
        {
            return false;
        }

        return true;
    }

    private bool HasImpFetchLineOfSight(Vector2 from, Vector2 to)
    {
        if (CurrentMap == null)
        {
            return true;
        }

        return CurrentMap.HasProjectileLineOfSight(from, to, radius: 0.12f);
    }

    private bool TryFindImpFetchTarget(SimHeroState hero, out SimFloorPickup? bestPickup)
    {
        bestPickup = null;
        IReadOnlyList<SimFloorPickup> pickups = Potions.FloorPickups;
        float fetchRange = PotionConstants.ImpFetchRange * hero.StatBoosts.MalacharImpMasteryMultiplier;
        float fetchRangeSq = fetchRange * fetchRange;
        Vector2 impPos = hero.ShoulderImpPosition;

        SimFloorPickup? bestUnclaimed = null;
        float bestUnclaimedDistSq = float.MaxValue;
        SimFloorPickup? bestAny = null;
        float bestAnyDistSq = float.MaxValue;

        for (int i = 0; i < pickups.Count; i++)
        {
            SimFloorPickup pickup = pickups[i];
            if (!CanHeroImpFetchPickup(hero, pickup))
            {
                continue;
            }

            if (hero.Position.DistanceSquaredTo(pickup.Position) > fetchRangeSq)
            {
                continue;
            }

            // Never target or loot through walls, pillars, closed locked doors, or unbroken secret/cracked walls.
            if (!HasImpFetchLineOfSight(hero.Position, pickup.Position)
                || (hero.IsShoulderImpDetached && !HasImpFetchLineOfSight(impPos, pickup.Position)))
            {
                continue;
            }

            float impDistSq = impPos.DistanceSquaredTo(pickup.Position);
            bool claimedByOther = IsPickupClaimedByOtherImp(hero.SlotIndex, pickup.Id);

            if (!claimedByOther && (bestUnclaimed == null || impDistSq < bestUnclaimedDistSq))
            {
                bestUnclaimed = pickup;
                bestUnclaimedDistSq = impDistSq;
            }

            if (bestAny == null || impDistSq < bestAnyDistSq)
            {
                bestAny = pickup;
                bestAnyDistSq = impDistSq;
            }
        }

        bestPickup = bestUnclaimed ?? bestAny;
        return bestPickup != null;
    }

    private bool IsPickupClaimedByOtherImp(int excludeSlot, uint pickupId)
    {
        for (int i = 0; i < MaxPlayers; i++)
        {
            if (i == excludeSlot)
            {
                continue;
            }

            SimHeroState other = _heroes[i];
            if (other.IsInPlay && other.HeroClass == HeroClass.Malachar
                && other.ShoulderImpTargetPickupId == pickupId)
            {
                return true;
            }
        }

        return false;
    }

    private Vector2 ComputeShoulderImpPerchPosition(SimHeroState hero)
    {
        float sideX = hero.AimDirection.X < -0.1f ? 0.56f : -0.56f;
        return hero.Position + new Vector2(sideX, -0.10f);
    }

    private void ResetShoulderImpToPerch(SimHeroState hero)
    {
        Vector2 perch = ComputeShoulderImpPerchPosition(hero);
        hero.ShoulderImpPosition = perch;
        hero.PrevShoulderImpPosition = perch;
        hero.IsShoulderImpDetached = false;
        hero.ShoulderImpTargetPickupId = 0;
    }

    private Vector2 ComputeShoulderImpFireOrigin(SimHeroState hero)
    {
        float clampMargin = MathF.Max(0.10f, PotionConstants.ShoulderImpShotRadius + 0.01f);
        Vector2 candidate = ClampToPlayableBounds(hero.ShoulderImpPosition, clampMargin);

        if (!hero.IsShoulderImpDetached
            && CurrentMap != null
            && !CurrentMap.IsWalkableWorldPosition(candidate, PotionConstants.ShoulderImpShotRadius, ignoresInteriorWalls: false))
        {
            return ClampToPlayableBounds(hero.Position, clampMargin);
        }

        return candidate;
    }

    private bool TryFindRandomOnScreenShoulderImpTarget(Vector2 origin, out Vector2 targetPosition)
    {
        targetPosition = Vector2.Zero;
        if (!TryComputeCameraFocus(out Vector2 cameraFocus))
        {
            return false;
        }

        IReadOnlyList<SimEnemyState> enemies = Enemies.Enemies;
        int matchCount = 0;

        for (int i = 0; i < enemies.Count; i++)
        {
            SimEnemyState enemy = enemies[i];
            if (!enemy.IsAlive || enemy.IsInvisible || enemy.Kind == EnemyKind.Reaper)
            {
                continue;
            }

            if (EnemyData.GetProfile(enemy.Kind).IsUnkillable)
            {
                continue;
            }

            if (!IsPositionOnScreen(enemy.Position, cameraFocus))
            {
                continue;
            }

            if (CurrentMap != null
                && !CurrentMap.HasProjectileLineOfSight(origin, enemy.Position, PotionConstants.ShoulderImpShotRadius))
            {
                continue;
            }

            matchCount++;
            if (matchCount == 1 || Rng.NextInt(0, matchCount) == 0)
            {
                targetPosition = enemy.Position;
            }
        }

        return matchCount > 0;
    }

    private Vector2 ComputeProjectileSpawnOrigin(SimHeroState hero, HeroProfile profile, Vector2 aimDir)
    {
        Vector2 origin = hero.Position + aimDir * (hero.CollisionRadius + 0.32f);

        // Malachar casts his Fireballs slightly off his shoulder side.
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
        float cosHalf = Math.Clamp(arcCosThreshold, -1.0f, 1.0f);
        if (dot >= cosHalf)
        {
            return true;
        }

        // Exact algebraic equivalent of Acos(dot) <= Acos(cosHalf) + Asin(safeRadius / dist),
        // avoiding Acos/Asin transcendental calls in the hot melee loop.
        float sinSlack = Math.Clamp(safeRadius / dist, 0.0f, 1.0f);
        float cosSlack = MathF.Sqrt(MathF.Max(0.0f, 1.0f - sinSlack * sinSlack));
        float sinHalf = MathF.Sqrt(MathF.Max(0.0f, 1.0f - cosHalf * cosHalf));
        float cosThresholdWithSlack = cosHalf * cosSlack - sinHalf * sinSlack;
        return dot >= cosThresholdWithSlack;
    }

    /// <summary>
    /// Deterministic capsule test along a hero's melee dash segment [segmentStart, segmentEnd].
    /// Excludes targets strictly behind the dash start when dashing away from them.
    /// </summary>
    public static bool IsInsideDashPath(
        Vector2 segmentStart,
        Vector2 segmentEnd,
        Vector2 dashDir,
        float dashHitRadius,
        Vector2 targetPosition,
        float targetRadius)
    {
        float safeHitRadius = MathF.Max(0.0f, dashHitRadius) + MathF.Max(0.0f, targetRadius);
        Vector2 fromStart = targetPosition - segmentStart;

        // Avoid hitting targets strictly behind the hero if they dash away from an adjacent enemy.
        if (fromStart.Dot(dashDir) < -MathF.Max(0.0f, targetRadius) * 0.5f)
        {
            return false;
        }

        Vector2 seg = segmentEnd - segmentStart;
        float segLenSq = seg.LengthSquared();
        float t = segLenSq > 0.000001f
            ? Math.Clamp(fromStart.Dot(seg) / segLenSq, 0.0f, 1.0f)
            : 0.0f;
        Vector2 closest = segmentStart + seg * t;
        return closest.DistanceSquaredTo(targetPosition) <= safeHitRadius * safeHitRadius;
    }

    private Vector2 ClampToPlayableBounds(Vector2 position, float radius)
    {
        return ClampToRectBounds(position, PlayableBounds, radius);
    }

    private static Vector2 ClampToRectBounds(Vector2 position, Rect2 bounds, float radius)
    {
        float x = float.IsFinite(position.X) ? position.X : 0.0f;
        float z = float.IsFinite(position.Y) ? position.Y : 0.0f;

        float minX = bounds.Position.X + radius;
        float maxX = bounds.End.X - radius;
        float clampedX = minX > maxX
            ? bounds.Position.X + bounds.Size.X * 0.5f
            : Math.Clamp(x, minX, maxX);

        float minZ = bounds.Position.Y + radius;
        float maxZ = bounds.End.Y - radius;
        float clampedZ = minZ > maxZ
            ? bounds.Position.Y + bounds.Size.Y * 0.5f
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

    private void PopulateFloorHazardsFromMap(DungeonMap map)
    {
        _floorHazards.Clear();
        _lavaEnemyTickTimer = 0.0f;
        IReadOnlyList<DungeonHazardSpawn> spawns = map.HazardSpawns;
        for (int i = 0; i < spawns.Count; i++)
        {
            DungeonHazardSpawn s = spawns[i];
            if (s.Kind == BiomeHazardKind.None)
            {
                continue;
            }

            _floorHazards.Add(new SimFloorHazard(i, s.Kind, s.Position, s.Radius));
        }
    }

    private void StepFloorHazards()
    {
        if (_floorHazards.Count == 0)
        {
            return;
        }

        _lavaEnemyTickTimer += FixedDelta;
        bool triggerLavaEnemyTick = false;
        if (_lavaEnemyTickTimer >= LavaTickInterval)
        {
            _lavaEnemyTickTimer -= LavaTickInterval;
            triggerLavaEnemyTick = true;
        }

        for (int h = 0; h < _floorHazards.Count; h++)
        {
            SimFloorHazard hazard = _floorHazards[h];
            if (hazard.IsDestroyed)
            {
                continue;
            }

            switch (hazard.Kind)
            {
                case BiomeHazardKind.SporeMushroom:
                {
                    float triggerRadius = hazard.Radius * 0.85f;
                    for (int s = 0; s < MaxPlayers; s++)
                    {
                        SimHeroState hero = _heroes[s];
                        if (!hero.IsInPlay || HeroData.GetProfile(hero.HeroClass).IsAlwaysFlying)
                        {
                            continue;
                        }

                        float hitDist = hero.CollisionRadius + triggerRadius;
                        if (hero.Position.DistanceSquaredTo(hazard.Position) <= hitDist * hitDist)
                        {
                            hero.ConfusedTimer = MushroomConfuseDuration;
                            hazard.IsDestroyed = true;
                            _events.Add(new SimEvent(
                                SimEventKind.HazardTriggered,
                                SourceSlot: hero.SlotIndex,
                                TargetSlot: hazard.Index,
                                Position: hazard.Position,
                                Direction: Vector2.Zero,
                                Value: (int)BiomeHazardKind.SporeMushroom,
                                HeroClass: hero.HeroClass));
                            break;
                        }
                    }

                    break;
                }

                case BiomeHazardKind.LavaPool:
                {
                    float burnRadius = hazard.Radius * 0.90f;
                    for (int s = 0; s < MaxPlayers; s++)
                    {
                        SimHeroState hero = _heroes[s];
                        if (!hero.IsInPlay || hero.LavaTickCooldown > 0.0f || HeroData.GetProfile(hero.HeroClass).IsAlwaysFlying)
                        {
                            continue;
                        }

                        float hitDist = hero.CollisionRadius + burnRadius;
                        if (hero.Position.DistanceSquaredTo(hazard.Position) <= hitDist * hitDist)
                        {
                            hero.LavaTickCooldown = LavaTickInterval;
                            ApplyDamageToHero(hero.SlotIndex, LavaHeroDamage, ignoreArmor: false, sourceSlot: -1);
                            _events.Add(new SimEvent(
                                SimEventKind.HazardTriggered,
                                SourceSlot: -1,
                                TargetSlot: hero.SlotIndex,
                                Position: hazard.Position,
                                Direction: Vector2.Zero,
                                Value: (int)BiomeHazardKind.LavaPool,
                                HeroClass: hero.HeroClass));
                        }
                    }

                    if (triggerLavaEnemyTick)
                    {
                        IReadOnlyList<SimEnemyState> enemies = Enemies.Enemies;
                        for (int e = 0; e < enemies.Count; e++)
                        {
                            SimEnemyState enemy = enemies[e];
                            if (!enemy.IsAlive)
                            {
                                continue;
                            }

                            // Hellhounds are fire-immune; Wraiths/Reapers/BoneDragons/Slimes hover or are unkillable.
                            if (enemy.Kind is EnemyKind.Hellhound
                                or EnemyKind.Wraith
                                or EnemyKind.Reaper
                                or EnemyKind.BoneDragon
                                or EnemyKind.CorrosiveSlime)
                            {
                                continue;
                            }

                            float hitDist = enemy.CollisionRadius + burnRadius;
                            if (enemy.Position.DistanceSquaredTo(hazard.Position) <= hitDist * hitDist)
                            {
                                int dealt = Enemies.ApplyDamage(
                                    enemy,
                                    LavaEnemyDamage,
                                    isMelee: false,
                                    isPotion: false,
                                    appliesVenom: false,
                                    sourceSlot: -1,
                                    out bool wasKilled,
                                    out int scoreReward);
                                if (dealt > 0)
                                {
                                    OnEnemyDamagedInternal(enemy, -1, dealt, wasKilled, scoreReward);
                                }
                            }
                        }
                    }

                    break;
                }

                case BiomeHazardKind.ArcaneRune:
                {
                    if (!hazard.IsArmed)
                    {
                        float triggerRadius = hazard.Radius * 0.85f;
                        for (int s = 0; s < MaxPlayers; s++)
                        {
                            SimHeroState hero = _heroes[s];
                            if (!hero.IsInPlay || hero.IsInvisibleToEnemies)
                            {
                                continue;
                            }

                            float hitDist = hero.CollisionRadius + triggerRadius;
                            if (hero.Position.DistanceSquaredTo(hazard.Position) <= hitDist * hitDist)
                            {
                                hazard.IsArmed = true;
                                hazard.ArmTimer = ArcaneRuneArmDuration;
                                hazard.TriggeredBySlot = hero.SlotIndex;
                                _events.Add(new SimEvent(
                                    SimEventKind.HazardTriggered,
                                    SourceSlot: hero.SlotIndex,
                                    TargetSlot: hazard.Index,
                                    Position: hazard.Position,
                                    Direction: Vector2.Zero,
                                    Value: (int)BiomeHazardKind.ArcaneRune,
                                    HeroClass: hero.HeroClass));
                                break;
                            }
                        }
                    }
                    else
                    {
                        hazard.ArmTimer -= FixedDelta;
                        if (hazard.ArmTimer <= 0.0f)
                        {
                            DetonateArcaneRune(hazard);
                        }
                    }

                    break;
                }

                case BiomeHazardKind.BoneCluster:
                {
                    float triggerRadius = hazard.Radius * 0.85f;
                    for (int s = 0; s < MaxPlayers; s++)
                    {
                        SimHeroState hero = _heroes[s];
                        if (!hero.IsInPlay || hero.IsInvisibleToEnemies || HeroData.GetProfile(hero.HeroClass).IsAlwaysFlying)
                        {
                            continue;
                        }

                        float hitDist = hero.CollisionRadius + triggerRadius;
                        if (hero.Position.DistanceSquaredTo(hazard.Position) <= hitDist * hitDist)
                        {
                            hazard.IsDestroyed = true;
                            WakeBoneClusterUndead(hazard, hero);
                            _events.Add(new SimEvent(
                                SimEventKind.HazardTriggered,
                                SourceSlot: hero.SlotIndex,
                                TargetSlot: hazard.Index,
                                Position: hazard.Position,
                                Direction: Vector2.Zero,
                                Value: (int)BiomeHazardKind.BoneCluster,
                                HeroClass: hero.HeroClass));
                            break;
                        }
                    }

                    break;
                }
            }
        }
    }

    private void ResolveProjectileFloorHazardCollisions()
    {
        if (_floorHazards.Count == 0)
        {
            return;
        }

        IReadOnlyList<SimProjectile> projectiles = Projectiles.Projectiles;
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

            for (int h = 0; h < _floorHazards.Count; h++)
            {
                SimFloorHazard hazard = _floorHazards[h];
                if (hazard.IsDestroyed || hazard.Kind == BiomeHazardKind.LavaPool)
                {
                    continue;
                }

                if (hazard.Kind == BiomeHazardKind.ArcaneRune && hazard.IsArmed)
                {
                    continue;
                }

                float hitRadius = proj.Radius + hazard.Radius * 0.85f;
                if (proj.Position.DistanceSquaredTo(hazard.Position) <= hitRadius * hitRadius)
                {
                    Projectiles.Deactivate(proj, ProjectileImpactReason.TargetHit, targetSlot: -1);
                    ApplyHeroAttackToFloorHazard(hazard, proj.OwnerSlot);
                    break;
                }
            }
        }
    }

    private void ApplyHeroAttackToFloorHazard(SimFloorHazard hazard, int attackerSlot)
    {
        if (hazard.IsDestroyed || hazard.Kind == BiomeHazardKind.LavaPool)
        {
            return;
        }

        if (hazard.Kind == BiomeHazardKind.ArcaneRune)
        {
            if (!hazard.IsArmed)
            {
                hazard.IsArmed = true;
                hazard.ArmTimer = ArcaneRuneArmDuration;
                hazard.TriggeredBySlot = attackerSlot;
                _events.Add(new SimEvent(
                    SimEventKind.HazardTriggered,
                    SourceSlot: attackerSlot,
                    TargetSlot: hazard.Index,
                    Position: hazard.Position,
                    Direction: Vector2.Zero,
                    Value: (int)BiomeHazardKind.ArcaneRune));
            }

            return;
        }

        // SporeMushroom and BoneCluster are cleanly destroyed when shot or meleed.
        hazard.IsDestroyed = true;
        _events.Add(new SimEvent(
            SimEventKind.HazardDestroyed,
            SourceSlot: attackerSlot,
            TargetSlot: hazard.Index,
            Position: hazard.Position,
            Direction: Vector2.Zero,
            Value: (int)hazard.Kind));
    }

    private void DetonateArcaneRune(SimFloorHazard hazard)
    {
        hazard.IsDestroyed = true;
        hazard.IsArmed = false;

        _events.Add(new SimEvent(
            SimEventKind.HazardExploded,
            SourceSlot: hazard.TriggeredBySlot,
            TargetSlot: hazard.Index,
            Position: hazard.Position,
            Direction: Vector2.Zero,
            Value: (int)BiomeHazardKind.ArcaneRune));

        for (int s = 0; s < MaxPlayers; s++)
        {
            SimHeroState hero = _heroes[s];
            if (!hero.IsInPlay)
            {
                continue;
            }

            float hitDist = ArcaneRuneBlastRadius + hero.CollisionRadius;
            if (hero.Position.DistanceSquaredTo(hazard.Position) <= hitDist * hitDist)
            {
                ApplyDamageToHero(hero.SlotIndex, ArcaneRuneHeroDamage, ignoreArmor: false, sourceSlot: -1);
            }
        }

        IReadOnlyList<SimEnemyState> enemies = Enemies.Enemies;
        for (int e = 0; e < enemies.Count; e++)
        {
            SimEnemyState enemy = enemies[e];
            if (!enemy.IsAlive || enemy.Kind == EnemyKind.Reaper || EnemyData.GetProfile(enemy.Kind).IsUnkillable)
            {
                continue;
            }

            float hitDist = ArcaneRuneBlastRadius + enemy.CollisionRadius;
            if (enemy.Position.DistanceSquaredTo(hazard.Position) <= hitDist * hitDist)
            {
                int dealt = Enemies.ApplyDamage(
                    enemy,
                    ArcaneRuneEnemyDamage,
                    isMelee: false,
                    isPotion: false,
                    appliesVenom: false,
                    sourceSlot: hazard.TriggeredBySlot,
                    out bool wasKilled,
                    out int scoreReward);
                if (dealt > 0)
                {
                    OnEnemyDamagedInternal(enemy, hazard.TriggeredBySlot, dealt, wasKilled, scoreReward);
                }
            }
        }
    }

    private void WakeBoneClusterUndead(SimFloorHazard hazard, SimHeroState triggerHero)
    {
        int spawnCount = Rng.NextInt(2) == 0 ? 1 : 2;
        int tier = Math.Clamp(1 + (CurrentFloor - 1) / 6, 1, 3);
        int playerCount = Math.Max(1, ActivePlayerCount);

        Vector2 awayDir = hazard.Position - triggerHero.Position;
        if (awayDir.LengthSquared() <= MotionEpsilonSq)
        {
            awayDir = Vector2.Right;
        }
        else
        {
            awayDir = awayDir.Normalized();
        }

        for (int i = 0; i < spawnCount; i++)
        {
            float angleOffset = i == 0 ? 0.35f : -0.35f;
            float cos = MathF.Cos(angleOffset);
            float sin = MathF.Sin(angleOffset);
            Vector2 dir = new(awayDir.X * cos - awayDir.Y * sin, awayDir.X * sin + awayDir.Y * cos);
            Vector2 desiredPos = hazard.Position + dir * 1.35f;
            if (CurrentMap != null && !CurrentMap.IsWalkableWorldPosition(desiredPos, 0.45f))
            {
                desiredPos = CurrentMap.FindNearestWalkablePosition(hazard.Position, 0.45f);
            }

            SimEnemyState spawned = Enemies.Spawn(
                EnemyKind.Ghoul,
                tier,
                desiredPos,
                PlayableBounds,
                Rng,
                sourceGeneratorId: 0,
                playerCount: playerCount);
            // Brief emerge grace so woken undead never deal unfair instant frame-1 contact damage.
            spawned.AttackCooldown = 0.65f;
        }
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
