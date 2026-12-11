using System;
using System.Collections.Generic;
using ArcaneGuantlet.Core;
using Godot;

namespace ArcaneGuantlet.Entities;

/// <summary>
/// Purely visual Node3D presentation manager for all active enemies, 3-tier generators,
/// and strictly no-gore combat/death/explosion particles (spectral dust, embers, smoke poofs, sparks).
/// Contains zero gameplay simulation logic.
/// </summary>
public partial class EnemyVisualController : Node3D
{
    private const int MaxActiveParticles = 160;
    private const int MaxActiveDyingEnemies = 48;
    private const int MaxActiveExplosionLights = 4;
    private const int MaxActiveScorchMarks = 12;

    private static readonly StringName ParamProgress = new("progress");
    private static readonly StringName ParamAlphaClip = new("alpha_clip");
    private static readonly StringName ParamBaseAlpha = new("base_alpha");
    private static readonly StringName ParamEmissionStrength = new("emission_strength");
    private static readonly StringName ParamEmberHeat = new("ember_heat");
    private static readonly StringName ParamFadeAlpha = new("fade_alpha");
    private const string FireballShaderPath = "res://assets/shaders/projectile_fireball.gdshader";
    private const string ScorchShaderPath = "res://assets/shaders/bomb_scorch.gdshader";
    private const string ShockwaveShaderPath = "res://assets/shaders/vfx_shockwave_ring.gdshader";
    private const string ImpactSpriteShaderPath = "res://assets/shaders/vfx_impact_sprite.gdshader";
    private const string SmokePuffShaderPath = "res://assets/shaders/vfx_smoke_puff.gdshader";

    private readonly Dictionary<EnemyKind, EnemySpriteSet> _enemySprites = new();
    private readonly Dictionary<GeneratorKind, PackedScene?> _generatorScenes = new();

    private sealed class EnemySpriteSet
    {
        public Texture2D? Idle { get; init; }
        public Texture2D? IdleBack { get; init; }
        public Texture2D? IdleSide { get; init; }
        public Texture2D? Walk1 { get; init; }
        public Texture2D? Walk2 { get; init; }
        public Texture2D? WalkBack1 { get; init; }
        public Texture2D? WalkBack2 { get; init; }
        public Texture2D? WalkSide1 { get; init; }
        public Texture2D? WalkSide2 { get; init; }
        public Texture2D? Attack { get; init; }

        public bool HasDirectionalOrWalkSprites =>
            IdleBack != null
            || IdleSide != null
            || Walk1 != null
            || Walk2 != null
            || WalkBack1 != null
            || WalkBack2 != null
            || WalkSide1 != null
            || WalkSide2 != null;

        public bool HasWalkFramesForFacing(CardinalDirection facing)
        {
            return facing switch
            {
                CardinalDirection.North => WalkBack1 != null || WalkBack2 != null,
                CardinalDirection.East or CardinalDirection.West => WalkSide1 != null || WalkSide2 != null,
                _ => Walk1 != null || Walk2 != null,
            };
        }
    }

    private Node3D? _enemyContainer;
    private Node3D? _generatorContainer;
    private Node3D? _vfxContainer;

    private readonly Dictionary<uint, EnemyVisualEntry> _enemyVisuals = new(64);
    private readonly HashSet<uint> _activeEnemyIds = new(64);
    private readonly List<uint> _staleEnemyIds = new(32);
    private readonly Stack<BillboardActor> _enemyActorPool = new(64);

    private readonly Dictionary<uint, GeneratorVisualEntry> _generatorVisuals = new(24);
    private readonly HashSet<uint> _activeGeneratorIds = new(24);
    private readonly List<uint> _staleGeneratorIds = new(16);

    private readonly List<DyingEnemyVisual> _dyingEnemies = new(32);
    private readonly List<NoGoreParticle> _particles = new(128);
    private readonly List<NoGoreShockRing> _shockRings = new(16);
    private readonly List<BombBlastDome> _bombBlasts = new(8);
    private readonly List<GroundScorchMark> _scorchMarks = new(12);
    private readonly List<DeathFlashLight> _deathLights = new(4);

    private SphereMesh? _puffMesh;
    private SphereMesh? _blastDomeMesh;
    private BoxMesh? _shrapnelMesh;
    private BoxMesh? _debrisChipMesh;
    private BoxMesh? _hitSparkMesh;
    private QuadMesh? _billboardQuadMesh;
    private PlaneMesh? _ringPlaneMesh;
    private PlaneMesh? _scorchPlaneMesh;
    private TorusMesh? _tierRingMesh;
    private TorusMesh? _shockRingMesh;
    private CylinderMesh? _fallbackGenMesh;
    private Shader? _fireballShader;
    private Shader? _scorchShader;
    private Shader? _shockwaveShader;
    private Shader? _impactSpriteShader;
    private Shader? _smokePuffShader;
    private uint _vfxCounter;
    private int _activeExplosionLights;

    private enum DeathAnimStyle : byte
    {
        CollapseAsh = 0,
        ElasticPop = 1,
        FieryCombust = 2,
        SpectralAscend = 3,
        ReaperBanish = 4,
        BoneDragonFinale = 5,
        QuickVanish = 6,
    }

    private sealed class DyingEnemyVisual
    {
        public required BillboardActor Actor { get; init; }
        public required EnemyKind Kind { get; init; }
        public required DeathAnimStyle Style { get; init; }
        public Vector3 BasePosition { get; set; }
        public Vector2 KnockbackVelocity { get; set; }
        public float TiltSign { get; init; }
        public Color DissolveColor { get; init; }
        public float DissolveSeed { get; init; }
        public int DissolveShaderStyle { get; init; }
        public float Elapsed { get; set; }
        public float Duration { get; init; }
        public float NextSecondaryBurstTime { get; set; }
        public bool FinalBurstTriggered { get; set; }
        public int Tier { get; init; }
    }

    private sealed class DeathFlashLight
    {
        public required OmniLight3D Light { get; init; }
        public float BaseEnergy { get; init; }
        public float Elapsed { get; set; }
        public float Duration { get; init; }
    }

    private sealed class EnemyVisualEntry
    {
        public required BillboardActor Actor { get; init; }
        public required EnemyKind Kind { get; init; }
        public int LastTier { get; set; }
        public CardinalDirection Facing { get; set; } = CardinalDirection.South;
        public Texture2D? ActiveTexture { get; set; }
        public bool ShowingAttackPose { get; set; }
        public bool IsPetrified { get; set; }
        public float HitRecoilTimer { get; set; }
        public float HitRecoilStrength { get; set; }
    }

    private sealed class GeneratorVisualEntry
    {
        public required Node3D Root { get; init; }
        public required Node3D ModelRoot { get; init; }
        public required MeshInstance3D TierRing { get; init; }
        public required StandardMaterial3D TierRingMaterial { get; init; }
        public required GeneratorKind Kind { get; init; }
        public float FlashTimer { get; set; }
        public float PulsePhase { get; set; }
    }

    private sealed class NoGoreParticle
    {
        public required MeshInstance3D Mesh { get; init; }
        public StandardMaterial3D? Material { get; init; }
        public ShaderMaterial? ShaderMat { get; init; }
        public Vector3 Velocity { get; set; }
        public Vector3 AngularVelocity { get; init; }
        public float Gravity { get; init; }
        public float Drag { get; init; }
        public float FloorBounce { get; init; }
        public bool AlignToVelocity { get; init; }
        public Color BaseColor { get; init; }
        public float Elapsed { get; set; }
        public float Duration { get; init; }
        public float StartScale { get; init; }
        public float EndScale { get; init; }
    }

    private sealed class BombBlastDome
    {
        public required MeshInstance3D DomeMesh { get; init; }
        public ShaderMaterial? DomeShaderMat { get; init; }
        public StandardMaterial3D? DomeFallbackMat { get; init; }
        public required MeshInstance3D FlashMesh { get; init; }
        public required StandardMaterial3D FlashMat { get; init; }
        public OmniLight3D? Light { get; init; }
        public float BaseLightEnergy { get; init; }
        public float Elapsed { get; set; }
        public float Duration { get; init; }
        public float FlashDuration { get; init; }
        public float StartScale { get; init; }
        public float EndScale { get; init; }
    }

    private sealed class GroundScorchMark
    {
        public required MeshInstance3D Mesh { get; init; }
        public ShaderMaterial? ShaderMat { get; init; }
        public StandardMaterial3D? FallbackMat { get; init; }
        public float Elapsed { get; set; }
        public float Duration { get; init; }
    }

    private sealed class NoGoreShockRing
    {
        public required MeshInstance3D Mesh { get; init; }
        public StandardMaterial3D? Material { get; init; }
        public ShaderMaterial? ShaderMat { get; init; }
        public Color BaseColor { get; init; }
        public float Elapsed { get; set; }
        public float Duration { get; init; }
        public float StartScale { get; init; }
        public float EndScale { get; init; }
    }

    public override void _Ready()
    {
        _enemyContainer = new Node3D { Name = "Enemies" };
        AddChild(_enemyContainer);

        _generatorContainer = new Node3D { Name = "Generators" };
        AddChild(_generatorContainer);

        _vfxContainer = new Node3D { Name = "EnemyAndGeneratorVfx" };
        AddChild(_vfxContainer);

        _fireballShader = ResourceLoader.Load<Shader>(FireballShaderPath);
        _scorchShader = ResourceLoader.Load<Shader>(ScorchShaderPath);
        _shockwaveShader = ResourceLoader.Load<Shader>(ShockwaveShaderPath);
        _impactSpriteShader = ResourceLoader.Load<Shader>(ImpactSpriteShaderPath);
        _smokePuffShader = ResourceLoader.Load<Shader>(SmokePuffShaderPath);

        PreloadAssets();
    }

    private void PreloadAssets()
    {
        IReadOnlyList<EnemyProfile> enemyProfiles = EnemyData.Profiles;
        for (int i = 0; i < enemyProfiles.Count; i++)
        {
            EnemyProfile profile = enemyProfiles[i];
            _enemySprites[profile.Kind] = new EnemySpriteSet
            {
                Idle = LoadOptionalTextureIfExists(profile.SpritePath),
                IdleBack = LoadOptionalTextureIfExists(profile.IdleBackSpritePath),
                IdleSide = LoadOptionalTextureIfExists(profile.IdleSideSpritePath),
                Walk1 = LoadOptionalTextureIfExists(profile.Walk1SpritePath),
                Walk2 = LoadOptionalTextureIfExists(profile.Walk2SpritePath),
                WalkBack1 = LoadOptionalTextureIfExists(profile.WalkBack1SpritePath),
                WalkBack2 = LoadOptionalTextureIfExists(profile.WalkBack2SpritePath),
                WalkSide1 = LoadOptionalTextureIfExists(profile.WalkSide1SpritePath),
                WalkSide2 = LoadOptionalTextureIfExists(profile.WalkSide2SpritePath),
                Attack = LoadOptionalTextureIfExists(profile.AttackSpritePath),
            };
        }

        IReadOnlyList<GeneratorProfile> genProfiles = GeneratorData.Profiles;
        for (int i = 0; i < genProfiles.Count; i++)
        {
            GeneratorProfile profile = genProfiles[i];
            _generatorScenes[profile.Kind] = ResourceLoader.Load<PackedScene>(profile.ModelPath);
        }
    }

    /// <summary>
    /// Clears all pooled/active enemy, generator, and VFX nodes (e.g. when starting a new match).
    /// </summary>
    public void ClearAllVisuals()
    {
        foreach (EnemyVisualEntry entry in _enemyVisuals.Values)
        {
            entry.Actor.QueueFree();
        }
        _enemyVisuals.Clear();
        _activeEnemyIds.Clear();
        _staleEnemyIds.Clear();

        while (_enemyActorPool.Count > 0)
        {
            BillboardActor pooled = _enemyActorPool.Pop();
            if (GodotObject.IsInstanceValid(pooled))
            {
                pooled.QueueFree();
            }
        }

        foreach (GeneratorVisualEntry entry in _generatorVisuals.Values)
        {
            entry.Root.QueueFree();
        }
        _generatorVisuals.Clear();
        _activeGeneratorIds.Clear();
        _staleGeneratorIds.Clear();

        for (int i = 0; i < _dyingEnemies.Count; i++)
        {
            if (GodotObject.IsInstanceValid(_dyingEnemies[i].Actor))
            {
                _dyingEnemies[i].Actor.QueueFree();
            }
        }
        _dyingEnemies.Clear();

        for (int i = 0; i < _deathLights.Count; i++)
        {
            if (GodotObject.IsInstanceValid(_deathLights[i].Light))
            {
                _deathLights[i].Light.QueueFree();
            }
        }
        _deathLights.Clear();

        for (int i = 0; i < _particles.Count; i++)
        {
            _particles[i].Mesh.QueueFree();
        }
        _particles.Clear();

        for (int i = 0; i < _shockRings.Count; i++)
        {
            _shockRings[i].Mesh.QueueFree();
        }
        _shockRings.Clear();

        for (int i = 0; i < _bombBlasts.Count; i++)
        {
            BombBlastDome blast = _bombBlasts[i];
            if (GodotObject.IsInstanceValid(blast.DomeMesh))
            {
                blast.DomeMesh.QueueFree();
            }

            if (GodotObject.IsInstanceValid(blast.FlashMesh))
            {
                blast.FlashMesh.QueueFree();
            }

            if (blast.Light != null && GodotObject.IsInstanceValid(blast.Light))
            {
                blast.Light.QueueFree();
            }
        }
        _bombBlasts.Clear();
        _activeExplosionLights = 0;

        for (int i = 0; i < _scorchMarks.Count; i++)
        {
            if (GodotObject.IsInstanceValid(_scorchMarks[i].Mesh))
            {
                _scorchMarks[i].Mesh.QueueFree();
            }
        }
        _scorchMarks.Clear();
    }

    /// <summary>
    /// Synchronizes all enemy billboards, 3-tier generator models, and active no-gore VFX from simulation state.
    /// </summary>
    public void SyncFromSimulation(GameSimulation simulation, float alpha, float delta)
    {
        float safeDelta = MathF.Max(0.0f, delta);
        SyncEnemies(simulation.Enemies.Enemies, alpha, safeDelta);
        SyncGenerators(simulation.Generators.Generators, safeDelta);
        UpdateDyingEnemies(safeDelta);
        UpdateParticles(safeDelta);
        UpdateShockRings(safeDelta);
        UpdateBombBlasts(safeDelta);
        UpdateScorchMarks(safeDelta);
        UpdateDeathLights(safeDelta);
    }

