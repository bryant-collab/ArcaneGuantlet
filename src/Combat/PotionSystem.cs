using System;
using System.Collections.Generic;
using ArcaneGuantlet.Entities;
using Godot;

namespace ArcaneGuantlet.Combat;

/// <summary>
/// Locked deterministic constants for class potions, hero passives, and Venom Blades.
/// </summary>
public static class PotionConstants
{
    public const float BloodrageDurationDrunk = 6.0f;
    public const float PetrifyDurationDrunk = 3.0f;
    public const float SummonPitDurationDrunk = 6.0f;
    public const float ShadowstepDurationDrunk = 3.0f;
    public const float SanctuaryBloomDurationDrunk = 6.0f;
    public const int SanctuaryBloomHealDrunk = 75;
    public const int SanctuaryBloomHealShot = 35;

    public const float BloodrageDamageMultiplier = 1.5f;
    public const float BloodrageMoveSpeedMultiplier = 1.5f;
    public const float StoneFormStandThreshold = 0.5f;
    public const float StoneFormDamageMultiplier = 0.5f;
    public const float StoneFormRegenMultiplier = 1.3f;
    public const float TrollHideFoodHealMultiplier = 1.25f;
    public const int BaseFoodHeal = 100;
    public const int TrollHideFoodHeal = 125;
    public const int TaintedMeadDamage = 100;
    public const int BlackVialDamage = 100;
    public const int CursedChestDefaultScore = 500;
    public const int CursedChestTrapDamage = 50;
    public const float DroppedPickupGraceDuration = 0.65f;
    public const float DropOffsetDistance = 0.85f;
    public const float RegenShimmerDuration = 0.85f;
    public const float DefaultAmuletDuration = 15.0f;

    /// <summary>Malachar's Imp Fetch acquisition range: 3 dungeon tiles = 6.0 world units.</summary>
    public const float ImpFetchRange = 6.0f;
    /// <summary>Maximum distance from Malachar before a mid-flight imp abandons its current target and returns.</summary>
    public const float ImpFetchLeashRange = 7.5f;

    /// <summary>Malachar's passive shoulder imp flies to fetch gold and auto-fires smaller green fel bolts at a random on-screen enemy.</summary>
    public const float ShoulderImpMoveSpeed = 11.0f;
    public const float ShoulderImpPickupRadius = 0.45f;
    public const float ShoulderImpPerchSnapRadius = 0.20f;
    public const float ShoulderImpFireInterval = 1.15f;
    public const float ShoulderImpDamageFraction = 0.20f;
    public const float ShoulderImpShotRadius = 0.16f;
    public const float ShoulderImpShotSpeed = 15.5f;
    public const float ShoulderImpShotLifetime = 1.35f;
    public const float ShoulderImpSpawnHeight = 0.48f;

    public const float DefaultPickupRadius = 0.45f;
    public const float ImpTurretFireInterval = 0.45f;
    public const float ImpTurretDamageFraction = 0.60f;
    public const float ImpTurretMaxRange = 11.0f;
    public const float ImpTurretShotLifetime = 1.25f;

    /// <summary>Screen-wide blast radius for drunk potions (matches visual shockwave ring &amp; shared screen extents).</summary>
    public const float DrunkPotionBlastRadius = 14.0f;

    /// <summary>Reduced blast radius for shot floor vials (matches visual shockwave ring).</summary>
    public const float ShotPotionBlastRadius = 8.5f;
}

/// <summary>
/// Deterministic constants for Nyx's Venom Blades passive.
/// </summary>
public static class VenomConstants
{
    public const int Damage = 10;
    public const float DelaySeconds = 1.0f;
}

/// <summary>
/// Deterministic per-enemy poison state for Nyx's Venom Blades passive.
/// Enemies that survive a Poisoned Dagger hit take +10 damage after 1.0s (never applied to heroes).
/// </summary>
public struct SimVenomState
{
    public bool IsActive { get; private set; }
    public float RemainingTimer { get; private set; }
    public int Damage { get; private set; }
    public int SourceSlot { get; private set; }

