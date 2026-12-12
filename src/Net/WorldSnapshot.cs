using System;
using System.Collections.Generic;
using ArcaneGuantlet.Combat;
using ArcaneGuantlet.Core;
using ArcaneGuantlet.Entities;
using ArcaneGuantlet.Levels;
using Godot;

namespace ArcaneGuantlet.Net;

/// <summary>
/// Global run/floor flags packed into a single byte in each <see cref="WorldSnapshot"/>.
/// </summary>
[Flags]
public enum WorldSnapshotFlags : byte
{
    None = 0,
    BossActive = 1 << 0,
    BossDefeated = 1 << 1,
    MatchOver = 1 << 2,
    CampaignVictoryPrompt = 1 << 3,
    BetweenFloorsPause = 1 << 4,
    FriendlyFire = 1 << 5,
    RunVictoryComplete = 1 << 6,
}

/// <summary>
/// Compact hero state bitflags packed into a 16-bit bitfield in <see cref="HeroSnapshot"/>.
/// </summary>
[Flags]
public enum HeroSnapshotFlags : ushort
{
    None = 0,
    Occupied = 1 << 0,
    Alive = 1 << 1,
    Connected = 1 << 2,
    Moving = 1 << 3,
    StoneForm = 1 << 4,
    HasSoulAnkh = 1 << 5,
    Hexed = 1 << 6,
    ShoulderImpDetached = 1 << 7,
    ReachedExit = 1 << 8,
}

/// <summary>
/// Compact enemy state bitflags packed into a single byte in <see cref="EnemySnapshot"/>.
/// </summary>
[Flags]
public enum EnemySnapshotFlags : byte
{
    None = 0,
    Moving = 1 << 0,
    Invisible = 1 << 1,
    Petrified = 1 << 2,
    HasVenom = 1 << 3,
    AttackPose = 1 << 4,
}

/// <summary>
/// Compact amulet bitmask for serializing only active timed amulets.
/// </summary>
[Flags]
public enum AmuletTimerMask : byte
{
    None = 0,
    ShadowCloak = 1 << 0,
    AegisWard = 1 << 1,
    StenchCharm = 1 << 2,
    MirrorRune = 1 << 3,
    BlinkStone = 1 << 4,
    InfernoSigil = 1 << 5,
}

/// <summary>
/// Compact snapshot of a single player slot (0..3).
/// </summary>
public struct HeroSnapshot
{
    public byte SlotIndex;
    public HeroSnapshotFlags Flags;
    public HeroClass HeroClass;
    public float DisconnectHoldSeconds;

    public Vector2 Position;
    public Vector2 AimDirection;
    public int Health;
    public int MaxHealth;
    public float Magic;
    public float MaxMagic;
    public float Stamina;
    public float MaxStamina;
    public int Score;
    public int Gold;
    public byte Keys;
    public byte Potions;
    public byte BonusCarryCapacity;

    public float AttackPoseTimer;
    public float MeleeSwingTimer;
    public float MeleeSwingDuration;
    public Vector2 MeleeSwingDirection;
    public float BloodrageTimer;
    public float ShadowstepTimer;
    public float SanctuaryDrainPauseTimer;
    public float RegenShimmerTimer;
    public float WalkTime;

    public float ShadowCloakTimer;
    public float AegisWardTimer;
    public float StenchCharmTimer;
    public float MirrorRuneTimer;
    public float BlinkStoneTimer;
    public float InfernoSigilTimer;

    public byte IronbarkStacks;
    public byte ArcaneStacks;
    public byte OgresStacks;
    public byte QuicksilverStacks;
    public byte BerserkersStacks;
    public byte MulesSatchelStacks;

    public Vector2 ShoulderImpPosition;

    public readonly bool IsOccupied => (Flags & HeroSnapshotFlags.Occupied) != 0;
    public readonly bool IsAlive => (Flags & HeroSnapshotFlags.Alive) != 0;
    public readonly bool IsConnected => (Flags & HeroSnapshotFlags.Connected) != 0;
    public readonly bool IsMoving => (Flags & HeroSnapshotFlags.Moving) != 0;
    public readonly bool IsStoneForm => (Flags & HeroSnapshotFlags.StoneForm) != 0;
    public readonly bool HasSoulAnkh => (Flags & HeroSnapshotFlags.HasSoulAnkh) != 0;
    public readonly bool IsHexed => (Flags & HeroSnapshotFlags.Hexed) != 0;
    public readonly bool IsShoulderImpDetached => (Flags & HeroSnapshotFlags.ShoulderImpDetached) != 0;
    public readonly bool HasReachedExit => (Flags & HeroSnapshotFlags.ReachedExit) != 0;
}

/// <summary>
/// Compact snapshot of a single living enemy.
/// </summary>
public struct EnemySnapshot
{
    public uint Id;
    public EnemyKind Kind;
    public byte Tier;
    public Vector2 Position;
    public Vector2 FacingDirection;
    public int Health;
    public int MaxHealth;
    public EnemySnapshotFlags Flags;
    public sbyte AttachedHeroSlot;
    public float WalkTime;
    public float OrbitAngle;
}

/// <summary>
/// Compact snapshot of a single living 3-tier generator.
/// </summary>
public struct GeneratorSnapshot
{
    public uint Id;
    public GeneratorKind Kind;
    public byte Tier;
    public Vector2 Position;
    public int TierHealth;
    public int MaxTierHealth;
}

/// <summary>
/// Compact snapshot of an active projectile.
/// </summary>
public struct ProjectileSnapshot
{
    public uint Id;
    public ProjectileKind Kind;
    public ProjectileOwnerKind OwnerKind;
    public sbyte OwnerSlot;
    public Vector2 Position;
    public Vector2 Velocity;
    public float Height;
    public bool IsLobbed;
}

/// <summary>
/// Compact snapshot of an active Malachar Imp Turret.
/// </summary>
public struct ImpTurretSnapshot
{
    public uint Id;
    public byte OwnerSlot;
    public Vector2 Position;
    public Vector2 FacingDirection;
    public float RemainingDuration;
}

/// <summary>
/// Compact snapshot of an active floor pickup.
/// </summary>
public struct PickupSnapshot
{
    public uint Id;
    public FloorPickupKind Kind;
    public Vector2 Position;
}

/// <summary>
/// Compact snapshot of a co-op Soul Stone slot.
/// </summary>
public struct SoulStoneSnapshot
{
    public byte OwnerSlot;
    public bool IsActive;
    public bool IsDisconnectedHold;
    public Vector2 Position;
    public float ReviveProgress;
    public int ReviveCost;
}

