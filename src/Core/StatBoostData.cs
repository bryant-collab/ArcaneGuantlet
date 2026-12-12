using System;
using System.Collections.Generic;
using ArcaneGuantlet.Entities;

namespace ArcaneGuantlet.Core;

/// <summary>
/// Permanent meta-progression stat boosts purchasable with run score at milestone floors.
/// Single-player and multiplayer boosts are persisted independently per game instance.
/// </summary>
public enum StatBoostId : byte
{
    // Level 5 Generic Boosts
    MaxMagicAndStamina = 0,
    PotionBlastPower = 1,
    CarryCapacity = 2,

    // Level 10 Generic Boosts
    MaxHealth = 3,
    ArmorPlating = 4,
    MovementSpeed = 5,

    // Level 15 Generic Boosts
    MeleeAttackRadius = 6,
    MeleeAttackSpeed = 7,
    MeleeDamage = 8,
    RangedShotDamage = 9,
    RangedAttackSpeed = 10,
    MagicAndStaminaRegen = 11,

    // Level 20 Hero-Specific Boosts: Grokk (Troll Berserker)
    GrokkTrollHideGluttony = 12,
    GrokkBloodrageDuration = 13,
    GrokkBloodrageFury = 14,
    GrokkCleaveArcWidth = 15,

    // Level 20 Hero-Specific Boosts: Vesper (Gargoyle)
    VesperPetrifyDuration = 16,
    VesperStoneFormActivation = 17,
    VesperStoneFormFortification = 18,
    VesperStoneFormMeditation = 19,

    // Level 20 Hero-Specific Boosts: Malachar (Demonologist)
    MalacharFireballSplashRadius = 20,
    MalacharFireballSplashDamage = 21,
    MalacharSummonPitDuration = 22,
    MalacharImpFamiliarMastery = 23,

    // Level 20 Hero-Specific Boosts: Nyx (Shadow Elf Assassin)
    NyxVenomSpeed = 24,
    NyxVenomPotency = 25,
    NyxShadowstepDuration = 26,
    NyxShadowDashDistance = 27,

    // Level 20 Hero-Specific Boosts: Mythic (Sylvan Fairy)
    MythicStarlightTransfer = 28,
    MythicWingGustForce = 29,
    MythicSanctuaryHeal = 30,
    MythicSanctuaryDuration = 31,
    MythicFaeAura = 32,
}

/// <summary>
/// Milestone tiers unlocking specific sets of stat boosts.
/// Flags allow multiple tiers to be offered if a teleporter/warp skips past multiple milestones.
/// </summary>
[Flags]
public enum StatBoostMilestoneTier : byte
{
    None = 0,
    Level5 = 1 << 0,
    Level10 = 1 << 1,
    Level15 = 1 << 2,
    Level20 = 1 << 3,
}

/// <summary>
/// Immutable catalog definition for a single stat boost.
/// </summary>
public sealed class StatBoostDefinition
{
    public StatBoostId Id { get; }
    public string Name { get; }
    public string Description { get; }
    public StatBoostMilestoneTier Tier { get; }
    public HeroClass? RequiredHero { get; }
    public int MaxRank { get; }
    public float PerRankValue { get; }
    public string ValueSuffix { get; }
    public bool IsNegativeReduction { get; }
    public int BaseScoreCost { get; }

    public bool IsHeroSpecific => RequiredHero.HasValue;

    public StatBoostDefinition(
        StatBoostId id,
        string name,
        string description,
        StatBoostMilestoneTier tier,
        HeroClass? requiredHero,
        int maxRank,
        float perRankValue,
        string valueSuffix,
        int baseScoreCost,
        bool isNegativeReduction = false)
    {
        Id = id;
        Name = name;
        Description = description;
        Tier = tier;
        RequiredHero = requiredHero;
        MaxRank = Math.Max(1, maxRank);
        PerRankValue = perRankValue;
        ValueSuffix = valueSuffix;
        BaseScoreCost = Math.Max(100, baseScoreCost);
        IsNegativeReduction = isNegativeReduction;
    }

    public int GetCostForNextRank(int currentRank, bool isMultiplayer = false)
    {
        return StatBoostCatalog.GetPurchaseCost(isMultiplayer);
    }

