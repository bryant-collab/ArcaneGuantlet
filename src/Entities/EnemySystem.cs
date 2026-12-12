using System;
using System.Collections.Generic;
using ArcaneGuantlet.Combat;
using ArcaneGuantlet.Core;
using ArcaneGuantlet.Levels;
using Godot;

namespace ArcaneGuantlet.Entities;

/// <summary>
/// Core and extra enemy archetypes, including the Bone Dragon boss (Tasks 3.3 &amp; 3.4).
/// </summary>
public enum EnemyKind : byte
{
    Wraith = 0,
    Ghoul = 1,
    Hellhound = 2,
    GoblinBomber = 3,
    CultistShade = 4,
    Reaper = 5,
    KoboldPickpocket = 6,
    BloodLeech = 7,
    CursedHex = 8,
    CultArchmage = 9,
    CorrosiveSlime = 10,
    BoneDragon = 11,
}

/// <summary>
/// Tier 1–3 scaling and shader visual parameters for enemies.
/// </summary>
public readonly record struct EnemyTierProfile(
    int Tier,
    float HealthMultiplier,
    float DamageMultiplier,
    int ScoreMultiplier,
    Color TintColor,
    Color RimColor,
    float RimAmount,
    float ScaleMultiplier);

/// <summary>
/// Immutable design profile for a core enemy archetype.
/// </summary>
public sealed class EnemyProfile
{
    public EnemyKind Kind { get; }
    public string DisplayName { get; }
    public int BaseHealth { get; }
    public float MoveSpeed { get; }
    public int BaseContactDamage { get; }
    public int BaseRangedDamage { get; }
    public float AttackCooldown { get; }
    public float RangedCooldown { get; }
    public float RangedRange { get; }
    public float FleeRadius { get; }
    public float BombSplashRadius { get; }
    public float VisibleDuration { get; }
    public float InvisibleDuration { get; }
    public int BaseDrainCap { get; }
    public int BaseScoreReward { get; }

    public float CollisionRadius { get; }
    public float VisualHeightUnits { get; }
    public float ShadowRadius { get; }
    public string SpritePath { get; }
    public string IdleBackSpritePath { get; }
    public string IdleSideSpritePath { get; }
    public string Walk1SpritePath { get; }
    public string Walk2SpritePath { get; }
    public string WalkBack1SpritePath { get; }
    public string WalkBack2SpritePath { get; }
    public string WalkSide1SpritePath { get; }
    public string WalkSide2SpritePath { get; }
    public string? AttackSpritePath { get; }
    public Color DeathPuffColor { get; }

    public bool IsMeleeImmune { get; }
    public bool IsImmuneToShotsAndMelee { get; }
    public bool IsImmuneToPetrify { get; }
    public bool IsUnkillable { get; }
    public bool IsSlowedByPetrify { get; }
    public float PetrifySlowFactor { get; }
    public bool SpriteFacesLeft { get; }
    public bool IsFloating { get; }

    public EnemyProfile(
        EnemyKind kind,
        string displayName,
        int baseHealth,
        float moveSpeed,
        int baseContactDamage,
        int baseRangedDamage,
        float attackCooldown,
        float rangedCooldown,
        float rangedRange,
        float fleeRadius,
        float bombSplashRadius,
        float visibleDuration,
        float invisibleDuration,
        int baseDrainCap,
        int baseScoreReward,
        float collisionRadius,
        float visualHeightUnits,
        float shadowRadius,
        string spritePath,
        string? attackSpritePath,
        Color deathPuffColor,
        bool isMeleeImmune = false,
        bool isImmuneToShotsAndMelee = false,
        bool isImmuneToPetrify = false,
        bool isUnkillable = false,
        bool isSlowedByPetrify = false,
        float petrifySlowFactor = 0.0f,
        bool spriteFacesLeft = false,
        bool isFloating = false)
    {
        Kind = kind;
        DisplayName = displayName;
        BaseHealth = baseHealth;
        MoveSpeed = moveSpeed;
        BaseContactDamage = baseContactDamage;
        BaseRangedDamage = baseRangedDamage;
        AttackCooldown = attackCooldown;
        RangedCooldown = rangedCooldown;
        RangedRange = rangedRange;
        FleeRadius = fleeRadius;
        BombSplashRadius = bombSplashRadius;
        VisibleDuration = visibleDuration;
        InvisibleDuration = invisibleDuration;
        BaseDrainCap = baseDrainCap;
        BaseScoreReward = baseScoreReward;
        CollisionRadius = collisionRadius;
        VisualHeightUnits = visualHeightUnits;
        ShadowRadius = shadowRadius;
        SpritePath = spritePath;
        string spriteBase = spritePath.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
            ? spritePath[..^4]
            : spritePath;
        IdleBackSpritePath = $"{spriteBase}_back.png";
        IdleSideSpritePath = $"{spriteBase}_side.png";
        Walk1SpritePath = $"{spriteBase}_walk_1.png";
        Walk2SpritePath = $"{spriteBase}_walk_2.png";
        WalkBack1SpritePath = $"{spriteBase}_walk_back_1.png";
        WalkBack2SpritePath = $"{spriteBase}_walk_back_2.png";
        WalkSide1SpritePath = $"{spriteBase}_walk_side_1.png";
        WalkSide2SpritePath = $"{spriteBase}_walk_side_2.png";
        AttackSpritePath = attackSpritePath;
        DeathPuffColor = deathPuffColor;
        IsMeleeImmune = isMeleeImmune;
        IsImmuneToShotsAndMelee = isImmuneToShotsAndMelee;
        IsImmuneToPetrify = isImmuneToPetrify;
        IsUnkillable = isUnkillable;
        IsSlowedByPetrify = isSlowedByPetrify;
        PetrifySlowFactor = petrifySlowFactor;
        SpriteFacesLeft = spriteFacesLeft;
        IsFloating = isFloating;
    }
}

/// <summary>
/// Central pure-C# registry of the 6 core enemy profiles and Tier 1–3 scaling tables.
/// </summary>
public static class EnemyData
{
    public const int MinTier = 1;
    public const int MaxTier = 3;

    public static readonly EnemyTierProfile Tier1 = new(
        Tier: 1,
        HealthMultiplier: 1.00f,
        DamageMultiplier: 1.00f,
        ScoreMultiplier: 1,
        TintColor: Colors.White,
        RimColor: Colors.White,
        RimAmount: 0.00f,
        ScaleMultiplier: 1.00f);

    public static readonly EnemyTierProfile Tier2 = new(
        Tier: 2,
        HealthMultiplier: 1.65f,
        DamageMultiplier: 1.35f,
        ScoreMultiplier: 2,
        TintColor: new Color(1.06f, 0.94f, 0.78f, 1.0f),
        RimColor: new Color(1.00f, 0.72f, 0.22f, 1.0f),
        RimAmount: 0.50f,
        ScaleMultiplier: 1.08f);

    public static readonly EnemyTierProfile Tier3 = new(
        Tier: 3,
        HealthMultiplier: 2.40f,
        DamageMultiplier: 1.75f,
        ScoreMultiplier: 3,
        TintColor: new Color(1.08f, 0.80f, 0.96f, 1.0f),
        RimColor: new Color(0.95f, 0.26f, 0.90f, 1.0f),
        RimAmount: 0.84f,
        ScaleMultiplier: 1.16f);

    public static readonly EnemyProfile Wraith = new(
        kind: EnemyKind.Wraith,
        displayName: "Wraith",
        baseHealth: 20,
        moveSpeed: 4.35f,
        baseContactDamage: 28,
        baseRangedDamage: 0,
        attackCooldown: 0.85f,
        rangedCooldown: 0.0f,
        rangedRange: 0.0f,
        fleeRadius: 0.0f,
        bombSplashRadius: 0.0f,
        visibleDuration: 0.0f,
        invisibleDuration: 0.0f,
        baseDrainCap: 0,
        baseScoreReward: 100,
        collisionRadius: 0.50f,
        visualHeightUnits: 2.10f,
        shadowRadius: 0.60f,
        spritePath: "res://assets/sprites/enemies/wraith.png",
        attackSpritePath: null,
        deathPuffColor: new Color(0.58f, 0.88f, 1.00f, 0.90f),
        isMeleeImmune: true,
        isFloating: true);

    public static readonly EnemyProfile Ghoul = new(
        kind: EnemyKind.Ghoul,
        displayName: "Ghoul",
        baseHealth: 36,
        moveSpeed: 3.60f,
        baseContactDamage: 16,
        baseRangedDamage: 0,
        attackCooldown: 0.85f,
        rangedCooldown: 0.0f,
        rangedRange: 0.0f,
        fleeRadius: 0.0f,
        bombSplashRadius: 0.0f,
        visibleDuration: 0.0f,
        invisibleDuration: 0.0f,
        baseDrainCap: 0,
        baseScoreReward: 50,
        collisionRadius: 0.52f,
        visualHeightUnits: 2.00f,
        shadowRadius: 0.66f,
        spritePath: "res://assets/sprites/enemies/ghoul.png",
        attackSpritePath: null,
        deathPuffColor: new Color(0.76f, 0.78f, 0.72f, 0.88f));

    public static readonly EnemyProfile Hellhound = new(
        kind: EnemyKind.Hellhound,
        displayName: "Hellhound",
        baseHealth: 58,
        moveSpeed: 3.90f,
        baseContactDamage: 20,
        baseRangedDamage: 22,
        attackCooldown: 0.90f,
        rangedCooldown: 2.10f,
        rangedRange: 9.50f,
        fleeRadius: 0.0f,
        bombSplashRadius: 0.0f,
        visibleDuration: 0.0f,
        invisibleDuration: 0.0f,
        baseDrainCap: 0,
        baseScoreReward: 150,
        collisionRadius: 0.58f,
        visualHeightUnits: 1.95f,
        shadowRadius: 0.76f,
        spritePath: "res://assets/sprites/enemies/hellhound.png",
        attackSpritePath: null,
        deathPuffColor: new Color(1.00f, 0.52f, 0.16f, 0.92f));

    public static readonly EnemyProfile GoblinBomber = new(
        kind: EnemyKind.GoblinBomber,
        displayName: "Goblin Bomber",
        baseHealth: 40,
        moveSpeed: 4.15f,
        baseContactDamage: 0,
        baseRangedDamage: 26,
        attackCooldown: 0.0f,
        rangedCooldown: 2.35f,
        rangedRange: 10.00f,
        fleeRadius: 4.20f,
        bombSplashRadius: 1.85f,
        visibleDuration: 0.0f,
        invisibleDuration: 0.0f,
        baseDrainCap: 0,
        baseScoreReward: 125,
        collisionRadius: 0.48f,
        visualHeightUnits: 1.85f,
        shadowRadius: 0.60f,
        spritePath: "res://assets/sprites/enemies/goblin_bomber.png",
        attackSpritePath: "res://assets/sprites/enemies/goblin_bomber_attack.png",
        deathPuffColor: new Color(0.95f, 0.76f, 0.34f, 0.90f));

    public static readonly EnemyProfile CultistShade = new(
        kind: EnemyKind.CultistShade,
        displayName: "Cultist Shade",
        baseHealth: 52,
        moveSpeed: 3.70f,
        baseContactDamage: 22,
        baseRangedDamage: 0,
        attackCooldown: 0.95f,
        rangedCooldown: 0.0f,
        rangedRange: 0.0f,
        fleeRadius: 0.0f,
        bombSplashRadius: 0.0f,
        visibleDuration: 2.40f,
        invisibleDuration: 1.80f,
        baseDrainCap: 0,
        baseScoreReward: 175,
        collisionRadius: 0.50f,
        visualHeightUnits: 2.15f,
        shadowRadius: 0.64f,
        spritePath: "res://assets/sprites/enemies/cultist_shade.png",
        attackSpritePath: null,
        deathPuffColor: new Color(0.68f, 0.44f, 0.98f, 0.90f));

    public static readonly EnemyProfile Reaper = new(
        kind: EnemyKind.Reaper,
        displayName: "The Reaper",
        baseHealth: 9999,
        moveSpeed: 4.45f,
        baseContactDamage: 18,
        baseRangedDamage: 0,
        attackCooldown: 0.35f,
        rangedCooldown: 0.0f,
        rangedRange: 0.0f,
        fleeRadius: 0.0f,
        bombSplashRadius: 0.0f,
        visibleDuration: 0.0f,
        invisibleDuration: 0.0f,
        baseDrainCap: 150,
        baseScoreReward: 1000,
        collisionRadius: 0.60f,
        visualHeightUnits: 2.50f,
        shadowRadius: 0.78f,
        spritePath: "res://assets/sprites/enemies/reaper.png",
        attackSpritePath: null,
        deathPuffColor: new Color(0.84f, 0.90f, 1.00f, 0.95f),
        isMeleeImmune: true,
        isImmuneToShotsAndMelee: true,
        isImmuneToPetrify: true);