    /// <summary>
    /// Applies Venom Blades to an enemy. If already ticking, keeps the active countdown
    /// so rapid dagger hits do not delay the +10 damage proc.
    /// </summary>
    public void Apply(int sourceSlot, int damage = VenomConstants.Damage, float delaySeconds = VenomConstants.DelaySeconds)
    {
        SourceSlot = sourceSlot;
        Damage = Math.Max(1, damage);
        float safeDelay = float.IsFinite(delaySeconds) ? MathF.Max(0.15f, delaySeconds) : VenomConstants.DelaySeconds;
        if (!IsActive)
        {
            IsActive = true;
            RemainingTimer = safeDelay;
        }
        else if (safeDelay < RemainingTimer)
        {
            RemainingTimer = safeDelay;
        }
    }

    /// <summary>
    /// Advances the poison timer by <paramref name="fixedDelta"/>.
    /// Returns true and outputs <paramref name="poisonDamage"/> and <paramref name="sourceSlot"/>
    /// on the tick the poison procs.
    /// </summary>
    public bool Step(float fixedDelta, out int poisonDamage, out int sourceSlot)
    {
        poisonDamage = 0;
        sourceSlot = -1;
        if (!IsActive)
        {
            return false;
        }

        float dt = float.IsFinite(fixedDelta) ? MathF.Max(0.0f, fixedDelta) : 0.0f;
        RemainingTimer -= dt;
        if (RemainingTimer <= 0.0f)
        {
            poisonDamage = Damage;
            sourceSlot = SourceSlot;
            Clear();
            return true;
        }

        return false;
    }

    public void Clear()
    {
        IsActive = false;
        RemainingTimer = 0.0f;
        Damage = 0;
        SourceSlot = -1;
    }
}

/// <summary>
/// Candidate enemy target descriptor used by Imp Turret targeting.
/// Explicitly tracks invisibility (Cultist Shade / Archmage) and Reaper immunity.
/// </summary>
public readonly record struct TurretTarget(
    uint TargetId,
    Vector2 Position,
    bool IsAlive,
    bool IsInvisible,
    bool IsReaper)
{
    public bool IsValidForTurret => IsAlive && !IsInvisible && !IsReaper;
}

/// <summary>
/// Callback delegate allowing enemy systems (Tasks 3.3/3.4) to supply the nearest valid enemy
/// for Malachar's stationary Imp Turret. Implementations MUST exclude dead enemies,
/// invisible Shades/Archmages, and The Reaper.
/// </summary>
public delegate bool TryFindNearestTurretTarget(
    Vector2 turretPosition,
    float maxRange,
    out Vector2 targetPosition);

/// <summary>
/// Deterministic floor pickup categories for all core pickups, permanent upgrades,
/// timed amulets, and the rare Soul Ankh revival relic.
/// </summary>
public enum FloorPickupKind : byte
{
    SoulVial = 0,
    GoldHoard = 1,
    RoastHaunch = 2,
    MeadFlask = 3,
    TaintedMead = 4,
    BoneKey = 5,
    CursedChest = 6,
    BlackVial = 7,
    UpgradeIronbarkDraught = 8,
    UpgradeArcaneDraught = 9,
    UpgradeOgresDraught = 10,
    UpgradeQuicksilverDraught = 11,
    UpgradeBerserkersDraught = 12,
    UpgradeMulesSatchel = 13,
    AmuletShadowCloak = 14,
    AmuletAegisWard = 15,
    AmuletStenchCharm = 16,
    AmuletMirrorRune = 17,
    AmuletBlinkStone = 18,
    AmuletInfernoSigil = 19,
    SoulAnkh = 20,
}