    public string FormatTotalBonus(int rank)
    {
        int clamped = Math.Clamp(rank, 0, MaxRank);
        float total = clamped * PerRankValue;
        string sign = IsNegativeReduction ? "-" : "+";
        return $"{sign}{total:0.#}{ValueSuffix}";
    }

    public string FormatPerRankStep()
    {
        string sign = IsNegativeReduction ? "-" : "+";
        return $"{sign}{PerRankValue:0.#}{ValueSuffix}";
    }
}

/// <summary>
/// Central registry of all generic and hero-specific stat boosts and milestone rules.
/// Pure C# data with zero Godot Node dependencies.
/// </summary>
public static class StatBoostCatalog
{
    public const int Count = 33;
    public const int SoloPurchaseCost = 10000;
    public const int MultiplayerPurchaseCost = 2000;

    public static int GetPurchaseCost(bool isMultiplayer)
    {
        return isMultiplayer ? MultiplayerPurchaseCost : SoloPurchaseCost;
    }

    private static readonly StatBoostDefinition[] Definitions =
    [
        // Level 5 Generic
        new(
            StatBoostId.MaxMagicAndStamina,
            "Arcane Reserves",
            "Increases Max Magic and Max Stamina pools.",
            StatBoostMilestoneTier.Level5,
            requiredHero: null,
            maxRank: 10,
            perRankValue: 10.0f,
            valueSuffix: "%",
            baseScoreCost: 1000),
        new(
            StatBoostId.PotionBlastPower,
            "Potion Blast Power",
            "Increases screen-wide Soul Vial magic blast damage.",
            StatBoostMilestoneTier.Level5,
            requiredHero: null,
            maxRank: 10,
            perRankValue: 10.0f,
            valueSuffix: "%",
            baseScoreCost: 1000),
        new(
            StatBoostId.CarryCapacity,
            "Carry Capacity",
            "Adds extra inventory slots for Bone Keys and Soul Vials.",
            StatBoostMilestoneTier.Level5,
            requiredHero: null,
            maxRank: 5,
            perRankValue: 1.0f,
            valueSuffix: " slots",
            baseScoreCost: 1200),

        // Level 10 Generic
        new(
            StatBoostId.MaxHealth,
            "Max Health",
            "Permanently increases maximum Health.",
            StatBoostMilestoneTier.Level10,
            requiredHero: null,
            maxRank: 10,
            perRankValue: 50.0f,
            valueSuffix: " HP",
            baseScoreCost: 1500),
        new(
            StatBoostId.ArmorPlating,
            "Armor Plating",
            "Reduces incoming enemy and trap damage.",
            StatBoostMilestoneTier.Level10,
            requiredHero: null,
            maxRank: 10,
            perRankValue: 3.0f,
            valueSuffix: "%",
            baseScoreCost: 1500),
        new(
            StatBoostId.MovementSpeed,
            "Movement Speed",
            "Increases hero movement speed through the dungeon.",
            StatBoostMilestoneTier.Level10,
            requiredHero: null,
            maxRank: 20,
            perRankValue: 1.0f,
            valueSuffix: "%",
            baseScoreCost: 750),

        // Level 15 Generic
        new(
            StatBoostId.MeleeAttackRadius,
            "Melee Attack Radius",
            "Increases melee attack reach and slash arc size.",
            StatBoostMilestoneTier.Level15,
            requiredHero: null,
            maxRank: 10,
            perRankValue: 10.0f,
            valueSuffix: "%",
            baseScoreCost: 2000),
        new(
            StatBoostId.MeleeAttackSpeed,
            "Melee Attack Speed",
            "Reduces melee swing cooldown and duration.",
            StatBoostMilestoneTier.Level15,
            requiredHero: null,
            maxRank: 10,
            perRankValue: 10.0f,
            valueSuffix: "%",
            baseScoreCost: 2000),
        new(
            StatBoostId.MeleeDamage,
            "Melee Damage",
            "Increases melee attack damage against enemies and generators.",
            StatBoostMilestoneTier.Level15,
            requiredHero: null,
            maxRank: 10,
            perRankValue: 10.0f,
            valueSuffix: "%",
            baseScoreCost: 2000),
        new(
            StatBoostId.RangedShotDamage,
            "Ranged Shot Damage",
            "Increases projectile damage against enemies and generators.",
            StatBoostMilestoneTier.Level15,
            requiredHero: null,
            maxRank: 10,
            perRankValue: 10.0f,
            valueSuffix: "%",
            baseScoreCost: 2000),
        new(
            StatBoostId.RangedAttackSpeed,
            "Ranged Attack Speed",
            "Increases projectile fire rate.",
            StatBoostMilestoneTier.Level15,
            requiredHero: null,
            maxRank: 10,
            perRankValue: 10.0f,
            valueSuffix: "%",
            baseScoreCost: 2000),
        new(
            StatBoostId.MagicAndStaminaRegen,
            "Magic & Stamina Regen",
            "Increases Magic and Stamina regeneration speed.",
            StatBoostMilestoneTier.Level15,
            requiredHero: null,
            maxRank: 10,
            perRankValue: 10.0f,
            valueSuffix: "%",
            baseScoreCost: 2000),

        // Level 20 Grokk
        new(
            StatBoostId.GrokkTrollHideGluttony,
            "Troll Hide Gluttony",
            "Increases bonus health restored from food pickups.",
            StatBoostMilestoneTier.Level20,
            requiredHero: HeroClass.Grokk,
            maxRank: 10,
            perRankValue: 10.0f,
            valueSuffix: "%",
            baseScoreCost: 3000),
        new(
            StatBoostId.GrokkBloodrageDuration,
            "Bloodrage Duration",
            "Extends the duration of Grokk's Bloodrage potion effect.",
            StatBoostMilestoneTier.Level20,
            requiredHero: HeroClass.Grokk,
            maxRank: 10,
            perRankValue: 10.0f,
            valueSuffix: "%",
            baseScoreCost: 3000),
        new(
            StatBoostId.GrokkBloodrageFury,
            "Bloodrage Fury",
            "Increases extra melee and shot damage dealt during Bloodrage.",
            StatBoostMilestoneTier.Level20,
            requiredHero: HeroClass.Grokk,
            maxRank: 10,
            perRankValue: 10.0f,
            valueSuffix: "%",
            baseScoreCost: 3000),
        new(
            StatBoostId.GrokkCleaveArcWidth,
            "Cleave Arc Width",
            "Widens Grokk's melee club sweep arc.",
            StatBoostMilestoneTier.Level20,
            requiredHero: HeroClass.Grokk,
            maxRank: 10,
            perRankValue: 5.0f,
            valueSuffix: "%",
            baseScoreCost: 3000),

        // Level 20 Vesper
        new(
            StatBoostId.VesperPetrifyDuration,
            "Petrify Duration",
            "Extends the freeze and slow duration of Vesper's Petrify.",
            StatBoostMilestoneTier.Level20,
            requiredHero: HeroClass.Vesper,
            maxRank: 10,
            perRankValue: 10.0f,
            valueSuffix: "%",
            baseScoreCost: 3000),
        new(
            StatBoostId.VesperStoneFormActivation,
            "Stone Form Activation",
            "Reduces the stand-still delay required to enter Stone Form.",
            StatBoostMilestoneTier.Level20,
            requiredHero: HeroClass.Vesper,
            maxRank: 10,
            perRankValue: 8.0f,
            valueSuffix: "%",
            baseScoreCost: 3000,
            isNegativeReduction: true),
        new(
            StatBoostId.VesperStoneFormFortification,
            "Stone Form Fortification",
            "Increases damage reduction while planted in Stone Form.",
            StatBoostMilestoneTier.Level20,
            requiredHero: HeroClass.Vesper,
            maxRank: 10,
            perRankValue: 3.0f,
            valueSuffix: "%",
            baseScoreCost: 3000),
        new(
            StatBoostId.VesperStoneFormMeditation,
            "Stone Form Meditation",
            "Increases bonus Magic and Stamina regen while in Stone Form.",
            StatBoostMilestoneTier.Level20,
            requiredHero: HeroClass.Vesper,
            maxRank: 10,
            perRankValue: 10.0f,
            valueSuffix: "%",
            baseScoreCost: 3000),

        // Level 20 Malachar
        new(
            StatBoostId.MalacharFireballSplashRadius,
            "Fireball Splash Radius",
            "Expands the explosion radius of Malachar's Fireballs.",
            StatBoostMilestoneTier.Level20,
            requiredHero: HeroClass.Malachar,
            maxRank: 10,
            perRankValue: 10.0f,
            valueSuffix: "%",
            baseScoreCost: 3000),
        new(
            StatBoostId.MalacharFireballSplashDamage,
            "Fireball Splash Damage",
            "Increases the splash damage ratio of Malachar's Fireballs.",
            StatBoostMilestoneTier.Level20,
            requiredHero: HeroClass.Malachar,
            maxRank: 10,
            perRankValue: 6.0f,
            valueSuffix: "%",
            baseScoreCost: 3000),
        new(
            StatBoostId.MalacharSummonPitDuration,
            "Summon Pit Duration",
            "Extends the lifetime of Malachar's Imp Turret.",
            StatBoostMilestoneTier.Level20,
            requiredHero: HeroClass.Malachar,
            maxRank: 10,
            perRankValue: 10.0f,
            valueSuffix: "%",
            baseScoreCost: 3000),
        new(
            StatBoostId.MalacharImpFamiliarMastery,
            "Imp Familiar Mastery",
            "Boosts Shoulder Imp & Imp Turret damage, fire rate, and fetch range.",
            StatBoostMilestoneTier.Level20,
            requiredHero: HeroClass.Malachar,
            maxRank: 10,
            perRankValue: 10.0f,
            valueSuffix: "%",
            baseScoreCost: 3000),

        // Level 20 Nyx
        new(
            StatBoostId.NyxVenomSpeed,
            "Venom Speed",
            "Speeds up Nyx's Venom Blades poison trigger time.",
            StatBoostMilestoneTier.Level20,
            requiredHero: HeroClass.Nyx,
            maxRank: 10,
            perRankValue: 10.0f,
            valueSuffix: "%",
            baseScoreCost: 3000),
        new(
            StatBoostId.NyxVenomPotency,
            "Venom Potency",
            "Increases delayed poison damage from Nyx's Venom Blades.",
            StatBoostMilestoneTier.Level20,
            requiredHero: HeroClass.Nyx,
            maxRank: 10,
            perRankValue: 10.0f,
            valueSuffix: "%",
            baseScoreCost: 3000),
        new(
            StatBoostId.NyxShadowstepDuration,
            "Shadowstep Duration",
            "Extends Nyx's Shadowstep invisibility duration.",
            StatBoostMilestoneTier.Level20,
            requiredHero: HeroClass.Nyx,
            maxRank: 10,
            perRankValue: 10.0f,
            valueSuffix: "%",
            baseScoreCost: 3000),
        new(
            StatBoostId.NyxShadowDashDistance,
            "Shadow Dash Distance",
            "Increases Nyx's melee Shadow Dash lunge distance.",
            StatBoostMilestoneTier.Level20,
            requiredHero: HeroClass.Nyx,
            maxRank: 10,
            perRankValue: 10.0f,
            valueSuffix: "%",
            baseScoreCost: 3000),

        // Level 20 Mythic
        new(
            StatBoostId.MythicStarlightTransfer,
            "Starlight Infusion",
            "Increases Magic or Stamina restored to teammates by Starlight Bolt.",
            StatBoostMilestoneTier.Level20,
            requiredHero: HeroClass.Mythic,
            maxRank: 10,
            perRankValue: 10.0f,
            valueSuffix: "%",
            baseScoreCost: 3000),
        new(
            StatBoostId.MythicWingGustForce,
            "Gale Force",
            "Increases Wing Gust knockback distance and arc width.",
            StatBoostMilestoneTier.Level20,
            requiredHero: HeroClass.Mythic,
            maxRank: 10,
            perRankValue: 10.0f,
            valueSuffix: "%",
            baseScoreCost: 3000),
        new(
            StatBoostId.MythicSanctuaryHeal,
            "Sanctuary Potency",
            "Increases the team heal amount of Mythic's Sanctuary Bloom.",
            StatBoostMilestoneTier.Level20,
            requiredHero: HeroClass.Mythic,
            maxRank: 10,
            perRankValue: 10.0f,
            valueSuffix: "%",
            baseScoreCost: 3000),
        new(
            StatBoostId.MythicSanctuaryDuration,
            "Sanctuary Grace",
            "Extends Sanctuary Bloom's health-drain pause duration.",
            StatBoostMilestoneTier.Level20,
            requiredHero: HeroClass.Mythic,
            maxRank: 10,
            perRankValue: 10.0f,
            valueSuffix: "%",
            baseScoreCost: 3000),
        new(
            StatBoostId.MythicFaeAura,
            "Fae Aura Mastery",
            "Increases Fae Aura health-drain slowdown (+5%/rank) and expands its radius (+10%/rank).",
            StatBoostMilestoneTier.Level20,
            requiredHero: HeroClass.Mythic,
            maxRank: 10,
            perRankValue: 5.0f,
            valueSuffix: "%",
            baseScoreCost: 3000),
    ];