    public static readonly EnemyProfile KoboldPickpocket = new(
        kind: EnemyKind.KoboldPickpocket,
        displayName: "Kobold Pickpocket",
        baseHealth: 45,
        moveSpeed: 5.35f,
        baseContactDamage: 0,
        baseRangedDamage: 0,
        attackCooldown: 0.40f,
        rangedCooldown: 0.0f,
        rangedRange: 0.0f,
        fleeRadius: 0.0f,
        bombSplashRadius: 0.0f,
        visibleDuration: 0.0f,
        invisibleDuration: 0.0f,
        baseDrainCap: 0,
        baseScoreReward: 300,
        collisionRadius: 0.46f,
        visualHeightUnits: 1.75f,
        shadowRadius: 0.56f,
        spritePath: "res://assets/sprites/enemies/kobold_pickpocket.png",
        attackSpritePath: null,
        deathPuffColor: new Color(1.00f, 0.84f, 0.28f, 0.92f),
        spriteFacesLeft: false);

    public static readonly EnemyProfile BloodLeech = new(
        kind: EnemyKind.BloodLeech,
        displayName: "Blood Leech",
        baseHealth: 42,
        moveSpeed: 4.55f,
        baseContactDamage: 14,
        baseRangedDamage: 0,
        attackCooldown: 0.65f,
        rangedCooldown: 0.0f,
        rangedRange: 0.0f,
        fleeRadius: 0.0f,
        bombSplashRadius: 0.0f,
        visibleDuration: 0.0f,
        invisibleDuration: 0.0f,
        baseDrainCap: 0,
        baseScoreReward: 150,
        collisionRadius: 0.45f,
        visualHeightUnits: 1.50f,
        shadowRadius: 0.52f,
        spritePath: "res://assets/sprites/enemies/blood_leech.png",
        attackSpritePath: null,
        deathPuffColor: new Color(0.68f, 0.34f, 0.52f, 0.90f),
        spriteFacesLeft: false);

    public static readonly EnemyProfile CursedHex = new(
        kind: EnemyKind.CursedHex,
        displayName: "Cursed Hex",
        baseHealth: 9999,
        moveSpeed: 4.10f,
        baseContactDamage: 0,
        baseRangedDamage: 0,
        attackCooldown: 0.0f,
        rangedCooldown: 0.0f,
        rangedRange: 0.0f,
        fleeRadius: 0.0f,
        bombSplashRadius: 0.0f,
        visibleDuration: 0.0f,
        invisibleDuration: 0.0f,
        baseDrainCap: 0,
        baseScoreReward: 0,
        collisionRadius: 0.42f,
        visualHeightUnits: 1.35f,
        shadowRadius: 0.0f,
        spritePath: "res://assets/sprites/enemies/cursed_hex.png",
        attackSpritePath: null,
        deathPuffColor: new Color(0.76f, 0.42f, 1.00f, 0.92f),
        isMeleeImmune: true,
        isImmuneToShotsAndMelee: true,
        isImmuneToPetrify: true,
        isUnkillable: true,
        spriteFacesLeft: false,
        isFloating: true);

    public static readonly EnemyProfile CultArchmage = new(
        kind: EnemyKind.CultArchmage,
        displayName: "Cult Archmage",
        baseHealth: 88,
        moveSpeed: 3.10f,
        baseContactDamage: 18,
        baseRangedDamage: 26,
        attackCooldown: 1.00f,
        rangedCooldown: 1.35f,
        rangedRange: 13.00f,
        fleeRadius: 0.0f,
        bombSplashRadius: 0.0f,
        visibleDuration: 2.30f,
        invisibleDuration: 1.45f,
        baseDrainCap: 0,
        baseScoreReward: 350,
        collisionRadius: 0.54f,
        visualHeightUnits: 2.25f,
        shadowRadius: 0.68f,
        spritePath: "res://assets/sprites/enemies/cult_archmage.png",
        attackSpritePath: null,
        deathPuffColor: new Color(0.74f, 0.36f, 1.00f, 0.92f),
        spriteFacesLeft: false);

    public static readonly EnemyProfile CorrosiveSlime = new(
        kind: EnemyKind.CorrosiveSlime,
        displayName: "Corrosive Slime",
        baseHealth: 9999,
        moveSpeed: 2.15f,
        baseContactDamage: 16,
        baseRangedDamage: 0,
        attackCooldown: 0.55f,
        rangedCooldown: 0.0f,
        rangedRange: 0.0f,
        fleeRadius: 0.0f,
        bombSplashRadius: 0.0f,
        visibleDuration: 0.0f,
        invisibleDuration: 0.0f,
        baseDrainCap: 0,
        baseScoreReward: 0,
        collisionRadius: 0.72f,
        visualHeightUnits: 1.65f,
        shadowRadius: 0.85f,
        spritePath: "res://assets/sprites/enemies/corrosive_slime.png",
        attackSpritePath: null,
        deathPuffColor: new Color(0.42f, 0.96f, 0.28f, 0.90f),
        isMeleeImmune: true,
        isImmuneToShotsAndMelee: true,
        isImmuneToPetrify: false,
        isUnkillable: true,
        isSlowedByPetrify: true,
        petrifySlowFactor: 0.35f,
        spriteFacesLeft: false);

    public static readonly EnemyProfile BoneDragon = new(
        kind: EnemyKind.BoneDragon,
        displayName: "Bone Dragon",
        baseHealth: 1400,
        moveSpeed: 2.45f,
        baseContactDamage: 38,
        baseRangedDamage: 28,
        attackCooldown: 1.15f,
        rangedCooldown: 3.40f,
        rangedRange: 13.50f,
        fleeRadius: 0.0f,
        bombSplashRadius: 0.0f,
        visibleDuration: 0.0f,
        invisibleDuration: 0.0f,
        baseDrainCap: 0,
        baseScoreReward: 2500,
        collisionRadius: 1.45f,
        visualHeightUnits: 3.85f,
        shadowRadius: 1.65f,
        spritePath: "res://assets/sprites/enemies/bone_dragon.png",
        attackSpritePath: "res://assets/sprites/enemies/bone_dragon_breath.png",
        deathPuffColor: new Color(0.56f, 0.96f, 0.76f, 0.94f),
        isSlowedByPetrify: true,
        petrifySlowFactor: 0.40f,
        spriteFacesLeft: false);

    private static readonly EnemyProfile[] AllProfiles =
    [
        Wraith,
        Ghoul,
        Hellhound,
        GoblinBomber,
        CultistShade,
        Reaper,
        KoboldPickpocket,
        BloodLeech,
        CursedHex,
        CultArchmage,
        CorrosiveSlime,
        BoneDragon,
    ];

    public static IReadOnlyList<EnemyProfile> Profiles => AllProfiles;

    public static int ClampTier(int tier) => Math.Clamp(tier, MinTier, MaxTier);

    public static EnemyTierProfile GetTierProfile(int tier)
    {
        return ClampTier(tier) switch
        {
            2 => Tier2,
            3 => Tier3,
            _ => Tier1,
        };
    }

    public static EnemyProfile GetProfile(EnemyKind kind)
    {
        return kind switch
        {
            EnemyKind.Wraith => Wraith,
            EnemyKind.Ghoul => Ghoul,
            EnemyKind.Hellhound => Hellhound,
            EnemyKind.GoblinBomber => GoblinBomber,
            EnemyKind.CultistShade => CultistShade,
            EnemyKind.Reaper => Reaper,
            EnemyKind.KoboldPickpocket => KoboldPickpocket,
            EnemyKind.BloodLeech => BloodLeech,
            EnemyKind.CursedHex => CursedHex,
            EnemyKind.CultArchmage => CultArchmage,
            EnemyKind.CorrosiveSlime => CorrosiveSlime,
            EnemyKind.BoneDragon => BoneDragon,
            _ => Ghoul,
        };
    }

    public static int ComputeMaxHealth(EnemyKind kind, int tier, int playerCount = 1)
    {
        EnemyProfile profile = GetProfile(kind);
        if (profile.IsImmuneToShotsAndMelee || profile.IsUnkillable)
        {
            return profile.BaseHealth;
        }

        EnemyTierProfile tierProfile = GetTierProfile(tier);
        float partyMult = MultiplayerBalance.GetEnemyHealthMultiplier(kind, playerCount);
        return Math.Max(1, (int)MathF.Round(profile.BaseHealth * tierProfile.HealthMultiplier * partyMult));
    }

    public static int ComputeContactDamage(EnemyKind kind, int tier)
    {
        EnemyProfile profile = GetProfile(kind);
        if (profile.BaseContactDamage <= 0)
        {
            return 0;
        }

        EnemyTierProfile tierProfile = GetTierProfile(tier);
        return Math.Max(1, (int)MathF.Round(profile.BaseContactDamage * tierProfile.DamageMultiplier));
    }

    public static int ComputeRangedDamage(EnemyKind kind, int tier)
    {
        EnemyProfile profile = GetProfile(kind);
        if (profile.BaseRangedDamage <= 0)
        {
            return 0;
        }

        EnemyTierProfile tierProfile = GetTierProfile(tier);
        return Math.Max(1, (int)MathF.Round(profile.BaseRangedDamage * tierProfile.DamageMultiplier));
    }

    public static int ComputeScoreReward(EnemyKind kind, int tier)
    {
        EnemyProfile profile = GetProfile(kind);
        EnemyTierProfile tierProfile = GetTierProfile(tier);
        return profile.BaseScoreReward * tierProfile.ScoreMultiplier;
    }

    public static int ComputeDrainCap(EnemyKind kind, int tier, int playerCount = 1)
    {
        EnemyProfile profile = GetProfile(kind);
        if (profile.BaseDrainCap <= 0)
        {
            return 0;
        }

        int clampedTier = ClampTier(tier);
        int baseCap = profile.BaseDrainCap + (clampedTier - 1) * 25;
        return Math.Max(1, (int)MathF.Round(baseCap * MultiplayerBalance.GetReaperDrainCapMultiplier(playerCount)));
    }
}

/// <summary>
/// Deterministic simulation state for a single active enemy.
/// Pure C# data container with zero Godot scene-tree dependencies.
/// </summary>
public sealed class SimEnemyState
{
    public uint Id { get; internal set; }
    public EnemyKind Kind { get; internal set; }
    public int Tier { get; internal set; } = 1;
    public Vector2 Position { get; internal set; }
    public Vector2 PrevPosition { get; internal set; }
    public Vector2 FacingDirection { get; internal set; } = Vector2.Right;

    public int Health { get; internal set; }
    public int MaxHealth { get; internal set; }
    public float CollisionRadius { get; internal set; }
    public float MoveSpeed { get; internal set; }
    public int ContactDamage { get; internal set; }
    public float AttackCooldown { get; internal set; }
    public float StateTimer { get; internal set; }
    public float AttackPoseTimer { get; internal set; }
    public float WalkTime { get; internal set; }
    public bool IsMoving { get; internal set; }
    public bool IsAlive { get; internal set; }
    public bool IsInvisible { get; internal set; }
    public float PetrifyTimer { get; internal set; }
    public bool IsPetrified => PetrifyTimer > 0.0f;
    public float HitFlashTimer { get; internal set; }

    /// <summary>Nyx's Venom Blades poison state (applied on surviving dagger hits).</summary>
    public SimVenomState Venom;

    // Reaper drain tracking
    public int DrainedTotal { get; internal set; }
    public int DrainCap { get; internal set; }

    // Shadowstep / solo wander state
    public Vector2 WanderDirection { get; internal set; } = Vector2.Right;
    public float WanderTimer { get; internal set; }

    // Kobold Pickpocket theft & flee state
    public bool IsFleeing { get; internal set; }
    public int StolenGold { get; internal set; }
    public int StolenPotions { get; internal set; }

    // Blood Leech latch state
    public int LatchedHeroSlot { get; internal set; } = -1;
    public float LatchBounceCooldown { get; internal set; }

    // Cursed Hex attachment & transfer state
    public int AttachedHeroSlot { get; internal set; } = -1;
    public float HexTransferCooldown { get; internal set; }
    public float OrbitAngle { get; internal set; }

    // Bone Dragon breath volley state
    public float BreathCooldown { get; internal set; }
    public int BreathVolleyRemaining { get; internal set; }
    public float BreathShotTimer { get; internal set; }
    public Vector2 BreathBaseDirection { get; internal set; } = Vector2.Left;

    /// <summary>Owning generator ID (0 if placed directly).</summary>
    public uint SourceGeneratorId { get; internal set; }

    internal SimEnemyState(uint id)
    {
        Id = id;
    }
}

