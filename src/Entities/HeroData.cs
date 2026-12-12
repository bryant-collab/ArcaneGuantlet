using System;
using System.Collections.Generic;
using ArcaneGuantlet.Combat;
using ArcaneGuantlet.Levels;
using Godot;

namespace ArcaneGuantlet.Entities;

/// <summary>
/// The 5 locked playable hero classes in Arcane Gauntlet.
/// </summary>
public enum HeroClass : byte
{
    Grokk = 0,
    Vesper = 1,
    Malachar = 2,
    Nyx = 3,
    Mythic = 4,
}

/// <summary>
/// Immutable profile containing a hero's exact 1–5 design stat ratings,
/// derived deterministic combat/movement constants, and art asset paths.
/// </summary>
public sealed class HeroProfile
{
    public HeroClass HeroClass { get; }
    public string DisplayName { get; }
    public string Title { get; }
    public Color PlayerColor { get; }
    public Color MeleeSlashColor { get; }

    // Exact 1–5 stat ratings from docs/design/characters.md
    public int ArmorStat { get; }
    public int ShotPowerStat { get; }
    public int ShotSpeedStat { get; }
    public int MeleeStat { get; }
    public int MagicStat { get; }
    public int MoveSpeedStat { get; }

    // Derived deterministic gameplay constants
    public int MaxHealth { get; }
    public int StartingPotions { get; }
    public float MoveSpeedUnits { get; }
    public float ArmorDamageMultiplier { get; }
    public ProjectileKind ProjectileKind { get; }
    public int ShotDamage { get; }
    public float ShotSpeed { get; }
    public float ShotCooldown { get; }
    public float ShotRadius { get; }
    public float ShotLifetime { get; }
    public float ShotSplashRadius { get; }
    public float ShotSplashDamageFraction { get; }
    public int MeleeDamage { get; }
    public float MeleeRange { get; }
    public float MeleeAttackRange { get; }
    public float MeleeArcHalfAngleRadians { get; }
    public float MeleeArcCos { get; }
    public float MeleeEffectiveArcHalfAngleRadians { get; }
    public float MeleeEffectiveArcCos { get; }
    public float MeleeCooldown { get; }
    public float MeleeSwingDuration { get; }
    public float MeleeDashDistance { get; }
    public bool IsMeleeDash => MeleeDashDistance > 0.0f;
    public float MeleeKnockbackDistance { get; }
    public bool IsAlwaysFlying { get; }
    public float HoverHeightUnits { get; }
    public int MagicBaseDamage { get; }
    public float MaxMagic { get; }
    public float ShotMagicCost { get; }
    public float MagicRegenPerSecond { get; }
    public float MaxStamina { get; }
    public float MeleeStaminaCost { get; }
    public float StaminaRegenPerSecond { get; }

    // Presentation & collision dimensions
    public float CollisionRadius { get; }
    public float VisualHeightUnits { get; }
    public float ShadowRadius { get; }

    // Art asset paths & sprite orientation
    // South (front) is the primary IdleSpritePath / Walk*SpritePath / AttackSpritePath.
    // North (back) uses *BackSpritePath; East (right) uses *SideSpritePath; West mirrors East via flip_h.
    public string IdleSpritePath { get; }
    public string? IdleBackSpritePath { get; }
    public string? IdleSideSpritePath { get; }
    public string? Walk1SpritePath { get; }
    public string? Walk2SpritePath { get; }
    public string? WalkBack1SpritePath { get; }
    public string? WalkBack2SpritePath { get; }
    public string? WalkSide1SpritePath { get; }
    public string? WalkSide2SpritePath { get; }
    public string AttackSpritePath { get; }
    public string? AttackBackSpritePath { get; }
    public string? AttackSideSpritePath { get; }
    public bool AttackSpriteFacesLeft { get; }
    public string? StoneFormSpritePath { get; }
    public string? StoneFormBackSpritePath { get; }
    public string? StoneFormSideSpritePath { get; }
    public string? CompanionSpritePath { get; }
    public string PortraitSpritePath { get; }