    public static IReadOnlyList<StatBoostDefinition> All => Definitions;

    public static bool IsValidId(StatBoostId id)
    {
        return (int)id >= 0 && (int)id < Definitions.Length;
    }

    public static StatBoostDefinition Get(StatBoostId id)
    {
        int index = (int)id;
        if (index >= 0 && index < Definitions.Length)
        {
            return Definitions[index];
        }

        return Definitions[0];
    }

    /// <summary>
    /// Returns all boosts unlocked by <paramref name="tiers"/> for <paramref name="heroClass"/>.
    /// </summary>
    public static List<StatBoostDefinition> GetBoostsForTiers(StatBoostMilestoneTier tiers, HeroClass heroClass)
    {
        List<StatBoostDefinition> results = new(12);
        if (tiers == StatBoostMilestoneTier.None)
        {
            return results;
        }

        for (int i = 0; i < Definitions.Length; i++)
        {
            StatBoostDefinition def = Definitions[i];
            if ((tiers & def.Tier) == 0)
            {
                continue;
            }

            if (def.RequiredHero.HasValue && def.RequiredHero.Value != heroClass)
            {
                continue;
            }

            results.Add(def);
        }

        return results;
    }

    /// <summary>
    /// Computes which milestone tier(s) were reached or skipped past when transitioning
    /// from <paramref name="previousFloor"/> to <paramref name="nextFloor"/>.
    /// Level 20 (boss floor) is excluded here because Level 20 hero boosts unlock once the boss
    /// is killed and the game ends.
    /// </summary>
    public static StatBoostMilestoneTier GetCrossedFloorMilestones(int previousFloor, int nextFloor)
    {
        if (nextFloor <= previousFloor || previousFloor < 1)
        {
            return StatBoostMilestoneTier.None;
        }

        StatBoostMilestoneTier tiers = StatBoostMilestoneTier.None;
        for (int floor = previousFloor + 1; floor <= nextFloor; floor++)
        {
            if (floor % 5 != 0)
            {
                continue;
            }

            int cycleFloor = ((floor - 1) % 20) + 1;
            switch (cycleFloor)
            {
                case 5:
                    tiers |= StatBoostMilestoneTier.Level5;
                    break;
                case 10:
                    tiers |= StatBoostMilestoneTier.Level10;
                    break;
                case 15:
                    tiers |= StatBoostMilestoneTier.Level15;
                    break;
                case 20:
                    // Level 20 unlocks upon defeating the boss and finishing the run (not upon entering floor 20).
                    // In endless mode (floor 40, 60, ...), only offer Level 20 boosts if skipping past a boss floor.
                    if (floor > 20 && floor < nextFloor)
                    {
                        tiers |= StatBoostMilestoneTier.Level20;
                    }
                    break;
            }
        }

        return tiers;
    }