/// <summary>
/// Dynamic dungeon geometry mutations on the current floor (opened doors, broken cracked walls,
/// revealed secret walls, and unlocked boss exit) so clients mirror the host's exact map geometry.
/// </summary>
public sealed class DungeonMutationState
{
    public int Version { get; set; }
    public bool IsExitUnlocked { get; set; }
    public List<int> UnlockedDoorGroups { get; } = new(8);
    public List<Vector2I> BrokenCrackedWalls { get; } = new(8);
    public List<Vector2I> RevealedSecretWalls { get; } = new(8);

    public void Clear()
    {
        Version = 0;
        IsExitUnlocked = false;
        UnlockedDoorGroups.Clear();
        BrokenCrackedWalls.Clear();
        RevealedSecretWalls.Clear();
    }

    public void CopyFrom(DungeonMutationState source)
    {
        ArgumentNullException.ThrowIfNull(source);
        Version = source.Version;
        IsExitUnlocked = source.IsExitUnlocked;

        UnlockedDoorGroups.Clear();
        UnlockedDoorGroups.AddRange(source.UnlockedDoorGroups);

        BrokenCrackedWalls.Clear();
        BrokenCrackedWalls.AddRange(source.BrokenCrackedWalls);

        RevealedSecretWalls.Clear();
        RevealedSecretWalls.AddRange(source.RevealedSecretWalls);
    }
}

/// <summary>
/// Packed 30 Hz host-authoritative world state snapshot.
/// Designed for horde-friendly custom binary serialization without per-enemy Godot synchronizers.
/// </summary>
public sealed class WorldSnapshot
{
    public const int MaxSnapshotEnemies = 256;
    public const int MaxSnapshotGenerators = 64;
    public const int MaxSnapshotProjectiles = 256;
    public const int MaxSnapshotTurrets = 32;
    public const int MaxSnapshotPickups = 256;
    public const int MaxSnapshotMutations = 128;

    /// <summary>
    /// Shared-screen relevance culling radius (in world meters) around the living heroes' centroid
    /// so dense off-screen dungeon rooms do not bloat network bandwidth or exceed ENet MTU.
    /// </summary>
    public const float SharedScreenRelevanceRadius = 18.5f;

    private const float PosQuantizeScale = 100.0f;      // 0.01m precision, range ±327.67m
    private const float InvPosQuantizeScale = 1.0f / PosQuantizeScale;
    private const float VelQuantizeScale = 20.0f;       // 0.05m/s precision, range ±1638m/s
    private const float InvVelQuantizeScale = 1.0f / VelQuantizeScale;
    private const float DirQuantizeScale = 127.0f;      // unit direction in sbyte (-127..127)
    private const float InvDirQuantizeScale = 1.0f / DirQuantizeScale;
    private const float AngleQuantizeScale = 255.0f / Mathf.Tau;
    private const float InvAngleQuantizeScale = Mathf.Tau / 255.0f;

    public uint SnapshotSeq { get; set; }
    public uint HostTick { get; set; }
    public int FloorNumber { get; set; } = 1;
    public bool IsTreasureRoom { get; set; }
    public float TreasureTimer { get; set; }
    public float FloorElapsed { get; set; }
    public WorldSnapshotFlags Flags { get; set; }
    public uint[] LastProcessedInputSeq { get; } = new uint[GameSimulation.MaxPlayers];
    public int DungeonMutationVersion { get; set; }

    public HeroSnapshot[] Heroes { get; } = new HeroSnapshot[GameSimulation.MaxPlayers];
    public List<EnemySnapshot> Enemies { get; } = new(64);
    public List<GeneratorSnapshot> Generators { get; } = new(16);
    public List<ProjectileSnapshot> Projectiles { get; } = new(64);
    public List<ImpTurretSnapshot> ImpTurrets { get; } = new(4);
    public List<PickupSnapshot> Pickups { get; } = new(32);
    public SoulStoneSnapshot[] SoulStones { get; } = new SoulStoneSnapshot[GameSimulation.MaxPlayers];
    public DungeonMutationState DungeonMutations { get; } = new();

    public void ClearEntities()
    {
        Enemies.Clear();
        Generators.Clear();
        Projectiles.Clear();
        ImpTurrets.Clear();
        Pickups.Clear();
        DungeonMutations.Clear();
    }

    /// <summary>
    /// Populates this snapshot from the host's authoritative <see cref="GameSimulation"/>,
    /// applying shared-screen relevance culling around living heroes.
    /// </summary>
    public void CaptureFromHost(
        GameSimulation simulation,
        uint snapshotSeq,
        float floorElapsed,
        bool isPausedBetweenFloors,
        ReadOnlySpan<uint> lastProcessedInputSeq,
        ReadOnlySpan<bool> slotConnected,
        ReadOnlySpan<float> slotDisconnectHoldSeconds)
    {
        ArgumentNullException.ThrowIfNull(simulation);

        SnapshotSeq = snapshotSeq;
        HostTick = simulation.CurrentTick;
        FloorNumber = simulation.CurrentFloor;
        IsTreasureRoom = simulation.IsInTreasureRoom;
        TreasureTimer = simulation.TreasureRoomTimer;
        FloorElapsed = floorElapsed;
        DungeonMutationVersion = simulation.DungeonMutationVersion;

        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            LastProcessedInputSeq[i] = i < lastProcessedInputSeq.Length ? lastProcessedInputSeq[i] : 0;
        }

        // Compute camera focus center (designated NPC party leader when only NPCs are in play,
        // otherwise living-hero centroid) for shared-screen relevance culling.
        Vector2 relevanceCenter;
        if (simulation.HasActiveNpcPartyLeader)
        {
            relevanceCenter = simulation.Heroes[simulation.NpcPartyLeaderSlot].Position;
        }
        else
        {
            Vector2 centroidSum = Vector2.Zero;
            int livingCount = 0;
            for (int i = 0; i < GameSimulation.MaxPlayers; i++)
            {
                SimHeroState hero = simulation.Heroes[i];
                if (hero.IsInPlay)
                {
                    centroidSum += hero.Position;
                    livingCount++;
                }
            }

            relevanceCenter = livingCount > 0
                ? centroidSum / livingCount
                : simulation.PlayableBounds.GetCenter();
        }
        float relevanceRadiusSq = SharedScreenRelevanceRadius * SharedScreenRelevanceRadius;

        // Heroes (all 4 slots always included)
        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            SimHeroState h = simulation.Heroes[i];
            bool connected = i < slotConnected.Length && slotConnected[i];
            float holdSec = i < slotDisconnectHoldSeconds.Length ? slotDisconnectHoldSeconds[i] : 0.0f;