    public HeroProfile(
        HeroClass heroClass,
        string displayName,
        string title,
        Color playerColor,
        Color meleeSlashColor,
        int armorStat,
        int shotPowerStat,
        int shotSpeedStat,
        int meleeStat,
        int magicStat,
        int moveSpeedStat,
        ProjectileKind projectileKind,
        float shotRadius,
        float shotLifetime,
        float meleeArcHalfAngleDegrees,
        float meleeCooldown,
        float meleeSwingDuration,
        float collisionRadius,
        float visualHeightUnits,
        float shadowRadius,
        string idleSpritePath,
        string attackSpritePath,
        string? stoneFormSpritePath,
        string? companionSpritePath,
        string portraitSpritePath,
        float maxMagic,
        float shotMagicCost,
        float magicRegenPerSecond,
        float maxStamina,
        float meleeStaminaCost,
        float staminaRegenPerSecond,
        bool attackSpriteFacesLeft = false,
        float shotDamageMultiplier = 1.0f,
        float shotSplashRadius = 0.0f,
        float shotSplashDamageFraction = 0.0f,
        float meleeDashDistance = 0.0f,
        float meleeKnockbackDistance = 0.0f,
        bool isAlwaysFlying = false,
        float hoverHeightUnits = 0.0f,
        int? magicBaseDamageOverride = null,
        string? idleBackSpritePath = null,
        string? idleSideSpritePath = null,
        string? walk1SpritePath = null,
        string? walk2SpritePath = null,
        string? walkBack1SpritePath = null,
        string? walkBack2SpritePath = null,
        string? walkSide1SpritePath = null,
        string? walkSide2SpritePath = null,
        string? attackBackSpritePath = null,
        string? attackSideSpritePath = null,
        string? stoneFormBackSpritePath = null,
        string? stoneFormSideSpritePath = null)
    {
        HeroClass = heroClass;
        DisplayName = displayName;
        Title = title;
        PlayerColor = playerColor;
        MeleeSlashColor = meleeSlashColor;

        ArmorStat = armorStat;
        ShotPowerStat = shotPowerStat;
        ShotSpeedStat = shotSpeedStat;
        MeleeStat = meleeStat;
        MagicStat = magicStat;
        MoveSpeedStat = moveSpeedStat;

        MaxHealth = HeroData.DefaultMaxHealth;
        StartingPotions = HeroData.DefaultStartingPotions;

        // Deterministic stat-to-gameplay derivations so all 4 heroes feel unmistakably distinct.
        MoveSpeedUnits = 3.60f + moveSpeedStat * 0.75f;
        ArmorDamageMultiplier = 1.00f - (armorStat - 1) * 0.125f;
        ProjectileKind = projectileKind;
        int baseShotDamage = 6 + shotPowerStat * 5;
        ShotDamage = Math.Max(1, (int)MathF.Round(baseShotDamage * shotDamageMultiplier));
        ShotSpeed = 10.0f + shotSpeedStat * 2.5f;
        ShotCooldown = 0.52f - (shotSpeedStat - 1) * 0.085f;
        ShotRadius = shotRadius;
        ShotLifetime = shotLifetime;
        ShotSplashRadius = MathF.Max(0.0f, shotSplashRadius);
        ShotSplashDamageFraction = Math.Clamp(shotSplashDamageFraction, 0.0f, 1.0f);

        MeleeDamage = 5 + meleeStat * 7;
        MeleeRange = 1.55f + meleeStat * 0.22f;
        MeleeAttackRange = MeleeRange * HeroData.MeleeArcEndScale;
        MeleeArcHalfAngleRadians = Mathf.DegToRad(meleeArcHalfAngleDegrees);
        MeleeArcCos = MathF.Cos(MeleeArcHalfAngleRadians);
        MeleeEffectiveArcHalfAngleRadians = MathF.Min(MathF.PI, MeleeArcHalfAngleRadians + HeroData.MeleeArcSweepHalfRadians);
        MeleeEffectiveArcCos = MathF.Cos(MeleeEffectiveArcHalfAngleRadians);
        MeleeCooldown = meleeCooldown;
        MeleeSwingDuration = meleeSwingDuration;
        MeleeDashDistance = MathF.Max(0.0f, meleeDashDistance);
        MeleeKnockbackDistance = MathF.Max(0.0f, meleeKnockbackDistance);
        IsAlwaysFlying = isAlwaysFlying;
        HoverHeightUnits = MathF.Max(0.0f, hoverHeightUnits);

        // Scaled so Grokk (1) deals low damage, Vesper/Nyx (3) deal medium damage that leaves
        // healthy enemies alive for Petrify/Shadowstep, and Malachar (5) delivers the strongest blast.
        MagicBaseDamage = magicBaseDamageOverride ?? (magicStat switch
        {
            <= 1 => 10,
            2 => 15,
            3 => 18,
            4 => 35,
            _ => 55,
        });

        MaxMagic = MathF.Max(1.0f, maxMagic);
        ShotMagicCost = MathF.Max(0.0f, shotMagicCost);
        MagicRegenPerSecond = MathF.Max(0.0f, magicRegenPerSecond);
        MaxStamina = MathF.Max(1.0f, maxStamina);
        MeleeStaminaCost = MathF.Max(0.0f, meleeStaminaCost);
        StaminaRegenPerSecond = MathF.Max(0.0f, staminaRegenPerSecond);

        CollisionRadius = collisionRadius;
        VisualHeightUnits = visualHeightUnits;
        ShadowRadius = shadowRadius;

        IdleSpritePath = idleSpritePath;
        IdleBackSpritePath = idleBackSpritePath;
        IdleSideSpritePath = idleSideSpritePath;
        Walk1SpritePath = walk1SpritePath;
        Walk2SpritePath = walk2SpritePath;
        WalkBack1SpritePath = walkBack1SpritePath;
        WalkBack2SpritePath = walkBack2SpritePath;
        WalkSide1SpritePath = walkSide1SpritePath;
        WalkSide2SpritePath = walkSide2SpritePath;
        AttackSpritePath = attackSpritePath;
        AttackBackSpritePath = attackBackSpritePath;
        AttackSideSpritePath = attackSideSpritePath;
        AttackSpriteFacesLeft = attackSpriteFacesLeft;
        StoneFormSpritePath = stoneFormSpritePath;
        StoneFormBackSpritePath = stoneFormBackSpritePath;
        StoneFormSideSpritePath = stoneFormSideSpritePath;
        CompanionSpritePath = companionSpritePath;
        PortraitSpritePath = portraitSpritePath;
    }
}