/// <summary>
/// Pure C# deterministic 60 Hz simulation system for the 6 core enemies.
/// Contains zero Godot Node inheritance and uses only <see cref="DeterministicRng"/>.
/// </summary>
public sealed class EnemySystem
{
    public const int MaxActiveEnemies = 64;
    public const float EnemyHitFlashDuration = 0.14f;

    private const float DirectionEpsilonSq = 0.0001f;
    private const float HellhoundFireballSpeed = 9.0f;
    private const float HellhoundFireballRadius = 0.26f;
    private const float HellhoundFireballLifetime = 1.65f;
    private const float HellhoundPreferredMinRange = 2.4f;
    private const float GoblinBombGravity = 16.0f;
    private const float GoblinBombInitialHeight = 0.65f;
    private const float GoblinBombRadius = 0.28f;
    private const float ArchmageHexBoltSpeed = 10.5f;
    private const float ArchmageHexBoltRadius = 0.26f;
    private const float ArchmageHexBoltLifetime = 1.85f;
    private const float DragonBreathSpeed = 10.0f;
    private const float DragonBreathRadius = 0.34f;
    private const float DragonBreathLifetime = 1.55f;
    private const int DragonBreathVolleyCount = 5;
    private const float DragonBreathShotSpacing = 0.12f;
    private const float DragonBreathSpreadRad = 0.2443461f; // 14 degrees per bolt (-28..+28 deg)
    private const float HexTransferCooldownDuration = 0.75f;
    private const float KoboldExitVanishRadius = 0.65f;
    private const float StenchCloseRepelRadius = 4.5f;
    private const float StenchAggroFleeRadius = 8.0f;

    private readonly List<SimEnemyState> _enemies = new(64);
    private uint _nextId = 1;

    public IReadOnlyList<SimEnemyState> Enemies => _enemies;

    public int ActiveCount
    {
        get
        {
            int count = 0;
            for (int i = 0; i < _enemies.Count; i++)
            {
                if (_enemies[i].IsAlive)
                {
                    count++;
                }
            }

            return count;
        }
    }

    public void ClearAll()
    {
        _enemies.Clear();
    }

    internal void ApplyClientSnapshot(IReadOnlyList<ArcaneGuantlet.Net.EnemySnapshot> snapshots)
    {
        int count = snapshots.Count;
        for (int i = 0; i < count; i++)
        {
            ArcaneGuantlet.Net.EnemySnapshot s = snapshots[i];
            EnemyProfile profile = EnemyData.GetProfile(s.Kind);

            SimEnemyState enemy;
            if (i < _enemies.Count)
            {
                enemy = _enemies[i];
                enemy.Id = s.Id;
            }
            else
            {
                enemy = new SimEnemyState(s.Id);
                _enemies.Add(enemy);
            }

            enemy.Kind = s.Kind;
            enemy.Tier = s.Tier;
            enemy.Position = s.Position;
            enemy.PrevPosition = s.Position;
            enemy.FacingDirection = s.FacingDirection;
            enemy.Health = s.Health;
            enemy.MaxHealth = s.MaxHealth;
            enemy.CollisionRadius = profile.CollisionRadius;
            enemy.MoveSpeed = profile.MoveSpeed;
            enemy.IsAlive = true;
            enemy.IsMoving = (s.Flags & ArcaneGuantlet.Net.EnemySnapshotFlags.Moving) != 0;
            enemy.IsInvisible = (s.Flags & ArcaneGuantlet.Net.EnemySnapshotFlags.Invisible) != 0;
            enemy.PetrifyTimer = (s.Flags & ArcaneGuantlet.Net.EnemySnapshotFlags.Petrified) != 0 ? 1.0f : 0.0f;
            enemy.AttackPoseTimer = (s.Flags & ArcaneGuantlet.Net.EnemySnapshotFlags.AttackPose) != 0 ? 0.15f : 0.0f;
            enemy.AttachedHeroSlot = s.AttachedHeroSlot;
            enemy.WalkTime = s.WalkTime;
            enemy.OrbitAngle = s.OrbitAngle;

            if ((s.Flags & ArcaneGuantlet.Net.EnemySnapshotFlags.HasVenom) != 0)
            {
                enemy.Venom.Apply(0);
            }
            else
            {
                enemy.Venom.Clear();
            }
        }

        if (_enemies.Count > count)
        {
            _enemies.RemoveRange(count, _enemies.Count - count);
        }
    }