    public static string GetTierTitle(StatBoostMilestoneTier tiers, int floorNumber)
    {
        if (tiers == StatBoostMilestoneTier.Level20)
        {
            return "LEVEL 20 VICTORY — HERO STAT BOOSTS";
        }

        if (tiers == StatBoostMilestoneTier.Level5)
        {
            return $"FLOOR {floorNumber} — ARCANE SHRINE (TIER I)";
        }

        if (tiers == StatBoostMilestoneTier.Level10)
        {
            return $"FLOOR {floorNumber} — IRON SANCTUM (TIER II)";
        }

        if (tiers == StatBoostMilestoneTier.Level15)
        {
            return $"FLOOR {floorNumber} — WARLORD'S FORGE (TIER III)";
        }

        return $"FLOOR {floorNumber} — MILESTONE STAT BOOSTS";
    }
}

/// <summary>
/// Deterministic per-player stat boost ranks (28 byte-sized ranks).
/// Attached to each player slot and synchronized from clients to host in multiplayer.
/// </summary>
public sealed class StatBoostLoadout
{
    private readonly byte[] _ranks = new byte[StatBoostCatalog.Count];

    public int GetRank(StatBoostId id)
    {
        int index = (int)id;
        return index >= 0 && index < _ranks.Length ? _ranks[index] : 0;
    }