/// <summary>
/// Central registry of all 4 playable hero profiles and slot identity colors.
/// Pure C# data with zero Godot Node dependencies.
/// </summary>
public static class HeroData
{
    public const int DefaultMaxHealth = 500;
    public const int DefaultStartingPotions = 1;
    public const float DefaultMaxMagic = 100.0f;
    public const float DefaultMaxStamina = 100.0f;
    public const float ResourceRegenDelaySeconds = 0.50f;

    // Shared visual & gameplay melee slash arc constants so attack reach matches the displayed arc.
    public const float MeleeArcStartScale = 0.84f;
    public const float MeleeArcEndScale = 1.06f;
    public const float MeleeArcSweepHalfRadians = 0.30f;

    public static readonly Color PlayerOneColor = new(0.92f, 0.18f, 0.16f, 0.76f);   // Red (Grokk)
    public static readonly Color PlayerTwoColor = new(0.20f, 0.56f, 0.96f, 0.76f);   // Blue (Vesper)
    public static readonly Color PlayerThreeColor = new(0.96f, 0.80f, 0.18f, 0.76f); // Yellow (Malachar)
    public static readonly Color PlayerFourColor = new(0.22f, 0.86f, 0.36f, 0.76f);  // Green (Nyx)
    public static readonly Color PlayerFiveColor = new(0.26f, 0.95f, 0.91f, 0.78f);  // Moonlight Cyan (Mythic)

    private static readonly Color[] SlotRingColors =
    [
        PlayerOneColor,
        PlayerTwoColor,
        PlayerThreeColor,
        PlayerFourColor,
        PlayerFiveColor,
    ];