    /// <summary>
    /// Counts living enemies currently spawned by <paramref name="generatorId"/>.
    /// </summary>
    public int CountActiveForGenerator(uint generatorId)
    {
        if (generatorId == 0)
        {
            return 0;
        }

        int count = 0;
        for (int i = 0; i < _enemies.Count; i++)
        {
            SimEnemyState enemy = _enemies[i];
            if (enemy.IsAlive && enemy.SourceGeneratorId == generatorId)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>
    /// Spawns a deterministic enemy of the given kind and tier (1..3) clamped inside playable bounds.
    /// </summary>
    public SimEnemyState Spawn(
        EnemyKind kind,
        int tier,
        Vector2 position,
        Rect2 playableBounds,
        DeterministicRng rng,
        uint sourceGeneratorId = 0,
        int playerCount = 1)
    {
        int clampedTier = EnemyData.ClampTier(tier);
        EnemyProfile profile = EnemyData.GetProfile(kind);
        int maxHp = EnemyData.ComputeMaxHealth(kind, clampedTier, playerCount);
        int contactDmg = EnemyData.ComputeContactDamage(kind, clampedTier);
        Vector2 clampedPos = ClampToBounds(position, playableBounds, profile.CollisionRadius);

        float initialWanderAngle = rng.NextFloat(0.0f, Mathf.Tau);
        Vector2 wanderDir = new(MathF.Cos(initialWanderAngle), MathF.Sin(initialWanderAngle));

        float initialStateTimer = kind == EnemyKind.CultistShade || kind == EnemyKind.CultArchmage
            ? profile.VisibleDuration
            : 0.0f;

        float initialAttackCooldown = kind switch
        {
            EnemyKind.Hellhound or EnemyKind.GoblinBomber => 0.65f,
            EnemyKind.CultArchmage => 0.75f,
            EnemyKind.BoneDragon => 0.60f,
            _ => 0.20f,
        };

        var enemy = new SimEnemyState(_nextId++)
        {
            Kind = kind,
            Tier = clampedTier,
            Position = clampedPos,
            PrevPosition = clampedPos,
            FacingDirection = Vector2.Left,
            Health = maxHp,
            MaxHealth = maxHp,
            CollisionRadius = profile.CollisionRadius,
            MoveSpeed = profile.MoveSpeed,
            ContactDamage = contactDmg,
            AttackCooldown = initialAttackCooldown,
            StateTimer = initialStateTimer,
            AttackPoseTimer = 0.0f,
            WalkTime = rng.NextFloat(0.0f, Mathf.Tau),
            IsMoving = false,
            IsAlive = true,
            IsInvisible = false,
            PetrifyTimer = 0.0f,
            HitFlashTimer = 0.0f,
            DrainedTotal = 0,
            DrainCap = EnemyData.ComputeDrainCap(kind, clampedTier, playerCount),
            WanderDirection = wanderDir,
            WanderTimer = rng.NextFloat(1.0f, 2.2f),
            IsFleeing = false,
            StolenGold = 0,
            StolenPotions = 0,
            LatchedHeroSlot = -1,
            LatchBounceCooldown = 0.0f,
            AttachedHeroSlot = -1,
            HexTransferCooldown = 0.0f,
            OrbitAngle = rng.NextFloat(0.0f, Mathf.Tau),
            BreathCooldown = kind == EnemyKind.BoneDragon ? 1.60f : 0.0f,
            BreathVolleyRemaining = 0,
            BreathShotTimer = 0.0f,
            BreathBaseDirection = Vector2.Left,
            SourceGeneratorId = sourceGeneratorId,
        };

        _enemies.Add(enemy);
        return enemy;
    }

    /// <summary>
    /// Rescales living enemies' max health (preserving each enemy's current health fraction)
    /// and Reaper drain caps when the active player count changes mid-floor (e.g. co-op drop-in or leave).
    /// </summary>
    public void RescaleForPlayerCount(int playerCount)
    {
        int clampedPlayers = MultiplayerBalance.ClampPlayerCount(playerCount);
        for (int i = 0; i < _enemies.Count; i++)
        {
            SimEnemyState enemy = _enemies[i];
            if (!enemy.IsAlive)
            {
                continue;
            }

            EnemyProfile profile = EnemyData.GetProfile(enemy.Kind);
            if (!profile.IsImmuneToShotsAndMelee && !profile.IsUnkillable)
            {
                int newMaxHp = EnemyData.ComputeMaxHealth(enemy.Kind, enemy.Tier, clampedPlayers);
                if (newMaxHp != enemy.MaxHealth)
                {
                    float healthRatio = enemy.MaxHealth > 0
                        ? Math.Clamp((float)enemy.Health / enemy.MaxHealth, 0.0f, 1.0f)
                        : 1.0f;
                    enemy.MaxHealth = newMaxHp;
                    enemy.Health = Math.Clamp((int)MathF.Round(newMaxHp * healthRatio), 1, newMaxHp);
                }
            }

            if (profile.BaseDrainCap > 0)
            {
                enemy.DrainCap = EnemyData.ComputeDrainCap(enemy.Kind, enemy.Tier, clampedPlayers);
            }
        }
    }

    /// <summary>
    /// Deterministic target provider for Malachar's Imp Turret.
    /// Excludes dead enemies, invisible Cultist Shades, and The Reaper.
    /// </summary>
    public bool TryFindNearestTurretTarget(
        Vector2 turretPosition,
        float maxRange,
        out Vector2 targetPosition)
    {
        targetPosition = Vector2.Zero;
        if (!float.IsFinite(maxRange) || maxRange <= 0.0f)
        {
            return false;
        }

        float bestDistSq = maxRange * maxRange;
        uint bestId = uint.MaxValue;
        bool found = false;

        for (int i = 0; i < _enemies.Count; i++)
        {
            SimEnemyState enemy = _enemies[i];
            if (!enemy.IsAlive || enemy.IsInvisible || enemy.Kind == EnemyKind.Reaper)
            {
                continue;
            }

            if (EnemyData.GetProfile(enemy.Kind).IsUnkillable)
            {
                continue;
            }

            float distSq = turretPosition.DistanceSquaredTo(enemy.Position);
            if (!float.IsFinite(distSq) || distSq > bestDistSq)
            {
                continue;
            }

            if (!found || distSq < bestDistSq || (distSq == bestDistSq && enemy.Id < bestId))
            {
                bestDistSq = distSq;
                bestId = enemy.Id;
                targetPosition = enemy.Position;
                found = true;
            }
        }

        return found;
    }

    /// <summary>
    /// Applies Vesper's screen-wide Petrify wave to all living non-Reaper enemies within blast radius.
    /// </summary>
    public void ApplyPetrifyWave(in PetrifyWave wave)
    {
        if (!float.IsFinite(wave.Duration) || wave.Duration <= 0.0f)
        {
            return;
        }

        float blastRadius = PotionSystem.ComputeBlastRadius(wave.IsShotVial);

        for (int i = 0; i < _enemies.Count; i++)
        {
            SimEnemyState enemy = _enemies[i];
            if (!enemy.IsAlive)
            {
                continue;
            }

            float enemyReach = blastRadius + enemy.CollisionRadius;
            if (wave.Origin.DistanceSquaredTo(enemy.Position) > enemyReach * enemyReach)
            {
                continue;
            }

            EnemyProfile profile = EnemyData.GetProfile(enemy.Kind);
            if (profile.IsImmuneToPetrify)
            {
                continue;
            }

            enemy.PetrifyTimer = MathF.Max(enemy.PetrifyTimer, wave.Duration);
            if (!profile.IsSlowedByPetrify)
            {
                enemy.IsMoving = false;
            }
        }
    }

    /// <summary>
    /// Applies deterministic damage to an enemy, respecting Wraith melee immunity and Reaper potion-only rules.
    /// Returns actual damage dealt (0 if immune).
    /// </summary>
    public int ApplyDamage(
        SimEnemyState enemy,
        int damage,
        bool isMelee,
        bool isPotion,
        bool appliesVenom,
        int sourceSlot,
        out bool wasKilled,
        out int scoreReward,
        int venomDamage = VenomConstants.Damage,
        float venomDelaySeconds = VenomConstants.DelaySeconds)
    {
        wasKilled = false;
        scoreReward = 0;

        if (!enemy.IsAlive || damage <= 0)
        {
            return 0;
        }

        EnemyProfile profile = EnemyData.GetProfile(enemy.Kind);

        // Unkillable hazards (Cursed Hex, Corrosive Slime) are immune to all damage sources.
        if (profile.IsUnkillable)
        {
            return 0;
        }

        // The Reaper is immune to all shots, melee, and turrets — ONLY potions kill it!
        if (profile.IsImmuneToShotsAndMelee)
        {
            if (!isPotion)
            {
                return 0;
            }

            int applied = enemy.Health;
            enemy.Health = 0;
            enemy.IsAlive = false;
            enemy.IsMoving = false;
            enemy.Venom.Clear();
            wasKilled = true;
            scoreReward = EnemyData.ComputeScoreReward(enemy.Kind, enemy.Tier);
            return applied;
        }

        // Wraith is strictly melee-immune.
        if (isMelee && profile.IsMeleeImmune)
        {
            return 0;
        }

        int finalDamage = Math.Min(enemy.Health, damage);
        enemy.Health = Math.Max(0, enemy.Health - finalDamage);
        enemy.HitFlashTimer = EnemyHitFlashDuration;

        if (enemy.Health <= 0)
        {
            enemy.IsAlive = false;
            enemy.IsMoving = false;
            enemy.Venom.Clear();
            wasKilled = true;
            scoreReward = EnemyData.ComputeScoreReward(enemy.Kind, enemy.Tier);
        }
        else if (appliesVenom)
        {
            enemy.Venom.Apply(sourceSlot, venomDamage, venomDelaySeconds);
        }

        return finalDamage;
    }

    /// <summary>
    /// Handles Nyx's Shadowstep activation: if a Cursed Hex is currently attached to the hero,
    /// it immediately jumps to the nearest living visible teammate (or detaches into free-floating drift).
    /// </summary>
    public void OnHeroShadowstepActivated(int heroSlot, GameSimulation simulation)
    {
        if (heroSlot < 0 || heroSlot >= GameSimulation.MaxPlayers)
        {
            return;
        }

        Vector2 origin = simulation.Heroes[heroSlot].Position;
        for (int i = 0; i < _enemies.Count; i++)
        {
            SimEnemyState enemy = _enemies[i];
            if (!enemy.IsAlive)
            {
                continue;
            }

            if (enemy.Kind == EnemyKind.BloodLeech && enemy.LatchedHeroSlot == heroSlot)
            {
                enemy.LatchedHeroSlot = -1;
                enemy.LatchBounceCooldown = 0.5f;
                continue;
            }

            if (enemy.Kind != EnemyKind.CursedHex || enemy.AttachedHeroSlot != heroSlot)
            {
                continue;
            }

            int nextSlot = simulation.FindNearestVisibleHeroExcluding(origin, heroSlot);
            if (nextSlot >= 0)
            {
                enemy.AttachedHeroSlot = nextSlot;
                enemy.HexTransferCooldown = HexTransferCooldownDuration;
                SimHeroState nextHost = simulation.Heroes[nextSlot];
                Vector2 orbitOffset = new(MathF.Cos(enemy.OrbitAngle) * 0.62f, MathF.Sin(enemy.OrbitAngle) * 0.42f);
                enemy.Position = ClampToBounds(nextHost.Position + orbitOffset, simulation.PlayableBounds, enemy.CollisionRadius);
            }
            else
            {
                enemy.AttachedHeroSlot = -1;
                enemy.HexTransferCooldown = HexTransferCooldownDuration;
            }
        }

        SyncHexedHeroSlot(simulation);
    }

    /// <summary>
    /// Advances all active enemies by one deterministic 60 Hz tick.
    /// </summary>
    public void Step(float fixedDelta, GameSimulation simulation)
    {
        float dt = float.IsFinite(fixedDelta) ? MathF.Max(0.0f, fixedDelta) : 0.0f;
        Rect2 bounds = simulation.PlayableBounds;
        bool hasCameraFocus = simulation.TryComputeCameraFocus(out Vector2 cameraFocus);

        for (int i = 0; i < _enemies.Count; i++)
        {
            SimEnemyState enemy = _enemies[i];
            if (!enemy.IsAlive)
            {
                continue;
            }

            enemy.PrevPosition = enemy.Position;
            enemy.HitFlashTimer = MathF.Max(0.0f, enemy.HitFlashTimer - dt);

            // Tick Nyx's Venom Blades poison countdown.
            if (enemy.Venom.Step(dt, out int poisonDamage, out int poisonSourceSlot))
            {
                int dealt = ApplyDamage(
                    enemy,
                    poisonDamage,
                    isMelee: false,
                    isPotion: false,
                    appliesVenom: false,
                    sourceSlot: poisonSourceSlot,
                    out bool killedByVenom,
                    out int scoreReward);

                if (dealt > 0)
                {
                    simulation.OnEnemyDamagedInternal(enemy, poisonSourceSlot, dealt, killedByVenom, scoreReward);
                }

                if (!enemy.IsAlive)
                {
                    continue;
                }
            }

            EnemyProfile profile = EnemyData.GetProfile(enemy.Kind);
            float actionDt = dt;

            // Petrify: freezes standard enemies; slows Corrosive Slime (35%) and Bone Dragon (40%).
            if (enemy.PetrifyTimer > 0.0f)
            {
                enemy.PetrifyTimer = MathF.Max(0.0f, enemy.PetrifyTimer - dt);
                if (!profile.IsSlowedByPetrify)
                {
                    enemy.IsMoving = false;
                    continue;
                }

                actionDt = dt * profile.PetrifySlowFactor;
            }

            enemy.AttackPoseTimer = MathF.Max(0.0f, enemy.AttackPoseTimer - actionDt);
            enemy.AttackCooldown = MathF.Max(0.0f, enemy.AttackCooldown - actionDt);

            // Enemies with self-contained targeting/wandering rules:
            if (enemy.Kind == EnemyKind.CursedHex)
            {
                StepCursedHex(enemy, actionDt, bounds, simulation);
                continue;
            }

            if (enemy.Kind == EnemyKind.CorrosiveSlime)
            {
                StepCorrosiveSlime(enemy, profile, actionDt, bounds, simulation, hasCameraFocus, cameraFocus);
                continue;
            }

            if (enemy.Kind == EnemyKind.KoboldPickpocket)
            {
                StepKoboldPickpocket(enemy, actionDt, bounds, simulation, hasCameraFocus, cameraFocus);
                continue;
            }

            if (enemy.Kind == EnemyKind.BloodLeech)
            {
                StepBloodLeech(enemy, profile, actionDt, bounds, simulation, hasCameraFocus, cameraFocus);
                continue;
            }

            // Cultist Shade periodic invisibility cycle.
            if (enemy.Kind == EnemyKind.CultistShade)
            {
                enemy.StateTimer -= actionDt;
                if (enemy.StateTimer <= 0.0f)
                {
                    enemy.IsInvisible = !enemy.IsInvisible;
                    enemy.StateTimer = enemy.IsInvisible
                        ? profile.InvisibleDuration
                        : profile.VisibleDuration;
                }
            }

            if (enemy.Kind == EnemyKind.CultArchmage)
            {
                StepCultArchmage(enemy, profile, actionDt, bounds, simulation, hasCameraFocus, cameraFocus);
                continue;
            }

            if (TryFindStenchHeroToFlee(enemy.Position, simulation, out Vector2 stenchHeroPos))
            {
                StepFleeFromPosition(enemy, stenchHeroPos, actionDt, bounds);
                continue;
            }

            int targetSlot = FindTargetHeroPreferringNonStench(enemy.Position, simulation);
            if (targetSlot < 0)
            {
                StepWander(enemy, actionDt, bounds, simulation.Rng);
                continue;
            }

            SimHeroState targetHero = simulation.Heroes[targetSlot];
            if (targetHero.IsStenchCharmActive)
            {
                float fleeRange = MathF.Max(StenchAggroFleeRadius, profile.RangedRange + 1.0f);
                if (enemy.Position.DistanceSquaredTo(targetHero.Position) <= fleeRange * fleeRange)
                {
                    StepFleeFromPosition(enemy, targetHero.Position, actionDt, bounds);
                }
                else
                {
                    StepWander(enemy, actionDt, bounds, simulation.Rng);
                }

                continue;
            }
            switch (enemy.Kind)
            {
                case EnemyKind.Wraith:
                case EnemyKind.Ghoul:
                case EnemyKind.CultistShade:
                    StepMeleeChaser(enemy, profile, targetHero, actionDt, bounds, simulation, hasCameraFocus, cameraFocus);
                    break;

                case EnemyKind.Hellhound:
                    StepHellhound(enemy, profile, targetHero, actionDt, bounds, simulation, hasCameraFocus, cameraFocus);
                    break;

                case EnemyKind.GoblinBomber:
                    StepGoblinBomber(enemy, profile, targetHero, actionDt, bounds, simulation, hasCameraFocus, cameraFocus);
                    break;

                case EnemyKind.Reaper:
                    StepReaper(enemy, profile, targetHero, actionDt, bounds, simulation, hasCameraFocus, cameraFocus);
                    break;

                case EnemyKind.BoneDragon:
                    StepBoneDragon(enemy, profile, targetHero, actionDt, bounds, simulation, hasCameraFocus, cameraFocus);
                    break;
            }
        }

        SyncHexedHeroSlot(simulation);
        ApplySoftSeparation(dt, bounds);
        ApplyGeneratorPushout(simulation.Generators.Generators, bounds);

        DungeonMap? dungeonMap = simulation.CurrentMap;
        if (dungeonMap != null)
        {
            for (int i = 0; i < _enemies.Count; i++)
            {
                SimEnemyState enemy = _enemies[i];
                if (!enemy.IsAlive)
                {
                    continue;
                }

                if (enemy.Kind == EnemyKind.BloodLeech && enemy.LatchedHeroSlot >= 0)
                {
                    continue;
                }

                if (enemy.Kind == EnemyKind.CursedHex && enemy.AttachedHeroSlot >= 0)
                {
                    continue;
                }

                if (enemy.Position == enemy.PrevPosition)
                {
                    continue;
                }

                enemy.Position = dungeonMap.ResolveEnemyCircleCollision(enemy.Position, enemy.CollisionRadius);
            }
        }
    }

    private void SyncHexedHeroSlot(GameSimulation simulation)
    {
        int hexedSlot = -1;
        for (int i = 0; i < _enemies.Count; i++)
        {
            SimEnemyState enemy = _enemies[i];
            if (!enemy.IsAlive || enemy.Kind != EnemyKind.CursedHex || enemy.AttachedHeroSlot < 0)
            {
                continue;
            }

            int slot = enemy.AttachedHeroSlot;
            if (slot < GameSimulation.MaxPlayers)
            {
                SimHeroState host = simulation.Heroes[slot];
                if (host.IsInPlay && !host.IsInvisibleToEnemies)
                {
                    hexedSlot = slot;
                    break;
                }
            }
        }

        simulation.HexedHeroSlot = hexedSlot;
    }

    /// <summary>
    /// Compacts dead enemies out of the active list while preserving deterministic order.
    /// </summary>
    public void PruneDead()
    {
        int writeIndex = 0;
        for (int readIndex = 0; readIndex < _enemies.Count; readIndex++)
        {
            SimEnemyState enemy = _enemies[readIndex];
            if (enemy.IsAlive)
            {
                _enemies[writeIndex++] = enemy;
            }
        }

        if (writeIndex < _enemies.Count)
        {
            _enemies.RemoveRange(writeIndex, _enemies.Count - writeIndex);
        }
    }

    private static bool TryFindStenchHeroToFlee(
        Vector2 enemyPos,
        GameSimulation simulation,
        out Vector2 stenchHeroPos)
    {
        stenchHeroPos = Vector2.Zero;
        float closeRadiusSq = StenchCloseRepelRadius * StenchCloseRepelRadius;
        float aggroRadiusSq = StenchAggroFleeRadius * StenchAggroFleeRadius;

        int nearestCloseSlot = -1;
        float nearestCloseDistSq = closeRadiusSq;
        int nearestAggroSlot = -1;
        float nearestAggroDistSq = aggroRadiusSq;
        bool hasNonStenchVisibleHero = false;

        for (int h = 0; h < GameSimulation.MaxPlayers; h++)
        {
            SimHeroState hero = simulation.Heroes[h];
            if (!hero.IsInPlay || hero.IsInvisibleToEnemies)
            {
                continue;
            }

            if (!hero.IsStenchCharmActive)
            {
                hasNonStenchVisibleHero = true;
                continue;
            }

            float distSq = enemyPos.DistanceSquaredTo(hero.Position);
            if (distSq <= closeRadiusSq && (nearestCloseSlot < 0 || distSq < nearestCloseDistSq))
            {
                nearestCloseSlot = h;
                nearestCloseDistSq = distSq;
            }

            if (distSq <= aggroRadiusSq && (nearestAggroSlot < 0 || distSq < nearestAggroDistSq))
            {
                nearestAggroSlot = h;
                nearestAggroDistSq = distSq;
            }
        }

        if (nearestCloseSlot >= 0)
        {
            stenchHeroPos = simulation.Heroes[nearestCloseSlot].Position;
            return true;
        }

        if (!hasNonStenchVisibleHero && nearestAggroSlot >= 0)
        {
            stenchHeroPos = simulation.Heroes[nearestAggroSlot].Position;
            return true;
        }

        return false;
    }

    private static int FindTargetHeroPreferringNonStench(Vector2 enemyPos, GameSimulation simulation)
    {
        int defaultSlot = simulation.FindNearestVisibleHero(enemyPos);
        if (defaultSlot < 0 || !simulation.Heroes[defaultSlot].IsStenchCharmActive)
        {
            return defaultSlot;
        }

        int bestNonStench = -1;
        float bestDistSq = float.PositiveInfinity;
        for (int h = 0; h < GameSimulation.MaxPlayers; h++)
        {
            SimHeroState candidate = simulation.Heroes[h];
            if (!candidate.IsInPlay || candidate.IsInvisibleToEnemies || candidate.IsStenchCharmActive)
            {
                continue;
            }

            float distSq = enemyPos.DistanceSquaredTo(candidate.Position);
            if (bestNonStench < 0 || distSq < bestDistSq)
            {
                bestNonStench = h;
                bestDistSq = distSq;
            }
        }

        return bestNonStench >= 0 ? bestNonStench : defaultSlot;
    }

    private static void StepFleeFromPosition(
        SimEnemyState enemy,
        Vector2 threatPos,
        float dt,
        Rect2 bounds)
    {
        Vector2 fromThreat = enemy.Position - threatPos;
        Vector2 awayDir = fromThreat.LengthSquared() > DirectionEpsilonSq
            ? NormalizeSafe(fromThreat)
            : new Vector2(MathF.Cos(enemy.Id * 1.37f), MathF.Sin(enemy.Id * 1.37f));

        Vector2 desired = enemy.Position + awayDir * (enemy.MoveSpeed * dt);
        Vector2 clamped = ClampToBounds(desired, bounds, enemy.CollisionRadius);

        // If pinned against a room wall, strafe tangentially so fleeing enemies keep moving smoothly.
        if (clamped.DistanceSquaredTo(enemy.Position) < 0.0001f)
        {
            Vector2 tangent = (enemy.Id & 1U) == 0U
                ? new Vector2(-awayDir.Y, awayDir.X)
                : new Vector2(awayDir.Y, -awayDir.X);
            clamped = ClampToBounds(enemy.Position + tangent * (enemy.MoveSpeed * dt), bounds, enemy.CollisionRadius);
            if (clamped.DistanceSquaredTo(enemy.Position) < 0.0001f)
            {
                tangent = -tangent;
                clamped = ClampToBounds(enemy.Position + tangent * (enemy.MoveSpeed * dt), bounds, enemy.CollisionRadius);
            }

            enemy.FacingDirection = tangent;
        }
        else
        {
            enemy.FacingDirection = awayDir;
        }

        enemy.Position = clamped;
        enemy.IsMoving = true;
        enemy.WalkTime = (enemy.WalkTime + dt * 11.5f) % Mathf.Tau;
    }

    private static void StepWander(SimEnemyState enemy, float dt, Rect2 bounds, DeterministicRng rng)
    {
        enemy.WanderTimer -= dt;
        if (enemy.WanderTimer <= 0.0f || enemy.WanderDirection.LengthSquared() <= DirectionEpsilonSq)
        {
            float angle = rng.NextFloat(0.0f, Mathf.Tau);
            enemy.WanderDirection = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
            enemy.WanderTimer = rng.NextFloat(1.0f, 2.2f);
        }

        Vector2 dir = NormalizeSafe(enemy.WanderDirection);
        Vector2 desired = enemy.Position + dir * (enemy.MoveSpeed * 0.55f * dt);
        Vector2 clamped = ClampToBounds(desired, bounds, enemy.CollisionRadius);

        // Bounce wander direction off walls so wandering enemies don't hug corners.
        if (MathF.Abs(clamped.X - desired.X) > 0.001f)
        {
            enemy.WanderDirection = new Vector2(-dir.X, dir.Y);
        }

        if (MathF.Abs(clamped.Y - desired.Y) > 0.001f)
        {
            enemy.WanderDirection = new Vector2(enemy.WanderDirection.X, -dir.Y);
        }

        enemy.Position = clamped;
        enemy.FacingDirection = dir;
        enemy.IsMoving = true;
        enemy.WalkTime = (enemy.WalkTime + dt * 7.5f) % Mathf.Tau;
    }

    private static bool IsOnScreen(Vector2 position, bool hasCameraFocus, Vector2 cameraFocus)
    {
        return hasCameraFocus && GameSimulation.IsPositionOnScreen(position, cameraFocus);
    }

    private static bool HasLineOfSightToHero(
        GameSimulation simulation,
        Vector2 from,
        Vector2 to,
        float projectileRadius)
    {
        DungeonMap? map = simulation.CurrentMap;
        return map == null || map.HasProjectileLineOfSight(from, to, projectileRadius);
    }

    private static bool TryComputeClearProjectileSpawn(
        GameSimulation simulation,
        Vector2 enemyPos,
        Vector2 desiredSpawnPos,
        Rect2 bounds,
        float projectileRadius,
        out Vector2 spawnPos)
    {
        spawnPos = ClampToBounds(desiredSpawnPos, bounds, projectileRadius + 0.02f);
        DungeonMap? map = simulation.CurrentMap;
        return map == null || map.HasProjectileLineOfSight(enemyPos, spawnPos, projectileRadius);
    }

    private static void StepMeleeChaser(
        SimEnemyState enemy,
        EnemyProfile profile,
        SimHeroState targetHero,
        float dt,
        Rect2 bounds,
        GameSimulation simulation,
        bool hasCameraFocus,
        Vector2 cameraFocus)
    {
        Vector2 toHero = targetHero.Position - enemy.Position;
        float distSq = toHero.LengthSquared();
        float dist = distSq > DirectionEpsilonSq ? MathF.Sqrt(distSq) : 0.0f;
        Vector2 dir = dist > 0.001f ? toHero / dist : enemy.FacingDirection;
        enemy.FacingDirection = dir;

        float contactDist = enemy.CollisionRadius + targetHero.CollisionRadius;
        float strikeDist = contactDist + 0.35f;

        if (dist > contactDist * 0.92f)
        {
            float stepDist = MathF.Min(enemy.MoveSpeed * dt, MathF.Max(0.0f, dist - contactDist * 0.88f));
            enemy.Position = ClampToBounds(enemy.Position + dir * stepDist, bounds, enemy.CollisionRadius);
            enemy.IsMoving = stepDist > 0.0005f;
            enemy.WalkTime = (enemy.WalkTime + dt * 10.0f) % Mathf.Tau;
        }
        else
        {
            enemy.IsMoving = false;
            enemy.WalkTime = (enemy.WalkTime + dt * 3.0f) % Mathf.Tau;
        }

        if (enemy.Position.DistanceSquaredTo(targetHero.Position) <= strikeDist * strikeDist
            && enemy.AttackCooldown <= 0.0f
            && !targetHero.IsMeleeDashing
            && IsOnScreen(enemy.Position, hasCameraFocus, cameraFocus))
        {
            simulation.ApplyDamageToHero(targetHero.SlotIndex, enemy.ContactDamage, ignoreArmor: false, sourceSlot: -1);
            enemy.AttackCooldown = profile.AttackCooldown;
            enemy.AttackPoseTimer = 0.22f;
        }
    }

    private static void StepHellhound(
        SimEnemyState enemy,
        EnemyProfile profile,
        SimHeroState targetHero,
        float dt,
        Rect2 bounds,
        GameSimulation simulation,
        bool hasCameraFocus,
        Vector2 cameraFocus)
    {
        Vector2 toHero = targetHero.Position - enemy.Position;
        float distSq = toHero.LengthSquared();
        float dist = distSq > DirectionEpsilonSq ? MathF.Sqrt(distSq) : 0.0f;
        Vector2 dir = dist > 0.001f ? toHero / dist : enemy.FacingDirection;
        enemy.FacingDirection = dir;

        float contactDist = enemy.CollisionRadius + targetHero.CollisionRadius;
        float biteDist = contactDist + 0.42f;

        if (dist > contactDist * 0.92f)
        {
            float stepDist = MathF.Min(enemy.MoveSpeed * dt, MathF.Max(0.0f, dist - contactDist * 0.88f));
            enemy.Position = ClampToBounds(enemy.Position + dir * stepDist, bounds, enemy.CollisionRadius);
            enemy.IsMoving = stepDist > 0.0005f;
            enemy.WalkTime = (enemy.WalkTime + dt * 10.5f) % Mathf.Tau;
        }
        else
        {
            enemy.IsMoving = false;
            enemy.WalkTime = (enemy.WalkTime + dt * 3.0f) % Mathf.Tau;
        }

        if (enemy.AttackCooldown > 0.0f || !IsOnScreen(enemy.Position, hasCameraFocus, cameraFocus))
        {
            return;
        }

        // Bite in melee up close; spit fireballs at medium/long range.
        float currentDist = enemy.Position.DistanceTo(targetHero.Position);
        if (currentDist <= biteDist)
        {
            if (!targetHero.IsMeleeDashing)
            {
                simulation.ApplyDamageToHero(targetHero.SlotIndex, enemy.ContactDamage, ignoreArmor: false, sourceSlot: -1);
                enemy.AttackCooldown = profile.AttackCooldown;
                enemy.AttackPoseTimer = 0.24f;
            }
        }
        else if (currentDist >= HellhoundPreferredMinRange
            && currentDist <= profile.RangedRange
            && HasLineOfSightToHero(simulation, enemy.Position, targetHero.Position, HellhoundFireballRadius)
            && TryComputeClearProjectileSpawn(
                simulation,
                enemy.Position,
                enemy.Position + dir * (enemy.CollisionRadius + 0.30f),
                bounds,
                HellhoundFireballRadius,
                out Vector2 spawnPos))
        {
            int fireballDamage = EnemyData.ComputeRangedDamage(enemy.Kind, enemy.Tier);
            simulation.Projectiles.Spawn(new ProjectileSpawnRequest(
                Kind: ProjectileKind.EnemyFireball,
                OwnerKind: ProjectileOwnerKind.Enemy,
                OwnerSlot: -1,
                Origin: spawnPos,
                Direction: dir,
                Speed: HellhoundFireballSpeed,
                Radius: HellhoundFireballRadius,
                Damage: fireballDamage,
                Lifetime: HellhoundFireballLifetime));

            enemy.AttackCooldown = profile.RangedCooldown;
            enemy.AttackPoseTimer = 0.24f;
        }
    }

    private static void StepGoblinBomber(
        SimEnemyState enemy,
        EnemyProfile profile,
        SimHeroState targetHero,
        float dt,
        Rect2 bounds,
        GameSimulation simulation,
        bool hasCameraFocus,
        Vector2 cameraFocus)
    {
        Vector2 toHero = targetHero.Position - enemy.Position;
        float distSq = toHero.LengthSquared();
        float dist = distSq > DirectionEpsilonSq ? MathF.Sqrt(distSq) : 0.0f;
        Vector2 dirToHero = dist > 0.001f ? toHero / dist : Vector2.Right;
        bool isOnScreenBeforeMove = IsOnScreen(enemy.Position, hasCameraFocus, cameraFocus);

        // Flee when a hero approaches within FleeRadius; otherwise close in until on-screen and within throw distance.
        if (dist < profile.FleeRadius)
        {
            Vector2 awayDir = -dirToHero;
            Vector2 desired = enemy.Position + awayDir * (enemy.MoveSpeed * dt);
            Vector2 clamped = ClampToBounds(desired, bounds, enemy.CollisionRadius);

            // If pinned against a room wall, strafe tangentially so the goblin keeps kiting.
            if (clamped.DistanceSquaredTo(enemy.Position) < 0.0001f)
            {
                Vector2 tangent = (enemy.Id & 1U) == 0U
                    ? new Vector2(-awayDir.Y, awayDir.X)
                    : new Vector2(awayDir.Y, -awayDir.X);
                clamped = ClampToBounds(enemy.Position + tangent * (enemy.MoveSpeed * dt), bounds, enemy.CollisionRadius);
                enemy.FacingDirection = tangent;
            }
            else
            {
                enemy.FacingDirection = awayDir;
            }

            enemy.Position = clamped;
            enemy.IsMoving = true;
            enemy.WalkTime = (enemy.WalkTime + dt * 12.0f) % Mathf.Tau;
        }
        else if (dist > profile.RangedRange * 0.85f || !isOnScreenBeforeMove)
        {
            enemy.Position = ClampToBounds(
                enemy.Position + dirToHero * (enemy.MoveSpeed * 0.85f * dt),
                bounds,
                enemy.CollisionRadius);
            enemy.FacingDirection = dirToHero;
            enemy.IsMoving = true;
            enemy.WalkTime = (enemy.WalkTime + dt * 10.0f) % Mathf.Tau;
        }
        else
        {
            enemy.FacingDirection = dirToHero;
            enemy.IsMoving = false;
            enemy.WalkTime = (enemy.WalkTime + dt * 3.0f) % Mathf.Tau;
        }

        // Lob arcing bombs toward the hero only when on screen, in range, off cooldown, and with clear line of sight.
        float throwDist = enemy.Position.DistanceTo(targetHero.Position);
        if (throwDist <= profile.RangedRange
            && enemy.AttackCooldown <= 0.0f
            && IsOnScreen(enemy.Position, hasCameraFocus, cameraFocus)
            && HasLineOfSightToHero(simulation, enemy.Position, targetHero.Position, GoblinBombRadius))
        {
            Vector2 throwDir = throwDist > 0.001f
                ? (targetHero.Position - enemy.Position) / throwDist
                : enemy.FacingDirection;
            enemy.FacingDirection = throwDir;

            if (!TryComputeClearProjectileSpawn(
                    simulation,
                    enemy.Position,
                    enemy.Position + throwDir * (enemy.CollisionRadius + 0.25f),
                    bounds,
                    GoblinBombRadius,
                    out Vector2 spawnPos))
            {
                return;
            }

            Vector2 toTargetFromSpawn = targetHero.Position - spawnPos;
            float flightDist = toTargetFromSpawn.Length();
            Vector2 launchDir = flightDist > 0.001f ? toTargetFromSpawn / flightDist : throwDir;

            float flightTime = Math.Clamp(flightDist / 7.5f, 0.45f, 1.25f);
            float horizSpeed = MathF.Max(0.5f, flightDist / flightTime);
            float initialVy = (0.5f * GoblinBombGravity * flightTime * flightTime - GoblinBombInitialHeight) / flightTime;

            int bombDamage = EnemyData.ComputeRangedDamage(enemy.Kind, enemy.Tier);
            simulation.Projectiles.Spawn(new ProjectileSpawnRequest(
                Kind: ProjectileKind.GoblinBomb,
                OwnerKind: ProjectileOwnerKind.Enemy,
                OwnerSlot: -1,
                Origin: spawnPos,
                Direction: launchDir,
                Speed: horizSpeed,
                Radius: GoblinBombRadius,
                Damage: bombDamage,
                Lifetime: flightTime + 0.55f,
                AppliesVenom: false,
                IsLobbed: true,
                InitialHeight: GoblinBombInitialHeight,
                InitialVerticalVelocity: initialVy,
                Gravity: GoblinBombGravity));

            enemy.AttackCooldown = profile.RangedCooldown;
            enemy.AttackPoseTimer = 0.34f;
        }
    }

    private static void StepReaper(
        SimEnemyState enemy,
        EnemyProfile profile,
        SimHeroState targetHero,
        float dt,
        Rect2 bounds,
        GameSimulation simulation,
        bool hasCameraFocus,
        Vector2 cameraFocus)
    {
        Vector2 toHero = targetHero.Position - enemy.Position;
        float distSq = toHero.LengthSquared();
        float dist = distSq > DirectionEpsilonSq ? MathF.Sqrt(distSq) : 0.0f;
        Vector2 dir = dist > 0.001f ? toHero / dist : enemy.FacingDirection;
        enemy.FacingDirection = dir;

        float contactDist = enemy.CollisionRadius + targetHero.CollisionRadius;
        float drainDist = contactDist + 0.25f;

        if (dist > contactDist * 0.85f)
        {
            float stepDist = MathF.Min(enemy.MoveSpeed * dt, MathF.Max(0.0f, dist - contactDist * 0.80f));
            enemy.Position = ClampToBounds(enemy.Position + dir * stepDist, bounds, enemy.CollisionRadius);
            enemy.IsMoving = stepDist > 0.0005f;
            enemy.WalkTime = (enemy.WalkTime + dt * 9.0f) % Mathf.Tau;
        }
        else
        {
            enemy.IsMoving = false;
            enemy.WalkTime = (enemy.WalkTime + dt * 3.0f) % Mathf.Tau;
        }

        if (enemy.Position.DistanceSquaredTo(targetHero.Position) <= drainDist * drainDist
            && enemy.AttackCooldown <= 0.0f
            && !targetHero.IsMeleeDashing
            && IsOnScreen(enemy.Position, hasCameraFocus, cameraFocus))
        {
            int remainingCap = Math.Max(0, enemy.DrainCap - enemy.DrainedTotal);
            int drainAttempt = Math.Min(enemy.ContactDamage, remainingCap);
            if (drainAttempt > 0)
            {
                int drained = simulation.ApplyDamageToHero(
                    targetHero.SlotIndex,
                    drainAttempt,
                    ignoreArmor: false,
                    sourceSlot: -1);

                // Count at least drainAttempt toward the cap so Stone Form / high armor still exhausts Reaper fairly.
                enemy.DrainedTotal += Math.Max(drained, drainAttempt);
            }

            enemy.AttackCooldown = profile.AttackCooldown;
            enemy.AttackPoseTimer = 0.22f;

            if (enemy.DrainedTotal >= enemy.DrainCap)
            {
                enemy.IsAlive = false;
                enemy.IsMoving = false;
                simulation.OnEnemyVanishedInternal(enemy);
            }
        }
    }

    private static void StepKoboldPickpocket(
        SimEnemyState enemy,
        float dt,
        Rect2 bounds,
        GameSimulation simulation,
        bool hasCameraFocus,
        Vector2 cameraFocus)
    {
        if (enemy.IsFleeing)
        {
            Vector2 exitTarget = ClampToBounds(simulation.RoomExitPosition, bounds, enemy.CollisionRadius);
            Vector2 toExit = exitTarget - enemy.Position;
            float exitDistSq = toExit.LengthSquared();
            if (exitDistSq <= KoboldExitVanishRadius * KoboldExitVanishRadius)
            {
                enemy.IsAlive = false;
                enemy.IsMoving = false;
                enemy.Venom.Clear();
                simulation.OnEnemyVanishedInternal(enemy);
                return;
            }

            Vector2 fleeDir = toExit / MathF.Sqrt(exitDistSq);
            enemy.FacingDirection = fleeDir;
            enemy.Position = ClampToBounds(
                enemy.Position + fleeDir * (enemy.MoveSpeed * 1.15f * dt),
                bounds,
                enemy.CollisionRadius);
            enemy.IsMoving = true;
            enemy.WalkTime = (enemy.WalkTime + dt * 13.5f) % Mathf.Tau;

            if (enemy.Position.DistanceSquaredTo(exitTarget) <= KoboldExitVanishRadius * KoboldExitVanishRadius)
            {
                enemy.IsAlive = false;
                enemy.IsMoving = false;
                enemy.Venom.Clear();
                simulation.OnEnemyVanishedInternal(enemy);
            }

            return;
        }

        if (TryFindStenchHeroToFlee(enemy.Position, simulation, out Vector2 stenchPos))
        {
            StepFleeFromPosition(enemy, stenchPos, dt, bounds);
            return;
        }

        int targetSlot = FindRichestVisibleHero(enemy.Position, simulation);
        if (targetSlot < 0)
        {
            StepWander(enemy, dt, bounds, simulation.Rng);
            return;
        }

        SimHeroState targetHero = simulation.Heroes[targetSlot];
        Vector2 toHero = targetHero.Position - enemy.Position;
        float distSq = toHero.LengthSquared();
        float dist = distSq > DirectionEpsilonSq ? MathF.Sqrt(distSq) : 0.0f;
        Vector2 dir = dist > 0.001f ? toHero / dist : enemy.FacingDirection;
        enemy.FacingDirection = dir;

        enemy.Position = ClampToBounds(enemy.Position + dir * (enemy.MoveSpeed * dt), bounds, enemy.CollisionRadius);
        enemy.IsMoving = true;
        enemy.WalkTime = (enemy.WalkTime + dt * 12.5f) % Mathf.Tau;

        float stealDist = enemy.CollisionRadius + targetHero.CollisionRadius + 0.15f;
        if (enemy.Position.DistanceSquaredTo(targetHero.Position) <= stealDist * stealDist
            && !targetHero.IsMeleeDashing
            && IsOnScreen(enemy.Position, hasCameraFocus, cameraFocus))
        {
            if (targetHero.Potions > 0)
            {
                targetHero.Potions--;
                enemy.StolenPotions = 1;
            }
            else
            {
                int stolen = Math.Min(150, targetHero.Gold);
                targetHero.Gold -= stolen;
                enemy.StolenGold = Math.Max(50, stolen);
            }

            enemy.IsFleeing = true;
            enemy.AttackPoseTimer = 0.28f;
        }
    }

    private static int FindRichestVisibleHero(Vector2 fromPos, GameSimulation simulation)
    {
        bool hasNonStenchVisible = false;
        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            SimHeroState candidate = simulation.Heroes[i];
            if (candidate.IsInPlay && !candidate.IsInvisibleToEnemies && !candidate.IsStenchCharmActive)
            {
                hasNonStenchVisible = true;
                break;
            }
        }

        // Respect Cursed Hex aggro override when the marked hero is alive, visible, and not avoided due to Stench Charm.
        int hexedSlot = simulation.HexedHeroSlot;
        if (hexedSlot >= 0 && hexedSlot < GameSimulation.MaxPlayers)
        {
            SimHeroState hexedHero = simulation.Heroes[hexedSlot];
            if (hexedHero.IsInPlay
                && !hexedHero.IsInvisibleToEnemies
                && (!hasNonStenchVisible || !hexedHero.IsStenchCharmActive))
            {
                return hexedSlot;
            }
        }

        int bestSlot = -1;
        int bestWealth = -1;
        float bestDistSq = float.PositiveInfinity;

        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            SimHeroState candidate = simulation.Heroes[i];
            if (!candidate.IsInPlay || candidate.IsInvisibleToEnemies)
            {
                continue;
            }

            if (hasNonStenchVisible && candidate.IsStenchCharmActive)
            {
                continue;
            }

            int wealth = candidate.Potions * 500 + candidate.Gold;
            float distSq = fromPos.DistanceSquaredTo(candidate.Position);
            if (bestSlot < 0
                || wealth > bestWealth
                || (wealth == bestWealth && distSq < bestDistSq))
            {
                bestSlot = i;
                bestWealth = wealth;
                bestDistSq = distSq;
            }
        }

        return bestSlot;
    }