/// <summary>
/// Deterministic simulation state for a floor pickup.
/// Pure C# data container with zero Godot scene-tree dependencies.
/// </summary>
public sealed class SimFloorPickup
{
    public uint Id { get; internal set; }
    public FloorPickupKind Kind { get; internal set; }
    public Vector2 Position { get; internal set; }
    public float Radius { get; internal set; }
    public int Value { get; internal set; }
    public bool IsActive { get; internal set; }
    public int DropperSlot { get; internal set; } = -1;
    public float DropperGraceTimer { get; internal set; }

    internal SimFloorPickup(uint id)
    {
        Id = id;
    }
}

/// <summary>
/// Deterministic simulation state for Malachar's stationary Imp Turret (Summon Pit).
/// Fires <see cref="ProjectileOwnerKind.ImpTurret"/> / <see cref="ProjectileKind.ImpTurretBolt"/>
/// at the nearest valid enemy target and never damages heroes.
/// </summary>
public sealed class SimImpTurret
{
    public uint Id { get; internal set; }
    public int OwnerSlot { get; internal set; }
    public Vector2 Position { get; internal set; }
    public Vector2 FacingDirection { get; internal set; } = Vector2.Right;
    public float RemainingDuration { get; internal set; }
    public float TotalDuration { get; internal set; }
    public float FireCooldown { get; internal set; }
    public float FireInterval { get; internal set; }
    public float MaxRange { get; internal set; }
    public int Damage { get; internal set; }
    public float ShotSpeed { get; internal set; }
    public float ShotRadius { get; internal set; }
    public float ShotLifetime { get; internal set; }
    public bool IsActive { get; internal set; }

    internal SimImpTurret(uint id)
    {
        Id = id;
    }
}

/// <summary>
/// Deterministic payload emitted when Vesper triggers Petrify (drunk or shot),
/// consumed by enemy systems (Tasks 3.3/3.4) to freeze non-Reaper/non-Generator enemies
/// and slow Corrosive Slime &amp; Bone Dragon.
/// </summary>
public readonly record struct PetrifyWave(
    int CasterSlot,
    Vector2 Origin,
    int MagicDamage,
    float Duration,
    bool IsShotVial);

/// <summary>
/// Deterministic result of triggering a class potion (drunk or shot).
/// Exposed per tick so enemy/generator systems can apply screen-wide magic damage
/// (including Reaper potion-only kills) without coupling to Godot Nodes.
/// </summary>
public readonly record struct PotionTriggerResult(
    HeroClass HeroClass,
    int CasterSlot,
    Vector2 Origin,
    bool IsShotVial,
    int MagicDamage,
    float EffectDuration,
    uint SpawnedTurretId);

/// <summary>
/// Pure C# deterministic system managing class potion triggers (drunk &amp; shot),
/// Malachar's stationary Imp Turrets, Petrify waves, and floor pickups.
/// Contains no Godot Node inheritance and zero non-deterministic RNG calls.
/// </summary>
public sealed class PotionSystem
{
    private const float DirectionEpsilonSq = 0.000001f;

    private readonly List<SimImpTurret> _impTurrets = new(8);
    private readonly List<SimFloorPickup> _floorPickups = new(32);
    private readonly List<PotionTriggerResult> _tickPotionBlasts = new(8);
    private readonly List<PetrifyWave> _tickPetrifyWaves = new(4);

    private uint _nextTurretId = 1;
    private uint _nextPickupId = 1;

    public IReadOnlyList<SimImpTurret> ImpTurrets => _impTurrets;
    public IReadOnlyList<SimFloorPickup> FloorPickups => _floorPickups;
    public IReadOnlyList<PotionTriggerResult> TickPotionBlasts => _tickPotionBlasts;
    public IReadOnlyList<PetrifyWave> TickPetrifyWaves => _tickPetrifyWaves;

    /// <summary>
    /// Clears per-tick potion blast and Petrify wave records.
    /// Call once at the start of each simulation tick.
    /// </summary>
    public void ClearTickEvents()
    {
        _tickPotionBlasts.Clear();
        _tickPetrifyWaves.Clear();
    }