    /// <summary>
    /// Handles discrete enemy, generator, and bomb simulation events with strictly no-gore feedback.
    /// </summary>
    public void HandleSimulationEvent(in SimEvent ev)
    {
        switch (ev.Kind)
        {
            case SimEventKind.EnemyDamaged:
            {
                uint enemyId = (uint)Math.Max(0, ev.TargetSlot);
                bool isPetrified = false;
                if (_enemyVisuals.TryGetValue(enemyId, out EnemyVisualEntry? entry))
                {
                    entry.Actor.TriggerHitFlash(EnemySystem.EnemyHitFlashDuration);
                    entry.HitRecoilTimer = 0.11f;
                    entry.HitRecoilStrength = ev.Value >= 28 ? 1.35f : (ev.Value <= 12 ? 0.55f : 1.0f);
                    isPetrified = entry.IsPetrified;
                }

                SpawnEnemyHitVfx(ev, isPetrified);
                break;
            }

            case SimEventKind.EnemyKilled:
            {
                BeginEnemyDeath(ev, isVanish: false);
                break;
            }

            case SimEventKind.EnemyVanished:
            {
                BeginEnemyDeath(ev, isVanish: true);
                break;
            }

            case SimEventKind.BombExploded:
            {
                SpawnBombExplosion(ev.Position, EnemyData.GoblinBomber.BombSplashRadius);
                break;
            }

            case SimEventKind.GeneratorDamaged:
            {
                uint genId = (uint)Math.Max(0, ev.TargetSlot);
                if (_generatorVisuals.TryGetValue(genId, out GeneratorVisualEntry? entry))
                {
                    entry.FlashTimer = GeneratorSystem.GeneratorHitFlashDuration;
                }

                Color accent = GeneratorData.GetProfile(ev.GeneratorKind).AccentColor;
                SpawnNoGoreBurst(ev.Position, 1.00f, accent, count: 5, speed: 2.6f, startScale: 0.18f, endScale: 0.48f, duration: 0.26f);
                break;
            }

            case SimEventKind.GeneratorTierDown:
            {
                uint genId = (uint)Math.Max(0, ev.TargetSlot);
                if (_generatorVisuals.TryGetValue(genId, out GeneratorVisualEntry? entry))
                {
                    entry.FlashTimer = GeneratorSystem.GeneratorHitFlashDuration * 1.6f;
                }

                Color tierColor = GeneratorData.GetTierGlowColor(ev.Value);
                Color stoneDust = new(0.76f, 0.74f, 0.70f, 0.88f);
                SpawnNoGoreBurst(ev.Position, 1.15f, stoneDust, count: 9, speed: 3.4f, startScale: 0.24f, endScale: 0.68f, duration: 0.38f);
                SpawnNoGoreBurst(ev.Position, 1.10f, tierColor, count: 7, speed: 3.8f, startScale: 0.20f, endScale: 0.56f, duration: 0.32f);
                SpawnShockRing(ev.Position, tierColor, 0.65f, 2.8f, 0.30f);
                break;
            }

            case SimEventKind.GeneratorDestroyed:
            {
                Color accent = GeneratorData.GetProfile(ev.GeneratorKind).AccentColor;
                Color rubbleDust = new(0.68f, 0.66f, 0.62f, 0.88f);
                SpawnNoGoreBurst(ev.Position, 1.10f, rubbleDust, count: 14, speed: 4.2f, startScale: 0.28f, endScale: 0.88f, duration: 0.48f);
                SpawnNoGoreBurst(ev.Position, 1.00f, accent, count: 10, speed: 4.8f, startScale: 0.22f, endScale: 0.68f, duration: 0.40f);
                SpawnShockRing(ev.Position, accent, 0.75f, 3.8f, 0.38f);
                break;
            }
        }
    }

    private void SyncEnemies(IReadOnlyList<SimEnemyState> enemies, float alpha, float delta)
    {
        if (_enemyContainer == null)
        {
            return;
        }

        _activeEnemyIds.Clear();

        for (int i = 0; i < enemies.Count; i++)
        {
            SimEnemyState enemy = enemies[i];
            if (!enemy.IsAlive)
            {
                continue;
            }

            _activeEnemyIds.Add(enemy.Id);

            if (!_enemyVisuals.TryGetValue(enemy.Id, out EnemyVisualEntry? entry))
            {
                entry = CreateEnemyVisual(enemy);
                _enemyVisuals[enemy.Id] = entry;
            }

            EnemyProfile profile = EnemyData.GetProfile(enemy.Kind);
            Vector2 interpPos = enemy.PrevPosition.Lerp(enemy.Position, alpha);
            float posY = 0.0f;
            if (enemy.Kind == EnemyKind.CursedHex)
            {
                // Float visibly above/orbiting the marked hero (or hover while free-floating).
                posY = enemy.AttachedHeroSlot >= 0
                    ? 0.95f + 0.14f * MathF.Sin(enemy.OrbitAngle * 1.5f)
                    : 0.52f + 0.12f * MathF.Sin(enemy.WalkTime);
            }

            entry.Actor.Position = new Vector3(interpPos.X, posY, interpPos.Y);

            if (enemy.Kind == EnemyKind.CursedHex)
            {
                // Distinct pulsing violet arcane rim glow for the Cursed Hex rune.
                float pulse = 0.68f + 0.30f * MathF.Sin(enemy.OrbitAngle * 2.6f);
                entry.Actor.SetTierVisuals(
                    tintColor: new Color(1.06f, 0.92f, 1.12f, 1.0f),
                    scaleMultiplier: enemy.AttachedHeroSlot >= 0 ? 0.92f : 1.0f,
                    rimColor: new Color(0.78f, 0.36f, 1.00f, 1.0f),
                    rimAmount: pulse);
                entry.LastTier = enemy.Tier;
            }
            else if (entry.LastTier != enemy.Tier)
            {
                ApplyEnemyTierVisuals(entry.Actor, enemy.Tier);
                entry.LastTier = enemy.Tier;
            }

            bool isFrozenByPetrify = enemy.IsPetrified && !profile.IsSlowedByPetrify;

            // Dedicated attack/breath pose swap (Goblin Bomber throw & Bone Dragon breath).
            bool wantsAttackPose = !string.IsNullOrEmpty(profile.AttackSpritePath)
                && enemy.AttackPoseTimer > 0.0f
                && !isFrozenByPetrify;

            _enemySprites.TryGetValue(enemy.Kind, out EnemySpriteSet? spriteSet);
            bool hasWalkFrames = false;

            if (spriteSet != null && spriteSet.HasDirectionalOrWalkSprites)
            {
                if (!isFrozenByPetrify)
                {
                    Vector2 faceDir = enemy.FacingDirection;
                    if (!wantsAttackPose && enemy.IsMoving)
                    {
                        Vector2 moveDelta = enemy.Position - enemy.PrevPosition;
                        if (moveDelta.LengthSquared() > 0.000001f)
                        {
                            faceDir = moveDelta;
                        }
                    }

                    entry.Facing = BillboardActor.ResolveCardinalDirection(faceDir, entry.Facing);
                }

                Texture2D? desiredTexture;
                bool effectiveFlip;

                if (wantsAttackPose && spriteSet.Attack != null)
                {
                    desiredTexture = spriteSet.Attack;
                    float attackFacingX = profile.SpriteFacesLeft ? -enemy.FacingDirection.X : enemy.FacingDirection.X;
                    effectiveFlip = MathF.Abs(attackFacingX) > 0.01f
                        ? attackFacingX < 0.0f
                        : entry.Facing == CardinalDirection.West;
                    entry.ShowingAttackPose = true;
                }
                else if (enemy.IsMoving && !isFrozenByPetrify)
                {
                    desiredTexture = ResolveEnemyWalkPose(spriteSet, entry.Facing, enemy.WalkTime, out effectiveFlip);
                    hasWalkFrames = spriteSet.HasWalkFramesForFacing(entry.Facing);
                    entry.ShowingAttackPose = false;
                }
                else
                {
                    desiredTexture = ResolveEnemyIdlePose(spriteSet, entry.Facing, out effectiveFlip);
                    entry.ShowingAttackPose = false;
                }

                if (!ReferenceEquals(desiredTexture, entry.ActiveTexture))
                {
                    entry.ActiveTexture = desiredTexture;
                    entry.Actor.SetTexture(desiredTexture);
                }

                entry.Actor.SetFlipH(effectiveFlip);
            }
            else
            {
                float facingX = profile.SpriteFacesLeft ? -enemy.FacingDirection.X : enemy.FacingDirection.X;
                entry.Actor.SetFacingFromX(facingX);

                if (wantsAttackPose != entry.ShowingAttackPose)
                {
                    entry.ShowingAttackPose = wantsAttackPose;
                    Texture2D? tex = wantsAttackPose && spriteSet?.Attack != null
                        ? spriteSet.Attack
                        : GetBaseEnemyTexture(enemy.Kind);
                    entry.ActiveTexture = tex;
                    entry.Actor.SetTexture(tex);
                }
            }

            // Status shaders: full Petrify (1.0) for frozen enemies, partial (0.55) for slowed Slime/Bone Dragon.
            entry.IsPetrified = enemy.IsPetrified;
            float petrifyAmount = enemy.IsPetrified
                ? (profile.IsSlowedByPetrify ? 0.55f : 1.0f)
                : 0.0f;
            entry.Actor.SetPetrify(petrifyAmount);
            entry.Actor.SetVenom(enemy.Venom.IsActive ? 1.0f : 0.0f);
            entry.Actor.SetInvisShimmer(enemy.IsInvisible ? 1.0f : 0.0f);

            if (entry.HitRecoilTimer > 0.0f)
            {
                entry.HitRecoilTimer = MathF.Max(0.0f, entry.HitRecoilTimer - delta);
            }

            // Attack squash-and-stretch lunge + crisp hit-recoil flinch.
            Vector3 targetSquash = Vector3.One;
            if (enemy.AttackPoseTimer > 0.0f && !isFrozenByPetrify)
            {
                targetSquash = enemy.Kind == EnemyKind.BoneDragon
                    ? new Vector3(1.06f, 0.97f, 1.0f)
                    : new Vector3(1.12f, 0.92f, 1.0f);
            }

            if (entry.HitRecoilTimer > 0.0f)
            {
                float recoil = (entry.HitRecoilTimer / 0.11f) * entry.HitRecoilStrength;
                if (isFrozenByPetrify)
                {
                    // Crisp stone-chisel micro-vibration while frozen
                    float chiselJitter = MathF.Sin(entry.HitRecoilTimer * 180.0f) * 0.055f * recoil;
                    entry.Actor.Position += new Vector3(chiselJitter, 0.0f, 0.0f);
                }
                else
                {
                    targetSquash = new Vector3(
                        targetSquash.X * (1.0f + 0.16f * recoil),
                        targetSquash.Y * MathF.Max(0.76f, 1.0f - 0.12f * recoil),
                        1.0f);
                }
            }

            entry.Actor.SetSquashStretch(targetSquash);

            if (!isFrozenByPetrify)
            {
                entry.Actor.UpdateWalkAnimation(enemy.WalkTime, enemy.IsMoving, delta, hasWalkFrames);
            }
        }

        _staleEnemyIds.Clear();
        foreach (uint id in _enemyVisuals.Keys)
        {
            if (!_activeEnemyIds.Contains(id))
            {
                _staleEnemyIds.Add(id);
            }
        }

        for (int i = 0; i < _staleEnemyIds.Count; i++)
        {
            uint staleId = _staleEnemyIds[i];
            if (_enemyVisuals.TryGetValue(staleId, out EnemyVisualEntry? entry))
            {
                ReleaseEnemyActor(entry.Actor);
                _enemyVisuals.Remove(staleId);
            }
        }
    }

    private void ReleaseEnemyActor(BillboardActor actor)
    {
        if (!GodotObject.IsInstanceValid(actor))
        {
            return;
        }

        actor.Visible = false;
        if (_enemyActorPool.Count < 64)
        {
            _enemyActorPool.Push(actor);
        }
        else
        {
            actor.QueueFree();
        }
    }

    private EnemyVisualEntry CreateEnemyVisual(SimEnemyState enemy)
    {
        EnemyProfile profile = EnemyData.GetProfile(enemy.Kind);
        BillboardActor? actor = null;
        while (_enemyActorPool.Count > 0)
        {
            BillboardActor candidate = _enemyActorPool.Pop();
            if (GodotObject.IsInstanceValid(candidate))
            {
                actor = candidate;
                break;
            }
        }

        if (actor != null)
        {
            actor.Position = new Vector3(enemy.Position.X, 0.0f, enemy.Position.Y);
            actor.Visible = true;
            actor.ResetForPool(
                texture: GetBaseEnemyTexture(enemy.Kind),
                heightUnits: profile.VisualHeightUnits,
                shadowRadius: profile.ShadowRadius,
                playerRingColor: null);
        }
        else
        {
            actor = new BillboardActor
            {
                Name = $"Enemy_{enemy.Kind}_{enemy.Id}",
                Position = new Vector3(enemy.Position.X, 0.0f, enemy.Position.Y),
            };

            actor.Initialize(
                texture: GetBaseEnemyTexture(enemy.Kind),
                heightUnits: profile.VisualHeightUnits,
                shadowRadius: profile.ShadowRadius,
                playerRingColor: null);
            _enemyContainer?.AddChild(actor);
        }

        ApplyEnemyTierVisuals(actor, enemy.Tier);

        Texture2D? baseTex = GetBaseEnemyTexture(enemy.Kind);
        CardinalDirection initialFacing = BillboardActor.ResolveCardinalDirection(
            enemy.FacingDirection,
            CardinalDirection.South);

        return new EnemyVisualEntry
        {
            Actor = actor,
            Kind = enemy.Kind,
            LastTier = enemy.Tier,
            Facing = initialFacing,
            ActiveTexture = baseTex,
            ShowingAttackPose = false,
        };
    }

    private static Texture2D? ResolveEnemyWalkPose(
        EnemySpriteSet sprites,
        CardinalDirection facing,
        float walkTime,
        out bool flipH)
    {
        Texture2D? idleTex;
        Texture2D? walk1Tex;
        Texture2D? walk2Tex;

        switch (facing)
        {
            case CardinalDirection.North:
                flipH = false;
                idleTex = sprites.IdleBack ?? sprites.Idle;
                walk1Tex = sprites.WalkBack1;
                walk2Tex = sprites.WalkBack2;
                break;

            case CardinalDirection.East:
                flipH = false;
                idleTex = sprites.IdleSide ?? sprites.Idle;
                walk1Tex = sprites.WalkSide1;
                walk2Tex = sprites.WalkSide2;
                break;

            case CardinalDirection.West:
                flipH = true;
                idleTex = sprites.IdleSide ?? sprites.Idle;
                walk1Tex = sprites.WalkSide1;
                walk2Tex = sprites.WalkSide2;
                break;

            case CardinalDirection.South:
            default:
                flipH = false;
                idleTex = sprites.Idle;
                walk1Tex = sprites.Walk1;
                walk2Tex = sprites.Walk2;
                break;
        }

        if (walk1Tex == null && walk2Tex == null)
        {
            return idleTex;
        }

        // 4-phase stride cycle matching HeroController.ResolveWalkPose.
        float phase = ((walkTime % Mathf.Tau) + Mathf.Tau) % Mathf.Tau;
        if (phase >= Mathf.Pi * 0.15f && phase < Mathf.Pi * 0.85f)
        {
            return walk1Tex ?? walk2Tex ?? idleTex;
        }

        if (phase >= Mathf.Pi * 1.15f && phase < Mathf.Pi * 1.85f)
        {
            return walk2Tex ?? walk1Tex ?? idleTex;
        }

        return idleTex;
    }