    public static readonly HeroProfile Grokk = new(
        heroClass: HeroClass.Grokk,
        displayName: "Grokk",
        title: "Troll Berserker",
        playerColor: PlayerOneColor,
        meleeSlashColor: new Color(1.00f, 0.36f, 0.18f, 0.88f),
        armorStat: 3,
        shotPowerStat: 3,
        shotSpeedStat: 2,
        meleeStat: 5,
        magicStat: 1,
        moveSpeedStat: 2,
        projectileKind: ProjectileKind.TuskSpear,
        shotRadius: 0.30f,
        shotLifetime: 1.60f,
        meleeArcHalfAngleDegrees: 72.0f,
        meleeCooldown: 0.46f,
        meleeSwingDuration: 0.24f,
        collisionRadius: 0.58f,
        visualHeightUnits: 2.35f,
        shadowRadius: 0.78f,
        idleSpritePath: "res://assets/sprites/heroes/grokk.png",
        attackSpritePath: "res://assets/sprites/heroes/grokk_attack.png",
        stoneFormSpritePath: null,
        companionSpritePath: null,
        portraitSpritePath: "res://assets/sprites/ui/portrait_grokk.png",
        maxMagic: 80.0f,
        shotMagicCost: 14.0f,
        magicRegenPerSecond: 16.0f,
        maxStamina: 120.0f,
        meleeStaminaCost: 12.0f,
        staminaRegenPerSecond: 28.0f,
        idleBackSpritePath: "res://assets/sprites/heroes/grokk_back.png",
        idleSideSpritePath: "res://assets/sprites/heroes/grokk_side.png",
        walk1SpritePath: "res://assets/sprites/heroes/grokk_walk_1.png",
        walk2SpritePath: "res://assets/sprites/heroes/grokk_walk_2.png",
        walkBack1SpritePath: "res://assets/sprites/heroes/grokk_walk_back_1.png",
        walkBack2SpritePath: "res://assets/sprites/heroes/grokk_walk_back_2.png",
        walkSide1SpritePath: "res://assets/sprites/heroes/grokk_walk_side_1.png",
        walkSide2SpritePath: "res://assets/sprites/heroes/grokk_walk_side_2.png",
        attackBackSpritePath: "res://assets/sprites/heroes/grokk_attack_back.png",
        attackSideSpritePath: "res://assets/sprites/heroes/grokk_attack_side.png");

    public static readonly HeroProfile Vesper = new(
        heroClass: HeroClass.Vesper,
        displayName: "Vesper",
        title: "Gargoyle",
        playerColor: PlayerTwoColor,
        meleeSlashColor: new Color(0.46f, 0.78f, 1.00f, 0.86f),
        armorStat: 5,
        shotPowerStat: 3,
        shotSpeedStat: 3,
        meleeStat: 3,
        magicStat: 3,
        moveSpeedStat: 3,
        projectileKind: ProjectileKind.StoneShard,
        shotRadius: 0.24f,
        shotLifetime: 1.45f,
        meleeArcHalfAngleDegrees: 58.0f,
        meleeCooldown: 0.36f,
        meleeSwingDuration: 0.19f,
        collisionRadius: 0.55f,
        visualHeightUnits: 2.25f,
        shadowRadius: 0.75f,
        idleSpritePath: "res://assets/sprites/heroes/vesper.png",
        attackSpritePath: "res://assets/sprites/heroes/vesper_attack.png",
        stoneFormSpritePath: "res://assets/sprites/heroes/vesper_stone.png",
        companionSpritePath: null,
        portraitSpritePath: "res://assets/sprites/ui/portrait_vesper.png",
        maxMagic: 100.0f,
        shotMagicCost: 12.0f,
        magicRegenPerSecond: 20.0f,
        maxStamina: 100.0f,
        meleeStaminaCost: 13.0f,
        staminaRegenPerSecond: 22.0f,
        attackSpriteFacesLeft: true,
        idleBackSpritePath: "res://assets/sprites/heroes/vesper_back.png",
        idleSideSpritePath: "res://assets/sprites/heroes/vesper_side.png",
        walk1SpritePath: "res://assets/sprites/heroes/vesper_walk_1.png",
        walk2SpritePath: "res://assets/sprites/heroes/vesper_walk_2.png",
        walkBack1SpritePath: "res://assets/sprites/heroes/vesper_walk_back_1.png",
        walkBack2SpritePath: "res://assets/sprites/heroes/vesper_walk_back_2.png",
        walkSide1SpritePath: "res://assets/sprites/heroes/vesper_walk_side_1.png",
        walkSide2SpritePath: "res://assets/sprites/heroes/vesper_walk_side_2.png",
        attackBackSpritePath: "res://assets/sprites/heroes/vesper_attack_back.png");