    /// <summary>
    /// Resets all turrets, floor pickups, and per-tick potion records.
    /// </summary>
    public void ClearAll()
    {
        _impTurrets.Clear();
        _floorPickups.Clear();
        _tickPotionBlasts.Clear();
        _tickPetrifyWaves.Clear();
    }

    internal void ApplyClientSnapshot(
        IReadOnlyList<ArcaneGuantlet.Net.ImpTurretSnapshot> turrets,
        IReadOnlyList<ArcaneGuantlet.Net.PickupSnapshot> pickups)
    {
        int turretCount = turrets.Count;
        for (int i = 0; i < turretCount; i++)
        {
            ArcaneGuantlet.Net.ImpTurretSnapshot t = turrets[i];

            SimImpTurret turret;
            if (i < _impTurrets.Count)
            {
                turret = _impTurrets[i];
                turret.Id = t.Id;
            }
            else
            {
                turret = new SimImpTurret(t.Id);
                _impTurrets.Add(turret);
            }

            turret.OwnerSlot = t.OwnerSlot;
            turret.Position = t.Position;
            turret.FacingDirection = t.FacingDirection;
            turret.RemainingDuration = t.RemainingDuration;
            turret.TotalDuration = PotionConstants.SummonPitDurationDrunk;
            turret.IsActive = true;
        }

        if (_impTurrets.Count > turretCount)
        {
            _impTurrets.RemoveRange(turretCount, _impTurrets.Count - turretCount);
        }

        int pickupCount = pickups.Count;
        for (int i = 0; i < pickupCount; i++)
        {
            ArcaneGuantlet.Net.PickupSnapshot pk = pickups[i];

            SimFloorPickup pickup;
            if (i < _floorPickups.Count)
            {
                pickup = _floorPickups[i];
                pickup.Id = pk.Id;
            }
            else
            {
                pickup = new SimFloorPickup(pk.Id);
                _floorPickups.Add(pickup);
            }

            pickup.Kind = pk.Kind;
            pickup.Position = pk.Position;
            pickup.Radius = PotionConstants.DefaultPickupRadius;
            pickup.IsActive = true;
        }

        if (_floorPickups.Count > pickupCount)
        {
            _floorPickups.RemoveRange(pickupCount, _floorPickups.Count - pickupCount);
        }
    }

    /// <summary>
    /// Imp Fetch collects Gold Hoards only (per design spec), never grabbing food, upgrades,
    /// amulets, keys, vials, or traps/hazards so Malachar cannot vacuum co-op loot from teammates.
    /// </summary>
    public static bool CanImpFetch(FloorPickupKind kind)
    {
        return kind == FloorPickupKind.GoldHoard;
    }

    /// <summary>
    /// Returns true ONLY for floor pickups that can be hit by hero/turret projectiles:
    /// Mead Flask (destroyed), Tainted Mead (destroyed safely), Soul Vial (detonated), and Black Vial (detonated).
    /// </summary>
    public static bool IsShootablePickup(FloorPickupKind kind)
    {
        return kind == FloorPickupKind.MeadFlask
            || kind == FloorPickupKind.TaintedMead
            || kind == FloorPickupKind.SoulVial
            || kind == FloorPickupKind.BlackVial;
    }

    /// <summary>
    /// Computes deterministic screen-wide magic damage for a class potion.
    /// Drunk potions deal full MagicBaseDamage (scaled by Arcane Draught); shot potions deal half (minimum 1).
    /// </summary>
    public static int ComputeMagicDamage(
        HeroClass heroClass,
        bool isShotVial,
        float magicDamageMultiplier = 1.0f)
    {
        int baseDamage = Math.Max(1, HeroData.GetProfile(heroClass).MagicBaseDamage);
        float safeMult = float.IsFinite(magicDamageMultiplier) ? MathF.Max(0.1f, magicDamageMultiplier) : 1.0f;
        int scaledDamage = Math.Max(1, (int)MathF.Round(baseDamage * safeMult));
        return isShotVial ? Math.Max(1, scaledDamage / 2) : scaledDamage;
    }