    private static void StepBloodLeech(
        SimEnemyState enemy,
        EnemyProfile profile,
        float dt,
        Rect2 bounds,
        GameSimulation simulation,
        bool hasCameraFocus,
        Vector2 cameraFocus)
    {
        enemy.LatchBounceCooldown = MathF.Max(0.0f, enemy.LatchBounceCooldown - dt);

        if (enemy.LatchedHeroSlot >= 0 && enemy.LatchedHeroSlot < GameSimulation.MaxPlayers)
        {
            SimHeroState host = simulation.Heroes[enemy.LatchedHeroSlot];
            if (!host.IsInPlay || host.IsInvisibleToEnemies || host.IsStenchCharmActive)
            {
                enemy.LatchedHeroSlot = -1;
                enemy.LatchBounceCooldown = 0.5f;
            }
            else if (enemy.Position.DistanceSquaredTo(host.Position) > 2.25f * 2.25f)
            {
                // Host walked away while leech was frozen by Petrify.
                enemy.LatchedHeroSlot = -1;
            }
            else
            {
                float offsetX = host.AimDirection.X >= 0.0f ? -0.34f : 0.34f;
                Vector2 ridePos = ClampToBounds(host.Position + new Vector2(offsetX, 0.14f), bounds, enemy.CollisionRadius);
                enemy.Position = ridePos;
                enemy.FacingDirection = NormalizeSafe(host.Position - enemy.Position);
                enemy.IsMoving = false;
                enemy.WalkTime = (enemy.WalkTime + dt * 11.0f) % Mathf.Tau;

                if (enemy.AttackCooldown <= 0.0f && IsOnScreen(enemy.Position, hasCameraFocus, cameraFocus))
                {
                    simulation.ApplyDamageToHero(host.SlotIndex, enemy.ContactDamage, ignoreArmor: false, sourceSlot: -1);
                    enemy.AttackCooldown = profile.AttackCooldown;
                    enemy.AttackPoseTimer = 0.20f;
                }

                return;
            }
        }

        if (TryFindStenchHeroToFlee(enemy.Position, simulation, out Vector2 stenchPos))
        {
            StepFleeFromPosition(enemy, stenchPos, dt, bounds);
            return;
        }

        int targetSlot = FindTargetHeroPreferringNonStench(enemy.Position, simulation);
        if (targetSlot < 0)
        {
            StepWander(enemy, dt, bounds, simulation.Rng);
            return;
        }

        SimHeroState targetHero = simulation.Heroes[targetSlot];
        Vector2 toHero = targetHero.Position - enemy.Position;
        float distSq = toHero.LengthSquared();
        float dist = distSq > DirectionEpsilonSq ? MathF.Sqrt(distSq) : 0.0f;
        Vector2 dir = dist > 0.001f ? toHero / dist : enemy.FacingDirection;
        enemy.FacingDirection = dir;

        enemy.Position = ClampToBounds(enemy.Position + dir * (enemy.MoveSpeed * dt), bounds, enemy.CollisionRadius);
        enemy.IsMoving = true;
        enemy.WalkTime = (enemy.WalkTime + dt * 11.5f) % Mathf.Tau;

        float latchDist = enemy.CollisionRadius + targetHero.CollisionRadius + 0.15f;
        if (enemy.LatchBounceCooldown <= 0.0f
            && !targetHero.IsMeleeDashing
            && enemy.Position.DistanceSquaredTo(targetHero.Position) <= latchDist * latchDist
            && IsOnScreen(enemy.Position, hasCameraFocus, cameraFocus))
        {
            if (targetHero.IsStoneForm)
            {
                // Vesper's Stone Form blocks Blood Leech latching and knocks it back with stone pebbles.
                Vector2 away = NormalizeSafe(enemy.Position - targetHero.Position);
                enemy.Position = ClampToBounds(enemy.Position + away * 0.95f, bounds, enemy.CollisionRadius);
                enemy.LatchBounceCooldown = 0.65f;
                enemy.AttackPoseTimer = 0.18f;
                simulation.EmitStoneFormBounceInternal(targetHero.SlotIndex, enemy.Position);
            }
            else
            {
                enemy.LatchedHeroSlot = targetHero.SlotIndex;
                enemy.AttackCooldown = 0.25f;
            }
        }
    }