    public static readonly HeroProfile Malachar = new(
        heroClass: HeroClass.Malachar,
        displayName: "Malachar",
        title: "Demonologist",
        playerColor: PlayerThreeColor,
        meleeSlashColor: new Color(1.00f, 0.78f, 0.22f, 0.82f),
        armorStat: 1,
        shotPowerStat: 5,
        shotSpeedStat: 3,
        meleeStat: 1,
        magicStat: 5,
        moveSpeedStat: 3,
        projectileKind: ProjectileKind.Fireball,
        shotRadius: 0.28f,
        shotLifetime: 1.50f,
        meleeArcHalfAngleDegrees: 36.0f,
        meleeCooldown: 0.42f,
        meleeSwingDuration: 0.16f,
        collisionRadius: 0.52f,
        visualHeightUnits: 2.20f,
        shadowRadius: 0.72f,
        idleSpritePath: "res://assets/sprites/heroes/malachar.png",
        attackSpritePath: "res://assets/sprites/heroes/malachar_attack.png",
        stoneFormSpritePath: null,
        companionSpritePath: "res://assets/sprites/heroes/malachar_imp.png",
        portraitSpritePath: "res://assets/sprites/ui/portrait_malachar.png",
        maxMagic: 120.0f,
        shotMagicCost: 14.0f,
        magicRegenPerSecond: 20.0f,
        maxStamina: 80.0f,
        meleeStaminaCost: 16.0f,
        staminaRegenPerSecond: 16.0f,
        shotDamageMultiplier: 1.00f,
        shotSplashRadius: DungeonMap.TileSize * 1.0f,
        shotSplashDamageFraction: 0.40f,
        idleBackSpritePath: "res://assets/sprites/heroes/malachar_back.png",
        idleSideSpritePath: "res://assets/sprites/heroes/malachar_side.png",
        walk1SpritePath: "res://assets/sprites/heroes/malachar_walk_1.png",
        walk2SpritePath: "res://assets/sprites/heroes/malachar_walk_2.png",
        walkBack1SpritePath: "res://assets/sprites/heroes/malachar_walk_back_1.png",
        walkBack2SpritePath: "res://assets/sprites/heroes/malachar_walk_back_2.png",
        walkSide1SpritePath: "res://assets/sprites/heroes/malachar_walk_side_1.png",
        walkSide2SpritePath: "res://assets/sprites/heroes/malachar_walk_side_2.png",
        attackBackSpritePath: "res://assets/sprites/heroes/malachar_attack_back.png");

    public static readonly HeroProfile Nyx = new(
        heroClass: HeroClass.Nyx,
        displayName: "Nyx",
        title: "Shadow Elf Assassin",
        playerColor: PlayerFourColor,
        meleeSlashColor: new Color(0.32f, 0.96f, 0.42f, 0.86f),
        armorStat: 2,
        shotPowerStat: 2,
        shotSpeedStat: 5,
        meleeStat: 2,
        magicStat: 3,
        moveSpeedStat: 5,
        projectileKind: ProjectileKind.PoisonedDagger,
        shotRadius: 0.20f,
        shotLifetime: 1.15f,
        meleeArcHalfAngleDegrees: 52.0f,
        meleeCooldown: 0.24f,
        meleeSwingDuration: 0.15f,
        collisionRadius: 0.50f,
        visualHeightUnits: 2.15f,
        shadowRadius: 0.68f,
        idleSpritePath: "res://assets/sprites/heroes/nyx.png",
        attackSpritePath: "res://assets/sprites/heroes/nyx_attack.png",
        stoneFormSpritePath: null,
        companionSpritePath: null,
        portraitSpritePath: "res://assets/sprites/ui/portrait_nyx.png",
        maxMagic: 100.0f,
        shotMagicCost: 7.0f,
        magicRegenPerSecond: 22.0f,
        maxStamina: 100.0f,
        meleeStaminaCost: 10.0f,
        staminaRegenPerSecond: 22.0f,
        meleeDashDistance: DungeonMap.TileSize * 2.0f,
        idleBackSpritePath: "res://assets/sprites/heroes/nyx_back.png",
        idleSideSpritePath: "res://assets/sprites/heroes/nyx_side.png",
        walk1SpritePath: "res://assets/sprites/heroes/nyx_walk_1.png",
        walk2SpritePath: "res://assets/sprites/heroes/nyx_walk_2.png",
        walkBack1SpritePath: "res://assets/sprites/heroes/nyx_walk_back_1.png",
        walkBack2SpritePath: "res://assets/sprites/heroes/nyx_walk_back_2.png",
        walkSide1SpritePath: "res://assets/sprites/heroes/nyx_walk_side_1.png",
        walkSide2SpritePath: "res://assets/sprites/heroes/nyx_walk_side_2.png",
        attackSideSpritePath: "res://assets/sprites/heroes/nyx_attack_side.png");