    /// <summary>
    /// Computes deterministic screen-wide blast radius for a drunk or shot potion.
    /// </summary>
    public static float ComputeBlastRadius(bool isShotVial)
    {
        return isShotVial
            ? PotionConstants.ShotPotionBlastRadius
            : PotionConstants.DrunkPotionBlastRadius;
    }

    /// <summary>
    /// Computes deterministic class effect duration for a drunk or shot potion.
    /// Shot potions last exactly half as long as drunk potions.
    /// </summary>
    public static float ComputeEffectDuration(HeroClass heroClass, bool isShotVial)
    {
        float fullDuration = heroClass switch
        {
            HeroClass.Grokk => PotionConstants.BloodrageDurationDrunk,
            HeroClass.Vesper => PotionConstants.PetrifyDurationDrunk,
            HeroClass.Malachar => PotionConstants.SummonPitDurationDrunk,
            HeroClass.Nyx => PotionConstants.ShadowstepDurationDrunk,
            HeroClass.Mythic => PotionConstants.SanctuaryBloomDurationDrunk,
            _ => PotionConstants.BloodrageDurationDrunk,
        };

        return isShotVial ? fullDuration * 0.5f : fullDuration;
    }

    /// <summary>
    /// Triggers a deterministic class potion effect (drunk or shot).
    /// Spawns Malachar's stationary Imp Turret and records Vesper's Petrify wave automatically.
    /// Friendly Fire Rule: potions never damage heroes/teammates.
    /// </summary>
    public PotionTriggerResult TriggerClassPotion(
        HeroClass heroClass,
        int casterSlot,
        Vector2 origin,
        bool isShotVial,
        float magicDamageMultiplier = 1.0f,
        float durationMultiplier = 1.0f,
        float turretPowerMultiplier = 1.0f)
    {
        Vector2 safeOrigin = SanitizeVector(origin);
        int magicDamage = ComputeMagicDamage(heroClass, isShotVial, magicDamageMultiplier);
        float safeDurMult = float.IsFinite(durationMultiplier) ? MathF.Max(0.1f, durationMultiplier) : 1.0f;
        float duration = ComputeEffectDuration(heroClass, isShotVial) * safeDurMult;
        uint turretId = 0;

        if (heroClass == HeroClass.Malachar)
        {
            SimImpTurret turret = SpawnImpTurret(casterSlot, safeOrigin, duration, turretPowerMultiplier);
            turretId = turret.Id;
        }
        else if (heroClass == HeroClass.Vesper)
        {
            _tickPetrifyWaves.Add(new PetrifyWave(
                CasterSlot: casterSlot,
                Origin: safeOrigin,
                MagicDamage: magicDamage,
                Duration: duration,
                IsShotVial: isShotVial));
        }

        var result = new PotionTriggerResult(
            HeroClass: heroClass,
            CasterSlot: casterSlot,
            Origin: safeOrigin,
            IsShotVial: isShotVial,
            MagicDamage: magicDamage,
            EffectDuration: duration,
            SpawnedTurretId: turretId);

        _tickPotionBlasts.Add(result);
        return result;
    }