    private static void StepCursedHex(
        SimEnemyState enemy,
        float dt,
        Rect2 bounds,
        GameSimulation simulation)
    {
        enemy.HexTransferCooldown = MathF.Max(0.0f, enemy.HexTransferCooldown - dt);
        enemy.OrbitAngle = (enemy.OrbitAngle + dt * 3.4f) % Mathf.Tau;

        if (enemy.AttachedHeroSlot >= 0 && enemy.AttachedHeroSlot < GameSimulation.MaxPlayers)
        {
            SimHeroState host = simulation.Heroes[enemy.AttachedHeroSlot];
            if (!host.IsInPlay)
            {
                enemy.AttachedHeroSlot = -1;
            }
            else if (host.IsInvisibleToEnemies)
            {
                int nextSlot = simulation.FindNearestVisibleHeroExcluding(host.Position, host.SlotIndex);
                enemy.AttachedHeroSlot = nextSlot;
                enemy.HexTransferCooldown = HexTransferCooldownDuration;
                if (nextSlot >= 0)
                {
                    host = simulation.Heroes[nextSlot];
                }
            }

            if (enemy.AttachedHeroSlot >= 0)
            {
                host = simulation.Heroes[enemy.AttachedHeroSlot];

                // Pass by touch to another living visible hero.
                if (enemy.HexTransferCooldown <= 0.0f)
                {
                    for (int h = 0; h < GameSimulation.MaxPlayers; h++)
                    {
                        if (h == host.SlotIndex)
                        {
                            continue;
                        }

                        SimHeroState other = simulation.Heroes[h];
                        if (!other.IsInPlay || other.IsInvisibleToEnemies)
                        {
                            continue;
                        }

                        float touchDist = host.CollisionRadius + other.CollisionRadius + 0.15f;
                        if (host.Position.DistanceSquaredTo(other.Position) <= touchDist * touchDist)
                        {
                            enemy.AttachedHeroSlot = h;
                            enemy.HexTransferCooldown = HexTransferCooldownDuration;
                            host = other;
                            break;
                        }
                    }
                }

                Vector2 orbitOffset = new(MathF.Cos(enemy.OrbitAngle) * 0.62f, MathF.Sin(enemy.OrbitAngle) * 0.42f);
                enemy.Position = ClampToBounds(host.Position + orbitOffset, bounds, enemy.CollisionRadius);
                enemy.FacingDirection = Vector2.Right;
                enemy.IsMoving = true;
                enemy.WalkTime = (enemy.WalkTime + dt * 5.0f) % Mathf.Tau;
                return;
            }
        }

        // Free-floating Cursed Hex drifts toward the nearest visible hero to mark them.
        int targetSlot = simulation.FindNearestVisibleHeroIgnoringHex(enemy.Position);
        if (targetSlot < 0)
        {
            StepWander(enemy, dt, bounds, simulation.Rng);
            return;
        }

        SimHeroState targetHero = simulation.Heroes[targetSlot];
        Vector2 toHero = targetHero.Position - enemy.Position;
        float distSq = toHero.LengthSquared();
        if (distSq > DirectionEpsilonSq)
        {
            Vector2 dir = toHero / MathF.Sqrt(distSq);
            enemy.Position = ClampToBounds(enemy.Position + dir * (enemy.MoveSpeed * dt), bounds, enemy.CollisionRadius);
            enemy.FacingDirection = Vector2.Right;
            enemy.IsMoving = true;
            enemy.WalkTime = (enemy.WalkTime + dt * 6.0f) % Mathf.Tau;
        }

        float markDist = enemy.CollisionRadius + targetHero.CollisionRadius + 0.15f;
        if (!targetHero.IsMeleeDashing
            && enemy.Position.DistanceSquaredTo(targetHero.Position) <= markDist * markDist)
        {
            enemy.AttachedHeroSlot = targetHero.SlotIndex;
            enemy.HexTransferCooldown = HexTransferCooldownDuration;
        }
    }

