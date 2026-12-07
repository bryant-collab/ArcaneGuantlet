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
    private const int MaxActiveExplosionLights = 4;
    private const int MaxActiveScorchMarks = 12;
    private const string FireballShaderPath = "res://assets/shaders/projectile_fireball.gdshader";
    private const string ScorchShaderPath = "res://assets/shaders/bomb_scorch.gdshader";

    private readonly Dictionary<EnemyKind, Texture2D?> _enemyBaseTextures = new();
    private readonly Dictionary<EnemyKind, Texture2D?> _enemyAttackTextures = new();
    private readonly Dictionary<GeneratorKind, PackedScene?> _generatorScenes = new();

    private Node3D? _enemyContainer;
    private Node3D? _generatorContainer;
    private Node3D? _vfxContainer;

    private readonly Dictionary<uint, EnemyVisualEntry> _enemyVisuals = new(64);
    private readonly HashSet<uint> _activeEnemyIds = new(64);
    private readonly List<uint> _staleEnemyIds = new(32);

    private readonly Dictionary<uint, GeneratorVisualEntry> _generatorVisuals = new(24);
    private readonly HashSet<uint> _activeGeneratorIds = new(24);
    private readonly List<uint> _staleGeneratorIds = new(16);

    private readonly List<NoGoreParticle> _particles = new(96);
    private readonly List<NoGoreShockRing> _shockRings = new(16);
    private readonly List<BombBlastDome> _bombBlasts = new(8);
    private readonly List<GroundScorchMark> _scorchMarks = new(12);

    private SphereMesh? _puffMesh;
    private SphereMesh? _blastDomeMesh;
    private BoxMesh? _shrapnelMesh;
    private PlaneMesh? _scorchPlaneMesh;
    private TorusMesh? _tierRingMesh;
    private TorusMesh? _shockRingMesh;
    private CylinderMesh? _fallbackGenMesh;
    private Shader? _fireballShader;
    private Shader? _scorchShader;
    private uint _vfxCounter;
    private int _activeExplosionLights;

    private sealed class EnemyVisualEntry
    {
        public required BillboardActor Actor { get; init; }
        public required EnemyKind Kind { get; init; }
        public int LastTier { get; set; }
        public bool ShowingAttackPose { get; set; }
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
        public required StandardMaterial3D Material { get; init; }
        public Vector3 Velocity { get; set; }
        public Vector3 AngularVelocity { get; init; }
        public float Gravity { get; init; }
        public float FloorBounce { get; init; }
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
        public required StandardMaterial3D Material { get; init; }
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

        PreloadAssets();
    }

    private void PreloadAssets()
    {
        IReadOnlyList<EnemyProfile> enemyProfiles = EnemyData.Profiles;
        for (int i = 0; i < enemyProfiles.Count; i++)
        {
            EnemyProfile profile = enemyProfiles[i];
            _enemyBaseTextures[profile.Kind] = ResourceLoader.Load<Texture2D>(profile.SpritePath);
            if (!string.IsNullOrEmpty(profile.AttackSpritePath))
            {
                _enemyAttackTextures[profile.Kind] = ResourceLoader.Load<Texture2D>(profile.AttackSpritePath);
            }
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

        foreach (GeneratorVisualEntry entry in _generatorVisuals.Values)
        {
            entry.Root.QueueFree();
        }
        _generatorVisuals.Clear();
        _activeGeneratorIds.Clear();
        _staleGeneratorIds.Clear();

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
        UpdateParticles(safeDelta);
        UpdateShockRings(safeDelta);
        UpdateBombBlasts(safeDelta);
        UpdateScorchMarks(safeDelta);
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
                if (_enemyVisuals.TryGetValue(enemyId, out EnemyVisualEntry? entry))
                {
                    entry.Actor.TriggerHitFlash(EnemySystem.EnemyHitFlashDuration);
                }

                Color dustColor = EnemyData.GetProfile(ev.EnemyKind).DeathPuffColor;
                SpawnNoGoreBurst(ev.Position, 0.95f, dustColor, count: 4, speed: 2.2f, startScale: 0.16f, endScale: 0.42f, duration: 0.24f);
                break;
            }

            case SimEventKind.EnemyKilled:
            {
                EnemyProfile profile = EnemyData.GetProfile(ev.EnemyKind);
                bool isReaper = ev.EnemyKind == EnemyKind.Reaper;
                bool isBoneDragon = ev.EnemyKind == EnemyKind.BoneDragon;
                bool isBossOrReaper = isReaper || isBoneDragon;
                SpawnNoGoreBurst(
                    ev.Position,
                    isBoneDragon ? 1.85f : (isReaper ? 1.25f : 0.95f),
                    profile.DeathPuffColor,
                    count: isBoneDragon ? 22 : (isReaper ? 14 : 8),
                    speed: isBoneDragon ? 5.6f : (isReaper ? 4.4f : 3.0f),
                    startScale: isBoneDragon ? 0.36f : (isReaper ? 0.28f : 0.22f),
                    endScale: isBoneDragon ? 1.25f : (isReaper ? 0.85f : 0.62f),
                    duration: isBoneDragon ? 0.62f : (isReaper ? 0.46f : 0.34f));

                if (isBossOrReaper)
                {
                    Color ringColor = isBoneDragon
                        ? new Color(0.46f, 0.98f, 0.72f, 0.94f)
                        : new Color(0.96f, 0.88f, 0.36f, 0.92f);
                    SpawnShockRing(ev.Position, ringColor, isBoneDragon ? 0.9f : 0.5f, isBoneDragon ? 5.8f : 3.6f, isBoneDragon ? 0.52f : 0.38f);
                }

                break;
            }

            case SimEventKind.EnemyVanished:
            {
                EnemyProfile profile = EnemyData.GetProfile(ev.EnemyKind);
                bool isWraith = ev.EnemyKind == EnemyKind.Wraith;
                Color puffColor = ev.EnemyKind switch
                {
                    EnemyKind.Wraith => new Color(0.56f, 0.90f, 1.00f, 0.92f),
                    EnemyKind.Reaper => new Color(0.68f, 0.56f, 0.94f, 0.90f),
                    _ => profile.DeathPuffColor,
                };

                SpawnNoGoreBurst(ev.Position, 1.05f, puffColor, count: 10, speed: 3.4f, startScale: 0.22f, endScale: 0.72f, duration: 0.38f);
                SpawnShockRing(ev.Position, puffColor, 0.35f, isWraith ? 2.2f : 2.8f, 0.30f);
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
                _enemyContainer.AddChild(entry.Actor);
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

            float facingX = profile.SpriteFacesLeft ? -enemy.FacingDirection.X : enemy.FacingDirection.X;
            entry.Actor.SetFacingFromX(facingX);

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
            if (wantsAttackPose != entry.ShowingAttackPose)
            {
                entry.ShowingAttackPose = wantsAttackPose;
                Texture2D? tex = wantsAttackPose
                    && _enemyAttackTextures.TryGetValue(enemy.Kind, out Texture2D? attackTex)
                    && attackTex != null
                    ? attackTex
                    : GetBaseEnemyTexture(enemy.Kind);
                entry.Actor.SetTexture(tex);
            }

            // Status shaders: full Petrify (1.0) for frozen enemies, partial (0.55) for slowed Slime/Bone Dragon.
            float petrifyAmount = enemy.IsPetrified
                ? (profile.IsSlowedByPetrify ? 0.55f : 1.0f)
                : 0.0f;
            entry.Actor.SetPetrify(petrifyAmount);
            entry.Actor.SetVenom(enemy.Venom.IsActive ? 1.0f : 0.0f);
            entry.Actor.SetInvisShimmer(enemy.IsInvisible ? 1.0f : 0.0f);

            // Attack squash-and-stretch lunge for non-frozen attacks.
            if (enemy.AttackPoseTimer > 0.0f && !isFrozenByPetrify)
            {
                Vector3 lungeScale = enemy.Kind == EnemyKind.BoneDragon
                    ? new Vector3(1.06f, 0.97f, 1.0f)
                    : new Vector3(1.12f, 0.92f, 1.0f);
                entry.Actor.SetSquashStretch(lungeScale);
            }
            else
            {
                entry.Actor.SetSquashStretch(Vector3.One);
            }

            if (!isFrozenByPetrify)
            {
                entry.Actor.UpdateWalkAnimation(enemy.WalkTime, enemy.IsMoving, delta);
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
                entry.Actor.QueueFree();
                _enemyVisuals.Remove(staleId);
            }
        }
    }

    private EnemyVisualEntry CreateEnemyVisual(SimEnemyState enemy)
    {
        EnemyProfile profile = EnemyData.GetProfile(enemy.Kind);
        var actor = new BillboardActor
        {
            Name = $"Enemy_{enemy.Kind}_{enemy.Id}",
            Position = new Vector3(enemy.Position.X, 0.0f, enemy.Position.Y),
        };

        actor.Initialize(
            texture: GetBaseEnemyTexture(enemy.Kind),
            heightUnits: profile.VisualHeightUnits,
            shadowRadius: profile.ShadowRadius,
            playerRingColor: null);

        ApplyEnemyTierVisuals(actor, enemy.Tier);

        return new EnemyVisualEntry
        {
            Actor = actor,
            Kind = enemy.Kind,
            LastTier = enemy.Tier,
            ShowingAttackPose = false,
        };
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
        return _enemyBaseTextures.TryGetValue(kind, out Texture2D? tex) ? tex : null;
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

            var mat = new StandardMaterial3D
            {
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = color,
                RenderPriority = 4,
            };

            var meshInstance = new MeshInstance3D
            {
                Name = "NoGorePuff",
                Mesh = _puffMesh,
                MaterialOverride = mat,
                Position = new Vector3(position.X, heightY, position.Y),
                Scale = Vector3.One * startScale,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            _vfxContainer.AddChild(meshInstance);

            _particles.Add(new NoGoreParticle
            {
                Mesh = meshInstance,
                Material = mat,
                Velocity = new Vector3(MathF.Cos(angle) * radialSpeed, vy, MathF.Sin(angle) * radialSpeed),
                Gravity = 5.5f,
                BaseColor = color,
                Elapsed = 0.0f,
                Duration = duration * (0.85f + (i % 3) * 0.12f),
                StartScale = startScale,
                EndScale = endScale,
            });
        }
    }

    private void SpawnShockRing(Vector2 position, Color color, float startScale, float endScale, float duration)
    {
        if (_vfxContainer == null)
        {
            return;
        }

        _shockRingMesh ??= new TorusMesh
        {
            InnerRadius = 0.80f,
            OuterRadius = 1.00f,
            Rings = 24,
            RingSegments = 8,
        };

        var mat = new StandardMaterial3D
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

        var meshInstance = new MeshInstance3D
        {
            Name = "NoGoreShockRing",
            Mesh = _shockRingMesh,
            MaterialOverride = mat,
            Position = new Vector3(position.X, 0.14f, position.Y),
            Scale = new Vector3(startScale, 0.16f, startScale),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _vfxContainer.AddChild(meshInstance);

        _shockRings.Add(new NoGoreShockRing
        {
            Mesh = meshInstance,
            Material = mat,
            BaseColor = color,
            Elapsed = 0.0f,
            Duration = duration,
            StartScale = startScale,
            EndScale = endScale,
        });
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
            if (p.AngularVelocity != Vector3.Zero)
            {
                p.Mesh.Rotation += p.AngularVelocity * delta;
            }

            float scale = Mathf.Lerp(p.StartScale, p.EndScale, t);
            p.Mesh.Scale = Vector3.One * scale;

            Color c = p.BaseColor;
            p.Material.AlbedoColor = new Color(c.R, c.G, c.B, c.A * (1.0f - t));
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
                scorch.ShaderMat.SetShaderParameter("ember_heat", emberHeat * emberHeat);
                scorch.ShaderMat.SetShaderParameter("fade_alpha", fadeAlpha);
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

            float easeOut = 1.0f - (1.0f - t) * (1.0f - t);
            float scale = Mathf.Lerp(ring.StartScale, ring.EndScale, easeOut);
            ring.Mesh.Scale = new Vector3(scale, 0.16f, scale);

            Color c = ring.BaseColor;
            ring.Material.AlbedoColor = new Color(c.R, c.G, c.B, c.A * (1.0f - t));
        }
    }
}