    /// <summary>
    /// Returns the default deterministic value for a floor pickup kind when no explicit positive value is provided.
    /// </summary>
    public static int GetDefaultPickupValue(FloorPickupKind kind)
    {
        return kind switch
        {
            FloorPickupKind.SoulVial => 1,
            FloorPickupKind.BoneKey => 1,
            FloorPickupKind.GoldHoard => 100,
            FloorPickupKind.RoastHaunch => PotionConstants.BaseFoodHeal,
            FloorPickupKind.MeadFlask => PotionConstants.BaseFoodHeal,
            FloorPickupKind.TaintedMead => PotionConstants.TaintedMeadDamage,
            FloorPickupKind.CursedChest => PotionConstants.CursedChestDefaultScore,
            FloorPickupKind.BlackVial => PotionConstants.BlackVialDamage,
            FloorPickupKind.UpgradeIronbarkDraught => 1,
            FloorPickupKind.UpgradeArcaneDraught => 1,
            FloorPickupKind.UpgradeOgresDraught => 1,
            FloorPickupKind.UpgradeQuicksilverDraught => 1,
            FloorPickupKind.UpgradeBerserkersDraught => 1,
            FloorPickupKind.UpgradeMulesSatchel => 1,
            FloorPickupKind.AmuletShadowCloak => (int)MathF.Round(PotionConstants.DefaultAmuletDuration),
            FloorPickupKind.AmuletAegisWard => (int)MathF.Round(PotionConstants.DefaultAmuletDuration),
            FloorPickupKind.AmuletStenchCharm => (int)MathF.Round(PotionConstants.DefaultAmuletDuration),
            FloorPickupKind.AmuletMirrorRune => (int)MathF.Round(PotionConstants.DefaultAmuletDuration),
            FloorPickupKind.AmuletBlinkStone => (int)MathF.Round(PotionConstants.DefaultAmuletDuration),
            FloorPickupKind.AmuletInfernoSigil => (int)MathF.Round(PotionConstants.DefaultAmuletDuration),
            FloorPickupKind.SoulAnkh => 1,
            _ => 100,
        };
    }

    /// <summary>
    /// Spawns a deterministic floor pickup.
    /// Pass <paramref name="value"/> &lt;= 0 to use <see cref="GetDefaultPickupValue(FloorPickupKind)"/>.
    /// </summary>
    public SimFloorPickup SpawnFloorPickup(
        FloorPickupKind kind,
        Vector2 position,
        int value = 0,
        float radius = PotionConstants.DefaultPickupRadius,
        int dropperSlot = -1,
        float dropperGraceTimer = 0.0f)
    {
        Vector2 safePos = SanitizeVector(position);
        float safeRadius = float.IsFinite(radius) ? MathF.Max(0.15f, radius) : PotionConstants.DefaultPickupRadius;
        int safeValue = value > 0 ? value : GetDefaultPickupValue(kind);
        float safeGrace = float.IsFinite(dropperGraceTimer) ? MathF.Max(0.0f, dropperGraceTimer) : 0.0f;

        var pickup = new SimFloorPickup(_nextPickupId++)
        {
            Kind = kind,
            Position = safePos,
            Radius = safeRadius,
            Value = safeValue,
            IsActive = true,
            DropperSlot = safeGrace > 0.0f ? dropperSlot : -1,
            DropperGraceTimer = safeGrace,
        };

        _floorPickups.Add(pickup);
        return pickup;
    }

    /// <summary>
    /// Advances floor pickup timers (such as dropper auto-pickup grace windows) by one fixed tick.
    /// </summary>
    public void StepFloorPickups(float fixedDelta)
    {
        float dt = float.IsFinite(fixedDelta) ? MathF.Max(0.0f, fixedDelta) : 0.0f;
        if (dt <= 0.0f)
        {
            return;
        }

        for (int i = 0; i < _floorPickups.Count; i++)
        {
            SimFloorPickup pickup = _floorPickups[i];
            if (!pickup.IsActive || pickup.DropperGraceTimer <= 0.0f)
            {
                continue;
            }

            pickup.DropperGraceTimer = MathF.Max(0.0f, pickup.DropperGraceTimer - dt);
            if (pickup.DropperGraceTimer <= 0.0f)
            {
                pickup.DropperSlot = -1;
            }
        }
    }

    /// <summary>
    /// Marks a floor pickup inactive so it is pruned at the end of the tick.
    /// </summary>
    public void DeactivateFloorPickup(SimFloorPickup pickup)
    {
        pickup.IsActive = false;
    }

