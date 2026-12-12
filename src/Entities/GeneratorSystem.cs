using System;
using System.Collections.Generic;
using ArcaneGuantlet.Core;
using ArcaneGuantlet.Levels;
using Godot;

namespace ArcaneGuantlet.Entities;

/// <summary>
/// The 6 core 3-tier enemy generators.
/// </summary>
public enum GeneratorKind : byte
{
    HauntedCrypt = 0,
    BonePile = 1,
    HellPortal = 2,
    GoblinHut = 3,
    RitualCircle = 4,
    BlackObelisk = 5,
}

/// <summary>
/// Outcome of damaging a 3-tier generator on a single hit.
/// </summary>
public enum GeneratorHitOutcome : byte
{
    None = 0,
    Damaged = 1,
    TierDown = 2,
    Destroyed = 3,
}

/// <summary>
/// Immutable design profile for a core 3-tier generator.
/// </summary>
public sealed class GeneratorProfile
{
    public GeneratorKind Kind { get; }
    public string DisplayName { get; }
    public EnemyKind SpawnsEnemy { get; }
    public string ModelPath { get; }
    public float CollisionRadius { get; }
    public int BaseTierHealth { get; }
    public float BaseSpawnInterval { get; }
    public int MaxActiveSpawns { get; }
    public int DestroyScore { get; }
    public Color AccentColor { get; }

    public GeneratorProfile(
        GeneratorKind kind,
        string displayName,
        EnemyKind spawnsEnemy,
        string modelPath,
        float collisionRadius,
        int baseTierHealth,
        float baseSpawnInterval,
        int maxActiveSpawns,
        int destroyScore,
        Color accentColor)
    {
        Kind = kind;
        DisplayName = displayName;
        SpawnsEnemy = spawnsEnemy;
        ModelPath = modelPath;
        CollisionRadius = collisionRadius;
        BaseTierHealth = baseTierHealth;
        BaseSpawnInterval = baseSpawnInterval;
        MaxActiveSpawns = maxActiveSpawns;
        DestroyScore = destroyScore;
        AccentColor = accentColor;
    }
}

/// <summary>
/// Central pure-C# registry mapping all 6 generator kinds to their enemy types, .glb models, and tier scaling.
/// </summary>
public static class GeneratorData
{
    public const int MinTier = 1;
    public const int MaxTier = 3;

    public static readonly GeneratorProfile HauntedCrypt = new(
        kind: GeneratorKind.HauntedCrypt,
        displayName: "Haunted Crypt",
        spawnsEnemy: EnemyKind.Wraith,
        modelPath: "res://assets/models/gen_haunted_crypt.glb",
        collisionRadius: 0.92f,
        baseTierHealth: 45,
        baseSpawnInterval: 3.20f,
        maxActiveSpawns: 4,
        destroyScore: 250,
        accentColor: new Color(0.52f, 0.86f, 1.00f, 0.90f));

    public static readonly GeneratorProfile BonePile = new(
        kind: GeneratorKind.BonePile,
        displayName: "Bone Pile",
        spawnsEnemy: EnemyKind.Ghoul,
        modelPath: "res://assets/models/gen_bone_pile.glb",
        collisionRadius: 0.90f,
        baseTierHealth: 40,
        baseSpawnInterval: 2.50f,
        maxActiveSpawns: 6,
        destroyScore: 200,
        accentColor: new Color(0.84f, 0.82f, 0.72f, 0.90f));

    public static readonly GeneratorProfile HellPortal = new(
        kind: GeneratorKind.HellPortal,
        displayName: "Hell Portal",
        spawnsEnemy: EnemyKind.Hellhound,
        modelPath: "res://assets/models/gen_hell_portal.glb",
        collisionRadius: 0.96f,
        baseTierHealth: 60,
        baseSpawnInterval: 4.20f,
        maxActiveSpawns: 3,
        destroyScore: 350,
        accentColor: new Color(1.00f, 0.48f, 0.14f, 0.92f));

    public static readonly GeneratorProfile GoblinHut = new(
        kind: GeneratorKind.GoblinHut,
        displayName: "Goblin Hut",
        spawnsEnemy: EnemyKind.GoblinBomber,
        modelPath: "res://assets/models/gen_goblin_hut.glb",
        collisionRadius: 0.95f,
        baseTierHealth: 50,
        baseSpawnInterval: 4.00f,
        maxActiveSpawns: 3,
        destroyScore: 300,
        accentColor: new Color(0.96f, 0.78f, 0.28f, 0.90f));