            HeroSnapshotFlags hFlags = HeroSnapshotFlags.None;
            if (h.IsActive) hFlags |= HeroSnapshotFlags.Occupied;
            if (h.IsAlive) hFlags |= HeroSnapshotFlags.Alive;
            if (connected) hFlags |= HeroSnapshotFlags.Connected;
            if (h.IsMoving) hFlags |= HeroSnapshotFlags.Moving;
            if (h.IsStoneForm) hFlags |= HeroSnapshotFlags.StoneForm;
            if (h.HasSoulAnkh) hFlags |= HeroSnapshotFlags.HasSoulAnkh;
            if (simulation.HexedHeroSlot == i) hFlags |= HeroSnapshotFlags.Hexed;
            if (h.HeroClass == HeroClass.Malachar && h.IsInPlay && h.IsShoulderImpDetached)
            {
                hFlags |= HeroSnapshotFlags.ShoulderImpDetached;
            }
            if (h.HasReachedExit) hFlags |= HeroSnapshotFlags.ReachedExit;

            Heroes[i] = new HeroSnapshot
            {
                SlotIndex = (byte)i,
                Flags = hFlags,
                HeroClass = h.HeroClass,
                DisconnectHoldSeconds = holdSec,
                Position = h.Position,
                AimDirection = h.AimDirection,
                Health = h.Health,
                MaxHealth = h.MaxHealth,
                Magic = h.Magic,
                MaxMagic = h.MaxMagic,
                Stamina = h.Stamina,
                MaxStamina = h.MaxStamina,
                Score = h.Score,
                Gold = h.Gold,
                Keys = (byte)Math.Clamp(h.Keys, 0, byte.MaxValue),
                Potions = (byte)Math.Clamp(h.Potions, 0, byte.MaxValue),
                BonusCarryCapacity = (byte)Math.Clamp(h.BonusCarryCapacity, 0, byte.MaxValue),
                AttackPoseTimer = h.AttackPoseTimer,
                MeleeSwingTimer = h.MeleeSwingTimer,
                MeleeSwingDuration = h.MeleeSwingDuration,
                MeleeSwingDirection = h.MeleeSwingDirection,
                BloodrageTimer = h.BloodrageTimer,
                ShadowstepTimer = h.ShadowstepTimer,
                SanctuaryDrainPauseTimer = h.SanctuaryDrainPauseTimer,
                RegenShimmerTimer = h.RegenShimmerTimer,
                WalkTime = h.WalkTime,
                ShadowCloakTimer = h.ShadowCloakTimer,
                AegisWardTimer = h.AegisWardTimer,
                StenchCharmTimer = h.StenchCharmTimer,
                MirrorRuneTimer = h.MirrorRuneTimer,
                BlinkStoneTimer = h.BlinkStoneTimer,
                InfernoSigilTimer = h.InfernoSigilTimer,
                IronbarkStacks = (byte)Math.Clamp(h.IronbarkStacks, 0, byte.MaxValue),
                ArcaneStacks = (byte)Math.Clamp(h.ArcaneStacks, 0, byte.MaxValue),
                OgresStacks = (byte)Math.Clamp(h.OgresStacks, 0, byte.MaxValue),
                QuicksilverStacks = (byte)Math.Clamp(h.QuicksilverStacks, 0, byte.MaxValue),
                BerserkersStacks = (byte)Math.Clamp(h.BerserkersStacks, 0, byte.MaxValue),
                MulesSatchelStacks = (byte)Math.Clamp(h.MulesSatchelStacks, 0, byte.MaxValue),
                ShoulderImpPosition = h.ShoulderImpPosition,
            };
        }

        // Enemies (relevance culled, but BoneDragon & Reaper are always included for HUD/audio)
        bool bossActive = false;
        Enemies.Clear();
        IReadOnlyList<SimEnemyState> enemies = simulation.Enemies.Enemies;
        for (int i = 0; i < enemies.Count && Enemies.Count < MaxSnapshotEnemies; i++)
        {
            SimEnemyState e = enemies[i];
            if (!e.IsAlive)
            {
                continue;
            }

            bool alwaysInclude = e.Kind == EnemyKind.BoneDragon || e.Kind == EnemyKind.Reaper;
            if (e.Kind == EnemyKind.BoneDragon)
            {
                bossActive = true;
            }

            if (!alwaysInclude && e.Position.DistanceSquaredTo(relevanceCenter) > relevanceRadiusSq)
            {
                continue;
            }

            EnemySnapshotFlags eFlags = EnemySnapshotFlags.None;
            if (e.IsMoving) eFlags |= EnemySnapshotFlags.Moving;
            if (e.IsInvisible) eFlags |= EnemySnapshotFlags.Invisible;
            if (e.IsPetrified) eFlags |= EnemySnapshotFlags.Petrified;
            if (e.Venom.IsActive) eFlags |= EnemySnapshotFlags.HasVenom;
            if (e.AttackPoseTimer > 0.0f) eFlags |= EnemySnapshotFlags.AttackPose;

            Enemies.Add(new EnemySnapshot
            {
                Id = e.Id,
                Kind = e.Kind,
                Tier = (byte)Math.Clamp(e.Tier, 1, 3),
                Position = e.Position,
                FacingDirection = e.FacingDirection,
                Health = e.Health,
                MaxHealth = e.MaxHealth,
                Flags = eFlags,
                AttachedHeroSlot = (sbyte)Math.Clamp(e.AttachedHeroSlot, -1, GameSimulation.MaxPlayers - 1),
                WalkTime = e.WalkTime,
                OrbitAngle = e.OrbitAngle,
            });
        }

        // Generators
        Generators.Clear();
        IReadOnlyList<SimGeneratorState> generators = simulation.Generators.Generators;
        for (int i = 0; i < generators.Count && Generators.Count < MaxSnapshotGenerators; i++)
        {
            SimGeneratorState g = generators[i];
            if (!g.IsAlive)
            {
                continue;
            }

            if (g.Position.DistanceSquaredTo(relevanceCenter) > relevanceRadiusSq)
            {
                continue;
            }

            Generators.Add(new GeneratorSnapshot
            {
                Id = g.Id,
                Kind = g.Kind,
                Tier = (byte)Math.Clamp(g.Tier, 1, 3),
                Position = g.Position,
                TierHealth = g.TierHealth,
                MaxTierHealth = g.MaxTierHealth,
            });
        }

        // Projectiles
        Projectiles.Clear();
        IReadOnlyList<SimProjectile> projectiles = simulation.Projectiles.Projectiles;
        for (int i = 0; i < projectiles.Count && Projectiles.Count < MaxSnapshotProjectiles; i++)
        {
            SimProjectile p = projectiles[i];
            if (!p.IsActive)
            {
                continue;
            }

            if (p.Position.DistanceSquaredTo(relevanceCenter) > relevanceRadiusSq)
            {
                continue;
            }

            Projectiles.Add(new ProjectileSnapshot
            {
                Id = p.Id,
                Kind = p.Kind,
                OwnerKind = p.OwnerKind,
                OwnerSlot = (sbyte)Math.Clamp(p.OwnerSlot, -1, GameSimulation.MaxPlayers - 1),
                Position = p.Position,
                Velocity = p.Velocity,
                Height = p.Height,
                IsLobbed = p.IsLobbed,
            });
        }

        // Imp Turrets
        ImpTurrets.Clear();
        IReadOnlyList<SimImpTurret> turrets = simulation.Potions.ImpTurrets;
        for (int i = 0; i < turrets.Count && ImpTurrets.Count < MaxSnapshotTurrets; i++)
        {
            SimImpTurret t = turrets[i];
            if (!t.IsActive)
            {
                continue;
            }

            ImpTurrets.Add(new ImpTurretSnapshot
            {
                Id = t.Id,
                OwnerSlot = (byte)Math.Clamp(t.OwnerSlot, 0, GameSimulation.MaxPlayers - 1),
                Position = t.Position,
                FacingDirection = t.FacingDirection,
                RemainingDuration = t.RemainingDuration,
            });
        }

        // Pickups
        Pickups.Clear();
        IReadOnlyList<SimFloorPickup> pickups = simulation.Potions.FloorPickups;
        for (int i = 0; i < pickups.Count && Pickups.Count < MaxSnapshotPickups; i++)
        {
            SimFloorPickup pk = pickups[i];
            if (!pk.IsActive)
            {
                continue;
            }

            if (pk.Position.DistanceSquaredTo(relevanceCenter) > relevanceRadiusSq)
            {
                continue;
            }

            Pickups.Add(new PickupSnapshot
            {
                Id = pk.Id,
                Kind = pk.Kind,
                Position = pk.Position,
            });
        }

        // Soul Stones (all 4 slots always included)
        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            SimSoulStone s = simulation.SoulStones[i];
            SimHeroState hero = simulation.Heroes[i];
            int reviveCost = GameSimulation.CoopReviveBaseScoreCost
                + GameSimulation.CoopReviveEscalationCost * hero.LevelReviveCount;
            SoulStones[i] = new SoulStoneSnapshot
            {
                OwnerSlot = (byte)i,
                IsActive = s.IsActive,
                IsDisconnectedHold = s.IsDisconnectedHold,
                Position = s.Position,
                ReviveProgress = s.ReviveProgress,
                ReviveCost = reviveCost,
            };
        }

        // Global flags
        WorldSnapshotFlags flags = WorldSnapshotFlags.None;
        if (bossActive) flags |= WorldSnapshotFlags.BossActive;
        if (simulation.CurrentMap != null && simulation.CurrentMap.IsBossFloor && !simulation.CurrentMap.IsExitLocked)
        {
            flags |= WorldSnapshotFlags.BossDefeated;
        }
        if (simulation.IsRunOver) flags |= WorldSnapshotFlags.MatchOver;
        if (simulation.IsCampaignVictoryPromptActive) flags |= WorldSnapshotFlags.CampaignVictoryPrompt;
        if (isPausedBetweenFloors) flags |= WorldSnapshotFlags.BetweenFloorsPause;
        if (simulation.FriendlyFireEnabled) flags |= WorldSnapshotFlags.FriendlyFire;
        if (simulation.IsRunVictoryComplete) flags |= WorldSnapshotFlags.RunVictoryComplete;
        Flags = flags;

        // Dynamic dungeon mutations
        simulation.CaptureDungeonMutations(DungeonMutations);
    }

    /// <summary>
    /// Serializes this snapshot into <paramref name="w"/> with message header <see cref="NetMessageType.WorldSnapshot"/>.
    /// </summary>
    public void WriteTo(NetPacketWriter w)
    {
        w.WriteByte((byte)NetMessageType.WorldSnapshot);
        w.WriteUInt32(SnapshotSeq);
        w.WriteUInt32(HostTick);
        w.WriteInt32(FloorNumber);
        w.WriteBool(IsTreasureRoom);
        w.WriteSingle(TreasureTimer);
        w.WriteSingle(FloorElapsed);
        w.WriteByte((byte)Flags);
        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            w.WriteUInt32(LastProcessedInputSeq[i]);
        }

        w.WriteInt32(DungeonMutationVersion);

        // Heroes (4 fixed slots)
        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            HeroSnapshot h = Heroes[i];
            w.WriteUInt16((ushort)h.Flags);
            if (!h.IsOccupied)
            {
                continue;
            }

            w.WriteByte((byte)h.HeroClass);
            w.WriteSingle(h.DisconnectHoldSeconds);
            w.WriteVector2(h.Position);
            w.WriteVector2(h.AimDirection);
            w.WriteInt32(h.Health);
            w.WriteInt32(h.MaxHealth);
            w.WriteSingle(h.Magic);
            w.WriteSingle(h.MaxMagic);
            w.WriteSingle(h.Stamina);
            w.WriteSingle(h.MaxStamina);
            w.WriteInt32(h.Score);
            w.WriteInt32(h.Gold);
            w.WriteByte(h.Keys);
            w.WriteByte(h.Potions);
            w.WriteByte(h.BonusCarryCapacity);

            w.WriteSingle(h.AttackPoseTimer);
            w.WriteSingle(h.MeleeSwingTimer);
            w.WriteSingle(h.MeleeSwingDuration);
            w.WriteVector2(h.MeleeSwingDirection);
            w.WriteSingle(h.BloodrageTimer);
            w.WriteSingle(h.ShadowstepTimer);
            w.WriteSingle(h.SanctuaryDrainPauseTimer);
            w.WriteSingle(h.RegenShimmerTimer);
            w.WriteSingle(h.WalkTime);

            AmuletTimerMask amuletMask = AmuletTimerMask.None;
            if (h.ShadowCloakTimer > 0.0f) amuletMask |= AmuletTimerMask.ShadowCloak;
            if (h.AegisWardTimer > 0.0f) amuletMask |= AmuletTimerMask.AegisWard;
            if (h.StenchCharmTimer > 0.0f) amuletMask |= AmuletTimerMask.StenchCharm;
            if (h.MirrorRuneTimer > 0.0f) amuletMask |= AmuletTimerMask.MirrorRune;
            if (h.BlinkStoneTimer > 0.0f) amuletMask |= AmuletTimerMask.BlinkStone;
            if (h.InfernoSigilTimer > 0.0f) amuletMask |= AmuletTimerMask.InfernoSigil;
            w.WriteByte((byte)amuletMask);

            if ((amuletMask & AmuletTimerMask.ShadowCloak) != 0) w.WriteSingle(h.ShadowCloakTimer);
            if ((amuletMask & AmuletTimerMask.AegisWard) != 0) w.WriteSingle(h.AegisWardTimer);
            if ((amuletMask & AmuletTimerMask.StenchCharm) != 0) w.WriteSingle(h.StenchCharmTimer);
            if ((amuletMask & AmuletTimerMask.MirrorRune) != 0) w.WriteSingle(h.MirrorRuneTimer);
            if ((amuletMask & AmuletTimerMask.BlinkStone) != 0) w.WriteSingle(h.BlinkStoneTimer);
            if ((amuletMask & AmuletTimerMask.InfernoSigil) != 0) w.WriteSingle(h.InfernoSigilTimer);

            w.WriteByte(h.IronbarkStacks);
            w.WriteByte(h.ArcaneStacks);
            w.WriteByte(h.OgresStacks);
            w.WriteByte(h.QuicksilverStacks);
            w.WriteByte(h.BerserkersStacks);
            w.WriteByte(h.MulesSatchelStacks);

            if (h.IsShoulderImpDetached)
            {
                w.WriteVector2(h.ShoulderImpPosition);
            }
        }

        // Enemies (quantized compact packing to stay well under ENet MTU even in heavy hordes)
        int enemyCount = Math.Min(Enemies.Count, MaxSnapshotEnemies);
        w.WriteUInt16((ushort)enemyCount);
        for (int i = 0; i < enemyCount; i++)
        {
            EnemySnapshot e = Enemies[i];
            w.WriteUInt32(e.Id);
            w.WriteByte((byte)e.Kind);
            w.WriteByte(e.Tier);
            WriteQuantizedPos(w, e.Position);
            WriteQuantizedDir(w, e.FacingDirection);
            w.WriteUInt16((ushort)Math.Clamp(e.Health, 0, ushort.MaxValue));
            w.WriteUInt16((ushort)Math.Clamp(e.MaxHealth, 1, ushort.MaxValue));
            w.WriteByte((byte)e.Flags);
            w.WriteSByte(e.AttachedHeroSlot);
            w.WriteByte(QuantizeAngle(e.WalkTime));
            w.WriteByte(QuantizeAngle(e.OrbitAngle));
        }

        // Generators
        int genCount = Math.Min(Generators.Count, MaxSnapshotGenerators);
        w.WriteUInt16((ushort)genCount);
        for (int i = 0; i < genCount; i++)
        {
            GeneratorSnapshot g = Generators[i];
            w.WriteUInt32(g.Id);
            w.WriteByte((byte)g.Kind);
            w.WriteByte(g.Tier);
            WriteQuantizedPos(w, g.Position);
            w.WriteUInt16((ushort)Math.Clamp(g.TierHealth, 0, ushort.MaxValue));
            w.WriteUInt16((ushort)Math.Clamp(g.MaxTierHealth, 1, ushort.MaxValue));
        }

        // Projectiles
        int projCount = Math.Min(Projectiles.Count, MaxSnapshotProjectiles);
        w.WriteUInt16((ushort)projCount);
        for (int i = 0; i < projCount; i++)
        {
            ProjectileSnapshot p = Projectiles[i];
            w.WriteUInt32(p.Id);
            w.WriteByte((byte)p.Kind);
            w.WriteByte((byte)p.OwnerKind);
            w.WriteSByte(p.OwnerSlot);
            WriteQuantizedPos(w, p.Position);
            WriteQuantizedVel(w, p.Velocity);
            w.WriteInt16(QuantizeFloatToShort(p.Height, PosQuantizeScale));
            w.WriteBool(p.IsLobbed);
        }

        // Imp Turrets
        int turretCount = Math.Min(ImpTurrets.Count, MaxSnapshotTurrets);
        w.WriteByte((byte)turretCount);
        for (int i = 0; i < turretCount; i++)
        {
            ImpTurretSnapshot t = ImpTurrets[i];
            w.WriteUInt32(t.Id);
            w.WriteByte(t.OwnerSlot);
            WriteQuantizedPos(w, t.Position);
            WriteQuantizedDir(w, t.FacingDirection);
            w.WriteUInt16((ushort)Math.Clamp((int)MathF.Round(t.RemainingDuration * 100.0f), 0, ushort.MaxValue));
        }

        // Pickups
        int pickupCount = Math.Min(Pickups.Count, MaxSnapshotPickups);
        w.WriteUInt16((ushort)pickupCount);
        for (int i = 0; i < pickupCount; i++)
        {
            PickupSnapshot pk = Pickups[i];
            w.WriteUInt32(pk.Id);
            w.WriteByte((byte)pk.Kind);
            WriteQuantizedPos(w, pk.Position);
        }

        // Soul Stones (4 fixed slots)
        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            SoulStoneSnapshot s = SoulStones[i];
            byte stoneMask = (byte)((s.IsActive ? 1 : 0) | (s.IsDisconnectedHold ? 2 : 0));
            w.WriteByte(stoneMask);
            if (!s.IsActive)
            {
                continue;
            }

            w.WriteVector2(s.Position);
            w.WriteSingle(s.ReviveProgress);
            w.WriteInt32(s.ReviveCost);
        }

        // Dynamic Dungeon Mutations
        WriteDungeonMutations(w, DungeonMutations);
    }

    /// <summary>
    /// Bounds-checked deserialization of a <see cref="WorldSnapshot"/> packet.
    /// Never throws on malformed or truncated payloads.
    /// </summary>
    public static bool TryReadFrom(ReadOnlySpan<byte> payload, out WorldSnapshot snapshot)
    {
        snapshot = new WorldSnapshot();
        NetPacketReader r = new(payload);

        if (!r.TryReadByte(out byte type) || type != (byte)NetMessageType.WorldSnapshot)
        {
            return false;
        }

        if (!r.TryReadUInt32(out uint seq)
            || !r.TryReadUInt32(out uint hostTick)
            || !r.TryReadInt32(out int floorNumber)
            || !r.TryReadBool(out bool isTreasureRoom)
            || !r.TryReadSingle(out float treasureTimer)
            || !r.TryReadSingle(out float floorElapsed)
            || !r.TryReadByte(out byte flagsByte))
        {
            return false;
        }

        snapshot.SnapshotSeq = seq;
        snapshot.HostTick = hostTick;
        snapshot.FloorNumber = Math.Max(1, floorNumber);
        snapshot.IsTreasureRoom = isTreasureRoom;
        snapshot.TreasureTimer = float.IsFinite(treasureTimer) ? MathF.Max(0.0f, treasureTimer) : 0.0f;
        snapshot.FloorElapsed = float.IsFinite(floorElapsed) ? MathF.Max(0.0f, floorElapsed) : 0.0f;
        snapshot.Flags = (WorldSnapshotFlags)flagsByte;

        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            if (!r.TryReadUInt32(out uint ackSeq))
            {
                return false;
            }

            snapshot.LastProcessedInputSeq[i] = ackSeq;
        }

        if (!r.TryReadInt32(out int mutationVersion))
        {
            return false;
        }

        snapshot.DungeonMutationVersion = mutationVersion;

        // Heroes
        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            if (!r.TryReadUInt16(out ushort hFlagsRaw))
            {
                return false;
            }

            HeroSnapshot h = new()
            {
                SlotIndex = (byte)i,
                Flags = (HeroSnapshotFlags)hFlagsRaw,
            };

            if (h.IsOccupied)
            {
                if (!r.TryReadByte(out byte heroClassByte)
                    || !r.TryReadSingle(out float holdSec)
                    || !r.TryReadVector2(out Vector2 pos)
                    || !r.TryReadVector2(out Vector2 aim)
                    || !r.TryReadInt32(out int hp)
                    || !r.TryReadInt32(out int maxHp)
                    || !r.TryReadSingle(out float magic)
                    || !r.TryReadSingle(out float maxMagic)
                    || !r.TryReadSingle(out float stamina)
                    || !r.TryReadSingle(out float maxStamina)
                    || !r.TryReadInt32(out int score)
                    || !r.TryReadInt32(out int gold)
                    || !r.TryReadByte(out byte keys)
                    || !r.TryReadByte(out byte potions)
                    || !r.TryReadByte(out byte bonusCarry)
                    || !r.TryReadSingle(out float attackPose)
                    || !r.TryReadSingle(out float meleeSwing)
                    || !r.TryReadSingle(out float meleeDuration)
                    || !r.TryReadVector2(out Vector2 meleeDir)
                    || !r.TryReadSingle(out float bloodrage)
                    || !r.TryReadSingle(out float shadowstep)
                    || !r.TryReadSingle(out float sanctuaryDrainPause)
                    || !r.TryReadSingle(out float regenShimmer)
                    || !r.TryReadSingle(out float walkTime)
                    || !r.TryReadByte(out byte amuletMaskByte))
                {
                    return false;
                }

                AmuletTimerMask amuletMask = (AmuletTimerMask)amuletMaskByte;
                float shadowCloak = 0.0f;
                float aegisWard = 0.0f;
                float stenchCharm = 0.0f;
                float mirrorRune = 0.0f;
                float blinkStone = 0.0f;
                float infernoSigil = 0.0f;

                if ((amuletMask & AmuletTimerMask.ShadowCloak) != 0 && !r.TryReadSingle(out shadowCloak)) return false;
                if ((amuletMask & AmuletTimerMask.AegisWard) != 0 && !r.TryReadSingle(out aegisWard)) return false;
                if ((amuletMask & AmuletTimerMask.StenchCharm) != 0 && !r.TryReadSingle(out stenchCharm)) return false;
                if ((amuletMask & AmuletTimerMask.MirrorRune) != 0 && !r.TryReadSingle(out mirrorRune)) return false;
                if ((amuletMask & AmuletTimerMask.BlinkStone) != 0 && !r.TryReadSingle(out blinkStone)) return false;
                if ((amuletMask & AmuletTimerMask.InfernoSigil) != 0 && !r.TryReadSingle(out infernoSigil)) return false;

                if (!r.TryReadByte(out byte ironbark)
                    || !r.TryReadByte(out byte arcane)
                    || !r.TryReadByte(out byte ogres)
                    || !r.TryReadByte(out byte quicksilver)
                    || !r.TryReadByte(out byte berserkers)
                    || !r.TryReadByte(out byte satchel))
                {
                    return false;
                }

                Vector2 impPos = pos;
                if (h.IsShoulderImpDetached && !r.TryReadVector2(out impPos))
                {
                    return false;
                }

                h.HeroClass = NetProtocol.SanitizeHeroClass(heroClassByte);
                h.DisconnectHoldSeconds = SanitizeNonNeg(holdSec);
                h.Position = SanitizeVec(pos);
                h.AimDirection = SanitizeVec(aim);
                h.Health = Math.Max(0, hp);
                h.MaxHealth = Math.Max(1, maxHp);
                h.MaxMagic = MathF.Max(1.0f, SanitizeNonNeg(maxMagic));
                h.Magic = Math.Clamp(SanitizeNonNeg(magic), 0.0f, h.MaxMagic);
                h.MaxStamina = MathF.Max(1.0f, SanitizeNonNeg(maxStamina));
                h.Stamina = Math.Clamp(SanitizeNonNeg(stamina), 0.0f, h.MaxStamina);
                h.Score = Math.Max(0, score);
                h.Gold = Math.Max(0, gold);
                h.Keys = keys;
                h.Potions = potions;
                h.BonusCarryCapacity = bonusCarry;
                h.AttackPoseTimer = SanitizeNonNeg(attackPose);
                h.MeleeSwingTimer = SanitizeNonNeg(meleeSwing);
                h.MeleeSwingDuration = SanitizeNonNeg(meleeDuration);
                h.MeleeSwingDirection = SanitizeVec(meleeDir);
                h.BloodrageTimer = SanitizeNonNeg(bloodrage);
                h.ShadowstepTimer = SanitizeNonNeg(shadowstep);
                h.SanctuaryDrainPauseTimer = SanitizeNonNeg(sanctuaryDrainPause);
                h.RegenShimmerTimer = SanitizeNonNeg(regenShimmer);
                h.WalkTime = float.IsFinite(walkTime) ? walkTime : 0.0f;
                h.ShadowCloakTimer = SanitizeNonNeg(shadowCloak);
                h.AegisWardTimer = SanitizeNonNeg(aegisWard);
                h.StenchCharmTimer = SanitizeNonNeg(stenchCharm);
                h.MirrorRuneTimer = SanitizeNonNeg(mirrorRune);
                h.BlinkStoneTimer = SanitizeNonNeg(blinkStone);
                h.InfernoSigilTimer = SanitizeNonNeg(infernoSigil);
                h.IronbarkStacks = ironbark;
                h.ArcaneStacks = arcane;
                h.OgresStacks = ogres;
                h.QuicksilverStacks = quicksilver;
                h.BerserkersStacks = berserkers;
                h.MulesSatchelStacks = satchel;
                h.ShoulderImpPosition = SanitizeVec(impPos);
            }

            snapshot.Heroes[i] = h;
        }

        // Enemies
        if (!r.TryReadUInt16(out ushort enemyCount) || enemyCount > MaxSnapshotEnemies)
        {
            return false;
        }

        for (int i = 0; i < enemyCount; i++)
        {
            if (!r.TryReadUInt32(out uint id)
                || !r.TryReadByte(out byte kindByte)
                || !r.TryReadByte(out byte tier)
                || !TryReadQuantizedPos(ref r, out Vector2 pos)
                || !TryReadQuantizedDir(ref r, out Vector2 facing)
                || !r.TryReadUInt16(out ushort hp)
                || !r.TryReadUInt16(out ushort maxHp)
                || !r.TryReadByte(out byte eFlagsByte)
                || !r.TryReadSByte(out sbyte attachedSlot)
                || !r.TryReadByte(out byte walkAngleByte)
                || !r.TryReadByte(out byte orbitAngleByte))
            {
                return false;
            }

            snapshot.Enemies.Add(new EnemySnapshot
            {
                Id = id,
                Kind = kindByte <= (byte)EnemyKind.BoneDragon ? (EnemyKind)kindByte : EnemyKind.Ghoul,
                Tier = (byte)Math.Clamp((int)tier, 1, 3),
                Position = pos,
                FacingDirection = facing,
                Health = hp,
                MaxHealth = Math.Max(1, (int)maxHp),
                Flags = (EnemySnapshotFlags)eFlagsByte,
                AttachedHeroSlot = (sbyte)Math.Clamp((int)attachedSlot, -1, GameSimulation.MaxPlayers - 1),
                WalkTime = walkAngleByte * InvAngleQuantizeScale,
                OrbitAngle = orbitAngleByte * InvAngleQuantizeScale,
            });
        }

        // Generators
        if (!r.TryReadUInt16(out ushort genCount) || genCount > MaxSnapshotGenerators)
        {
            return false;
        }

        for (int i = 0; i < genCount; i++)
        {
            if (!r.TryReadUInt32(out uint id)
                || !r.TryReadByte(out byte kindByte)
                || !r.TryReadByte(out byte tier)
                || !TryReadQuantizedPos(ref r, out Vector2 pos)
                || !r.TryReadUInt16(out ushort tierHp)
                || !r.TryReadUInt16(out ushort maxTierHp))
            {
                return false;
            }

            snapshot.Generators.Add(new GeneratorSnapshot
            {
                Id = id,
                Kind = kindByte <= (byte)GeneratorKind.BlackObelisk ? (GeneratorKind)kindByte : GeneratorKind.BonePile,
                Tier = (byte)Math.Clamp((int)tier, 1, 3),
                Position = pos,
                TierHealth = tierHp,
                MaxTierHealth = Math.Max(1, (int)maxTierHp),
            });
        }

        // Projectiles
        if (!r.TryReadUInt16(out ushort projCount) || projCount > MaxSnapshotProjectiles)
        {
            return false;
        }

        for (int i = 0; i < projCount; i++)
        {
            if (!r.TryReadUInt32(out uint id)
                || !r.TryReadByte(out byte kindByte)
                || !r.TryReadByte(out byte ownerKindByte)
                || !r.TryReadSByte(out sbyte ownerSlot)
                || !TryReadQuantizedPos(ref r, out Vector2 pos)
                || !TryReadQuantizedVel(ref r, out Vector2 vel)
                || !r.TryReadInt16(out short qHeight)
                || !r.TryReadBool(out bool isLobbed))
            {
                return false;
            }

            snapshot.Projectiles.Add(new ProjectileSnapshot
            {
                Id = id,
                Kind = kindByte <= (byte)ProjectileKind.StarlightBolt ? (ProjectileKind)kindByte : ProjectileKind.TuskSpear,
                OwnerKind = ownerKindByte <= (byte)ProjectileOwnerKind.ImpTurret ? (ProjectileOwnerKind)ownerKindByte : ProjectileOwnerKind.Hero,
                OwnerSlot = (sbyte)Math.Clamp((int)ownerSlot, -1, GameSimulation.MaxPlayers - 1),
                Position = pos,
                Velocity = vel,
                Height = qHeight * InvPosQuantizeScale,
                IsLobbed = isLobbed,
            });
        }

        // Imp Turrets
        if (!r.TryReadByte(out byte turretCount) || turretCount > MaxSnapshotTurrets)
        {
            return false;
        }

        for (int i = 0; i < turretCount; i++)
        {
            if (!r.TryReadUInt32(out uint id)
                || !r.TryReadByte(out byte ownerSlot)
                || !TryReadQuantizedPos(ref r, out Vector2 pos)
                || !TryReadQuantizedDir(ref r, out Vector2 facing)
                || !r.TryReadUInt16(out ushort qRemaining))
            {
                return false;
            }

            snapshot.ImpTurrets.Add(new ImpTurretSnapshot
            {
                Id = id,
                OwnerSlot = (byte)Math.Clamp((int)ownerSlot, 0, GameSimulation.MaxPlayers - 1),
                Position = pos,
                FacingDirection = facing,
                RemainingDuration = qRemaining * 0.01f,
            });
        }

        // Pickups
        if (!r.TryReadUInt16(out ushort pickupCount) || pickupCount > MaxSnapshotPickups)
        {
            return false;
        }

        for (int i = 0; i < pickupCount; i++)
        {
            if (!r.TryReadUInt32(out uint id)
                || !r.TryReadByte(out byte kindByte)
                || !TryReadQuantizedPos(ref r, out Vector2 pos))
            {
                return false;
            }

            snapshot.Pickups.Add(new PickupSnapshot
            {
                Id = id,
                Kind = kindByte <= (byte)FloorPickupKind.SoulAnkh ? (FloorPickupKind)kindByte : FloorPickupKind.GoldHoard,
                Position = pos,
            });
        }

        // Soul Stones
        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            if (!r.TryReadByte(out byte stoneMask))
            {
                return false;
            }

            bool isActive = (stoneMask & 1) != 0;
            bool isHold = (stoneMask & 2) != 0;
            SoulStoneSnapshot s = new()
            {
                OwnerSlot = (byte)i,
                IsActive = isActive,
                IsDisconnectedHold = isHold,
            };

            if (isActive)
            {
                if (!r.TryReadVector2(out Vector2 pos)
                    || !r.TryReadSingle(out float progress)
                    || !r.TryReadInt32(out int cost))
                {
                    return false;
                }

                s.Position = SanitizeVec(pos);
                s.ReviveProgress = float.IsFinite(progress) ? Math.Clamp(progress, 0.0f, 1.0f) : 0.0f;
                s.ReviveCost = Math.Max(0, cost);
            }

            snapshot.SoulStones[i] = s;
        }

        // Dynamic Dungeon Mutations
        if (!TryReadDungeonMutations(ref r, snapshot.DungeonMutations))
        {
            return false;
        }

        return true;
    }

    public static void WriteDungeonMutations(NetPacketWriter w, DungeonMutationState mutations)
    {
        w.WriteInt32(mutations.Version);
        w.WriteBool(mutations.IsExitUnlocked);

        int doorCount = Math.Min(mutations.UnlockedDoorGroups.Count, MaxSnapshotMutations);
        w.WriteByte((byte)doorCount);
        for (int i = 0; i < doorCount; i++)
        {
            w.WriteInt32(mutations.UnlockedDoorGroups[i]);
        }

        int crackedCount = Math.Min(mutations.BrokenCrackedWalls.Count, MaxSnapshotMutations);
        w.WriteByte((byte)crackedCount);
        for (int i = 0; i < crackedCount; i++)
        {
            Vector2I cell = mutations.BrokenCrackedWalls[i];
            w.WriteInt16((short)Math.Clamp(cell.X, short.MinValue, short.MaxValue));
            w.WriteInt16((short)Math.Clamp(cell.Y, short.MinValue, short.MaxValue));
        }

        int secretCount = Math.Min(mutations.RevealedSecretWalls.Count, MaxSnapshotMutations);
        w.WriteByte((byte)secretCount);
        for (int i = 0; i < secretCount; i++)
        {
            Vector2I cell = mutations.RevealedSecretWalls[i];
            w.WriteInt16((short)Math.Clamp(cell.X, short.MinValue, short.MaxValue));
            w.WriteInt16((short)Math.Clamp(cell.Y, short.MinValue, short.MaxValue));
        }
    }

    public static bool TryReadDungeonMutations(ref NetPacketReader r, DungeonMutationState target)
    {
        target.Clear();
        if (!r.TryReadInt32(out int version) || !r.TryReadBool(out bool exitUnlocked))
        {
            return false;
        }

        target.Version = version;
        target.IsExitUnlocked = exitUnlocked;

        if (!r.TryReadByte(out byte doorCount) || doorCount > MaxSnapshotMutations)
        {
            return false;
        }

        for (int i = 0; i < doorCount; i++)
        {
            if (!r.TryReadInt32(out int groupId))
            {
                return false;
            }

            target.UnlockedDoorGroups.Add(groupId);
        }

        if (!r.TryReadByte(out byte crackedCount) || crackedCount > MaxSnapshotMutations)
        {
            return false;
        }

        for (int i = 0; i < crackedCount; i++)
        {
            if (!r.TryReadInt16(out short x) || !r.TryReadInt16(out short z))
            {
                return false;
            }

            target.BrokenCrackedWalls.Add(new Vector2I(x, z));
        }

        if (!r.TryReadByte(out byte secretCount) || secretCount > MaxSnapshotMutations)
        {
            return false;
        }

        for (int i = 0; i < secretCount; i++)
        {
            if (!r.TryReadInt16(out short x) || !r.TryReadInt16(out short z))
            {
                return false;
            }

            target.RevealedSecretWalls.Add(new Vector2I(x, z));
        }

        return true;
    }

    private static float SanitizeNonNeg(float v) => float.IsFinite(v) ? MathF.Max(0.0f, v) : 0.0f;

    private static Vector2 SanitizeVec(Vector2 v) => new(
        float.IsFinite(v.X) ? v.X : 0.0f,
        float.IsFinite(v.Y) ? v.Y : 0.0f);

    private static short QuantizeFloatToShort(float value, float scale)
    {
        if (!float.IsFinite(value))
        {
            return 0;
        }

        float scaled = MathF.Round(value * scale);
        return (short)Math.Clamp(scaled, short.MinValue, short.MaxValue);
    }

    private static void WriteQuantizedPos(NetPacketWriter w, Vector2 pos)
    {
        w.WriteInt16(QuantizeFloatToShort(pos.X, PosQuantizeScale));
        w.WriteInt16(QuantizeFloatToShort(pos.Y, PosQuantizeScale));
    }

    private static bool TryReadQuantizedPos(ref NetPacketReader r, out Vector2 pos)
    {
        if (!r.TryReadInt16(out short qx) || !r.TryReadInt16(out short qy))
        {
            pos = Vector2.Zero;
            return false;
        }

        pos = new Vector2(qx * InvPosQuantizeScale, qy * InvPosQuantizeScale);
        return true;
    }

    private static void WriteQuantizedVel(NetPacketWriter w, Vector2 vel)
    {
        w.WriteInt16(QuantizeFloatToShort(vel.X, VelQuantizeScale));
        w.WriteInt16(QuantizeFloatToShort(vel.Y, VelQuantizeScale));
    }

    private static bool TryReadQuantizedVel(ref NetPacketReader r, out Vector2 vel)
    {
        if (!r.TryReadInt16(out short qx) || !r.TryReadInt16(out short qy))
        {
            vel = Vector2.Zero;
            return false;
        }

        vel = new Vector2(qx * InvVelQuantizeScale, qy * InvVelQuantizeScale);
        return true;
    }

    private static void WriteQuantizedDir(NetPacketWriter w, Vector2 dir)
    {
        Vector2 norm = dir.LengthSquared() > 0.0001f ? dir.Normalized() : Vector2.Right;
        sbyte qx = (sbyte)Math.Clamp((int)MathF.Round(norm.X * DirQuantizeScale), -127, 127);
        sbyte qy = (sbyte)Math.Clamp((int)MathF.Round(norm.Y * DirQuantizeScale), -127, 127);
        w.WriteSByte(qx);
        w.WriteSByte(qy);
    }

    private static bool TryReadQuantizedDir(ref NetPacketReader r, out Vector2 dir)
    {
        if (!r.TryReadSByte(out sbyte qx) || !r.TryReadSByte(out sbyte qy))
        {
            dir = Vector2.Right;
            return false;
        }

        Vector2 raw = new(qx * InvDirQuantizeScale, qy * InvDirQuantizeScale);
        dir = raw.LengthSquared() > 0.0001f ? raw.Normalized() : Vector2.Right;
        return true;
    }

    private static byte QuantizeAngle(float radians)
    {
        if (!float.IsFinite(radians))
        {
            return 0;
        }

        float wrapped = radians % Mathf.Tau;
        if (wrapped < 0.0f)
        {
            wrapped += Mathf.Tau;
        }

        return (byte)Math.Clamp((int)MathF.Round(wrapped * AngleQuantizeScale), 0, 255);
    }
}