    /// <summary>
    /// Deterministically finds the nearest valid turret target from a candidate span,
    /// explicitly excluding dead enemies, invisible Shades/Archmages, and The Reaper.
    /// </summary>
    public static bool FindNearestValidTarget(
        Vector2 turretPosition,
        float maxRange,
        ReadOnlySpan<TurretTarget> candidates,
        out TurretTarget nearestTarget)
    {
        nearestTarget = default;
        if (candidates.IsEmpty || !float.IsFinite(maxRange) || maxRange <= 0.0f)
        {
            return false;
        }

        float bestDistSq = maxRange * maxRange;
        bool found = false;

        for (int i = 0; i < candidates.Length; i++)
        {
            TurretTarget candidate = candidates[i];
            if (!candidate.IsValidForTurret)
            {
                continue;
            }

            float distSq = turretPosition.DistanceSquaredTo(candidate.Position);
            if (!float.IsFinite(distSq) || distSq > bestDistSq)
            {
                continue;
            }

            if (!found || distSq < bestDistSq || (distSq == bestDistSq && candidate.TargetId < nearestTarget.TargetId))
            {
                bestDistSq = distSq;
                nearestTarget = candidate;
                found = true;
            }
        }

        return found;
    }

    /// <summary>
    /// Advances all active Imp Turrets by one fixed tick and fires Imp-Fire Bolts
    /// at the nearest valid enemy supplied by <paramref name="targetProvider"/>.
    /// </summary>
    public void StepImpTurrets(
        float fixedDelta,
        ProjectileSystem projectiles,
        TryFindNearestTurretTarget? targetProvider)
    {
        float dt = float.IsFinite(fixedDelta) ? MathF.Max(0.0f, fixedDelta) : 0.0f;

        for (int i = 0; i < _impTurrets.Count; i++)
        {
            SimImpTurret turret = _impTurrets[i];
            if (!turret.IsActive)
            {
                continue;
            }

            turret.RemainingDuration -= dt;
            if (turret.RemainingDuration <= 0.0f)
            {
                turret.RemainingDuration = 0.0f;
                turret.IsActive = false;
                continue;
            }

            turret.FireCooldown = MathF.Max(0.0f, turret.FireCooldown - dt);
            if (turret.FireCooldown > 0.0f || targetProvider == null)
            {
                continue;
            }

            if (targetProvider(turret.Position, turret.MaxRange, out Vector2 targetPos))
            {
                FireTurretBolt(turret, targetPos, projectiles);
            }
        }
    }

    /// <summary>
    /// Overload of <see cref="StepImpTurrets(float, ProjectileSystem, TryFindNearestTurretTarget?)"/>
    /// accepting a direct span of <see cref="TurretTarget"/> candidates.
    /// </summary>
    public void StepImpTurrets(
        float fixedDelta,
        ProjectileSystem projectiles,
        ReadOnlySpan<TurretTarget> candidateTargets)
    {
        float dt = float.IsFinite(fixedDelta) ? MathF.Max(0.0f, fixedDelta) : 0.0f;

        for (int i = 0; i < _impTurrets.Count; i++)
        {
            SimImpTurret turret = _impTurrets[i];
            if (!turret.IsActive)
            {
                continue;
            }

            turret.RemainingDuration -= dt;
            if (turret.RemainingDuration <= 0.0f)
            {
                turret.RemainingDuration = 0.0f;
                turret.IsActive = false;
                continue;
            }

            turret.FireCooldown = MathF.Max(0.0f, turret.FireCooldown - dt);
            if (turret.FireCooldown > 0.0f || candidateTargets.IsEmpty)
            {
                continue;
            }

            if (FindNearestValidTarget(turret.Position, turret.MaxRange, candidateTargets, out TurretTarget target))
            {
                FireTurretBolt(turret, target.Position, projectiles);
            }
        }
    }