    public void SetRank(StatBoostId id, int rank)
    {
        int index = (int)id;
        if (index < 0 || index >= _ranks.Length)
        {
            return;
        }

        int maxRank = StatBoostCatalog.Get(id).MaxRank;
        _ranks[index] = (byte)Math.Clamp(rank, 0, maxRank);
    }

    public bool CanUpgrade(StatBoostId id)
    {
        if (!StatBoostCatalog.IsValidId(id))
        {
            return false;
        }

        return GetRank(id) < StatBoostCatalog.Get(id).MaxRank;
    }

    public int GetNextRankCost(StatBoostId id)
    {
        return StatBoostCatalog.Get(id).GetCostForNextRank(GetRank(id));
    }

    public bool TryIncrementRank(StatBoostId id, out int newRank)
    {
        newRank = GetRank(id);
        if (!CanUpgrade(id))
        {
            return false;
        }

        newRank++;
        SetRank(id, newRank);
        return true;
    }

    public void Clear()
    {
        Array.Clear(_ranks, 0, _ranks.Length);
    }

    public void CopyFrom(StatBoostLoadout? other)
    {
        if (other == null)
        {
            Clear();
            return;
        }

        for (int i = 0; i < _ranks.Length; i++)
        {
            StatBoostId id = (StatBoostId)i;
            int maxRank = StatBoostCatalog.Get(id).MaxRank;
            _ranks[i] = (byte)Math.Clamp(other._ranks[i], 0, maxRank);
        }
    }