    private static void StepCultArchmage(
        SimEnemyState enemy,
        EnemyProfile profile,
        float dt,
        Rect2 bounds,
        GameSimulation simulation,
        bool hasCameraFocus,
        Vector2 cameraFocus)
    {
        enemy.StateTimer -= dt;

        if (enemy.IsInvisible)
        {
            // Invisible phase between teleports: shot-immune & Imp-Turret-immune; wanders slowly.
            StepWander(enemy, dt * 0.65f, bounds, simulation.Rng);

            if (enemy.StateTimer <= 0.0f)
            {
                Vector2 dest = PickDeterministicTeleportSpot(enemy, bounds, simulation);
                enemy.Position = dest;
                enemy.PrevPosition = dest;
                enemy.IsInvisible = false;
                enemy.StateTimer = profile.VisibleDuration;
                enemy.AttackCooldown = 0.45f;
            }

            return;
        }

        // Visible casting phase: flee from Stench Charm heroes, otherwise maintain mid-range and fire hex bolts.
        if (TryFindStenchHeroToFlee(enemy.Position, simulation, out Vector2 stenchPos))
        {
            StepFleeFromPosition(enemy, stenchPos, dt, bounds);
            if (enemy.StateTimer <= 0.0f)
            {
                enemy.IsInvisible = true;
                enemy.StateTimer = profile.InvisibleDuration;
            }

            return;
        }

        int targetSlot = FindTargetHeroPreferringNonStench(enemy.Position, simulation);
        if (targetSlot < 0)
        {
            StepWander(enemy, dt, bounds, simulation.Rng);
        }
        else if (simulation.Heroes[targetSlot].IsStenchCharmActive)
        {
            SimHeroState stenchTarget = simulation.Heroes[targetSlot];
            float fleeRange = MathF.Max(StenchAggroFleeRadius, profile.RangedRange + 1.0f);
            if (enemy.Position.DistanceSquaredTo(stenchTarget.Position) <= fleeRange * fleeRange)
            {
                StepFleeFromPosition(enemy, stenchTarget.Position, dt, bounds);
            }
            else
            {
                StepWander(enemy, dt, bounds, simulation.Rng);
            }
        }
        else
        {
            SimHeroState targetHero = simulation.Heroes[targetSlot];
            Vector2 toHero = targetHero.Position - enemy.Position;
            float distSq = toHero.LengthSquared();
            float dist = distSq > DirectionEpsilonSq ? MathF.Sqrt(distSq) : 0.0f;
            Vector2 dir = dist > 0.001f ? toHero / dist : enemy.FacingDirection;
            enemy.FacingDirection = dir;

            bool isOnScreenBeforeMove = IsOnScreen(enemy.Position, hasCameraFocus, cameraFocus);

            if (dist < 3.6f)
            {
                enemy.Position = ClampToBounds(enemy.Position - dir * (enemy.MoveSpeed * 0.75f * dt), bounds, enemy.CollisionRadius);
                enemy.IsMoving = true;
                enemy.WalkTime = (enemy.WalkTime + dt * 8.5f) % Mathf.Tau;
            }
            else if (dist > 9.5f || !isOnScreenBeforeMove)
            {
                enemy.Position = ClampToBounds(enemy.Position + dir * (enemy.MoveSpeed * 0.70f * dt), bounds, enemy.CollisionRadius);
                enemy.IsMoving = true;
                enemy.WalkTime = (enemy.WalkTime + dt * 8.5f) % Mathf.Tau;
            }
            else
            {
                enemy.IsMoving = false;
                enemy.WalkTime = (enemy.WalkTime + dt * 3.0f) % Mathf.Tau;
            }

            if (enemy.AttackCooldown <= 0.0f
                && dist <= profile.RangedRange
                && IsOnScreen(enemy.Position, hasCameraFocus, cameraFocus)
                && HasLineOfSightToHero(simulation, enemy.Position, targetHero.Position, ArchmageHexBoltRadius)
                && TryComputeClearProjectileSpawn(
                    simulation,
                    enemy.Position,
                    enemy.Position + dir * (enemy.CollisionRadius + 0.30f),
                    bounds,
                    ArchmageHexBoltRadius,
                    out Vector2 spawnPos))
            {
                int boltDamage = EnemyData.ComputeRangedDamage(enemy.Kind, enemy.Tier);
                simulation.Projectiles.Spawn(new ProjectileSpawnRequest(
                    Kind: ProjectileKind.EnemyHexBolt,
                    OwnerKind: ProjectileOwnerKind.Enemy,
                    OwnerSlot: -1,
                    Origin: spawnPos,
                    Direction: dir,
                    Speed: ArchmageHexBoltSpeed,
                    Radius: ArchmageHexBoltRadius,
                    Damage: boltDamage,
                    Lifetime: ArchmageHexBoltLifetime));

                enemy.AttackCooldown = profile.RangedCooldown;
                enemy.AttackPoseTimer = 0.28f;
            }
        }

        if (enemy.StateTimer <= 0.0f)
        {
            enemy.IsInvisible = true;
            enemy.StateTimer = profile.InvisibleDuration;
        }
    }

    private static Vector2 PickDeterministicTeleportSpot(
        SimEnemyState enemy,
        Rect2 bounds,
        GameSimulation simulation)
    {
        float margin = enemy.CollisionRadius + 0.45f;
        float minX = bounds.Position.X + margin;
        float maxX = bounds.End.X - margin;
        float minZ = bounds.Position.Y + margin;
        float maxZ = bounds.End.Y - margin;

        if (minX > maxX)
        {
            minX = maxX = bounds.Position.X + bounds.Size.X * 0.5f;
        }

        if (minZ > maxZ)
        {
            minZ = maxZ = bounds.Position.Y + bounds.Size.Y * 0.5f;
        }

        IReadOnlyList<SimGeneratorState> generators = simulation.Generators.Generators;
        DungeonMap? dungeonMap = simulation.CurrentMap;
        Vector2 fallback = enemy.Position;

        for (int attempt = 0; attempt < 12; attempt++)
        {
            Vector2 candidate = new(
                simulation.Rng.NextFloat(minX, maxX),
                simulation.Rng.NextFloat(minZ, maxZ));

            if (dungeonMap != null && !dungeonMap.IsWalkableWorldPosition(candidate, enemy.CollisionRadius))
            {
                continue;
            }

            bool blocked = false;
            for (int h = 0; h < GameSimulation.MaxPlayers; h++)
            {
                SimHeroState hero = simulation.Heroes[h];
                if (!hero.IsInPlay || hero.IsMeleeDashing)
                {
                    continue;
                }

                float minHeroDist = 2.4f + enemy.CollisionRadius + hero.CollisionRadius;
                if (candidate.DistanceSquaredTo(hero.Position) < minHeroDist * minHeroDist)
                {
                    blocked = true;
                    break;
                }
            }

            if (blocked)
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

                float minGenDist = enemy.CollisionRadius + gen.CollisionRadius + 0.35f;
                if (candidate.DistanceSquaredTo(gen.Position) < minGenDist * minGenDist)
                {
                    blocked = true;
                    break;
                }
            }

            if (!blocked)
            {
                return candidate;
            }
        }