    private static void FireTurretBolt(SimImpTurret turret, Vector2 targetPos, ProjectileSystem projectiles)
    {
        Vector2 toTarget = SanitizeVector(targetPos) - turret.Position;
        if (toTarget.LengthSquared() <= DirectionEpsilonSq)
        {
            toTarget = turret.FacingDirection;
        }

        Vector2 fireDir = NormalizeSafe(toTarget);
        turret.FacingDirection = fireDir;
        turret.FireCooldown = turret.FireInterval;

        Vector2 spawnOrigin = turret.Position + fireDir * 0.45f;
        projectiles.Spawn(new ProjectileSpawnRequest(
            Kind: ProjectileKind.ImpTurretBolt,
            OwnerKind: ProjectileOwnerKind.ImpTurret,
            OwnerSlot: turret.OwnerSlot,
            Origin: spawnOrigin,
            Direction: fireDir,
            Speed: turret.ShotSpeed,
            Radius: turret.ShotRadius,
            Damage: turret.Damage,
            Lifetime: turret.ShotLifetime,
            AppliesVenom: false));
    }

    /// <summary>
    /// Compacts inactive turrets and floor pickups deterministically.
    /// </summary>
    public void PruneInactive()
    {
        int turretWrite = 0;
        for (int i = 0; i < _impTurrets.Count; i++)
        {
            if (_impTurrets[i].IsActive)
            {
                _impTurrets[turretWrite++] = _impTurrets[i];
            }
        }

        if (turretWrite < _impTurrets.Count)
        {
            _impTurrets.RemoveRange(turretWrite, _impTurrets.Count - turretWrite);
        }

        int pickupWrite = 0;
        for (int i = 0; i < _floorPickups.Count; i++)
        {
            if (_floorPickups[i].IsActive)
            {
                _floorPickups[pickupWrite++] = _floorPickups[i];
            }
        }

        if (pickupWrite < _floorPickups.Count)
        {
            _floorPickups.RemoveRange(pickupWrite, _floorPickups.Count - pickupWrite);
        }
    }

    private SimImpTurret SpawnImpTurret(int ownerSlot, Vector2 position, float duration, float turretPowerMultiplier = 1.0f)
    {
        HeroProfile malachar = HeroData.Malachar;
        float safeDuration = float.IsFinite(duration) ? MathF.Max(0.1f, duration) : PotionConstants.SummonPitDurationDrunk;
        float safePower = float.IsFinite(turretPowerMultiplier) ? MathF.Max(0.1f, turretPowerMultiplier) : 1.0f;

        var turret = new SimImpTurret(_nextTurretId++)
        {
            OwnerSlot = ownerSlot,
            Position = position,
            FacingDirection = Vector2.Right,
            RemainingDuration = safeDuration,
            TotalDuration = safeDuration,
            FireCooldown = 0.15f,
            FireInterval = MathF.Max(0.12f, PotionConstants.ImpTurretFireInterval / safePower),
            MaxRange = PotionConstants.ImpTurretMaxRange,
            Damage = Math.Max(1, (int)MathF.Round(malachar.ShotDamage * PotionConstants.ImpTurretDamageFraction * safePower, MidpointRounding.AwayFromZero)),
            ShotSpeed = malachar.ShotSpeed,
            ShotRadius = malachar.ShotRadius,
            ShotLifetime = PotionConstants.ImpTurretShotLifetime,
            IsActive = true,
        };

        _impTurrets.Add(turret);
        return turret;
    }

    private static Vector2 SanitizeVector(Vector2 value)
    {
        float x = float.IsFinite(value.X) ? value.X : 0.0f;
        float y = float.IsFinite(value.Y) ? value.Y : 0.0f;
        return new Vector2(x, y);
    }

    private static Vector2 NormalizeSafe(Vector2 value)
    {
        Vector2 safe = SanitizeVector(value);
        float lenSq = safe.LengthSquared();
        if (lenSq <= DirectionEpsilonSq)
        {
            return Vector2.Right;
        }

        return safe / MathF.Sqrt(lenSq);
    }
}