    public static readonly HeroProfile Mythic = new(
        heroClass: HeroClass.Mythic,
        displayName: "Mythic",
        title: "Sylvan Fairy",
        playerColor: PlayerFiveColor,
        meleeSlashColor: new Color(0.42f, 0.98f, 0.94f, 0.88f),
        armorStat: 1,
        shotPowerStat: 2,
        shotSpeedStat: 4,
        meleeStat: 1,
        magicStat: 5,
        moveSpeedStat: 4,
        projectileKind: ProjectileKind.StarlightBolt,
        shotRadius: 0.22f,
        shotLifetime: 1.45f,
        meleeArcHalfAngleDegrees: 75.0f,
        meleeCooldown: 0.34f,
        meleeSwingDuration: 0.20f,
        collisionRadius: 0.46f,
        visualHeightUnits: 2.05f,
        shadowRadius: 0.56f,
        idleSpritePath: "res://assets/sprites/heroes/mythic.png",
        attackSpritePath: "res://assets/sprites/heroes/mythic_attack.png",
        stoneFormSpritePath: null,
        companionSpritePath: null,
        portraitSpritePath: "res://assets/sprites/ui/portrait_mythic.png",
        maxMagic: 130.0f,
        shotMagicCost: 10.0f,
        magicRegenPerSecond: 27.0f,
        maxStamina: 100.0f,
        meleeStaminaCost: 14.0f,
        staminaRegenPerSecond: 24.0f,
        meleeKnockbackDistance: 3.4f,
        isAlwaysFlying: true,
        hoverHeightUnits: 0.42f,
        magicBaseDamageOverride: 16,
        idleBackSpritePath: "res://assets/sprites/heroes/mythic_back.png",
        idleSideSpritePath: "res://assets/sprites/heroes/mythic_side.png",
        walk1SpritePath: "res://assets/sprites/heroes/mythic_walk_1.png",
        walk2SpritePath: "res://assets/sprites/heroes/mythic_walk_2.png",
        walkBack1SpritePath: "res://assets/sprites/heroes/mythic_walk_back_1.png",
        walkBack2SpritePath: "res://assets/sprites/heroes/mythic_walk_back_2.png",
        walkSide1SpritePath: "res://assets/sprites/heroes/mythic_walk_side_1.png",
        walkSide2SpritePath: "res://assets/sprites/heroes/mythic_walk_side_2.png",
        attackBackSpritePath: "res://assets/sprites/heroes/mythic_attack_back.png",
        attackSideSpritePath: "res://assets/sprites/heroes/mythic_attack_side.png");

    private static readonly HeroProfile[] AllProfiles =
    [
        Grokk,
        Vesper,
        Malachar,
        Nyx,
        Mythic,
    ];

    public static IReadOnlyList<HeroProfile> Profiles => AllProfiles;

    public static HeroProfile GetProfile(HeroClass heroClass)
    {
        return heroClass switch
        {
            HeroClass.Grokk => Grokk,
            HeroClass.Vesper => Vesper,
            HeroClass.Malachar => Malachar,
            HeroClass.Nyx => Nyx,
            HeroClass.Mythic => Mythic,
            _ => Grokk,
        };
    }

    public static Color GetSlotRingColor(int slotIndex)
    {
        if (slotIndex >= 0 && slotIndex < SlotRingColors.Length)
        {
            return SlotRingColors[slotIndex];
        }

        return PlayerOneColor;
    }
}