    public StatBoostLoadout Clone()
    {
        StatBoostLoadout copy = new();
        copy.CopyFrom(this);
        return copy;
    }

    public ReadOnlySpan<byte> RawRanks => _ranks;

    public void CopyFromRawBytes(ReadOnlySpan<byte> raw)
    {
        Clear();
        int len = Math.Min(raw.Length, _ranks.Length);
        for (int i = 0; i < len; i++)
        {
            StatBoostId id = (StatBoostId)i;
            int maxRank = StatBoostCatalog.Get(id).MaxRank;
            _ranks[i] = (byte)Math.Clamp(raw[i], 0, maxRank);
        }
    }

    public Dictionary<string, int> ToDictionary()
    {
        Dictionary<string, int> map = new(StringComparer.Ordinal);
        for (int i = 0; i < _ranks.Length; i++)
        {
            if (_ranks[i] > 0)
            {
                map[((StatBoostId)i).ToString()] = _ranks[i];
            }
        }

        return map;
    }

    public void LoadFromDictionary(Dictionary<string, int>? map)
    {
        Clear();
        if (map == null)
        {
            return;
        }

        foreach (KeyValuePair<string, int> kvp in map)
        {
            if (Enum.TryParse<StatBoostId>(kvp.Key, ignoreCase: true, out StatBoostId id)
                && StatBoostCatalog.IsValidId(id))
            {
                SetRank(id, kvp.Value);
            }
        }
    }

    // ── Generic Derived Modifiers ─────────────────────────────────────────
    public float MaxMagicAndStaminaMultiplier => 1.0f + 0.10f * GetRank(StatBoostId.MaxMagicAndStamina);
    public float PotionBlastPowerMultiplier => 1.0f + 0.10f * GetRank(StatBoostId.PotionBlastPower);
    public int CarryCapacityBonus => GetRank(StatBoostId.CarryCapacity);

    public int MaxHealthBonus => 50 * GetRank(StatBoostId.MaxHealth);
    public float ArmorDamageMultiplier => MathF.Max(0.70f, 1.0f - 0.03f * GetRank(StatBoostId.ArmorPlating));
    public float MoveSpeedMultiplier => 1.0f + 0.01f * GetRank(StatBoostId.MovementSpeed);

    public float MeleeRadiusMultiplier => 1.0f + 0.10f * GetRank(StatBoostId.MeleeAttackRadius);
    public float MeleeAttackSpeedMultiplier => 1.0f + 0.10f * GetRank(StatBoostId.MeleeAttackSpeed);
    public float MeleeDamageMultiplier => 1.0f + 0.10f * GetRank(StatBoostId.MeleeDamage);
    public float RangedDamageMultiplier => 1.0f + 0.10f * GetRank(StatBoostId.RangedShotDamage);
    public float RangedAttackSpeedMultiplier => 1.0f + 0.10f * GetRank(StatBoostId.RangedAttackSpeed);
    public float MagicAndStaminaRegenMultiplier => 1.0f + 0.10f * GetRank(StatBoostId.MagicAndStaminaRegen);