    private static Texture2D? ResolveEnemyIdlePose(
        EnemySpriteSet sprites,
        CardinalDirection facing,
        out bool flipH)
    {
        switch (facing)
        {
            case CardinalDirection.North:
                flipH = false;
                return sprites.IdleBack ?? sprites.Idle;

            case CardinalDirection.East:
                flipH = false;
                return sprites.IdleSide ?? sprites.Idle;

            case CardinalDirection.West:
                flipH = true;
                return sprites.IdleSide ?? sprites.Idle;

            case CardinalDirection.South:
            default:
                flipH = false;
                return sprites.Idle;
        }
    }

    private static Texture2D? LoadOptionalTextureIfExists(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        if (ResourceLoader.Exists(path))
        {
            Texture2D? loaded = ResourceLoader.Load<Texture2D>(path);
            if (loaded != null)
            {
                return loaded;
            }
        }

        // Fallback for newly added PNGs that have not yet been imported by the Godot editor.
        string globalPath = ProjectSettings.GlobalizePath(path);
        if (System.IO.File.Exists(globalPath))
        {
            var image = new Image();
            if (image.Load(globalPath) == Error.Ok)
            {
                image.GenerateMipmaps();
                return ImageTexture.CreateFromImage(image);
            }
        }

        return null;
    }

    private static void ApplyEnemyTierVisuals(BillboardActor actor, int tier)
    {
        EnemyTierProfile tierProfile = EnemyData.GetTierProfile(tier);
        actor.SetTierVisuals(
            tintColor: tierProfile.TintColor,
            scaleMultiplier: tierProfile.ScaleMultiplier,
            rimColor: tierProfile.RimColor,
            rimAmount: tierProfile.RimAmount);
    }

    private Texture2D? GetBaseEnemyTexture(EnemyKind kind)
    {
        return _enemySprites.TryGetValue(kind, out EnemySpriteSet? set) ? set.Idle : null;
    }

    private void SyncGenerators(IReadOnlyList<SimGeneratorState> generators, float delta)
    {
        if (_generatorContainer == null)
        {
            return;
        }

        _activeGeneratorIds.Clear();

        for (int i = 0; i < generators.Count; i++)
        {
            SimGeneratorState gen = generators[i];
            if (!gen.IsAlive)
            {
                continue;
            }

            _activeGeneratorIds.Add(gen.Id);

            if (!_generatorVisuals.TryGetValue(gen.Id, out GeneratorVisualEntry? entry))
            {
                entry = CreateGeneratorVisual(gen);
                _generatorContainer.AddChild(entry.Root);
                _generatorVisuals[gen.Id] = entry;
            }

            entry.Root.Position = new Vector3(gen.Position.X, 0.0f, gen.Position.Y);
            entry.PulsePhase = (entry.PulsePhase + delta * (2.2f + gen.Tier * 0.9f)) % Mathf.Tau;

            if (entry.FlashTimer > 0.0f)
            {
                entry.FlashTimer = MathF.Max(0.0f, entry.FlashTimer - delta);
            }

            float flashNorm = entry.FlashTimer > 0.0f
                ? Mathf.Clamp(entry.FlashTimer / GeneratorSystem.GeneratorHitFlashDuration, 0.0f, 1.0f)
                : 0.0f;

            float tierScale = GeneratorData.GetTierScale(gen.Tier);
            float punchScale = 1.0f + flashNorm * 0.12f;
            entry.ModelRoot.Scale = Vector3.One * (tierScale * punchScale);

            Color baseGlow = GeneratorData.GetTierGlowColor(gen.Tier);
            float pulse = 0.85f + 0.25f * MathF.Sin(entry.PulsePhase);
            Color ringColor = baseGlow.Lerp(Colors.White, flashNorm * 0.85f);
            entry.TierRingMaterial.AlbedoColor = ringColor;
            entry.TierRingMaterial.Emission = new Color(ringColor.R, ringColor.G, ringColor.B);
            entry.TierRingMaterial.EmissionEnergyMultiplier = (0.9f + gen.Tier * 0.45f) * pulse + flashNorm * 2.4f;
            entry.TierRing.Scale = new Vector3(tierScale, 0.18f, tierScale);
        }

        _staleGeneratorIds.Clear();
        foreach (uint id in _generatorVisuals.Keys)
        {
            if (!_activeGeneratorIds.Contains(id))
            {
                _staleGeneratorIds.Add(id);
            }
        }

        for (int i = 0; i < _staleGeneratorIds.Count; i++)
        {
            uint staleId = _staleGeneratorIds[i];
            if (_generatorVisuals.TryGetValue(staleId, out GeneratorVisualEntry? entry))
            {
                entry.Root.QueueFree();
                _generatorVisuals.Remove(staleId);
            }
        }
    }