        Vector2 clampedFallback = ClampToBounds(fallback, bounds, enemy.CollisionRadius);
        if (dungeonMap != null && !dungeonMap.IsWalkableWorldPosition(clampedFallback, enemy.CollisionRadius))
        {
            return dungeonMap.FindNearestWalkablePosition(clampedFallback, enemy.CollisionRadius);
        }

        return clampedFallback;
    }

    private static void StepCorrosiveSlime(
        SimEnemyState enemy,
        EnemyProfile profile,
        float dt,
        Rect2 bounds,
        GameSimulation simulation,
        bool hasCameraFocus,
        Vector2 cameraFocus)
    {
        enemy.WanderTimer -= dt;
        if (enemy.WanderTimer <= 0.0f || enemy.WanderDirection.LengthSquared() <= DirectionEpsilonSq)
        {
            float angle = simulation.Rng.NextFloat(0.0f, Mathf.Tau);
            enemy.WanderDirection = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
            enemy.WanderTimer = simulation.Rng.NextFloat(1.8f, 3.4f);
        }

        Vector2 dir = NormalizeSafe(enemy.WanderDirection);
        Vector2 desired = enemy.Position + dir * (enemy.MoveSpeed * dt);
        Vector2 clamped = ClampToBounds(desired, bounds, enemy.CollisionRadius);

        if (MathF.Abs(clamped.X - desired.X) > 0.001f)
        {
            enemy.WanderDirection = new Vector2(-dir.X, dir.Y);
        }

        if (MathF.Abs(clamped.Y - desired.Y) > 0.001f)
        {
            enemy.WanderDirection = new Vector2(enemy.WanderDirection.X, -dir.Y);
        }

        enemy.Position = clamped;
        enemy.FacingDirection = dir;
        enemy.IsMoving = true;
        enemy.WalkTime = (enemy.WalkTime + dt * 5.2f) % Mathf.Tau;

        // Burn any living hero who steps into the slime puddle while on screen.
        if (enemy.AttackCooldown <= 0.0f && IsOnScreen(enemy.Position, hasCameraFocus, cameraFocus))
        {
            bool burnedAny = false;
            for (int h = 0; h < GameSimulation.MaxPlayers; h++)
            {
                SimHeroState hero = simulation.Heroes[h];
                if (!hero.IsInPlay || hero.IsMeleeDashing || HeroData.GetProfile(hero.HeroClass).IsAlwaysFlying)
                {
                    continue;
                }

                float burnDist = enemy.CollisionRadius + hero.CollisionRadius + 0.08f;
                if (enemy.Position.DistanceSquaredTo(hero.Position) <= burnDist * burnDist)
                {
                    simulation.ApplyDamageToHero(h, enemy.ContactDamage, ignoreArmor: false, sourceSlot: -1);
                    burnedAny = true;
                }
            }

            if (burnedAny)
            {
                enemy.AttackCooldown = profile.AttackCooldown;
                enemy.AttackPoseTimer = 0.22f;
            }
        }
    }

    private static void StepBoneDragon(
        SimEnemyState enemy,
        EnemyProfile profile,
        SimHeroState targetHero,
        float dt,
        Rect2 bounds,
        GameSimulation simulation,
        bool hasCameraFocus,
        Vector2 cameraFocus)
    {
        enemy.BreathCooldown = MathF.Max(0.0f, enemy.BreathCooldown - dt);

        Vector2 toHero = targetHero.Position - enemy.Position;
        float distSq = toHero.LengthSquared();
        float dist = distSq > DirectionEpsilonSq ? MathF.Sqrt(distSq) : 0.0f;
        Vector2 dir = dist > 0.001f ? toHero / dist : enemy.FacingDirection;
        enemy.FacingDirection = dir;

        float contactDist = enemy.CollisionRadius + targetHero.CollisionRadius;
        float meleeDist = contactDist + 0.55f;

        if (dist > contactDist * 0.92f)
        {
            float moveMultiplier = enemy.BreathVolleyRemaining > 0 ? 0.55f : 1.0f;
            float stepDist = MathF.Min(enemy.MoveSpeed * moveMultiplier * dt, MathF.Max(0.0f, dist - contactDist * 0.88f));
            enemy.Position = ClampToBounds(enemy.Position + dir * stepDist, bounds, enemy.CollisionRadius);
            enemy.IsMoving = stepDist > 0.0005f;
            enemy.WalkTime = (enemy.WalkTime + dt * 6.5f) % Mathf.Tau;
        }
        else
        {
            enemy.IsMoving = false;
            enemy.WalkTime = (enemy.WalkTime + dt * 2.5f) % Mathf.Tau;
        }

        bool isOnScreen = IsOnScreen(enemy.Position, hasCameraFocus, cameraFocus);

        // Heavy close-range claw/bite melee damage.
        float currentDist = enemy.Position.DistanceTo(targetHero.Position);
        if (currentDist <= meleeDist && enemy.AttackCooldown <= 0.0f && !targetHero.IsMeleeDashing && isOnScreen)
        {
            simulation.ApplyDamageToHero(targetHero.SlotIndex, enemy.ContactDamage, ignoreArmor: false, sourceSlot: -1);
            enemy.AttackCooldown = profile.AttackCooldown;
            enemy.AttackPoseTimer = MathF.Max(enemy.AttackPoseTimer, 0.30f);
        }

        // Sweeping 5-bolt fan breath attack using bone_dragon_breath.png during AttackPoseTimer.
        if (enemy.BreathVolleyRemaining > 0)
        {
            if (!isOnScreen)
            {
                enemy.BreathVolleyRemaining = 0;
                return;
            }

            enemy.AttackPoseTimer = MathF.Max(enemy.AttackPoseTimer, 0.28f);
            enemy.BreathShotTimer -= dt;
            if (enemy.BreathShotTimer <= 0.0f)
            {
                int shotIndex = DragonBreathVolleyCount - enemy.BreathVolleyRemaining;
                float angleOffset = (shotIndex - (DragonBreathVolleyCount - 1) * 0.5f) * DragonBreathSpreadRad;
                Vector2 boltDir = RotateVector(enemy.BreathBaseDirection, angleOffset);

                if (TryComputeClearProjectileSpawn(
                        simulation,
                        enemy.Position,
                        enemy.Position + boltDir * (enemy.CollisionRadius + 0.35f),
                        bounds,
                        DragonBreathRadius,
                        out Vector2 spawnPos))
                {
                    int breathDamage = EnemyData.ComputeRangedDamage(enemy.Kind, enemy.Tier);
                    simulation.Projectiles.Spawn(new ProjectileSpawnRequest(
                        Kind: ProjectileKind.DragonBreath,
                        OwnerKind: ProjectileOwnerKind.Enemy,
                        OwnerSlot: -1,
                        Origin: spawnPos,
                        Direction: boltDir,
                        Speed: DragonBreathSpeed,
                        Radius: DragonBreathRadius,
                        Damage: breathDamage,
                        Lifetime: DragonBreathLifetime));
                }

                enemy.BreathVolleyRemaining--;
                enemy.BreathShotTimer = DragonBreathShotSpacing;
            }
        }
        else if (enemy.BreathCooldown <= 0.0f
            && currentDist <= profile.RangedRange
            && isOnScreen
            && HasLineOfSightToHero(simulation, enemy.Position, targetHero.Position, DragonBreathRadius))
        {
            enemy.BreathBaseDirection = dir;
            enemy.BreathVolleyRemaining = DragonBreathVolleyCount;
            enemy.BreathShotTimer = 0.0f;
            enemy.BreathCooldown = profile.RangedCooldown;
            enemy.AttackPoseTimer = 0.72f;
        }
    }

    private static Vector2 RotateVector(Vector2 dir, float radians)
    {
        float cos = MathF.Cos(radians);
        float sin = MathF.Sin(radians);
        return NormalizeSafe(new Vector2(dir.X * cos - dir.Y * sin, dir.X * sin + dir.Y * cos));
    }

    private void ApplySoftSeparation(float dt, Rect2 bounds)
    {
        int count = _enemies.Count;
        if (count < 2)
        {
            return;
        }

        float pushStrength = 4.5f * dt;
        for (int i = 0; i < count; i++)
        {
            SimEnemyState a = _enemies[i];
            if (!a.IsAlive || a.Kind == EnemyKind.CursedHex || a.LatchedHeroSlot >= 0)
            {
                continue;
            }

            bool aFrozen = a.IsPetrified && !EnemyData.GetProfile(a.Kind).IsSlowedByPetrify;
            if (aFrozen)
            {
                continue;
            }

            for (int j = i + 1; j < count; j++)
            {
                SimEnemyState b = _enemies[j];
                if (!b.IsAlive || b.Kind == EnemyKind.CursedHex || b.LatchedHeroSlot >= 0)
                {
                    continue;
                }

                float minDist = (a.CollisionRadius + b.CollisionRadius) * 0.85f;
                Vector2 delta = a.Position - b.Position;
                float distSq = delta.LengthSquared();
                if (distSq >= minDist * minDist)
                {
                    continue;
                }

                Vector2 pushDir;
                float overlap;
                if (distSq <= DirectionEpsilonSq)
                {
                    float angle = ((a.Id + b.Id) % 8U) * (Mathf.Tau / 8.0f);
                    pushDir = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
                    overlap = minDist * 0.5f;
                }
                else
                {
                    float dist = MathF.Sqrt(distSq);
                    pushDir = delta / dist;
                    overlap = minDist - dist;
                }

                Vector2 push = pushDir * MathF.Min(overlap * 0.5f, pushStrength);
                a.Position = ClampToBounds(a.Position + push, bounds, a.CollisionRadius);
                bool bFrozen = b.IsPetrified && !EnemyData.GetProfile(b.Kind).IsSlowedByPetrify;
                if (!bFrozen)
                {
                    b.Position = ClampToBounds(b.Position - push, bounds, b.CollisionRadius);
                }
            }
        }
    }

    private void ApplyGeneratorPushout(IReadOnlyList<SimGeneratorState> generators, Rect2 bounds)
    {
        if (generators.Count == 0)
        {
            return;
        }

        for (int e = 0; e < _enemies.Count; e++)
        {
            SimEnemyState enemy = _enemies[e];
            // Floating enemies (Wraith, Cursed Hex) float over generators; latched Blood Leeches ride their host.
            if (!enemy.IsAlive || enemy.LatchedHeroSlot >= 0 || EnemyData.GetProfile(enemy.Kind).IsFloating)
            {
                continue;
            }

            Vector2 resolved = enemy.Position;
            bool pushed = false;
            Vector2 lastPushNormal = Vector2.Zero;

            for (int g = 0; g < generators.Count; g++)
            {
                SimGeneratorState gen = generators[g];
                if (!gen.IsAlive)
                {
                    continue;
                }

                float minDist = enemy.CollisionRadius + gen.CollisionRadius;
                Vector2 delta = resolved - gen.Position;
                float distSq = delta.LengthSquared();
                if (distSq >= minDist * minDist)
                {
                    continue;
                }

                if (distSq <= DirectionEpsilonSq)
                {
                    float angle = (enemy.Id % 8U) * (Mathf.Tau / 8.0f);
                    lastPushNormal = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
                    resolved = gen.Position + lastPushNormal * minDist;
                }
                else
                {
                    float dist = MathF.Sqrt(distSq);
                    lastPushNormal = delta / dist;
                    resolved = gen.Position + lastPushNormal * minDist;
                }

                pushed = true;
            }

            if (pushed)
            {
                enemy.Position = ClampToBounds(resolved, bounds, enemy.CollisionRadius);
                if (enemy.Kind == EnemyKind.CorrosiveSlime && lastPushNormal.LengthSquared() > DirectionEpsilonSq)
                {
                    enemy.WanderDirection = lastPushNormal;
                }
            }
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

    private static Vector2 NormalizeSafe(Vector2 value)
    {
        float x = float.IsFinite(value.X) ? value.X : 0.0f;
        float y = float.IsFinite(value.Y) ? value.Y : 0.0f;
        float lenSq = x * x + y * y;
        if (lenSq <= DirectionEpsilonSq)
        {
            return Vector2.Right;
        }

        float invLen = 1.0f / MathF.Sqrt(lenSq);
        return new Vector2(x * invLen, y * invLen);
    }
}