    // ── Grokk Derived Modifiers ───────────────────────────────────────────
    public float GrokkFoodHealMultiplierBonus => 0.10f * GetRank(StatBoostId.GrokkTrollHideGluttony);
    public float GrokkBloodrageDurationMultiplier => 1.0f + 0.10f * GetRank(StatBoostId.GrokkBloodrageDuration);
    public float GrokkBloodrageDamageBonus => 0.10f * GetRank(StatBoostId.GrokkBloodrageFury);
    public float GrokkCleaveArcWidthMultiplier => 1.0f + 0.05f * GetRank(StatBoostId.GrokkCleaveArcWidth);

    // ── Vesper Derived Modifiers ──────────────────────────────────────────
    public float VesperPetrifyDurationMultiplier => 1.0f + 0.10f * GetRank(StatBoostId.VesperPetrifyDuration);
    public float VesperStoneFormActivationScale => MathF.Max(0.20f, 1.0f - 0.08f * GetRank(StatBoostId.VesperStoneFormActivation));
    public float VesperStoneFormDamageReductionBonus => 0.03f * GetRank(StatBoostId.VesperStoneFormFortification);
    public float VesperStoneFormRegenBonus => 0.10f * GetRank(StatBoostId.VesperStoneFormMeditation);

    // ── Malachar Derived Modifiers ────────────────────────────────────────
    public float MalacharFireballSplashRadiusMultiplier => 1.0f + 0.10f * GetRank(StatBoostId.MalacharFireballSplashRadius);
    public float MalacharFireballSplashDamageBonus => 0.06f * GetRank(StatBoostId.MalacharFireballSplashDamage);
    public float MalacharSummonPitDurationMultiplier => 1.0f + 0.10f * GetRank(StatBoostId.MalacharSummonPitDuration);
    public float MalacharImpMasteryMultiplier => 1.0f + 0.10f * GetRank(StatBoostId.MalacharImpFamiliarMastery);

    // ── Nyx Derived Modifiers ─────────────────────────────────────────────
    public float NyxVenomSpeedMultiplier => 1.0f + 0.10f * GetRank(StatBoostId.NyxVenomSpeed);
    public float NyxVenomPotencyMultiplier => 1.0f + 0.10f * GetRank(StatBoostId.NyxVenomPotency);
    public float NyxShadowstepDurationMultiplier => 1.0f + 0.10f * GetRank(StatBoostId.NyxShadowstepDuration);
    public float NyxShadowDashDistanceMultiplier => 1.0f + 0.10f * GetRank(StatBoostId.NyxShadowDashDistance);

    // ── Mythic Derived Modifiers ──────────────────────────────────────────
    public float MythicStarlightTransferMultiplier => 1.0f + 0.10f * GetRank(StatBoostId.MythicStarlightTransfer);
    public float MythicWingGustForceMultiplier => 1.0f + 0.10f * GetRank(StatBoostId.MythicWingGustForce);
    public float MythicSanctuaryHealMultiplier => 1.0f + 0.10f * GetRank(StatBoostId.MythicSanctuaryHeal);
    public float MythicSanctuaryDurationMultiplier => 1.0f + 0.10f * GetRank(StatBoostId.MythicSanctuaryDuration);
    public float MythicFaeAuraDrainReductionBonus => 0.05f * GetRank(StatBoostId.MythicFaeAura);
    public float MythicFaeAuraRadiusMultiplier => 1.0f + 0.10f * GetRank(StatBoostId.MythicFaeAura);

    public float GetPotionDurationMultiplier(HeroClass heroClass)
    {
        return heroClass switch
        {
            HeroClass.Grokk => GrokkBloodrageDurationMultiplier,
            HeroClass.Vesper => VesperPetrifyDurationMultiplier,
            HeroClass.Malachar => MalacharSummonPitDurationMultiplier,
            HeroClass.Nyx => NyxShadowstepDurationMultiplier,
            HeroClass.Mythic => MythicSanctuaryDurationMultiplier,
            _ => 1.0f,
        };
    }
}