    public static readonly GeneratorProfile RitualCircle = new(
        kind: GeneratorKind.RitualCircle,
        displayName: "Ritual Circle",
        spawnsEnemy: EnemyKind.CultistShade,
        modelPath: "res://assets/models/gen_ritual_circle.glb",
        collisionRadius: 0.92f,
        baseTierHealth: 55,
        baseSpawnInterval: 4.40f,
        maxActiveSpawns: 3,
        destroyScore: 350,
        accentColor: new Color(0.72f, 0.38f, 0.98f, 0.92f));

    public static readonly GeneratorProfile BlackObelisk = new(
        kind: GeneratorKind.BlackObelisk,
        displayName: "Black Obelisk",
        spawnsEnemy: EnemyKind.Reaper,
        modelPath: "res://assets/models/gen_black_obelisk.glb",
        collisionRadius: 0.95f,
        baseTierHealth: 75,
        baseSpawnInterval: 7.50f,
        maxActiveSpawns: 1,
        destroyScore: 500,
        accentColor: new Color(0.78f, 0.86f, 1.00f, 0.92f));

    private static readonly GeneratorProfile[] AllProfiles =
    [
        HauntedCrypt,
        BonePile,
        HellPortal,
        GoblinHut,
        RitualCircle,
        BlackObelisk,
    ];

    public static IReadOnlyList<GeneratorProfile> Profiles => AllProfiles;

    public static int ClampTier(int tier) => Math.Clamp(tier, MinTier, MaxTier);

    public static GeneratorProfile GetProfile(GeneratorKind kind)
    {
        return kind switch
        {
            GeneratorKind.HauntedCrypt => HauntedCrypt,
            GeneratorKind.BonePile => BonePile,
            GeneratorKind.HellPortal => HellPortal,
            GeneratorKind.GoblinHut => GoblinHut,
            GeneratorKind.RitualCircle => RitualCircle,
            GeneratorKind.BlackObelisk => BlackObelisk,
            _ => BonePile,
        };
    }

    public static int ComputeTierHealth(GeneratorKind kind, int tier, int playerCount = 1)
    {
        GeneratorProfile profile = GetProfile(kind);
        float mult = ClampTier(tier) switch
        {
            2 => 1.35f,
            3 => 1.75f,
            _ => 1.00f,
        };
        float partyMult = MultiplayerBalance.GetGeneratorHealthMultiplier(playerCount);
        return Math.Max(1, (int)MathF.Round(profile.BaseTierHealth * mult * partyMult));
    }

    public static float GetTierScale(int tier)
    {
        return ClampTier(tier) switch
        {
            2 => 1.12f,
            3 => 1.24f,
            _ => 1.00f,
        };
    }

    public static Color GetTierGlowColor(int tier)
    {
        return ClampTier(tier) switch
        {
            2 => new Color(1.00f, 0.72f, 0.24f, 0.85f), // Tier 2 gilded amber
            3 => new Color(0.94f, 0.28f, 0.90f, 0.92f), // Tier 3 arcane crimson-violet
            _ => new Color(0.56f, 0.72f, 0.86f, 0.65f), // Tier 1 muted spectral steel
        };
    }
}

/// <summary>
/// Deterministic simulation state for a single 3-tier enemy generator.
/// Pure C# data container with zero Godot scene-tree dependencies.
/// </summary>
public sealed class SimGeneratorState
{
    public uint Id { get; internal set; }
    public GeneratorKind Kind { get; internal set; }
    public int Tier { get; internal set; } = 1;
    public Vector2 Position { get; internal set; }
    public float CollisionRadius { get; internal set; }
    public int TierHealth { get; internal set; }
    public int MaxTierHealth { get; internal set; }
    public float SpawnCooldown { get; internal set; }
    public float SpawnInterval { get; internal set; }
    public int MaxActiveSpawns { get; internal set; }
    public bool IsAlive { get; internal set; }
    public float HitFlashTimer { get; internal set; }

    internal SimGeneratorState(uint id)
    {
        Id = id;
    }
}

/// <summary>
/// Pure C# deterministic 60 Hz simulation system for the 6 core 3-tier generators.
/// Generators are unaffected by Petrify, take damage from hero shots/melee (including Bloodrage +50%)
/// and potion magic blasts, knock down at most 1 tier per hit (Tier 3 -> 2 -> 1 -> Destroyed),
/// and spawn enemies matching their current tier.
/// </summary>
public sealed class GeneratorSystem
{
    public const float GeneratorHitFlashDuration = 0.16f;
    private const float CapRetryInterval = 0.75f;