    private GeneratorVisualEntry CreateGeneratorVisual(SimGeneratorState gen)
    {
        var root = new Node3D
        {
            Name = $"Generator_{gen.Kind}_{gen.Id}",
            Position = new Vector3(gen.Position.X, 0.0f, gen.Position.Y),
        };

        var modelRoot = new Node3D { Name = "ModelRoot" };
        root.AddChild(modelRoot);

        if (_generatorScenes.TryGetValue(gen.Kind, out PackedScene? scene) && scene != null)
        {
            Node instance = scene.Instantiate();
            modelRoot.AddChild(instance);
        }
        else
        {
            _fallbackGenMesh ??= new CylinderMesh
            {
                TopRadius = 0.75f,
                BottomRadius = 0.90f,
                Height = 1.80f,
                RadialSegments = 8,
            };

            modelRoot.AddChild(new MeshInstance3D
            {
                Name = "FallbackGeneratorMesh",
                Mesh = _fallbackGenMesh,
                Position = new Vector3(0.0f, 0.90f, 0.0f),
            });
        }

        _tierRingMesh ??= new TorusMesh
        {
            InnerRadius = 0.92f,
            OuterRadius = 1.08f,
            Rings = 24,
            RingSegments = 8,
        };

        Color glow = GeneratorData.GetTierGlowColor(gen.Tier);
        var ringMat = new StandardMaterial3D
        {
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = glow,
            EmissionEnabled = true,
            Emission = new Color(glow.R, glow.G, glow.B),
            EmissionEnergyMultiplier = 1.4f,
            RenderPriority = 1,
        };

        var tierRing = new MeshInstance3D
        {
            Name = "TierGlowRing",
            Mesh = _tierRingMesh,
            MaterialOverride = ringMat,
            Position = new Vector3(0.0f, 0.04f, 0.0f),
            Scale = new Vector3(1.0f, 0.18f, 1.0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        root.AddChild(tierRing);

        float initialScale = GeneratorData.GetTierScale(gen.Tier);
        modelRoot.Scale = Vector3.One * initialScale;
        tierRing.Scale = new Vector3(initialScale, 0.18f, initialScale);

        return new GeneratorVisualEntry
        {
            Root = root,
            ModelRoot = modelRoot,
            TierRing = tierRing,
            TierRingMaterial = ringMat,
            Kind = gen.Kind,
            FlashTimer = 0.0f,
            PulsePhase = (gen.Id * 0.9f) % Mathf.Tau,
        };
    }

    private void SpawnNoGoreBurst(
        Vector2 position,
        float heightY,
        Color color,
        int count,
        float speed,
        float startScale,
        float endScale,
        float duration)
    {
        if (_vfxContainer == null || count <= 0)
        {
            return;
        }

        _puffMesh ??= new SphereMesh
        {
            Radius = 0.36f,
            Height = 0.72f,
            RadialSegments = 8,
            Rings = 5,
        };

        int availableSlots = MaxActiveParticles - _particles.Count;
        int spawnCount = Math.Min(count, availableSlots);
        if (spawnCount <= 0)
        {
            return;
        }

        uint seedBase = ++_vfxCounter * 2654435761U;
        for (int i = 0; i < spawnCount; i++)
        {
            float frac = (float)i / spawnCount;
            float angle = frac * Mathf.Tau + ((seedBase + (uint)i * 7919U) % 100U) * 0.01f;
            float radialSpeed = speed * (0.65f + ((seedBase + (uint)i * 3571U) % 50U) * 0.014f);
            float vy = 1.4f + ((seedBase + (uint)i * 1993U) % 40U) * 0.06f;

            Mesh mesh;
            StandardMaterial3D? stdMat = null;
            ShaderMaterial? shaderMat = null;
            Material overrideMat;
            float sStart = startScale;
            float sEnd = endScale;

            if (_impactSpriteShader != null)
            {
                _billboardQuadMesh ??= new QuadMesh { Size = new Vector2(1.0f, 1.0f) };
                mesh = _billboardQuadMesh;
                shaderMat = new ShaderMaterial { Shader = _impactSpriteShader };
                shaderMat.SetShaderParameter("mode", 1.0f); // Painterly glowing FBM puff
                shaderMat.SetShaderParameter("tint_color", color);
                shaderMat.SetShaderParameter("core_color", Colors.White.Lerp(color, 0.35f));
                shaderMat.SetShaderParameter("progress", 0.0f);
                shaderMat.SetShaderParameter("seed", ((seedBase + (uint)i * 137U) % 1000U) * 0.017f);
                shaderMat.SetShaderParameter("spin", angle);
                overrideMat = shaderMat;
                sStart = startScale * 1.35f;
                sEnd = endScale * 1.45f;
            }
            else
            {
                _puffMesh ??= new SphereMesh
                {
                    Radius = 0.36f,
                    Height = 0.72f,
                    RadialSegments = 8,
                    Rings = 5,
                };
                mesh = _puffMesh;
                stdMat = new StandardMaterial3D
                {
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    AlbedoColor = color,
                    RenderPriority = 4,
                };
                overrideMat = stdMat;
            }

            var meshInstance = new MeshInstance3D
            {
                Name = "NoGorePuff",
                Mesh = mesh,
                MaterialOverride = overrideMat,
                Position = new Vector3(position.X, heightY, position.Y),
                Scale = Vector3.One * sStart,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            _vfxContainer.AddChild(meshInstance);

            _particles.Add(new NoGoreParticle
            {
                Mesh = meshInstance,
                Material = stdMat,
                ShaderMat = shaderMat,
                Velocity = new Vector3(MathF.Cos(angle) * radialSpeed, vy, MathF.Sin(angle) * radialSpeed),
                Gravity = 3.8f,
                Drag = 3.5f,
                BaseColor = color,
                Elapsed = 0.0f,
                Duration = duration * (0.85f + (i % 3) * 0.12f),
                StartScale = sStart,
                EndScale = sEnd,
            });
        }
    }

    private void SpawnShockRing(
        Vector2 position,
        Color color,
        float startScale,
        float endScale,
        float duration,
        float ringThickness = 0.13f,
        float noiseStrength = 0.52f)
    {
        if (_vfxContainer == null)
        {
            return;
        }

        Mesh mesh;
        StandardMaterial3D? stdMat = null;
        ShaderMaterial? shaderMat = null;
        Material overrideMat;

        if (_shockwaveShader != null)
        {
            _ringPlaneMesh ??= new PlaneMesh { Size = new Vector2(2.0f, 2.0f) };
            mesh = _ringPlaneMesh;
            shaderMat = new ShaderMaterial { Shader = _shockwaveShader };
            shaderMat.SetShaderParameter("ring_color", color);
            shaderMat.SetShaderParameter("core_color", new Color(1.0f, 0.98f, 0.90f, 1.0f));
            shaderMat.SetShaderParameter("progress", 0.0f);
            shaderMat.SetShaderParameter("ring_thickness", ringThickness);
            shaderMat.SetShaderParameter("noise_strength", noiseStrength);
            shaderMat.SetShaderParameter("seed", (++_vfxCounter % 1000U) * 0.029f);
            overrideMat = shaderMat;
        }
        else
        {
            _shockRingMesh ??= new TorusMesh
            {
                InnerRadius = 0.80f,
                OuterRadius = 1.00f,
                Rings = 24,
                RingSegments = 8,
            };
            mesh = _shockRingMesh;
            stdMat = new StandardMaterial3D
            {
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = color,
                EmissionEnabled = true,
                Emission = new Color(color.R, color.G, color.B),
                EmissionEnergyMultiplier = 1.9f,
                RenderPriority = 5,
            };
            overrideMat = stdMat;
        }

        var meshInstance = new MeshInstance3D
        {
            Name = "NoGoreShockRing",
            Mesh = mesh,
            MaterialOverride = overrideMat,
            Position = new Vector3(position.X, 0.09f, position.Y),
            Scale = shaderMat != null ? new Vector3(startScale, 1.0f, startScale) : new Vector3(startScale, 0.16f, startScale),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _vfxContainer.AddChild(meshInstance);

        _shockRings.Add(new NoGoreShockRing
        {
            Mesh = meshInstance,
            Material = stdMat,
            ShaderMat = shaderMat,
            BaseColor = color,
            Elapsed = 0.0f,
            Duration = duration,
            StartScale = startScale,
            EndScale = endScale,
        });
    }

    private void SpawnEnemyHitVfx(in SimEvent ev, bool isPetrified)
    {
        EnemyProfile profile = EnemyData.GetProfile(ev.EnemyKind);
        bool isBoneDragon = ev.EnemyKind == EnemyKind.BoneDragon;
        bool isHeavyHit = ev.Value >= 28;
        bool isLightTick = ev.Value <= 12;

        float hitY = MathF.Max(0.65f, profile.VisualHeightUnits * 0.48f);
        float sizeScale = isBoneDragon ? 1.45f : 1.0f;
        Vector2 recoilDir = ev.Direction.LengthSquared() > 0.001f
            ? -ev.Direction.Normalized()
            : Vector2.Right;

        Color accentColor = isPetrified
            ? new Color(0.84f, 0.86f, 0.90f, 0.95f)
            : ResolveDeathDissolveColor(ev.EnemyKind, profile, isVanish: false);

        // 1. Crisp white-hot impact flash core for instant hit-confirm readability
        float flashScale = (isLightTick ? 0.65f : (isHeavyHit ? 1.25f : 0.95f)) * sizeScale;
        Color flashTint = Colors.White.Lerp(accentColor, 0.35f);
        SpawnHitFlashCore(ev.Position, hitY, flashTint, flashScale, duration: isHeavyHit ? 0.11f : 0.085f);

        // 2. Fast directional velocity-stretched spark streaks
        int sparkCount = isLightTick ? 3 : (isHeavyHit ? 8 : 5);
        if (isBoneDragon)
        {
            sparkCount += 3;
        }

        SpawnHitSparkStreaks(
            ev.Position,
            hitY,
            recoilDir,
            primaryColor: isPetrified ? new Color(0.95f, 0.96f, 1.00f, 0.98f) : new Color(1.00f, 0.95f, 0.76f, 0.98f),
            secondaryColor: accentColor,
            count: sparkCount,
            speed: (isHeavyHit ? 7.4f : 5.6f) * (isBoneDragon ? 1.18f : 1.0f),
            scale: (isHeavyHit ? 1.15f : 0.92f) * (isBoneDragon ? 1.25f : 1.0f),
            duration: isHeavyHit ? 0.21f : 0.16f);

        // 3. Archetype-specific no-gore hit particles
        if (isPetrified)
        {
            // Stone pebbles + dusty puff when striking petrified monsters
            SpawnDeathDebrisChips(
                ev.Position,
                hitY,
                baseColor: new Color(0.64f, 0.66f, 0.70f, 1.0f),
                emissionColor: new Color(0.32f, 0.35f, 0.40f),
                count: isHeavyHit ? 5 : 3,
                speed: 3.6f,
                scale: 0.58f * sizeScale,
                duration: 0.34f);
            SpawnNoGoreBurst(ev.Position, hitY, new Color(0.76f, 0.78f, 0.82f, 0.82f), count: 2, speed: 1.8f, startScale: 0.14f, endScale: 0.38f, duration: 0.20f);
        }
        else
        {
            switch (ev.EnemyKind)
            {
                case EnemyKind.BoneDragon:
                    SpawnDeathDebrisChips(
                        ev.Position,
                        hitY,
                        baseColor: new Color(0.92f, 0.90f, 0.82f, 1.0f),
                        emissionColor: accentColor,
                        count: isHeavyHit ? 5 : 3,
                        speed: 4.5f,
                        scale: 0.82f,
                        duration: 0.42f);
                    SpawnRisingWisps(ev.Position, hitY, accentColor, count: isHeavyHit ? 4 : 2, riseSpeed: 2.8f, spread: 0.75f, duration: 0.34f);
                    break;

                case EnemyKind.Hellhound:
                    SpawnDeathDebrisChips(
                        ev.Position,
                        hitY,
                        baseColor: new Color(1.00f, 0.68f, 0.18f, 1.0f),
                        emissionColor: new Color(1.00f, 0.42f, 0.08f),
                        count: isHeavyHit ? 4 : 2,
                        speed: 3.9f,
                        scale: 0.48f,
                        duration: 0.32f);
                    if (!isLightTick)
                    {
                        SpawnDarkDeathSmoke(ev.Position, hitY, count: 2, tint: new Color(0.14f, 0.12f, 0.12f, 0.72f), emberGlow: new Color(0.45f, 0.16f, 0.04f), duration: 0.34f);
                    }

                    break;

                case EnemyKind.GoblinBomber:
                    SpawnDeathDebrisChips(
                        ev.Position,
                        hitY,
                        baseColor: new Color(1.00f, 0.80f, 0.28f, 1.0f),
                        emissionColor: new Color(1.00f, 0.52f, 0.10f),
                        count: isHeavyHit ? 4 : 2,
                        speed: 4.0f,
                        scale: 0.46f,
                        duration: 0.30f);
                    if (!isLightTick)
                    {
                        SpawnDarkDeathSmoke(ev.Position, hitY, count: 1, tint: new Color(0.18f, 0.17f, 0.18f, 0.66f), emberGlow: new Color(0.28f, 0.12f, 0.04f), duration: 0.30f);
                    }

                    break;

                case EnemyKind.KoboldPickpocket:
                    // Bouncing gold coin glints whenever you smack the pickpocket
                    SpawnDeathDebrisChips(
                        ev.Position,
                        hitY,
                        baseColor: new Color(1.00f, 0.86f, 0.22f, 1.0f),
                        emissionColor: new Color(1.00f, 0.76f, 0.14f),
                        count: isHeavyHit ? 5 : 3,
                        speed: 3.7f,
                        scale: 0.62f,
                        duration: 0.40f);
                    break;

                case EnemyKind.Wraith:
                case EnemyKind.CultistShade:
                case EnemyKind.CultArchmage:
                    SpawnRisingWisps(
                        ev.Position,
                        hitY,
                        accentColor,
                        count: isHeavyHit ? 5 : 3,
                        riseSpeed: 2.5f,
                        spread: 0.55f,
                        duration: 0.32f);
                    break;

                case EnemyKind.BloodLeech:
                    SpawnNoGoreBurst(ev.Position, hitY, accentColor, count: isHeavyHit ? 4 : 2, speed: 2.4f, startScale: 0.14f, endScale: 0.38f, duration: 0.22f);
                    break;

                default: // Ghoul & general undead
                    SpawnDeathDebrisChips(
                        ev.Position,
                        hitY,
                        baseColor: new Color(0.82f, 0.80f, 0.72f, 1.0f),
                        emissionColor: new Color(0.32f, 0.38f, 0.28f),
                        count: isHeavyHit ? 4 : 2,
                        speed: 3.3f,
                        scale: 0.52f,
                        duration: 0.32f);
                    SpawnNoGoreBurst(ev.Position, hitY, profile.DeathPuffColor, count: 2, speed: 1.9f, startScale: 0.14f, endScale: 0.36f, duration: 0.20f);
                    break;
            }
        }

        // 4. Only ultra-heavy hits (e.g. Bloodrage crits / boss slams) add a subtle thin impact ring
        if (ev.Value >= 40)
        {
            Color ringCol = new(accentColor.R, accentColor.G, accentColor.B, 0.62f);
            SpawnShockRing(ev.Position, ringCol, 0.18f * sizeScale, 1.05f * sizeScale, 0.16f, ringThickness: 0.09f, noiseStrength: 0.55f);
        }
    }

    private void SpawnHitFlashCore(Vector2 position, float heightY, Color color, float scale, float duration)
    {
        if (_vfxContainer == null || _particles.Count >= MaxActiveParticles)
        {
            return;
        }

        Color flashCol = new(color.R, color.G, color.B, 0.94f);
        Mesh mesh;
        StandardMaterial3D? stdMat = null;
        ShaderMaterial? shaderMat = null;
        Material overrideMat;
        float sStart;
        float sEnd;

        if (_impactSpriteShader != null)
        {
            _billboardQuadMesh ??= new QuadMesh { Size = new Vector2(1.0f, 1.0f) };
            mesh = _billboardQuadMesh;
            shaderMat = new ShaderMaterial { Shader = _impactSpriteShader };
            shaderMat.SetShaderParameter("mode", 0.0f); // Crisp starburst impact flare
            shaderMat.SetShaderParameter("tint_color", flashCol);
            shaderMat.SetShaderParameter("core_color", new Color(1.0f, 0.99f, 0.92f, 1.0f));
            shaderMat.SetShaderParameter("progress", 0.0f);
            shaderMat.SetShaderParameter("seed", (++_vfxCounter % 1000U) * 0.023f);
            shaderMat.SetShaderParameter("spin", (_vfxCounter % 360U) * Mathf.Pi / 180.0f);
            overrideMat = shaderMat;
            sStart = 0.34f * scale;
            sEnd = 0.96f * scale;
        }
        else
        {
            _puffMesh ??= new SphereMesh
            {
                Radius = 0.36f,
                Height = 0.72f,
                RadialSegments = 8,
                Rings = 5,
            };
            mesh = _puffMesh;
            stdMat = new StandardMaterial3D
            {
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = flashCol,
                RenderPriority = 6,
            };
            overrideMat = stdMat;
            sStart = 0.22f * scale;
            sEnd = 0.72f * scale;
        }

        var meshInst = new MeshInstance3D
        {
            Name = "HitFlashCore",
            Mesh = mesh,
            MaterialOverride = overrideMat,
            Position = new Vector3(position.X, heightY, position.Y),
            Scale = Vector3.One * sStart,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _vfxContainer.AddChild(meshInst);

        _particles.Add(new NoGoreParticle
        {
            Mesh = meshInst,
            Material = stdMat,
            ShaderMat = shaderMat,
            Velocity = Vector3.Zero,
            AngularVelocity = Vector3.Zero,
            Gravity = 0.0f,
            Drag = 0.0f,
            FloorBounce = 0.0f,
            AlignToVelocity = false,
            BaseColor = flashCol,
            Elapsed = 0.0f,
            Duration = duration,
            StartScale = sStart,
            EndScale = sEnd,
        });
    }

    private void SpawnHitSparkStreaks(
        Vector2 position,
        float heightY,
        Vector2 recoilDir,
        Color primaryColor,
        Color secondaryColor,
        int count,
        float speed,
        float scale,
        float duration)
    {
        if (_vfxContainer == null || count <= 0)
        {
            return;
        }

        _hitSparkMesh ??= new BoxMesh { Size = new Vector3(0.032f, 0.032f, 0.34f) };

        int spawnCount = Math.Min(count, MaxActiveParticles - _particles.Count);
        if (spawnCount <= 0)
        {
            return;
        }

        uint seedBase = ++_vfxCounter * 2654435761U;
        float baseAngle = MathF.Atan2(recoilDir.Y, recoilDir.X);

        for (int i = 0; i < spawnCount; i++)
        {
            // Bias most sparks into a crisp directional fan along recoilDir, with occasional rim scatter
            float angle;
            if (i < spawnCount - 1)
            {
                float frac = spawnCount > 2 ? ((float)i / (spawnCount - 2)) - 0.5f : 0.0f;
                float jitter = (((seedBase + (uint)i * 7919U) % 100U) * 0.01f - 0.5f) * 0.35f;
                angle = baseAngle + frac * 2.15f + jitter;
            }
            else
            {
                angle = baseAngle + Mathf.Pi + (((seedBase + (uint)i * 3571U) % 100U) * 0.01f - 0.5f) * 1.4f;
            }

            float radialSpeed = speed * (0.68f + ((seedBase + (uint)i * 2719U) % 100U) * 0.0068f);
            float vy = 1.4f + ((seedBase + (uint)i * 1993U) % 100U) * 0.032f;

            Color sparkCol = (i & 1) == 0 ? primaryColor : secondaryColor;
            var mat = new StandardMaterial3D
            {
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = sparkCol,
                RenderPriority = 6,
            };

            Vector3 vel = new(MathF.Cos(angle) * radialSpeed, vy, MathF.Sin(angle) * radialSpeed);
            Vector3 dir = vel.Normalized();
            Vector3 up = MathF.Abs(dir.Y) > 0.94f ? Vector3.Right : Vector3.Up;

            var meshInst = new MeshInstance3D
            {
                Name = "HitSparkStreak",
                Mesh = _hitSparkMesh,
                MaterialOverride = mat,
                Position = new Vector3(position.X, heightY, position.Y),
                Basis = Basis.LookingAt(dir, up).Scaled(new Vector3(scale, scale, scale * 1.25f)),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            _vfxContainer.AddChild(meshInst);

            _particles.Add(new NoGoreParticle
            {
                Mesh = meshInst,
                Material = mat,
                Velocity = vel,
                AngularVelocity = Vector3.Zero,
                Gravity = 8.5f,
                Drag = 7.5f,
                FloorBounce = 0.25f,
                AlignToVelocity = true,
                BaseColor = sparkCol,
                Elapsed = 0.0f,
                Duration = duration * (0.82f + (i % 3) * 0.14f),
                StartScale = scale,
                EndScale = scale * 0.18f,
            });
        }
    }

    private void BeginEnemyDeath(in SimEvent ev, bool isVanish)
    {
        EnemyProfile profile = EnemyData.GetProfile(ev.EnemyKind);
        uint enemyId = (uint)Math.Max(0, ev.TargetSlot);

        BillboardActor? actor = null;
        int tier = 1;
        if (_enemyVisuals.TryGetValue(enemyId, out EnemyVisualEntry? existing))
        {
            actor = existing.Actor;
            tier = existing.LastTier;
            _enemyVisuals.Remove(enemyId);
        }
        else if (_enemyContainer != null)
        {
            actor = CreateDetachedDeathActor(ev.EnemyKind, ev.Position, ev.Direction);
            _enemyContainer.AddChild(actor);
        }

        DeathAnimStyle animStyle = ResolveDeathAnimStyle(ev.EnemyKind, isVanish);
        int dissolveShaderStyle = animStyle switch
        {
            DeathAnimStyle.SpectralAscend or DeathAnimStyle.QuickVanish => 1,
            DeathAnimStyle.ReaperBanish or DeathAnimStyle.BoneDragonFinale => 2,
            _ => 0,
        };

        Color dissolveColor = ResolveDeathDissolveColor(ev.EnemyKind, profile, isVanish);
        float duration = animStyle switch
        {
            DeathAnimStyle.BoneDragonFinale => 1.35f,
            DeathAnimStyle.ReaperBanish => 0.85f,
            DeathAnimStyle.FieryCombust => 0.54f,
            DeathAnimStyle.SpectralAscend => ev.EnemyKind == EnemyKind.CultArchmage ? 0.62f : 0.50f,
            DeathAnimStyle.ElasticPop => 0.42f,
            DeathAnimStyle.QuickVanish => 0.34f,
            _ => 0.48f,
        };

        uint seed = ++_vfxCounter * 2654435761U;
        Vector2 knockDir = ev.Direction.LengthSquared() > 0.001f
            ? -ev.Direction.Normalized()
            : new Vector2(MathF.Cos(seed * 0.013f), MathF.Sin(seed * 0.013f));

        float knockSpeed = animStyle switch
        {
            DeathAnimStyle.CollapseAsh => 3.4f,
            DeathAnimStyle.ElasticPop => 2.6f,
            DeathAnimStyle.FieryCombust => 2.8f,
            DeathAnimStyle.SpectralAscend => 1.1f,
            DeathAnimStyle.ReaperBanish => 0.4f,
            DeathAnimStyle.BoneDragonFinale => 0.2f,
            DeathAnimStyle.QuickVanish => 0.8f,
            _ => 2.5f,
        };

        float tiltSign = MathF.Abs(knockDir.X) > 0.12f
            ? (knockDir.X >= 0.0f ? -1.0f : 1.0f)
            : ((seed & 1U) == 0 ? 1.0f : -1.0f);

        if (actor != null)
        {
            if (_dyingEnemies.Count >= MaxActiveDyingEnemies)
            {
                if (GodotObject.IsInstanceValid(_dyingEnemies[0].Actor))
                {
                    _dyingEnemies[0].Actor.QueueFree();
                }

                _dyingEnemies.RemoveAt(0);
            }

            // Clear invisibility shimmer so dying Cultist Shades / Archmages read clearly
            actor.SetInvisShimmer(0.0f);
            actor.SetFlashAmount(isVanish ? 0.45f : 1.0f);

            float dissolveSeed = (seed % 1000U) * 0.017f;
            actor.SetDeathDissolve(0.0f, dissolveColor, dissolveSeed, dissolveShaderStyle);

            _dyingEnemies.Add(new DyingEnemyVisual
            {
                Actor = actor,
                Kind = ev.EnemyKind,
                Style = animStyle,
                BasePosition = actor.Position,
                KnockbackVelocity = knockDir * knockSpeed,
                TiltSign = tiltSign,
                DissolveColor = dissolveColor,
                DissolveSeed = dissolveSeed,
                DissolveShaderStyle = dissolveShaderStyle,
                Elapsed = 0.0f,
                Duration = duration,
                NextSecondaryBurstTime = 0.10f,
                FinalBurstTriggered = false,
                Tier = tier,
            });
        }

        SpawnDeathInitialVfx(ev.Position, ev.EnemyKind, profile, dissolveColor, animStyle, tier, isVanish);
    }

    private BillboardActor CreateDetachedDeathActor(EnemyKind kind, Vector2 position, Vector2 direction)
    {
        EnemyProfile profile = EnemyData.GetProfile(kind);
        var actor = new BillboardActor
        {
            Name = $"Dying_{kind}_{++_vfxCounter}",
            Position = new Vector3(position.X, 0.0f, position.Y),
        };

        actor.Initialize(
            texture: GetBaseEnemyTexture(kind),
            heightUnits: profile.VisualHeightUnits,
            shadowRadius: profile.ShadowRadius,
            playerRingColor: null);

        float facingX = profile.SpriteFacesLeft ? -direction.X : direction.X;
        actor.SetFacingFromX(facingX);
        return actor;
    }

    private static DeathAnimStyle ResolveDeathAnimStyle(EnemyKind kind, bool isVanish)
    {
        if (isVanish)
        {
            return DeathAnimStyle.QuickVanish;
        }

        return kind switch
        {
            EnemyKind.BoneDragon => DeathAnimStyle.BoneDragonFinale,
            EnemyKind.Reaper => DeathAnimStyle.ReaperBanish,
            EnemyKind.Hellhound => DeathAnimStyle.FieryCombust,
            EnemyKind.BloodLeech => DeathAnimStyle.ElasticPop,
            EnemyKind.Wraith
                or EnemyKind.CultistShade
                or EnemyKind.CultArchmage
                or EnemyKind.CursedHex => DeathAnimStyle.SpectralAscend,
            _ => DeathAnimStyle.CollapseAsh,
        };
    }

    private static Color ResolveDeathDissolveColor(EnemyKind kind, EnemyProfile profile, bool isVanish)
    {
        if (isVanish)
        {
            return kind switch
            {
                EnemyKind.Wraith => new Color(0.56f, 0.92f, 1.00f, 1.0f),
                EnemyKind.Reaper => new Color(0.76f, 0.58f, 1.00f, 1.0f),
                _ => profile.DeathPuffColor,
            };
        }

        return kind switch
        {
            EnemyKind.Wraith => new Color(0.52f, 0.94f, 1.00f, 1.0f),
            EnemyKind.Ghoul => new Color(0.84f, 0.94f, 0.64f, 1.0f),
            EnemyKind.Hellhound => new Color(1.00f, 0.54f, 0.14f, 1.0f),
            EnemyKind.GoblinBomber => new Color(1.00f, 0.72f, 0.22f, 1.0f),
            EnemyKind.CultistShade => new Color(0.76f, 0.46f, 1.00f, 1.0f),
            EnemyKind.Reaper => new Color(1.00f, 0.92f, 0.46f, 1.0f),
            EnemyKind.KoboldPickpocket => new Color(1.00f, 0.86f, 0.26f, 1.0f),
            EnemyKind.BloodLeech => new Color(0.86f, 0.44f, 0.74f, 1.0f),
            EnemyKind.CultArchmage => new Color(0.86f, 0.42f, 1.00f, 1.0f),
            EnemyKind.BoneDragon => new Color(0.42f, 1.00f, 0.76f, 1.0f),
            _ => profile.DeathPuffColor,
        };
    }

    private void SpawnDeathInitialVfx(
        Vector2 position,
        EnemyKind kind,
        EnemyProfile profile,
        Color dissolveColor,
        DeathAnimStyle animStyle,
        int tier,
        bool isVanish)
    {
        if (isVanish)
        {
            bool isWraith = kind == EnemyKind.Wraith;
            SpawnRisingWisps(position, 0.75f, dissolveColor, count: 7, riseSpeed: 2.6f, spread: 0.75f, duration: 0.40f);
            SpawnShockRing(position, dissolveColor, 0.30f, isWraith ? 2.0f : 2.6f, 0.28f);
            return;
        }

        switch (animStyle)
        {
            case DeathAnimStyle.BoneDragonFinale:
                // Epic opening impact burst; secondary bursts and grand finale trigger during UpdateDyingEnemies
                SpawnNoGoreBurst(position, 1.80f, dissolveColor, count: 16, speed: 5.2f, startScale: 0.34f, endScale: 1.10f, duration: 0.52f);
                SpawnShockRing(position, dissolveColor, 0.85f, 4.4f, 0.38f);
                SpawnDeathLight(position, 2.0f, dissolveColor, energy: 4.8f, range: 9.0f, duration: 0.65f);
                break;

            case DeathAnimStyle.ReaperBanish:
                SpawnNoGoreBurst(position, 1.25f, new Color(1.00f, 0.96f, 0.76f, 0.95f), count: 12, speed: 4.0f, startScale: 0.26f, endScale: 0.82f, duration: 0.44f);
                SpawnRisingWisps(position, 0.85f, dissolveColor, count: 12, riseSpeed: 3.8f, spread: 1.15f, duration: 0.72f);
                SpawnShockRing(position, dissolveColor, 0.45f, 3.6f, 0.42f);
                SpawnDeathLight(position, 1.5f, dissolveColor, energy: 4.2f, range: 6.5f, duration: 0.50f);
                break;

            case DeathAnimStyle.FieryCombust:
                SpawnNoGoreBurst(position, 0.85f, new Color(1.00f, 0.58f, 0.16f, 0.94f), count: 7, speed: 3.2f, startScale: 0.22f, endScale: 0.66f, duration: 0.34f);
                SpawnDarkDeathSmoke(position, 0.75f, count: 4, tint: new Color(0.14f, 0.12f, 0.12f, 0.82f), emberGlow: new Color(0.55f, 0.18f, 0.04f), duration: 0.58f);
                SpawnDeathDebrisChips(position, 0.75f, new Color(1.00f, 0.72f, 0.20f, 1.0f), new Color(1.00f, 0.46f, 0.08f), count: 7, speed: 4.2f, scale: 0.62f, duration: 0.46f);
                break;

            case DeathAnimStyle.SpectralAscend:
            {
                bool isArchmage = kind == EnemyKind.CultArchmage;
                SpawnRisingWisps(position, 0.80f, dissolveColor, count: isArchmage ? 12 : 8, riseSpeed: isArchmage ? 3.4f : 2.9f, spread: isArchmage ? 1.1f : 0.8f, duration: isArchmage ? 0.60f : 0.46f);
                SpawnNoGoreBurst(position, 0.95f, dissolveColor, count: isArchmage ? 9 : 5, speed: isArchmage ? 3.6f : 2.6f, startScale: 0.20f, endScale: 0.62f, duration: 0.34f);
                SpawnShockRing(position, dissolveColor, 0.35f, isArchmage ? 3.1f : 1.95f, isArchmage ? 0.36f : 0.26f);
                if (isArchmage)
                {
                    SpawnDeathDebrisChips(position, 0.95f, new Color(0.84f, 0.48f, 1.00f, 1.0f), new Color(0.75f, 0.30f, 1.00f), count: 6, speed: 3.6f, scale: 0.68f, duration: 0.48f);
                    SpawnDeathLight(position, 1.3f, dissolveColor, energy: 3.2f, range: 5.5f, duration: 0.36f);
                }

                break;
            }

            case DeathAnimStyle.ElasticPop:
                SpawnNoGoreBurst(position, 0.68f, dissolveColor, count: 8, speed: 3.1f, startScale: 0.22f, endScale: 0.64f, duration: 0.34f);
                SpawnRisingWisps(position, 0.55f, new Color(0.72f, 0.34f, 0.62f, 0.88f), count: 5, riseSpeed: 2.0f, spread: 0.7f, duration: 0.42f);
                break;

            default: // CollapseAsh (Ghoul, GoblinBomber, KoboldPickpocket)
                SpawnNoGoreBurst(position, 0.85f, profile.DeathPuffColor, count: 6, speed: 2.8f, startScale: 0.20f, endScale: 0.56f, duration: 0.32f);
                SpawnRisingWisps(position, 0.60f, dissolveColor, count: 5, riseSpeed: 2.2f, spread: 0.75f, duration: 0.44f);
                if (kind == EnemyKind.KoboldPickpocket)
                {
                    // Sparkling bouncing gold coin glints!
                    SpawnDeathDebrisChips(position, 0.80f, new Color(1.00f, 0.86f, 0.22f, 1.0f), new Color(1.00f, 0.78f, 0.16f), count: 9, speed: 3.9f, scale: 0.78f, duration: 0.56f);
                    SpawnShockRing(position, new Color(1.00f, 0.88f, 0.30f, 0.88f), 0.28f, 1.85f, 0.26f);
                }
                else if (kind == EnemyKind.GoblinBomber)
                {
                    // Sizzling gunpowder sparks + mini charcoal puff
                    SpawnDeathDebrisChips(position, 0.78f, new Color(1.00f, 0.76f, 0.26f, 1.0f), new Color(1.00f, 0.52f, 0.10f), count: 6, speed: 4.1f, scale: 0.56f, duration: 0.42f);
                    SpawnDarkDeathSmoke(position, 0.72f, count: 3, tint: new Color(0.16f, 0.15f, 0.16f, 0.76f), emberGlow: new Color(0.32f, 0.14f, 0.04f), duration: 0.50f);
                }
                else
                {
                    // Ghoul & default: tumbling pale bone/stone chips
                    SpawnDeathDebrisChips(position, 0.75f, new Color(0.80f, 0.79f, 0.72f, 1.0f), new Color(0.35f, 0.42f, 0.32f), count: 5, speed: 3.3f, scale: 0.65f, duration: 0.46f);
                }

                break;
        }

        // Extra elite flourish for Tier 2 & Tier 3 enemies
        if (tier >= 2 && animStyle != DeathAnimStyle.BoneDragonFinale && animStyle != DeathAnimStyle.ReaperBanish)
        {
            EnemyTierProfile tierProfile = EnemyData.GetTierProfile(tier);
            Color ringColor = new(tierProfile.RimColor.R, tierProfile.RimColor.G, tierProfile.RimColor.B, 0.86f);
            SpawnShockRing(position, ringColor, 0.32f, tier >= 3 ? 2.45f : 1.75f, tier >= 3 ? 0.32f : 0.24f);
            if (tier >= 3)
            {
                SpawnDeathLight(position, 1.15f, tierProfile.RimColor, energy: 2.6f, range: 4.8f, duration: 0.30f);
            }
        }
    }

    private void UpdateDyingEnemies(float delta)
    {
        for (int i = _dyingEnemies.Count - 1; i >= 0; i--)
        {
            DyingEnemyVisual d = _dyingEnemies[i];
            d.Elapsed += delta;
            float t = Mathf.Clamp(d.Elapsed / d.Duration, 0.0f, 1.0f);

            if (!GodotObject.IsInstanceValid(d.Actor) || t >= 1.0f)
            {
                if (GodotObject.IsInstanceValid(d.Actor))
                {
                    ReleaseEnemyActor(d.Actor);
                }

                _dyingEnemies.RemoveAt(i);
                continue;
            }

            // Apply damped knockback drift
            float drag = MathF.Exp(-7.5f * delta);
            d.KnockbackVelocity *= drag;
            Vector3 nextBase = d.BasePosition + new Vector3(d.KnockbackVelocity.X * delta, 0.0f, d.KnockbackVelocity.Y * delta);
            d.BasePosition = nextBase;

            switch (d.Style)
            {
                case DeathAnimStyle.CollapseAsh:
                {
                    // Phase 1 (0..0.16): bright impact flash + squash pop + micro-jolt
                    // Phase 2 (0.16..1.0): knockback hop, sideways tip-over onto floor, burning ash dissolve
                    float flash = t < 0.18f ? 1.0f - (t / 0.18f) * 0.4f : MathF.Max(0.0f, 0.6f * (1.0f - (t - 0.18f) / 0.25f));
                    d.Actor.SetFlashAmount(flash);

                    float hopT = Mathf.Clamp(t / 0.36f, 0.0f, 1.0f);
                    float hopY = MathF.Sin(hopT * Mathf.Pi) * 0.34f;
                    d.Actor.SetDeathOffsetY(hopY);

                    float tiltT = Mathf.Clamp((t - 0.06f) / 0.44f, 0.0f, 1.0f);
                    float tiltEase = 1.0f - MathF.Pow(1.0f - tiltT, 2.6f);
                    d.Actor.SetDeathTilt(d.TiltSign * tiltEase * 1.18f);

                    Vector3 squash = t < 0.14f
                        ? new Vector3(1.24f, 0.78f, 1.0f)
                        : new Vector3(
                            Mathf.Lerp(1.16f, 0.88f, (t - 0.14f) / 0.86f),
                            Mathf.Lerp(0.84f, 0.62f, (t - 0.14f) / 0.86f),
                            1.0f);
                    d.Actor.SetSquashStretch(squash);

                    float dissolve = Mathf.Clamp((t - 0.16f) / 0.84f, 0.0f, 1.0f);
                    d.Actor.SetDeathDissolve(dissolve * dissolve * 0.35f + dissolve * 0.65f, d.DissolveColor, d.DissolveSeed, d.DissolveShaderStyle);
                    d.Actor.SetShadowFade(1.0f - dissolve, 1.0f - dissolve * 0.35f);

                    float jolt = t < 0.12f ? MathF.Sin(d.Elapsed * 95.0f) * 0.08f * (1.0f - t / 0.12f) : 0.0f;
                    d.Actor.Position = nextBase + new Vector3(jolt, 0.0f, 0.0f);
                    break;
                }

                case DeathAnimStyle.ElasticPop:
                {
                    // Inflate-swell then snap flat as arcane plum mist dissolves
                    float flash = MathF.Max(0.0f, 1.0f - t / 0.24f);
                    d.Actor.SetFlashAmount(flash);

                    Vector3 scale;
                    if (t < 0.22f)
                    {
                        float p = t / 0.22f;
                        scale = new Vector3(Mathf.Lerp(1.0f, 1.36f, p), Mathf.Lerp(1.0f, 0.72f, p), 1.0f);
                    }
                    else
                    {
                        float p = (t - 0.22f) / 0.78f;
                        scale = new Vector3(Mathf.Lerp(1.36f, 0.68f, p), Mathf.Lerp(0.72f, 1.24f, p), 1.0f);
                    }

                    d.Actor.SetSquashStretch(scale);
                    d.Actor.SetDeathOffsetY(MathF.Sin(Mathf.Clamp(t / 0.45f, 0.0f, 1.0f) * Mathf.Pi) * 0.26f);
                    d.Actor.SetDeathTilt(d.TiltSign * MathF.Sin(t * 14.0f) * 0.22f * (1.0f - t));

                    float dissolve = Mathf.Clamp((t - 0.14f) / 0.86f, 0.0f, 1.0f);
                    d.Actor.SetDeathDissolve(dissolve, d.DissolveColor, d.DissolveSeed, d.DissolveShaderStyle);
                    d.Actor.SetShadowFade(1.0f - dissolve, 1.0f - dissolve * 0.45f);
                    d.Actor.Position = nextBase;
                    break;
                }

                case DeathAnimStyle.FieryCombust:
                {
                    // Incandescent flash + rear-back tilt + rapid fiery burn dissolve
                    float flash = MathF.Max(0.0f, 1.0f - t / 0.28f);
                    d.Actor.SetFlashAmount(flash);

                    float hopY = MathF.Sin(Mathf.Clamp(t / 0.45f, 0.0f, 1.0f) * Mathf.Pi) * 0.30f;
                    d.Actor.SetDeathOffsetY(hopY);

                    float tiltEase = 1.0f - MathF.Pow(1.0f - Mathf.Clamp(t / 0.55f, 0.0f, 1.0f), 2.2f);
                    d.Actor.SetDeathTilt(d.TiltSign * tiltEase * 0.78f);

                    Vector3 scale = t < 0.16f
                        ? new Vector3(1.22f, 0.84f, 1.0f)
                        : new Vector3(Mathf.Lerp(1.14f, 0.76f, (t - 0.16f) / 0.84f), Mathf.Lerp(0.92f, 1.18f, (t - 0.16f) / 0.84f), 1.0f);
                    d.Actor.SetSquashStretch(scale);

                    float dissolve = Mathf.Clamp((t - 0.10f) / 0.90f, 0.0f, 1.0f);
                    d.Actor.SetDeathDissolve(dissolve, d.DissolveColor, d.DissolveSeed, d.DissolveShaderStyle);
                    d.Actor.SetShadowFade(1.0f - dissolve, 1.0f - dissolve * 0.40f);

                    float shudder = t < 0.20f ? MathF.Sin(d.Elapsed * 88.0f) * 0.07f * (1.0f - t / 0.20f) : 0.0f;
                    d.Actor.Position = nextBase + new Vector3(shudder, 0.0f, 0.0f);
                    break;
                }

                case DeathAnimStyle.SpectralAscend:
                {
                    // Spirit lifts upward, narrows & stretches vertically, sways gently, vaporizes from feet up
                    float flash = MathF.Max(0.0f, 1.0f - t / 0.22f);
                    d.Actor.SetFlashAmount(flash);

                    float liftEase = 1.0f - MathF.Pow(1.0f - t, 2.0f);
                    d.Actor.SetDeathOffsetY(liftEase * 1.35f);
                    d.Actor.SetDeathTilt(MathF.Sin(d.Elapsed * 12.0f) * 0.16f * (1.0f - t * 0.4f));
                    d.Actor.SetSquashStretch(new Vector3(
                        Mathf.Lerp(1.14f, 0.46f, t),
                        Mathf.Lerp(0.90f, 1.52f, t),
                        1.0f));

                    float dissolve = Mathf.Clamp((t - 0.08f) / 0.92f, 0.0f, 1.0f);
                    d.Actor.SetDeathDissolve(dissolve, d.DissolveColor, d.DissolveSeed, d.DissolveShaderStyle);
                    d.Actor.SetShadowFade(1.0f - t, 1.0f - t * 0.60f);
                    d.Actor.Position = nextBase;
                    break;
                }

                case DeathAnimStyle.ReaperBanish:
                {
                    // Dramatic slow-motion banish with shudder, soaring lift, and secondary golden shockwave
                    float flash = t < 0.22f
                        ? 1.0f
                        : MathF.Max(0.0f, 1.0f - (t - 0.22f) / 0.42f);
                    d.Actor.SetFlashAmount(flash);

                    float shudder = t < 0.34f ? MathF.Sin(d.Elapsed * 105.0f) * 0.14f * (1.0f - t / 0.34f) : 0.0f;
                    d.Actor.Position = nextBase + new Vector3(shudder, 0.0f, 0.0f);

                    float liftT = Mathf.Clamp((t - 0.12f) / 0.88f, 0.0f, 1.0f);
                    d.Actor.SetDeathOffsetY(liftT * liftT * 1.85f);
                    d.Actor.SetDeathTilt(MathF.Sin(d.Elapsed * 9.0f) * 0.14f);
                    d.Actor.SetSquashStretch(new Vector3(
                        Mathf.Lerp(1.18f, 0.52f, liftT),
                        Mathf.Lerp(0.92f, 1.56f, liftT),
                        1.0f));

                    float dissolve = Mathf.Clamp((t - 0.18f) / 0.82f, 0.0f, 1.0f);
                    d.Actor.SetDeathDissolve(dissolve, d.DissolveColor, d.DissolveSeed, d.DissolveShaderStyle);
                    d.Actor.SetShadowFade(1.0f - liftT, 1.0f - liftT * 0.65f);

                    if (!d.FinalBurstTriggered && t >= 0.42f)
                    {
                        d.FinalBurstTriggered = true;
                        Vector2 pos2 = new(nextBase.X, nextBase.Z);
                        SpawnShockRing(pos2, new Color(1.00f, 0.96f, 0.68f, 0.94f), 0.70f, 4.6f, 0.44f);
                        SpawnNoGoreBurst(pos2, 1.65f, d.DissolveColor, count: 14, speed: 4.8f, startScale: 0.26f, endScale: 0.92f, duration: 0.46f);
                    }

                    break;
                }

                case DeathAnimStyle.BoneDragonFinale:
                {
                    // Multi-beat boss finale:
                    // 0.00..0.38: violent shudder + staggered necromantic bursts across massive body
                    // 0.38..1.00: heavy collapse + blinding emerald core fracture + grand finale burst
                    if (t < 0.38f)
                    {
                        float pulseFlash = 0.45f + 0.55f * MathF.Abs(MathF.Sin(d.Elapsed * 28.0f));
                        d.Actor.SetFlashAmount(pulseFlash);

                        float shakeAmp = 0.22f * (0.4f + t * 1.6f);
                        float sx = MathF.Sin(d.Elapsed * 92.0f) * shakeAmp;
                        float sz = MathF.Cos(d.Elapsed * 77.0f) * shakeAmp * 0.7f;
                        d.Actor.Position = nextBase + new Vector3(sx, 0.0f, sz);
                        d.Actor.SetDeathTilt(MathF.Sin(d.Elapsed * 24.0f) * 0.09f);
                        d.Actor.SetSquashStretch(new Vector3(1.06f + 0.06f * MathF.Sin(d.Elapsed * 36.0f), 0.95f, 1.0f));

                        // Crack open initial fissures (0.0 -> 0.22)
                        float crack = (t / 0.38f) * 0.22f;
                        d.Actor.SetDeathDissolve(crack, d.DissolveColor, d.DissolveSeed, d.DissolveShaderStyle);

                        if (d.Elapsed >= d.NextSecondaryBurstTime)
                        {
                            d.NextSecondaryBurstTime += 0.11f;
                            uint subSeed = ++_vfxCounter * 7919U;
                            float offAngle = (subSeed % 360U) * Mathf.Pi / 180.0f;
                            float offR = 0.45f + (subSeed % 100U) * 0.011f;
                            Vector2 burstPos = new(nextBase.X + MathF.Cos(offAngle) * offR, nextBase.Z + MathF.Sin(offAngle) * offR);
                            float burstY = 1.10f + (subSeed % 100U) * 0.018f;
                            SpawnNoGoreBurst(burstPos, burstY, d.DissolveColor, count: 7, speed: 4.4f, startScale: 0.28f, endScale: 0.88f, duration: 0.38f);
                            SpawnDeathDebrisChips(burstPos, burstY, new Color(0.92f, 0.90f, 0.82f, 1.0f), d.DissolveColor, count: 4, speed: 4.8f, scale: 1.05f, duration: 0.58f);
                        }
                    }
                    else
                    {
                        float p = (t - 0.38f) / 0.62f;
                        if (!d.FinalBurstTriggered)
                        {
                            d.FinalBurstTriggered = true;
                            Vector2 pos2 = new(nextBase.X, nextBase.Z);
                            SpawnShockRing(pos2, d.DissolveColor, 0.95f, 6.8f, 0.58f);
                            SpawnShockRing(pos2, new Color(0.88f, 1.00f, 0.92f, 0.94f), 0.60f, 5.2f, 0.42f);
                            SpawnNoGoreBurst(pos2, 2.00f, d.DissolveColor, count: 24, speed: 6.2f, startScale: 0.38f, endScale: 1.35f, duration: 0.68f);
                            SpawnDeathDebrisChips(pos2, 1.85f, new Color(0.94f, 0.92f, 0.84f, 1.0f), d.DissolveColor, count: 14, speed: 5.8f, scale: 1.25f, duration: 0.78f);
                            SpawnDarkDeathSmoke(pos2, 1.40f, count: 8, tint: new Color(0.10f, 0.16f, 0.14f, 0.84f), emberGlow: new Color(0.18f, 0.65f, 0.44f), duration: 0.92f);
                            SpawnRisingWisps(pos2, 1.30f, d.DissolveColor, count: 14, riseSpeed: 3.8f, spread: 1.8f, duration: 0.85f);
                            SpawnDeathLight(pos2, 2.4f, d.DissolveColor, energy: 6.2f, range: 12.0f, duration: 0.72f);
                        }

                        float flash = MathF.Max(0.0f, 1.0f - p / 0.30f);
                        d.Actor.SetFlashAmount(flash);

                        float shakeDecay = (1.0f - p) * 0.14f;
                        d.Actor.Position = nextBase + new Vector3(MathF.Sin(d.Elapsed * 64.0f) * shakeDecay, 0.0f, 0.0f);
                        d.Actor.SetDeathTilt(d.TiltSign * MathF.Pow(p, 1.6f) * 0.68f);
                        d.Actor.SetDeathOffsetY(-p * 0.35f);
                        d.Actor.SetSquashStretch(new Vector3(Mathf.Lerp(1.12f, 0.82f, p), Mathf.Lerp(0.92f, 0.68f, p), 1.0f));

                        float dissolve = Mathf.Lerp(0.22f, 1.0f, p);
                        d.Actor.SetDeathDissolve(dissolve, d.DissolveColor, d.DissolveSeed, d.DissolveShaderStyle);
                        d.Actor.SetShadowFade(1.0f - p, 1.0f - p * 0.45f);
                    }

                    break;
                }

                case DeathAnimStyle.QuickVanish:
                {
                    float flash = MathF.Max(0.0f, 0.45f * (1.0f - t / 0.35f));
                    d.Actor.SetFlashAmount(flash);
                    d.Actor.SetDeathOffsetY(t * 0.85f);
                    d.Actor.SetSquashStretch(new Vector3(Mathf.Lerp(1.0f, 0.42f, t), Mathf.Lerp(1.0f, 1.38f, t), 1.0f));
                    d.Actor.SetDeathDissolve(t, d.DissolveColor, d.DissolveSeed, d.DissolveShaderStyle);
                    d.Actor.SetShadowFade(1.0f - t, 1.0f - t * 0.55f);
                    d.Actor.Position = nextBase;
                    break;
                }
            }
        }
    }

    private void SpawnDeathDebrisChips(
        Vector2 position,
        float heightY,
        Color baseColor,
        Color emissionColor,
        int count,
        float speed,
        float scale,
        float duration)
    {
        if (_vfxContainer == null || count <= 0)
        {
            return;
        }

        _debrisChipMesh ??= new BoxMesh { Size = new Vector3(0.12f, 0.08f, 0.10f) };

        int spawnCount = Math.Min(count, MaxActiveParticles - _particles.Count);
        if (spawnCount <= 0)
        {
            return;
        }

        uint seedBase = ++_vfxCounter * 2246822519U;
        for (int i = 0; i < spawnCount; i++)
        {
            float angle = ((float)i / spawnCount) * Mathf.Tau + ((seedBase + (uint)i * 5113U) % 100U) * 0.011f;
            float radialSpeed = speed * (0.55f + ((seedBase + (uint)i * 2719U) % 100U) * 0.008f);
            float vy = 2.8f + ((seedBase + (uint)i * 1559U) % 100U) * 0.032f;

            var mat = new StandardMaterial3D
            {
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                AlbedoColor = baseColor,
                EmissionEnabled = true,
                Emission = new Color(emissionColor.R, emissionColor.G, emissionColor.B),
                EmissionEnergyMultiplier = 1.25f,
                Roughness = 0.45f,
                Metallic = 0.35f,
            };

            float chipScale = scale * (0.78f + (i % 3) * 0.22f);
            var meshInst = new MeshInstance3D
            {
                Name = "DeathDebrisChip",
                Mesh = _debrisChipMesh,
                MaterialOverride = mat,
                Position = new Vector3(position.X, heightY, position.Y),
                Scale = Vector3.One * chipScale,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            _vfxContainer.AddChild(meshInst);

            _particles.Add(new NoGoreParticle
            {
                Mesh = meshInst,
                Material = mat,
                Velocity = new Vector3(MathF.Cos(angle) * radialSpeed, vy, MathF.Sin(angle) * radialSpeed),
                AngularVelocity = new Vector3(10.0f + i * 1.9f, 7.5f + i * 2.3f, 12.0f),
                Gravity = 13.5f,
                FloorBounce = 0.44f,
                BaseColor = baseColor,
                Elapsed = 0.0f,
                Duration = duration * (0.85f + (i % 3) * 0.12f),
                StartScale = chipScale,
                EndScale = chipScale * 0.28f,
            });
        }
    }

    private void SpawnRisingWisps(
        Vector2 position,
        float heightY,
        Color color,
        int count,
        float riseSpeed,
        float spread,
        float duration)
    {
        if (_vfxContainer == null || count <= 0)
        {
            return;
        }

        _puffMesh ??= new SphereMesh
        {
            Radius = 0.36f,
            Height = 0.72f,
            RadialSegments = 8,
            Rings = 5,
        };

        int spawnCount = Math.Min(count, MaxActiveParticles - _particles.Count);
        if (spawnCount <= 0)
        {
            return;
        }

        uint seedBase = ++_vfxCounter * 1664525U;
        for (int i = 0; i < spawnCount; i++)
        {
            float angle = ((float)i / spawnCount) * Mathf.Tau + ((seedBase + (uint)i * 3571U) % 100U) * 0.012f;
            float offsetR = spread * (0.18f + ((seedBase + (uint)i * 1993U) % 100U) * 0.006f);
            float radialDrift = 0.45f + ((seedBase + (uint)i * 997U) % 100U) * 0.010f;
            float vy = riseSpeed * (0.72f + ((seedBase + (uint)i * 4099U) % 100U) * 0.006f);

            Color wispCol = new(color.R, color.G, color.B, 0.92f);
            Mesh mesh;
            StandardMaterial3D? stdMat = null;
            ShaderMaterial? shaderMat = null;
            Material overrideMat;
            float sStart;
            float sEnd;

            if (_impactSpriteShader != null)
            {
                _billboardQuadMesh ??= new QuadMesh { Size = new Vector2(1.0f, 1.0f) };
                mesh = _billboardQuadMesh;
                shaderMat = new ShaderMaterial { Shader = _impactSpriteShader };
                shaderMat.SetShaderParameter("mode", 2.0f); // Pinpoint glowing ember / wisp
                shaderMat.SetShaderParameter("tint_color", wispCol);
                shaderMat.SetShaderParameter("core_color", new Color(1.0f, 0.99f, 0.92f, 1.0f));
                shaderMat.SetShaderParameter("progress", 0.0f);
                shaderMat.SetShaderParameter("seed", ((seedBase + (uint)i * 211U) % 1000U) * 0.017f);
                shaderMat.SetShaderParameter("spin", 0.0f);
                overrideMat = shaderMat;
                sStart = 0.30f;
                sEnd = 0.06f;
            }
            else
            {
                mesh = _puffMesh;
                stdMat = new StandardMaterial3D
                {
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    AlbedoColor = wispCol,
                    RenderPriority = 5,
                };
                overrideMat = stdMat;
                sStart = 0.24f;
                sEnd = 0.04f;
            }

            var meshInst = new MeshInstance3D
            {
                Name = "DeathWisp",
                Mesh = mesh,
                MaterialOverride = overrideMat,
                Position = new Vector3(
                    position.X + MathF.Cos(angle) * offsetR,
                    heightY + (i % 3) * 0.18f,
                    position.Y + MathF.Sin(angle) * offsetR),
                Scale = Vector3.One * sStart,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            _vfxContainer.AddChild(meshInst);

            _particles.Add(new NoGoreParticle
            {
                Mesh = meshInst,
                Material = stdMat,
                ShaderMat = shaderMat,
                Velocity = new Vector3(MathF.Cos(angle) * radialDrift, vy, MathF.Sin(angle) * radialDrift),
                AngularVelocity = Vector3.Zero,
                Gravity = -1.6f, // Buoyant upward float
                FloorBounce = 0.0f,
                BaseColor = wispCol,
                Elapsed = 0.0f,
                Duration = duration * (0.82f + (i % 3) * 0.14f),
                StartScale = sStart,
                EndScale = sEnd,
            });
        }
    }

    private void SpawnDarkDeathSmoke(
        Vector2 position,
        float heightY,
        int count,
        Color tint,
        Color emberGlow,
        float duration)
    {
        if (_vfxContainer == null || count <= 0)
        {
            return;
        }

        _puffMesh ??= new SphereMesh
        {
            Radius = 0.36f,
            Height = 0.72f,
            RadialSegments = 8,
            Rings = 5,
        };

        int spawnCount = Math.Min(count, MaxActiveParticles - _particles.Count);
        if (spawnCount <= 0)
        {
            return;
        }

        uint seedBase = ++_vfxCounter * 2654435761U;
        for (int i = 0; i < spawnCount; i++)
        {
            float angle = ((float)i / spawnCount) * Mathf.Tau + ((seedBase + (uint)i * 4099U) % 100U) * 0.009f;
            float radialSpeed = 0.95f + ((seedBase + (uint)i * 2203U) % 100U) * 0.014f;
            float upSpeed = 1.45f + ((seedBase + (uint)i * 997U) % 100U) * 0.012f;

            Mesh mesh;
            StandardMaterial3D? stdMat = null;
            ShaderMaterial? shaderMat = null;
            Material overrideMat;
            float sStart;
            float sEnd;

            if (_smokePuffShader != null)
            {
                _billboardQuadMesh ??= new QuadMesh { Size = new Vector2(1.0f, 1.0f) };
                mesh = _billboardQuadMesh;
                shaderMat = new ShaderMaterial { Shader = _smokePuffShader };
                shaderMat.SetShaderParameter("smoke_color", tint);
                shaderMat.SetShaderParameter("ember_color", emberGlow);
                shaderMat.SetShaderParameter("ember_strength", 0.45f);
                shaderMat.SetShaderParameter("progress", 0.0f);
                shaderMat.SetShaderParameter("seed", ((seedBase + (uint)i * 197U) % 1000U) * 0.017f);
                shaderMat.SetShaderParameter("spin", angle * 0.8f);
                overrideMat = shaderMat;
                sStart = 0.48f;
                sEnd = 1.35f;
            }
            else
            {
                mesh = _puffMesh;
                stdMat = new StandardMaterial3D
                {
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    BlendMode = BaseMaterial3D.BlendModeEnum.Mix,
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.PerPixel,
                    AlbedoColor = tint,
                    EmissionEnabled = true,
                    Emission = new Color(emberGlow.R, emberGlow.G, emberGlow.B),
                    EmissionEnergyMultiplier = 0.42f,
                    Roughness = 0.95f,
                    RenderPriority = 3,
                };
                overrideMat = stdMat;
                sStart = 0.42f;
                sEnd = 1.25f;
            }

            var meshInst = new MeshInstance3D
            {
                Name = "DeathSmokePlume",
                Mesh = mesh,
                MaterialOverride = overrideMat,
                Position = new Vector3(
                    position.X + MathF.Cos(angle) * 0.25f,
                    heightY + (i % 3) * 0.12f,
                    position.Y + MathF.Sin(angle) * 0.25f),
                Scale = Vector3.One * sStart,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            _vfxContainer.AddChild(meshInst);

            _particles.Add(new NoGoreParticle
            {
                Mesh = meshInst,
                Material = stdMat,
                ShaderMat = shaderMat,
                Velocity = new Vector3(MathF.Cos(angle) * radialSpeed, upSpeed, MathF.Sin(angle) * radialSpeed),
                AngularVelocity = Vector3.Zero,
                Gravity = -0.90f,
                Drag = 2.6f,
                FloorBounce = 0.0f,
                BaseColor = tint,
                Elapsed = 0.0f,
                Duration = duration * (0.85f + (i % 3) * 0.12f),
                StartScale = sStart,
                EndScale = sEnd,
            });
        }
    }

    private void SpawnDeathLight(Vector2 position, float heightY, Color color, float energy, float range, float duration)
    {
        if (_vfxContainer == null || _activeExplosionLights >= MaxActiveExplosionLights)
        {
            return;
        }

        _activeExplosionLights++;
        var light = new OmniLight3D
        {
            Name = "DeathFlashLight",
            Position = new Vector3(position.X, heightY, position.Y),
            LightColor = new Color(color.R, color.G, color.B),
            LightEnergy = energy,
            OmniRange = range,
            OmniAttenuation = 1.5f,
            ShadowEnabled = false,
        };
        _vfxContainer.AddChild(light);

        _deathLights.Add(new DeathFlashLight
        {
            Light = light,
            BaseEnergy = energy,
            Elapsed = 0.0f,
            Duration = duration,
        });
    }

    private void UpdateDeathLights(float delta)
    {
        for (int i = _deathLights.Count - 1; i >= 0; i--)
        {
            DeathFlashLight entry = _deathLights[i];
            entry.Elapsed += delta;
            float t = Mathf.Clamp(entry.Elapsed / entry.Duration, 0.0f, 1.0f);
            if (!GodotObject.IsInstanceValid(entry.Light) || t >= 1.0f)
            {
                if (GodotObject.IsInstanceValid(entry.Light))
                {
                    entry.Light.QueueFree();
                }

                _activeExplosionLights = Math.Max(0, _activeExplosionLights - 1);
                _deathLights.RemoveAt(i);
                continue;
            }

            entry.Light.LightEnergy = entry.BaseEnergy * MathF.Pow(1.0f - t, 2.0f);
        }
    }

    private void UpdateParticles(float delta)
    {
        for (int i = _particles.Count - 1; i >= 0; i--)
        {
            NoGoreParticle p = _particles[i];
            p.Elapsed += delta;
            float t = Mathf.Clamp(p.Elapsed / p.Duration, 0.0f, 1.0f);
            if (t >= 1.0f)
            {
                p.Mesh.QueueFree();
                _particles.RemoveAt(i);
                continue;
            }

            Vector3 vel = p.Velocity;
            if (p.Drag > 0.0f)
            {
                vel *= MathF.Exp(-p.Drag * delta);
            }

            vel.Y -= p.Gravity * delta;
            p.Velocity = vel;

            Vector3 nextPos = p.Mesh.Position + vel * delta;
            if (nextPos.Y < 0.08f)
            {
                nextPos.Y = 0.08f;
                if (p.FloorBounce > 0.0f && vel.Y < 0.0f)
                {
                    p.Velocity = new Vector3(vel.X * 0.62f, -vel.Y * p.FloorBounce, vel.Z * 0.62f);
                }
            }

            p.Mesh.Position = nextPos;
            float scale = Mathf.Lerp(p.StartScale, p.EndScale, t);
            if (p.AlignToVelocity && p.Velocity.LengthSquared() > 0.01f)
            {
                Vector3 dir = p.Velocity.Normalized();
                Vector3 up = MathF.Abs(dir.Y) > 0.94f ? Vector3.Right : Vector3.Up;
                float speedStretch = Mathf.Clamp(p.Velocity.Length() * 0.16f, 0.45f, 1.85f);
                p.Mesh.Basis = Basis.LookingAt(dir, up).Scaled(new Vector3(scale, scale, scale * speedStretch));
            }
            else
            {
                if (p.AngularVelocity != Vector3.Zero)
                {
                    p.Mesh.Rotation += p.AngularVelocity * delta;
                }

                p.Mesh.Scale = Vector3.One * scale;
            }

            if (p.ShaderMat != null)
            {
                p.ShaderMat.SetShaderParameter(ParamProgress, t);
            }
            else if (p.Material != null)
            {
                Color c = p.BaseColor;
                p.Material.AlbedoColor = new Color(c.R, c.G, c.B, c.A * (1.0f - t));
            }
        }
    }

    private void SpawnBombExplosion(Vector2 position, float splashRadius)
    {
        if (_vfxContainer == null)
        {
            return;
        }

        float radius = MathF.Max(1.2f, splashRadius);

        // 1. Roaring shader-driven fireball dome + blinding white-gold flash core + blast OmniLight3D
        _blastDomeMesh ??= new SphereMesh
        {
            Radius = 1.0f,
            Height = 2.0f,
            RadialSegments = 18,
            Rings = 12,
        };

        ShaderMaterial? domeShaderMat = null;
        StandardMaterial3D? domeFallbackMat = null;
        Material domeMat;

        if (_fireballShader != null)
        {
            domeShaderMat = new ShaderMaterial { Shader = _fireballShader };
            domeShaderMat.SetShaderParameter("core_color", new Color(1.00f, 0.98f, 0.80f, 1.0f));
            domeShaderMat.SetShaderParameter("mid_color", new Color(1.00f, 0.48f, 0.08f, 1.0f));
            domeShaderMat.SetShaderParameter("edge_color", new Color(0.68f, 0.08f, 0.02f, 1.0f));
            domeShaderMat.SetShaderParameter("emission_strength", 2.8f);
            domeShaderMat.SetShaderParameter("scroll_speed", 7.2f);
            domeShaderMat.SetShaderParameter("noise_scale", 3.4f);
            domeShaderMat.SetShaderParameter("displace_amount", 0.14f);
            domeShaderMat.SetShaderParameter("alpha_clip", 0.0f);
            domeShaderMat.SetShaderParameter("base_alpha", 0.96f);
            domeShaderMat.SetShaderParameter("tail_fade", 0.0f);
            domeMat = domeShaderMat;
        }
        else
        {
            domeFallbackMat = new StandardMaterial3D
            {
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = new Color(1.00f, 0.56f, 0.14f, 0.92f),
                RenderPriority = 5,
            };
            domeMat = domeFallbackMat;
        }

        var domeMesh = new MeshInstance3D
        {
            Name = "BombFireballDome",
            Mesh = _blastDomeMesh,
            MaterialOverride = domeMat,
            Position = new Vector3(position.X, 0.48f, position.Y),
            Scale = Vector3.One * 0.28f,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _vfxContainer.AddChild(domeMesh);

        var flashMat = new StandardMaterial3D
        {
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = new Color(1.00f, 0.96f, 0.78f, 0.96f),
            RenderPriority = 6,
        };
        var flashMesh = new MeshInstance3D
        {
            Name = "BombFlashCore",
            Mesh = _blastDomeMesh,
            MaterialOverride = flashMat,
            Position = new Vector3(position.X, 0.52f, position.Y),
            Scale = Vector3.One * 0.35f,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _vfxContainer.AddChild(flashMesh);

        OmniLight3D? blastLight = null;
        float lightEnergy = 5.2f;
        if (_activeExplosionLights < MaxActiveExplosionLights)
        {
            _activeExplosionLights++;
            blastLight = new OmniLight3D
            {
                Name = "BombFlashLight",
                Position = new Vector3(position.X, 1.35f, position.Y),
                LightColor = new Color(1.00f, 0.62f, 0.22f),
                LightEnergy = lightEnergy,
                OmniRange = radius * 3.6f,
                OmniAttenuation = 1.4f,
                ShadowEnabled = false,
            };
            _vfxContainer.AddChild(blastLight);
        }

        _bombBlasts.Add(new BombBlastDome
        {
            DomeMesh = domeMesh,
            DomeShaderMat = domeShaderMat,
            DomeFallbackMat = domeFallbackMat,
            FlashMesh = flashMesh,
            FlashMat = flashMat,
            Light = blastLight,
            BaseLightEnergy = lightEnergy,
            Elapsed = 0.0f,
            Duration = 0.44f,
            FlashDuration = 0.15f,
            StartScale = 0.28f,
            EndScale = radius * 0.78f,
        });

        // 2. Dual ground shockwave rings (hot inner blast + outer concussive pressure wave matching splash radius)
        SpawnShockRing(position, new Color(1.00f, 0.74f, 0.22f, 0.94f), 0.32f, radius * 0.88f, 0.24f);
        SpawnShockRing(position, new Color(1.00f, 0.90f, 0.62f, 0.86f), 0.44f, radius * 1.18f, 0.36f);

        // 3. Lingering charred ground scorch mark with cooling glowing embers
        SpawnGroundScorch(position, radius);

        // 4. Real alpha-blended dark charcoal/soot smoke plumes that billow upward
        SpawnBombSmokePlumes(position, radius);

        // 5. Fast-flying bouncing hot ember sparks + tumbling cast-iron bomb shrapnel
        SpawnBombShrapnelAndEmbers(position, radius);
    }

    private void SpawnGroundScorch(Vector2 position, float splashRadius)
    {
        if (_vfxContainer == null)
        {
            return;
        }

        // Recycle oldest scorch mark if at cap
        if (_scorchMarks.Count >= MaxActiveScorchMarks)
        {
            if (GodotObject.IsInstanceValid(_scorchMarks[0].Mesh))
            {
                _scorchMarks[0].Mesh.QueueFree();
            }

            _scorchMarks.RemoveAt(0);
        }

        _scorchPlaneMesh ??= new PlaneMesh { Size = new Vector2(2.0f, 2.0f) };

        ShaderMaterial? shaderMat = null;
        StandardMaterial3D? fallbackMat = null;
        Material mat;

        if (_scorchShader != null)
        {
            shaderMat = new ShaderMaterial { Shader = _scorchShader };
            shaderMat.SetShaderParameter("ember_heat", 1.0f);
            shaderMat.SetShaderParameter("fade_alpha", 1.0f);
            mat = shaderMat;
        }
        else
        {
            fallbackMat = new StandardMaterial3D
            {
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = new Color(0.06f, 0.05f, 0.05f, 0.72f),
                RenderPriority = 1,
            };
            mat = fallbackMat;
        }

        uint seed = ++_vfxCounter;
        float rotY = (seed % 360) * Mathf.Pi / 180.0f;
        float discScale = splashRadius * 1.08f;

        var meshInst = new MeshInstance3D
        {
            Name = "BombScorchMark",
            Mesh = _scorchPlaneMesh,
            MaterialOverride = mat,
            Position = new Vector3(position.X, 0.032f + (_scorchMarks.Count * 0.001f), position.Y),
            Rotation = new Vector3(0.0f, rotY, 0.0f),
            Scale = new Vector3(discScale, 1.0f, discScale),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _vfxContainer.AddChild(meshInst);

        _scorchMarks.Add(new GroundScorchMark
        {
            Mesh = meshInst,
            ShaderMat = shaderMat,
            FallbackMat = fallbackMat,
            Elapsed = 0.0f,
            Duration = 3.4f,
        });
    }

    private void SpawnBombSmokePlumes(Vector2 position, float splashRadius)
    {
        if (_vfxContainer == null)
        {
            return;
        }

        _puffMesh ??= new SphereMesh
        {
            Radius = 0.36f,
            Height = 0.72f,
            RadialSegments = 8,
            Rings = 5,
        };

        const int smokeCount = 8;
        int available = MaxActiveParticles - _particles.Count;
        int spawnCount = Math.Min(smokeCount, available);
        uint seedBase = ++_vfxCounter * 2654435761U;

        for (int i = 0; i < spawnCount; i++)
        {
            float angle = ((float)i / spawnCount) * Mathf.Tau + ((seedBase + (uint)i * 4099U) % 100U) * 0.008f;
            float offsetR = splashRadius * (0.14f + ((seedBase + (uint)i * 1301U) % 100U) * 0.0022f);
            float radialSpeed = 1.25f + ((seedBase + (uint)i * 2203U) % 100U) * 0.018f;
            float upSpeed = 1.65f + ((seedBase + (uint)i * 997U) % 100U) * 0.015f;

            // True alpha-blended dark charcoal/soot smoke (not additive!)
            float shade = 0.12f + (i % 3) * 0.04f;
            Color smokeCol = new(shade, shade * 0.92f, shade * 0.88f, 0.84f);
            var mat = new StandardMaterial3D
            {
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = BaseMaterial3D.BlendModeEnum.Mix,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.PerPixel,
                AlbedoColor = smokeCol,
                EmissionEnabled = true,
                Emission = new Color(0.28f, 0.10f, 0.03f),
                EmissionEnergyMultiplier = 0.35f,
                Roughness = 0.95f,
                RenderPriority = 3,
            };

            var meshInst = new MeshInstance3D
            {
                Name = "BombSmokePlume",
                Mesh = _puffMesh,
                MaterialOverride = mat,
                Position = new Vector3(
                    position.X + MathF.Cos(angle) * offsetR,
                    0.42f + (i % 3) * 0.14f,
                    position.Y + MathF.Sin(angle) * offsetR),
                Scale = Vector3.One * 0.55f,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            _vfxContainer.AddChild(meshInst);

            _particles.Add(new NoGoreParticle
            {
                Mesh = meshInst,
                Material = mat,
                Velocity = new Vector3(MathF.Cos(angle) * radialSpeed, upSpeed, MathF.Sin(angle) * radialSpeed),
                AngularVelocity = Vector3.Zero,
                Gravity = -0.85f, // Gentle buoyancy so smoke billows upward
                FloorBounce = 0.0f,
                BaseColor = smokeCol,
                Elapsed = 0.0f,
                Duration = 0.72f + (i % 3) * 0.14f,
                StartScale = 0.55f,
                EndScale = 1.65f,
            });
        }
    }

    private void SpawnBombShrapnelAndEmbers(Vector2 position, float splashRadius)
    {
        if (_vfxContainer == null)
        {
            return;
        }

        _puffMesh ??= new SphereMesh
        {
            Radius = 0.36f,
            Height = 0.72f,
            RadialSegments = 8,
            Rings = 5,
        };
        _shrapnelMesh ??= new BoxMesh { Size = new Vector3(0.14f, 0.09f, 0.11f) };

        uint seedBase = ++_vfxCounter * 2246822519U;

        // 10 fast bouncing hot ember sparks
        int emberCount = Math.Min(10, MaxActiveParticles - _particles.Count);
        for (int i = 0; i < emberCount; i++)
        {
            float angle = ((float)i / emberCount) * Mathf.Tau + ((seedBase + (uint)i * 6151U) % 100U) * 0.01f;
            float speed = 3.8f + ((seedBase + (uint)i * 3571U) % 100U) * 0.042f;
            float vy = 3.2f + ((seedBase + (uint)i * 1993U) % 100U) * 0.035f;

            Color emberCol = (i & 1) == 0
                ? new Color(1.00f, 0.90f, 0.38f, 0.98f)
                : new Color(1.00f, 0.44f, 0.10f, 0.94f);

            var mat = new StandardMaterial3D
            {
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = emberCol,
                RenderPriority = 5,
            };

            var meshInst = new MeshInstance3D
            {
                Name = "BombEmberSpark",
                Mesh = _puffMesh,
                MaterialOverride = mat,
                Position = new Vector3(position.X, 0.45f, position.Y),
                Scale = Vector3.One * 0.26f,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            _vfxContainer.AddChild(meshInst);

            _particles.Add(new NoGoreParticle
            {
                Mesh = meshInst,
                Material = mat,
                Velocity = new Vector3(MathF.Cos(angle) * speed, vy, MathF.Sin(angle) * speed),
                AngularVelocity = Vector3.Zero,
                Gravity = 11.5f,
                FloorBounce = 0.45f,
                BaseColor = emberCol,
                Elapsed = 0.0f,
                Duration = 0.46f + (i % 3) * 0.09f,
                StartScale = 0.26f,
                EndScale = 0.05f,
            });
        }

        // 6 tumbling dark cast-iron shrapnel chunks with glowing hot rims
        int shrapnelCount = Math.Min(6, MaxActiveParticles - _particles.Count);
        for (int i = 0; i < shrapnelCount; i++)
        {
            float angle = ((float)i / shrapnelCount) * Mathf.Tau + 0.28f + ((seedBase + (uint)i * 5113U) % 100U) * 0.008f;
            float speed = 3.2f + ((seedBase + (uint)i * 2719U) % 100U) * 0.032f;
            float vy = 3.8f + ((seedBase + (uint)i * 1559U) % 100U) * 0.030f;

            Color ironCol = new(0.22f, 0.20f, 0.24f, 1.0f);
            var mat = new StandardMaterial3D
            {
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                AlbedoColor = ironCol,
                EmissionEnabled = true,
                Emission = new Color(1.00f, 0.42f, 0.08f),
                EmissionEnergyMultiplier = 1.15f,
                Roughness = 0.55f,
                Metallic = 0.65f,
            };

            var meshInst = new MeshInstance3D
            {
                Name = "BombShrapnel",
                Mesh = _shrapnelMesh,
                MaterialOverride = mat,
                Position = new Vector3(position.X, 0.50f, position.Y),
                Scale = Vector3.One * (0.95f + (i % 3) * 0.20f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            _vfxContainer.AddChild(meshInst);

            _particles.Add(new NoGoreParticle
            {
                Mesh = meshInst,
                Material = mat,
                Velocity = new Vector3(MathF.Cos(angle) * speed, vy, MathF.Sin(angle) * speed),
                AngularVelocity = new Vector3(11.0f + i * 1.5f, 8.0f + i * 2.0f, 13.0f),
                Gravity = 14.0f,
                FloorBounce = 0.38f,
                BaseColor = ironCol,
                Elapsed = 0.0f,
                Duration = 0.55f + (i % 2) * 0.12f,
                StartScale = 1.05f,
                EndScale = 0.45f,
            });
        }
    }

    private void UpdateBombBlasts(float delta)
    {
        for (int i = _bombBlasts.Count - 1; i >= 0; i--)
        {
            BombBlastDome blast = _bombBlasts[i];
            blast.Elapsed += delta;
            float t = Mathf.Clamp(blast.Elapsed / blast.Duration, 0.0f, 1.0f);
            if (t >= 1.0f)
            {
                if (GodotObject.IsInstanceValid(blast.DomeMesh))
                {
                    blast.DomeMesh.QueueFree();
                }

                if (GodotObject.IsInstanceValid(blast.FlashMesh))
                {
                    blast.FlashMesh.QueueFree();
                }

                if (blast.Light != null && GodotObject.IsInstanceValid(blast.Light))
                {
                    blast.Light.QueueFree();
                    _activeExplosionLights = Math.Max(0, _activeExplosionLights - 1);
                }

                _bombBlasts.RemoveAt(i);
                continue;
            }

            // Rapid ease-out expansion of roaring fireball dome + progressive alpha erosion
            float easeOut = 1.0f - MathF.Pow(1.0f - t, 3.0f);
            float domeScale = Mathf.Lerp(blast.StartScale, blast.EndScale, easeOut);
            blast.DomeMesh.Scale = new Vector3(domeScale, domeScale * 0.86f, domeScale);
            blast.DomeMesh.Position = new Vector3(
                blast.DomeMesh.Position.X,
                0.42f + easeOut * 0.32f,
                blast.DomeMesh.Position.Z);

            if (blast.DomeShaderMat != null)
            {
                float erosion = Mathf.Lerp(0.0f, 0.94f, t * t);
                blast.DomeShaderMat.SetShaderParameter("alpha_clip", erosion);
                blast.DomeShaderMat.SetShaderParameter("base_alpha", 1.0f - t * 0.35f);
                blast.DomeShaderMat.SetShaderParameter("emission_strength", Mathf.Lerp(3.2f, 1.2f, t));
            }
            else if (blast.DomeFallbackMat != null)
            {
                blast.DomeFallbackMat.AlbedoColor = new Color(1.00f, 0.56f, 0.14f, (1.0f - t) * 0.90f);
            }

            // Fast blinding white-gold flash core
            float flashT = Mathf.Clamp(blast.Elapsed / blast.FlashDuration, 0.0f, 1.0f);
            if (flashT >= 1.0f)
            {
                blast.FlashMesh.Visible = false;
            }
            else
            {
                float flashScale = Mathf.Lerp(0.35f, blast.EndScale * 0.72f, 1.0f - (1.0f - flashT) * (1.0f - flashT));
                blast.FlashMesh.Scale = Vector3.One * flashScale;
                blast.FlashMat.AlbedoColor = new Color(1.00f, 0.96f, 0.78f, (1.0f - flashT) * 0.95f);
            }

            // Intense blast light decaying cleanly
            if (blast.Light != null)
            {
                float lightDecay = MathF.Pow(1.0f - t, 2.2f);
                blast.Light.LightEnergy = blast.BaseLightEnergy * lightDecay;
            }
        }
    }

    private void UpdateScorchMarks(float delta)
    {
        for (int i = _scorchMarks.Count - 1; i >= 0; i--)
        {
            GroundScorchMark scorch = _scorchMarks[i];
            scorch.Elapsed += delta;
            float t = Mathf.Clamp(scorch.Elapsed / scorch.Duration, 0.0f, 1.0f);
            if (t >= 1.0f)
            {
                if (GodotObject.IsInstanceValid(scorch.Mesh))
                {
                    scorch.Mesh.QueueFree();
                }

                _scorchMarks.RemoveAt(i);
                continue;
            }

            // Glowing embers cool over the first 28% of lifetime; charred soot fades smoothly in the final 45%
            float emberHeat = 1.0f - Mathf.Clamp(t / 0.28f, 0.0f, 1.0f);
            float fadeAlpha = t < 0.55f ? 1.0f : 1.0f - (t - 0.55f) / 0.45f;

            if (scorch.ShaderMat != null)
            {
                scorch.ShaderMat.SetShaderParameter(ParamEmberHeat, emberHeat * emberHeat);
                scorch.ShaderMat.SetShaderParameter(ParamFadeAlpha, fadeAlpha);
            }
            else if (scorch.FallbackMat != null)
            {
                scorch.FallbackMat.AlbedoColor = new Color(0.06f, 0.05f, 0.05f, 0.72f * fadeAlpha);
            }
        }
    }

    private void UpdateShockRings(float delta)
    {
        for (int i = _shockRings.Count - 1; i >= 0; i--)
        {
            NoGoreShockRing ring = _shockRings[i];
            ring.Elapsed += delta;
            float t = Mathf.Clamp(ring.Elapsed / ring.Duration, 0.0f, 1.0f);
            if (t >= 1.0f)
            {
                ring.Mesh.QueueFree();
                _shockRings.RemoveAt(i);
                continue;
            }

            float easeOut = 1.0f - MathF.Pow(1.0f - t, 2.5f);
            float scale = Mathf.Lerp(ring.StartScale, ring.EndScale, easeOut);
            if (ring.ShaderMat != null)
            {
                ring.Mesh.Scale = new Vector3(scale, 1.0f, scale);
                ring.ShaderMat.SetShaderParameter(ParamProgress, t);
            }
            else
            {
                ring.Mesh.Scale = new Vector3(scale, 0.16f, scale);
                if (ring.Material != null)
                {
                    Color c = ring.BaseColor;
                    ring.Material.AlbedoColor = new Color(c.R, c.G, c.B, c.A * (1.0f - t));
                }
            }
        }
    }
}