    private readonly List<SimGeneratorState> _generators = new(24);
    private uint _nextId = 1;

    public IReadOnlyList<SimGeneratorState> Generators => _generators;

    public int ActiveCount
    {
        get
        {
            int count = 0;
            for (int i = 0; i < _generators.Count; i++)
            {
                if (_generators[i].IsAlive)
                {
                    count++;
                }
            }

            return count;
        }
    }

    public void ClearAll()
    {
        _generators.Clear();
    }

    internal void ApplyClientSnapshot(IReadOnlyList<ArcaneGuantlet.Net.GeneratorSnapshot> snapshots)
    {
        int count = snapshots.Count;
        for (int i = 0; i < count; i++)
        {
            ArcaneGuantlet.Net.GeneratorSnapshot s = snapshots[i];
            GeneratorProfile profile = GeneratorData.GetProfile(s.Kind);

            SimGeneratorState gen;
            if (i < _generators.Count)
            {
                gen = _generators[i];
                gen.Id = s.Id;
            }
            else
            {
                gen = new SimGeneratorState(s.Id);
                _generators.Add(gen);
            }

            gen.Kind = s.Kind;
            gen.Tier = s.Tier;
            gen.Position = s.Position;
            gen.CollisionRadius = profile.CollisionRadius;
            gen.TierHealth = s.TierHealth;
            gen.MaxTierHealth = s.MaxTierHealth;
            gen.IsAlive = true;
        }

        if (_generators.Count > count)
        {
            _generators.RemoveRange(count, _generators.Count - count);
        }
    }

    /// <summary>
    /// Spawns a deterministic 3-tier generator clamped inside playable bounds.
    /// </summary>
    public SimGeneratorState Spawn(
        GeneratorKind kind,
        int tier,
        Vector2 position,
        Rect2 playableBounds,
        DeterministicRng rng,
        int playerCount = 1)
    {
        int clampedTier = GeneratorData.ClampTier(tier);
        GeneratorProfile profile = GeneratorData.GetProfile(kind);
        int tierHp = GeneratorData.ComputeTierHealth(kind, clampedTier, playerCount);
        Vector2 clampedPos = ClampToBounds(position, playableBounds, profile.CollisionRadius);

        // Stagger initial spawn cooldown slightly via deterministic RNG so simultaneous generators don't all fire on the exact same tick.
        float initialCooldown = profile.BaseSpawnInterval * rng.NextFloat(0.28f, 0.65f);

        var generator = new SimGeneratorState(_nextId++)
        {
            Kind = kind,
            Tier = clampedTier,
            Position = clampedPos,
            CollisionRadius = profile.CollisionRadius,
            TierHealth = tierHp,
            MaxTierHealth = tierHp,
            SpawnCooldown = initialCooldown,
            SpawnInterval = profile.BaseSpawnInterval,
            MaxActiveSpawns = profile.MaxActiveSpawns,
            IsAlive = true,
            HitFlashTimer = 0.0f,
        };

        _generators.Add(generator);
        return generator;
    }

    /// <summary>
    /// Applies deterministic damage to a generator.
    /// A single hit knocks down at most 1 tier (Tier 3 -> Tier 2 -> Tier 1 -> Destroyed)
    /// so players visibly see each tier step down per design spec.
    /// </summary>
    public GeneratorHitOutcome ApplyDamage(
        SimGeneratorState generator,
        int damage,
        out int scoreReward,
        int playerCount = 1)
    {
        scoreReward = 0;
        if (!generator.IsAlive || damage <= 0)
        {
            return GeneratorHitOutcome.None;
        }

        generator.HitFlashTimer = GeneratorHitFlashDuration;
        generator.TierHealth -= damage;

        if (generator.TierHealth > 0)
        {
            return GeneratorHitOutcome.Damaged;
        }

        if (generator.Tier > GeneratorData.MinTier)
        {
            generator.Tier--;
            int nextTierHp = GeneratorData.ComputeTierHealth(generator.Kind, generator.Tier, playerCount);
            generator.MaxTierHealth = nextTierHp;
            generator.TierHealth = nextTierHp;
            return GeneratorHitOutcome.TierDown;
        }

        generator.TierHealth = 0;
        generator.IsAlive = false;
        scoreReward = GeneratorData.GetProfile(generator.Kind).DestroyScore;
        return GeneratorHitOutcome.Destroyed;
    }

    /// <summary>
    /// Advances all living generators by one deterministic 60 Hz tick, spawning tier-matched enemies
    /// while respecting per-generator and arena-wide active enemy caps.
    /// </summary>
    public void Step(
        float fixedDelta,
        EnemySystem enemies,
        Rect2 playableBounds,
        DeterministicRng rng,
        DungeonMap? dungeonMap = null,
        IReadOnlyList<SimHeroState>? heroes = null,
        int playerCount = 1,
        GameDifficulty difficulty = GameDifficulty.Normal,
        float customSpawnRate = 1.0f)
    {
        float dt = float.IsFinite(fixedDelta) ? MathF.Max(0.0f, fixedDelta) : 0.0f;
        int maxActiveEnemies = MultiplayerBalance.GetMaxActiveEnemies(playerCount);
        float spawnRateMult = MultiplayerBalance.GetGeneratorSpawnRateMultiplier(playerCount, difficulty, customSpawnRate);
        const float activationRadiusSq = MultiplayerBalance.GeneratorActivationRadius * MultiplayerBalance.GeneratorActivationRadius;

        for (int i = 0; i < _generators.Count; i++)
        {
            SimGeneratorState gen = _generators[i];
            if (!gen.IsAlive)
            {
                continue;
            }

            gen.HitFlashTimer = MathF.Max(0.0f, gen.HitFlashTimer - dt);

            if (heroes != null && !IsAnyLivingHeroWithinRadius(gen.Position, heroes, activationRadiusSq))
            {
                continue;
            }

            gen.SpawnCooldown -= dt * spawnRateMult;
            if (gen.SpawnCooldown > 0.0f)
            {
                continue;
            }

            if (enemies.ActiveCount >= maxActiveEnemies
                || enemies.CountActiveForGenerator(gen.Id) >= gen.MaxActiveSpawns)
            {
                gen.SpawnCooldown = CapRetryInterval;
                continue;
            }

            GeneratorProfile profile = GeneratorData.GetProfile(gen.Kind);
            EnemyProfile enemyProfile = EnemyData.GetProfile(profile.SpawnsEnemy);
            float spawnRingRadius = gen.CollisionRadius + enemyProfile.CollisionRadius + 0.35f;
            float angle = rng.NextFloat(0.0f, Mathf.Tau);
            Vector2 offset = new(MathF.Cos(angle) * spawnRingRadius, MathF.Sin(angle) * spawnRingRadius);
            Vector2 spawnPos = ClampToBounds(gen.Position + offset, playableBounds, enemyProfile.CollisionRadius);
            if (dungeonMap != null && !dungeonMap.IsWalkableWorldPosition(spawnPos, enemyProfile.CollisionRadius))
            {
                spawnPos = dungeonMap.FindNearestWalkablePosition(spawnPos, enemyProfile.CollisionRadius);
            }

            enemies.Spawn(
                profile.SpawnsEnemy,
                gen.Tier,
                spawnPos,
                playableBounds,
                rng,
                sourceGeneratorId: gen.Id,
                playerCount: playerCount);

            gen.SpawnCooldown = gen.SpawnInterval;
        }
    }

    private static bool IsAnyLivingHeroWithinRadius(
        Vector2 origin,
        IReadOnlyList<SimHeroState> heroes,
        float radiusSq)
    {
        for (int i = 0; i < heroes.Count; i++)
        {
            SimHeroState hero = heroes[i];
            if (hero.IsInPlay && hero.Position.DistanceSquaredTo(origin) <= radiusSq)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Compacts destroyed generators out of the active list while preserving deterministic order.
    /// </summary>
    public void PruneDestroyed()
    {
        int writeIndex = 0;
        for (int readIndex = 0; readIndex < _generators.Count; readIndex++)
        {
            SimGeneratorState gen = _generators[readIndex];
            if (gen.IsAlive)
            {
                _generators[writeIndex++] = gen;
            }
        }

        if (writeIndex < _generators.Count)
        {
            _generators.RemoveRange(writeIndex, _generators.Count - writeIndex);
        }
    }

    private static Vector2 ClampToBounds(Vector2 pos, Rect2 bounds, float radius)
    {
        float x = float.IsFinite(pos.X) ? pos.X : 0.0f;
        float z = float.IsFinite(pos.Y) ? pos.Y : 0.0f;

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
}
