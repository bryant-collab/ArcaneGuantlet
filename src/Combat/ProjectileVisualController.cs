using System;
using System.Collections.Generic;
using ArcaneGuantlet.Entities;
using Godot;

namespace ArcaneGuantlet.Combat;

/// <summary>
/// Purely visual Node3D presentation manager for all active projectiles, dynamic ribbon trails,
/// shedding flight motes, dynamic projectile point lights, and tailored no-gore impact VFX.
/// Contains zero gameplay simulation logic.
/// </summary>
public partial class ProjectileVisualController : Node3D
{
    public const float ProjectileBaseHeightY = 0.96f;

    private const string FireballShaderPath = "res://assets/shaders/projectile_fireball.gdshader";
    private const string StoneShaderPath = "res://assets/shaders/projectile_stone.gdshader";
    private const string StarlightShaderPath = "res://assets/shaders/projectile_starlight.gdshader";
    private const string TrailShaderPath = "res://assets/shaders/projectile_trail.gdshader";
    private const string ShockwaveShaderPath = "res://assets/shaders/vfx_shockwave_ring.gdshader";
    private const string ImpactSpriteShaderPath = "res://assets/shaders/vfx_impact_sprite.gdshader";
    private const string SmokePuffShaderPath = "res://assets/shaders/vfx_smoke_puff.gdshader";

    private const int MaxActiveParticles = 120;
    private const int MaxActiveProjectileLights = 4;
    private const float TrailSampleMinDistSq = 0.015f;

    private static readonly StringName ParamProgress = new("progress");

    private Node3D? _projectileContainer;
    private Node3D? _trailContainer;
    private Node3D? _vfxContainer;

    private Shader? _fireballShader;
    private Shader? _stoneShader;
    private Shader? _starlightShader;
    private Shader? _trailShader;
    private Shader? _shockwaveShader;
    private Shader? _impactSpriteShader;
    private Shader? _smokePuffShader;

    private readonly Dictionary<uint, ProjectileVisualEntry> _projectileVisuals = new(64);
    private readonly HashSet<uint> _activeProjectileIds = new(64);
    private readonly List<uint> _staleProjectileIds = new(32);

    private readonly Dictionary<ProjectileKind, ProjectileVisualPart[]> _partCache = new();
    private readonly Dictionary<ProjectileKind, TrailStyle> _trailStyles = new();
    private readonly Dictionary<ProjectileKind, ShaderMaterial> _trailMaterialCache = new();
    private readonly Dictionary<ProjectileKind, Stack<ProjectileVisualEntry>> _projectilePool = new();
    private readonly Stack<PooledTrail> _trailPool = new(32);

    private readonly List<FadingTrail> _fadingTrails = new(32);
    private readonly List<VfxParticle> _particles = new(96);
    private readonly List<ImpactFlash> _flashes = new(24);
    private readonly List<SplashRing> _splashRings = new(12);

    private SphereMesh? _moteSphereMesh;
    private ArrayMesh? _rockChipMesh;
    private QuadMesh? _billboardQuadMesh;
    private PlaneMesh? _ringPlaneMesh;
    private SphereMesh? _impactFlashMesh;
    private TorusMesh? _splashRingMesh;
    private ArrayMesh? _tuskSpearheadMesh;
    private ArrayMesh? _stoneShardMesh;
    private ArrayMesh? _daggerBladeMesh;
    private ArrayMesh? _starlightLanceMesh;
    private ArrayMesh? _starSparkMesh;

    private uint _vfxCounter;
    private int _activeLightCount;

    private readonly record struct ProjectileVisualPart(
        Mesh Mesh,
        Material Material,
        Vector3 Position,
        Vector3 Rotation,
        Vector3 Scale,
        bool IsOrbitPart = false,
        bool IsOuterFlame = false);

    private readonly record struct TrailStyle(
        bool Enabled,
        int MaxPoints,
        float HalfWidth,
        float PointLifetime,
        Color HeadColor,
        Color TailColor,
        float Intensity,
        float ScrollSpeed,
        float StreakFreq);

    private readonly record struct TrailPoint(Vector3 Position, float Age);

    private sealed class PooledTrail
    {
        public required MeshInstance3D MeshInstance { get; init; }
        public required ImmediateMesh ImmediateMesh { get; init; }
        public required List<TrailPoint> Points { get; init; }
    }

    private sealed class ProjectileVisualEntry
    {
        public required Node3D Root { get; init; }
        public required Node3D BodyPivot { get; init; }
        public Node3D? OrbitPivot { get; init; }
        public MeshInstance3D? OuterFlameMesh { get; init; }
        public OmniLight3D? Light { get; set; }
        public float BaseLightEnergy { get; set; }
        public required ProjectileKind Kind { get; init; }
        public float SpinPhase { get; set; }
        public float MoteTimer { get; set; }

        // Dynamic world-space ribbon trail
        public MeshInstance3D? TrailMeshInstance { get; set; }
        public ImmediateMesh? TrailImmediateMesh { get; set; }
        public ShaderMaterial? TrailMaterial { get; set; }
        public List<TrailPoint>? TrailPoints { get; set; }
        public TrailStyle TrailStyle { get; init; }
    }

    private sealed class FadingTrail
    {
        public required MeshInstance3D MeshInstance { get; init; }
        public required ImmediateMesh ImmediateMesh { get; init; }
        public required List<TrailPoint> Points { get; init; }
        public required TrailStyle Style { get; init; }
        public float Elapsed { get; set; }
        public float Duration { get; init; }
    }

    private sealed class VfxParticle
    {
        public required MeshInstance3D Mesh { get; init; }
        public StandardMaterial3D? Material { get; init; }
        public ShaderMaterial? ShaderMat { get; init; }
        public Vector3 Velocity { get; set; }
        public Vector3 AngularVelocity { get; init; }
        public float Gravity { get; init; }
        public float Drag { get; init; }
        public Color BaseColor { get; init; }
        public float Elapsed { get; set; }
        public float Duration { get; init; }
        public float StartScale { get; init; }
        public float EndScale { get; init; }
    }

    private sealed class ImpactFlash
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

    private sealed class SplashRing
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
        _projectileContainer = new Node3D { Name = "Projectiles" };
        AddChild(_projectileContainer);

        _trailContainer = new Node3D { Name = "ProjectileTrails" };
        AddChild(_trailContainer);

        _vfxContainer = new Node3D { Name = "ProjectileVfx" };
        AddChild(_vfxContainer);

        _fireballShader = ResourceLoader.Load<Shader>(FireballShaderPath);
        _stoneShader = ResourceLoader.Load<Shader>(StoneShaderPath);
        _starlightShader = ResourceLoader.Load<Shader>(StarlightShaderPath);
        _trailShader = ResourceLoader.Load<Shader>(TrailShaderPath);
        _shockwaveShader = ResourceLoader.Load<Shader>(ShockwaveShaderPath);
        _impactSpriteShader = ResourceLoader.Load<Shader>(ImpactSpriteShaderPath);
        _smokePuffShader = ResourceLoader.Load<Shader>(SmokePuffShaderPath);

        InitTrailStyles();
    }

    /// <summary>
    /// Clears all active projectile visuals, trails, and transient impact VFX (e.g. on floor load/reset).
    /// </summary>
    public void ClearAll()
    {
        foreach (ProjectileVisualEntry entry in _projectileVisuals.Values)
        {
            if (entry.Light != null)
            {
                _activeLightCount = Math.Max(0, _activeLightCount - 1);
            }

            if (entry.TrailMeshInstance != null && GodotObject.IsInstanceValid(entry.TrailMeshInstance))
            {
                entry.TrailMeshInstance.QueueFree();
            }

            if (GodotObject.IsInstanceValid(entry.Root))
            {
                entry.Root.QueueFree();
            }
        }

        _projectileVisuals.Clear();

        foreach (Stack<ProjectileVisualEntry> pool in _projectilePool.Values)
        {
            while (pool.Count > 0)
            {
                ProjectileVisualEntry pooled = pool.Pop();
                if (GodotObject.IsInstanceValid(pooled.Root))
                {
                    pooled.Root.QueueFree();
                }
            }
        }

        _projectilePool.Clear();
        _activeLightCount = 0;

        for (int i = 0; i < _fadingTrails.Count; i++)
        {
            if (GodotObject.IsInstanceValid(_fadingTrails[i].MeshInstance))
            {
                _fadingTrails[i].MeshInstance.QueueFree();
            }
        }

        _fadingTrails.Clear();

        while (_trailPool.Count > 0)
        {
            PooledTrail pt = _trailPool.Pop();
            if (GodotObject.IsInstanceValid(pt.MeshInstance))
            {
                pt.MeshInstance.QueueFree();
            }
        }

        for (int i = 0; i < _particles.Count; i++)
        {
            if (GodotObject.IsInstanceValid(_particles[i].Mesh))
            {
                _particles[i].Mesh.QueueFree();
            }
        }

        _particles.Clear();

        for (int i = 0; i < _flashes.Count; i++)
        {
            if (GodotObject.IsInstanceValid(_flashes[i].Mesh))
            {
                _flashes[i].Mesh.QueueFree();
            }
        }

        _flashes.Clear();

        for (int i = 0; i < _splashRings.Count; i++)
        {
            if (GodotObject.IsInstanceValid(_splashRings[i].Mesh))
            {
                _splashRings[i].Mesh.QueueFree();
            }
        }

        _splashRings.Clear();
    }

    /// <summary>
    /// Synchronizes all active projectile meshes, animations, trails, and transient VFX.
    /// </summary>
    public void SyncProjectiles(IReadOnlyList<SimProjectile> projectiles, float alpha, float delta)
    {
        if (_projectileContainer == null)
        {
            return;
        }

        float dt = MathF.Max(0.0f, delta);
        _activeProjectileIds.Clear();

        for (int i = 0; i < projectiles.Count; i++)
        {
            SimProjectile proj = projectiles[i];
            if (!proj.IsActive)
            {
                continue;
            }

            _activeProjectileIds.Add(proj.Id);

            Vector2 interpPos = proj.PrevPosition.Lerp(proj.Position, alpha);
            float interpHeight = Mathf.Lerp(proj.PrevHeight, proj.Height, alpha);
            float baseY = proj.IsLobbed ? 0.26f : ProjectileBaseHeightY;
            Vector3 worldPos = new(interpPos.X, baseY + interpHeight, interpPos.Y);

            if (!_projectileVisuals.TryGetValue(proj.Id, out ProjectileVisualEntry? entry))
            {
                entry = AcquireProjectileVisual(proj.Kind, worldPos);
                _projectileVisuals[proj.Id] = entry;
                if (proj.Kind == ProjectileKind.StarlightBolt)
                {
                    // Crisp lunar wand-cast starburst glint when a Starlight Bolt launches
                    SpawnFlash(worldPos, new Color(0.68f, 1.00f, 0.98f, 0.78f), 0.16f, 0.56f, 0.09f);
                }
            }

            entry.Root.Position = worldPos;
            UpdateProjectileAnimation(entry, proj, dt);
            UpdateProjectileTrail(entry, worldPos, dt);
            UpdateFlightMotes(entry, proj, worldPos, dt);
        }

        _staleProjectileIds.Clear();
        foreach (uint id in _projectileVisuals.Keys)
        {
            if (!_activeProjectileIds.Contains(id))
            {
                _staleProjectileIds.Add(id);
            }
        }

        for (int i = 0; i < _staleProjectileIds.Count; i++)
        {
            uint staleId = _staleProjectileIds[i];
            if (_projectileVisuals.TryGetValue(staleId, out ProjectileVisualEntry? entry))
            {
                ReleaseProjectileVisual(entry);
                _projectileVisuals.Remove(staleId);
            }
        }

        UpdateFadingTrails(dt);
        UpdateParticles(dt);
        UpdateFlashes(dt);
        UpdateSplashRings(dt);
    }

    /// <summary>
    /// Spawns tailored, no-gore impact VFX for a projectile hit or wall collision.
    /// </summary>
    public void SpawnImpactEffect(ProjectileKind kind, Vector2 position)
    {
        if (_vfxContainer == null)
        {
            return;
        }

        Vector3 impactPos = new(position.X, ProjectileBaseHeightY, position.Y);
        Color impactColor = GetProjectileImpactColor(kind);

        switch (kind)
        {
            case ProjectileKind.TuskSpear:
                SpawnFlash(impactPos, impactColor, 0.35f, 0.95f, 0.13f);
                SpawnBurstParticles(
                    impactPos,
                    count: 6,
                    colorA: new Color(0.95f, 0.88f, 0.72f, 0.95f),
                    colorB: new Color(1.00f, 0.42f, 0.16f, 0.92f),
                    minSpeed: 2.6f,
                    maxSpeed: 5.8f,
                    upBias: 2.0f,
                    gravity: 9.5f,
                    duration: 0.26f,
                    startScale: 0.72f,
                    endScale: 0.12f,
                    useChips: true);
                break;

            case ProjectileKind.StoneShard:
                // Crisp rock shatter: starburst glint + single thin arcane-dust shockwave + tumbling granite chips + soft stone dust
                SpawnFlash(impactPos, new Color(0.68f, 0.86f, 1.00f, 0.92f), 0.36f, 0.96f, 0.13f);
                SpawnSplashRing(position, new Color(0.46f, 0.78f, 1.00f, 0.78f), 0.88f, 0.22f, ringThickness: 0.11f, noiseStrength: 0.50f);
                SpawnBurstParticles(
                    impactPos,
                    count: 8,
                    colorA: new Color(0.38f, 0.40f, 0.44f, 1.00f),
                    colorB: new Color(0.58f, 0.60f, 0.64f, 1.00f),
                    minSpeed: 2.4f,
                    maxSpeed: 5.6f,
                    upBias: 3.0f,
                    gravity: 14.5f,
                    duration: 0.38f,
                    startScale: 0.92f,
                    endScale: 0.24f,
                    useChips: true);
                SpawnBurstParticles(
                    impactPos,
                    count: 6,
                    colorA: new Color(0.76f, 0.90f, 1.00f, 0.92f),
                    colorB: new Color(0.34f, 0.76f, 1.00f, 0.90f),
                    minSpeed: 1.8f,
                    maxSpeed: 4.4f,
                    upBias: 2.0f,
                    gravity: 2.0f,
                    duration: 0.26f,
                    startScale: 0.26f,
                    endScale: 0.04f,
                    useChips: false);
                SpawnSmokePuffs(impactPos, count: 2, smokeColor: new Color(0.54f, 0.56f, 0.60f, 0.48f), emberColor: new Color(0.36f, 0.72f, 1.00f, 1.0f), emberStrength: 0.25f, duration: 0.36f);
                break;

            case ProjectileKind.Fireball:
                SpawnFlash(impactPos, new Color(1.00f, 0.86f, 0.42f, 0.98f), 0.55f, 1.55f, 0.16f);
                SpawnSplashRing(position, impactColor, HeroData.Malachar.ShotSplashRadius, 0.28f, ringThickness: 0.14f, noiseStrength: 0.62f);
                SpawnBurstParticles(
                    impactPos,
                    count: 14,
                    colorA: new Color(1.00f, 0.92f, 0.44f, 0.96f),
                    colorB: new Color(1.00f, 0.38f, 0.08f, 0.92f),
                    minSpeed: 3.2f,
                    maxSpeed: 7.4f,
                    upBias: 2.4f,
                    gravity: 6.5f,
                    duration: 0.34f,
                    startScale: 0.30f,
                    endScale: 0.04f,
                    useChips: false);
                SpawnSmokePuffs(impactPos, count: 3, smokeColor: new Color(0.14f, 0.12f, 0.12f, 0.68f), emberColor: new Color(0.95f, 0.36f, 0.08f, 1.0f), emberStrength: 0.55f, duration: 0.44f);
                break;

            case ProjectileKind.ImpTurretBolt:
                SpawnFlash(impactPos, impactColor, 0.32f, 0.92f, 0.13f);
                SpawnBurstParticles(
                    impactPos,
                    count: 7,
                    colorA: new Color(1.00f, 0.88f, 0.34f, 0.95f),
                    colorB: new Color(1.00f, 0.42f, 0.08f, 0.90f),
                    minSpeed: 2.2f,
                    maxSpeed: 5.0f,
                    upBias: 1.8f,
                    gravity: 6.0f,
                    duration: 0.24f,
                    startScale: 0.24f,
                    endScale: 0.04f,
                    useChips: false);
                break;

            case ProjectileKind.ImpFelBolt:
                SpawnFlash(impactPos, new Color(0.62f, 1.00f, 0.40f, 0.94f), 0.24f, 0.68f, 0.11f);
                SpawnBurstParticles(
                    impactPos,
                    count: 6,
                    colorA: new Color(0.70f, 1.00f, 0.42f, 0.95f),
                    colorB: new Color(0.14f, 0.88f, 0.24f, 0.90f),
                    minSpeed: 1.8f,
                    maxSpeed: 4.2f,
                    upBias: 1.6f,
                    gravity: 5.0f,
                    duration: 0.22f,
                    startScale: 0.20f,
                    endScale: 0.03f,
                    useChips: false);
                break;

            case ProjectileKind.PoisonedDagger:
                SpawnFlash(impactPos, impactColor, 0.30f, 0.84f, 0.12f);
                SpawnBurstParticles(
                    impactPos,
                    count: 8,
                    colorA: new Color(0.46f, 1.00f, 0.52f, 0.95f),
                    colorB: new Color(0.16f, 0.78f, 0.26f, 0.88f),
                    minSpeed: 1.8f,
                    maxSpeed: 4.4f,
                    upBias: 2.2f,
                    gravity: 2.4f,
                    duration: 0.30f,
                    startScale: 0.24f,
                    endScale: 0.04f,
                    useChips: false);
                break;

            case ProjectileKind.StarlightBolt:
                // Celestial starburst glint + delicate moonlight ripple ring + two-layer fairy dust burst
                SpawnFlash(impactPos, new Color(0.76f, 1.00f, 0.99f, 0.96f), 0.34f, 1.08f, 0.15f);
                SpawnSplashRing(
                    position,
                    new Color(0.36f, 0.96f, 0.94f, 0.80f),
                    splashRadius: 0.78f,
                    duration: 0.24f,
                    ringThickness: 0.09f,
                    noiseStrength: 0.34f);
                SpawnBurstParticles(
                    impactPos,
                    count: 8,
                    colorA: new Color(0.92f, 1.00f, 1.00f, 0.98f),
                    colorB: new Color(0.30f, 0.96f, 0.94f, 0.92f),
                    minSpeed: 2.0f,
                    maxSpeed: 4.8f,
                    upBias: 2.2f,
                    gravity: 1.4f,
                    duration: 0.30f,
                    startScale: 0.26f,
                    endScale: 0.03f,
                    useChips: false);
                SpawnBurstParticles(
                    impactPos,
                    count: 6,
                    colorA: new Color(0.68f, 0.96f, 1.00f, 0.86f),
                    colorB: new Color(0.16f, 0.78f, 0.92f, 0.80f),
                    minSpeed: 0.8f,
                    maxSpeed: 2.4f,
                    upBias: 2.6f,
                    gravity: -0.6f,
                    duration: 0.44f,
                    startScale: 0.20f,
                    endScale: 0.02f,
                    useChips: false);
                break;

            case ProjectileKind.GoblinBomb:
                // Full multi-layered blast VFX is handled by EnemyVisualController on SimEventKind.BombExploded.
                break;

            default:
                SpawnFlash(impactPos, impactColor, 0.28f, 0.78f, 0.13f);
                break;
        }
    }

    /// <summary>
    /// Spawns a luminous moonlight-cyan sparkle pulse when Mythic's Starlight Bolt transfers
    /// Magic or Stamina to a teammate.
    /// </summary>
    public void SpawnAllyTransferEffect(Vector2 position, bool isMagic)
    {
        if (_vfxContainer == null)
        {
            return;
        }

        Color primaryColor = isMagic
            ? new Color(0.36f, 0.96f, 1.00f, 0.94f)
            : new Color(0.38f, 1.00f, 0.80f, 0.94f);
        Color accentColor = isMagic
            ? new Color(0.84f, 0.98f, 1.00f, 0.96f)
            : new Color(0.86f, 1.00f, 0.92f, 0.96f);

        Vector3 pulsePos = new(position.X, ProjectileBaseHeightY + 0.14f, position.Y);
        SpawnFlash(pulsePos, accentColor, 0.34f, 1.12f, 0.18f);
        SpawnSplashRing(
            position,
            primaryColor,
            splashRadius: 1.05f,
            duration: 0.34f,
            ringThickness: 0.11f,
            noiseStrength: 0.28f);

        // Rising ring of twinkling starlight motes around the infused ally
        const int moteCount = 10;
        for (int i = 0; i < moteCount; i++)
        {
            if (_particles.Count >= MaxActiveParticles)
            {
                break;
            }

            uint seed = ++_vfxCounter;
            float angle = (Mathf.Tau / moteCount) * i + (seed % 7) * 0.08f;
            float ringRadius = 0.28f + ((seed * 19) % 100) / 100.0f * 0.24f;
            Vector3 offset = new(MathF.Cos(angle) * ringRadius, -0.35f + (i % 3) * 0.22f, MathF.Sin(angle) * ringRadius);
            Vector3 vel = new(MathF.Cos(angle) * 0.85f, 1.85f + ((seed * 13) % 100) / 100.0f * 1.15f, MathF.Sin(angle) * 0.85f);

            SpawnSingleParticle(
                pulsePos + offset,
                velocity: vel,
                angularVelocity: Vector3.Zero,
                gravity: -1.2f,
                color: (i & 1) == 0 ? accentColor : primaryColor,
                duration: 0.38f + (i % 3) * 0.06f,
                startScale: (i % 3) == 0 ? 0.34f : 0.22f,
                endScale: 0.03f,
                useChip: false,
                spriteMode: (i % 3) == 0 ? 0.0f : 2.0f);
        }
    }

    public static Color GetProjectileImpactColor(ProjectileKind kind)
    {
        return kind switch
        {
            ProjectileKind.TuskSpear => new Color(1.00f, 0.62f, 0.32f, 0.88f),
            ProjectileKind.StoneShard => new Color(0.56f, 0.84f, 1.00f, 0.88f),
            ProjectileKind.Fireball => new Color(1.00f, 0.48f, 0.12f, 0.94f),
            ProjectileKind.ImpTurretBolt => new Color(1.00f, 0.60f, 0.16f, 0.90f),
            ProjectileKind.ImpFelBolt => new Color(0.28f, 0.98f, 0.34f, 0.92f),
            ProjectileKind.PoisonedDagger => new Color(0.34f, 0.98f, 0.44f, 0.90f),
            ProjectileKind.EnemyFireball => new Color(1.00f, 0.42f, 0.10f, 0.92f),
            ProjectileKind.GoblinBomb => new Color(1.00f, 0.68f, 0.20f, 0.92f),
            ProjectileKind.EnemyHexBolt => new Color(0.76f, 0.36f, 1.00f, 0.92f),
            ProjectileKind.DragonBreath => new Color(0.48f, 0.98f, 0.72f, 0.94f),
            ProjectileKind.StarlightBolt => new Color(0.40f, 0.98f, 0.95f, 0.94f),
            _ => new Color(0.95f, 0.92f, 0.85f, 0.82f),
        };
    }

    private void InitTrailStyles()
    {
        _trailStyles[ProjectileKind.TuskSpear] = new TrailStyle(
            Enabled: true,
            MaxPoints: 10,
            HalfWidth: 0.11f,
            PointLifetime: 0.15f,
            HeadColor: new Color(1.00f, 0.56f, 0.28f, 0.68f),
            TailColor: new Color(0.88f, 0.14f, 0.08f, 0.00f),
            Intensity: 1.55f,
            ScrollSpeed: 8.5f,
            StreakFreq: 5.0f);

        _trailStyles[ProjectileKind.StoneShard] = new TrailStyle(
            Enabled: true,
            MaxPoints: 11,
            HalfWidth: 0.16f,
            PointLifetime: 0.17f,
            HeadColor: new Color(0.56f, 0.68f, 0.86f, 0.74f),
            TailColor: new Color(0.28f, 0.33f, 0.42f, 0.00f),
            Intensity: 1.48f,
            ScrollSpeed: 7.5f,
            StreakFreq: 5.5f);

        _trailStyles[ProjectileKind.Fireball] = new TrailStyle(
            Enabled: true,
            MaxPoints: 14,
            HalfWidth: 0.24f,
            PointLifetime: 0.22f,
            HeadColor: new Color(1.00f, 0.88f, 0.36f, 0.92f),
            TailColor: new Color(0.92f, 0.18f, 0.02f, 0.00f),
            Intensity: 2.15f,
            ScrollSpeed: 10.5f,
            StreakFreq: 7.5f);

        _trailStyles[ProjectileKind.ImpTurretBolt] = new TrailStyle(
            Enabled: true,
            MaxPoints: 10,
            HalfWidth: 0.15f,
            PointLifetime: 0.16f,
            HeadColor: new Color(1.00f, 0.84f, 0.28f, 0.86f),
            TailColor: new Color(0.95f, 0.28f, 0.04f, 0.00f),
            Intensity: 1.90f,
            ScrollSpeed: 9.5f,
            StreakFreq: 6.5f);

        _trailStyles[ProjectileKind.ImpFelBolt] = new TrailStyle(
            Enabled: true,
            MaxPoints: 9,
            HalfWidth: 0.10f,
            PointLifetime: 0.14f,
            HeadColor: new Color(0.56f, 1.00f, 0.38f, 0.88f),
            TailColor: new Color(0.06f, 0.64f, 0.16f, 0.00f),
            Intensity: 1.85f,
            ScrollSpeed: 10.5f,
            StreakFreq: 7.0f);

        _trailStyles[ProjectileKind.PoisonedDagger] = new TrailStyle(
            Enabled: true,
            MaxPoints: 12,
            HalfWidth: 0.10f,
            PointLifetime: 0.14f,
            HeadColor: new Color(0.46f, 1.00f, 0.56f, 0.86f),
            TailColor: new Color(0.08f, 0.62f, 0.18f, 0.00f),
            Intensity: 1.95f,
            ScrollSpeed: 12.0f,
            StreakFreq: 8.5f);

        _trailStyles[ProjectileKind.StarlightBolt] = new TrailStyle(
            Enabled: true,
            MaxPoints: 14,
            HalfWidth: 0.14f,
            PointLifetime: 0.20f,
            HeadColor: new Color(0.84f, 1.00f, 0.99f, 0.94f),
            TailColor: new Color(0.12f, 0.68f, 0.92f, 0.00f),
            Intensity: 2.25f,
            ScrollSpeed: 12.5f,
            StreakFreq: 9.0f);
    }

    private ProjectileVisualEntry AcquireProjectileVisual(ProjectileKind kind, Vector3 initialPos)
    {
        if (_projectilePool.TryGetValue(kind, out Stack<ProjectileVisualEntry>? pool) && pool.Count > 0)
        {
            ProjectileVisualEntry reused = pool.Pop();
            if (GodotObject.IsInstanceValid(reused.Root))
            {
                reused.Root.Position = initialPos;
                reused.Root.Visible = true;
                reused.SpinPhase = 0.0f;
                reused.MoteTimer = 0.0f;
                if (reused.Light != null)
                {
                    if (_activeLightCount < MaxActiveProjectileLights)
                    {
                        reused.Light.Visible = true;
                        reused.Light.LightEnergy = reused.BaseLightEnergy;
                        _activeLightCount++;
                    }
                    else
                    {
                        reused.Light.Visible = false;
                    }
                }

                AttachTrailToEntry(reused, kind, initialPos);
                return reused;
            }
        }

        ProjectileVisualEntry created = CreateProjectileVisual(kind, initialPos);
        _projectileContainer?.AddChild(created.Root);
        return created;
    }

    private void ReleaseProjectileVisual(ProjectileVisualEntry entry)
    {
        if (entry.Light != null && entry.Light.Visible)
        {
            entry.Light.Visible = false;
            _activeLightCount = Math.Max(0, _activeLightCount - 1);
        }

        DetachTrailForFadeOut(entry);

        if (!GodotObject.IsInstanceValid(entry.Root))
        {
            return;
        }

        entry.Root.Visible = false;
        if (!_projectilePool.TryGetValue(entry.Kind, out Stack<ProjectileVisualEntry>? pool))
        {
            pool = new Stack<ProjectileVisualEntry>(16);
            _projectilePool[entry.Kind] = pool;
        }

        if (pool.Count < 32)
        {
            pool.Push(entry);
        }
        else
        {
            entry.Root.QueueFree();
        }
    }

    private ShaderMaterial? GetOrCreateTrailMaterial(ProjectileKind kind, TrailStyle style)
    {
        if (_trailMaterialCache.TryGetValue(kind, out ShaderMaterial? cached))
        {
            return cached;
        }

        ShaderMaterial? mat = CreateTrailMaterial(style);
        if (mat != null)
        {
            _trailMaterialCache[kind] = mat;
        }

        return mat;
    }

    private void AttachTrailToEntry(ProjectileVisualEntry entry, ProjectileKind kind, Vector3 initialPos)
    {
        TrailStyle trailStyle = _trailStyles.TryGetValue(kind, out TrailStyle style) ? style : default;
        if (!trailStyle.Enabled || _trailContainer == null)
        {
            entry.TrailMeshInstance = null;
            entry.TrailImmediateMesh = null;
            entry.TrailMaterial = null;
            entry.TrailPoints = null;
            return;
        }

        ShaderMaterial? trailMat = GetOrCreateTrailMaterial(kind, trailStyle);
        if (_trailPool.Count > 0)
        {
            PooledTrail reused = _trailPool.Pop();
            if (GodotObject.IsInstanceValid(reused.MeshInstance))
            {
                reused.ImmediateMesh.ClearSurfaces();
                reused.MeshInstance.MaterialOverride = trailMat;
                reused.MeshInstance.Visible = true;
                reused.Points.Clear();
                reused.Points.Add(new TrailPoint(initialPos, 0.0f));
                entry.TrailMeshInstance = reused.MeshInstance;
                entry.TrailImmediateMesh = reused.ImmediateMesh;
                entry.TrailMaterial = trailMat;
                entry.TrailPoints = reused.Points;
                return;
            }
        }

        var trailImmediate = new ImmediateMesh();
        var trailMeshInst = new MeshInstance3D
        {
            Name = $"Trail_{kind}",
            Mesh = trailImmediate,
            MaterialOverride = trailMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _trailContainer.AddChild(trailMeshInst);

        var trailPoints = new List<TrailPoint>(trailStyle.MaxPoints + 2)
        {
            new(initialPos, 0.0f),
        };

        entry.TrailMeshInstance = trailMeshInst;
        entry.TrailImmediateMesh = trailImmediate;
        entry.TrailMaterial = trailMat;
        entry.TrailPoints = trailPoints;
    }

    private void ReleaseTrail(MeshInstance3D meshInst, ImmediateMesh immediateMesh, List<TrailPoint> points)
    {
        if (!GodotObject.IsInstanceValid(meshInst))
        {
            return;
        }

        immediateMesh.ClearSurfaces();
        points.Clear();
        meshInst.Visible = false;
        if (_trailPool.Count < 48)
        {
            _trailPool.Push(new PooledTrail
            {
                MeshInstance = meshInst,
                ImmediateMesh = immediateMesh,
                Points = points,
            });
        }
        else
        {
            meshInst.QueueFree();
        }
    }

    private ProjectileVisualEntry CreateProjectileVisual(ProjectileKind kind, Vector3 initialPos)
    {
        var root = new Node3D
        {
            Name = $"Proj_{kind}",
            Position = initialPos,
        };

        var bodyPivot = new Node3D { Name = "BodyPivot" };
        root.AddChild(bodyPivot);

        Node3D? orbitPivot = null;
        MeshInstance3D? outerFlameMesh = null;

        ProjectileVisualPart[] parts = GetOrCreateProjectileParts(kind);
        for (int i = 0; i < parts.Length; i++)
        {
            ProjectileVisualPart part = parts[i];
            var meshInst = new MeshInstance3D
            {
                Mesh = part.Mesh,
                MaterialOverride = part.Material,
                Position = part.Position,
                Rotation = part.Rotation,
                Scale = part.Scale,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };

            if (part.IsOrbitPart)
            {
                if (orbitPivot == null)
                {
                    orbitPivot = new Node3D { Name = "OrbitPivot" };
                    root.AddChild(orbitPivot);
                }

                orbitPivot.AddChild(meshInst);
            }
            else
            {
                bodyPivot.AddChild(meshInst);
                if (part.IsOuterFlame)
                {
                    outerFlameMesh = meshInst;
                }
            }
        }

        OmniLight3D? light = TryCreateProjectileLight(kind, out float baseLightEnergy);
        if (light != null)
        {
            root.AddChild(light);
        }

        TrailStyle trailStyle = _trailStyles.TryGetValue(kind, out TrailStyle style) ? style : default;
        var entry = new ProjectileVisualEntry
        {
            Root = root,
            BodyPivot = bodyPivot,
            OrbitPivot = orbitPivot,
            OuterFlameMesh = outerFlameMesh,
            Light = light,
            BaseLightEnergy = baseLightEnergy,
            Kind = kind,
            TrailStyle = trailStyle,
        };

        AttachTrailToEntry(entry, kind, initialPos);
        return entry;
    }

    private OmniLight3D? TryCreateProjectileLight(ProjectileKind kind, out float baseEnergy)
    {
        baseEnergy = 0.0f;
        if (_activeLightCount >= MaxActiveProjectileLights)
        {
            return null;
        }

        Color color;
        float range;
        switch (kind)
        {
            case ProjectileKind.Fireball:
                color = new Color(1.00f, 0.56f, 0.16f);
                range = 4.6f;
                baseEnergy = 1.55f;
                break;

            case ProjectileKind.ImpTurretBolt:
                color = new Color(1.00f, 0.64f, 0.18f);
                range = 3.2f;
                baseEnergy = 0.95f;
                break;

            case ProjectileKind.ImpFelBolt:
                color = new Color(0.24f, 0.98f, 0.32f);
                range = 2.4f;
                baseEnergy = 0.72f;
                break;

            case ProjectileKind.StoneShard:
                color = new Color(0.32f, 0.62f, 1.00f);
                range = 2.8f;
                baseEnergy = 0.65f;
                break;

            case ProjectileKind.PoisonedDagger:
                color = new Color(0.30f, 0.98f, 0.44f);
                range = 2.6f;
                baseEnergy = 0.68f;
                break;

            case ProjectileKind.TuskSpear:
                color = new Color(1.00f, 0.42f, 0.18f);
                range = 2.4f;
                baseEnergy = 0.50f;
                break;

            case ProjectileKind.StarlightBolt:
                color = new Color(0.36f, 0.96f, 0.94f);
                range = 3.1f;
                baseEnergy = 0.88f;
                break;

            default:
                return null;
        }

        _activeLightCount++;
        return new OmniLight3D
        {
            Name = "GlowLight",
            LightColor = color,
            LightEnergy = baseEnergy,
            OmniRange = range,
            OmniAttenuation = 1.6f,
            ShadowEnabled = false,
        };
    }

    private void UpdateProjectileAnimation(ProjectileVisualEntry entry, SimProjectile proj, float dt)
    {
        float yaw = proj.Velocity.LengthSquared() > 0.0001f
            ? Mathf.Atan2(-proj.Velocity.Y, proj.Velocity.X)
            : entry.Root.Rotation.Y;

        switch (proj.Kind)
        {
            case ProjectileKind.TuskSpear:
                // High-speed axial barrel-roll along the spear's flight axis
                entry.SpinPhase = (entry.SpinPhase + dt * 11.5f) % Mathf.Tau;
                entry.Root.Rotation = new Vector3(0.0f, yaw, 0.0f);
                entry.BodyPivot.Rotation = new Vector3(entry.SpinPhase, 0.0f, 0.0f);
                break;

            case ProjectileKind.StoneShard:
                // Heavy tumbling jagged boulder + whipping satellite rock pebbles + pulsing fissure light
                entry.SpinPhase = (entry.SpinPhase + dt * 8.5f) % Mathf.Tau;
                entry.Root.Rotation = new Vector3(0.0f, yaw, 0.0f);
                entry.BodyPivot.Rotation = new Vector3(entry.SpinPhase * 0.72f, entry.SpinPhase * 0.42f, entry.SpinPhase * 1.05f);
                if (entry.OrbitPivot != null)
                {
                    entry.OrbitPivot.Rotation = new Vector3(-entry.SpinPhase * 1.85f, entry.SpinPhase * 0.95f, entry.SpinPhase * 0.55f);
                }

                if (entry.Light != null)
                {
                    entry.Light.LightEnergy = entry.BaseLightEnergy + MathF.Sin(entry.SpinPhase * 2.0f) * 0.14f;
                }

                break;

            case ProjectileKind.Fireball:
            {
                // Roaring scale pulse, counter-rotating outer flame shell, orbiting embers, flickering firelight
                entry.SpinPhase = (entry.SpinPhase + dt * 14.0f) % Mathf.Tau;
                entry.Root.Rotation = new Vector3(0.0f, yaw, 0.0f);
                float pulse = 1.0f + 0.09f * MathF.Sin(entry.SpinPhase * 1.4f);
                entry.BodyPivot.Scale = new Vector3(pulse * 1.06f, pulse, pulse);
                if (entry.OuterFlameMesh != null)
                {
                    entry.OuterFlameMesh.Rotation = new Vector3(entry.SpinPhase * 0.9f, -entry.SpinPhase * 0.7f, 0.0f);
                }

                if (entry.OrbitPivot != null)
                {
                    entry.OrbitPivot.Rotation = new Vector3(entry.SpinPhase * 1.8f, 0.0f, entry.SpinPhase * 0.45f);
                }

                if (entry.Light != null)
                {
                    float flicker = MathF.Sin(entry.SpinPhase * 2.3f) * 0.22f + MathF.Sin(entry.SpinPhase * 3.7f) * 0.12f;
                    entry.Light.LightEnergy = entry.BaseLightEnergy + flicker;
                }

                break;
            }

            case ProjectileKind.ImpTurretBolt:
            case ProjectileKind.ImpFelBolt:
            {
                entry.SpinPhase = (entry.SpinPhase + dt * 16.0f) % Mathf.Tau;
                entry.Root.Rotation = new Vector3(0.0f, yaw, 0.0f);
                float pulse = 1.0f + 0.08f * MathF.Sin(entry.SpinPhase * 1.6f);
                entry.BodyPivot.Scale = Vector3.One * pulse;
                if (entry.OuterFlameMesh != null)
                {
                    entry.OuterFlameMesh.Rotation = new Vector3(entry.SpinPhase * 1.1f, -entry.SpinPhase * 0.8f, 0.0f);
                }

                if (entry.OrbitPivot != null)
                {
                    entry.OrbitPivot.Rotation = new Vector3(entry.SpinPhase * 2.1f, 0.0f, 0.0f);
                }

                if (entry.Light != null)
                {
                    entry.Light.LightEnergy = entry.BaseLightEnergy + MathF.Sin(entry.SpinPhase * 2.5f) * 0.16f;
                }

                break;
            }

            case ProjectileKind.PoisonedDagger:
            {
                // Sleek dart-straight flight with crisp metallic glint-roll
                entry.SpinPhase = (entry.SpinPhase + dt * 18.0f) % Mathf.Tau;
                entry.Root.Rotation = new Vector3(0.0f, yaw, 0.0f);
                float glintRoll = MathF.Sin(entry.SpinPhase) * 0.32f;
                entry.BodyPivot.Rotation = new Vector3(glintRoll, 0.0f, 0.0f);
                break;
            }

            case ProjectileKind.GoblinBomb:
                entry.SpinPhase = (entry.SpinPhase + dt * 14.0f) % Mathf.Tau;
                entry.Root.Rotation = new Vector3(0.0f, yaw, 0.0f);
                entry.BodyPivot.Rotation = new Vector3(entry.SpinPhase * 0.6f, 0.0f, entry.SpinPhase);
                break;

            case ProjectileKind.EnemyHexBolt:
            {
                entry.SpinPhase = (entry.SpinPhase + dt * 10.0f) % Mathf.Tau;
                float pulse = 1.0f + 0.14f * MathF.Sin(entry.SpinPhase);
                entry.Root.Rotation = new Vector3(0.0f, yaw, 0.0f);
                entry.BodyPivot.Scale = Vector3.One * pulse;
                entry.BodyPivot.Rotation = new Vector3(0.0f, 0.0f, entry.SpinPhase);
                break;
            }

            case ProjectileKind.StarlightBolt:
            {
                // Graceful axial glint-spin on the faceted starlight lance, counter-rotating
                // translucent corona sheath, helical orbiting starlets, and twinkling moonlight glow
                entry.SpinPhase = (entry.SpinPhase + dt * 13.5f) % Mathf.Tau;
                entry.Root.Rotation = new Vector3(0.0f, yaw, 0.0f);
                float pulse = 1.0f + 0.07f * MathF.Sin(entry.SpinPhase * 1.6f);
                entry.BodyPivot.Scale = new Vector3(pulse * 1.04f, pulse, pulse);
                entry.BodyPivot.Rotation = new Vector3(entry.SpinPhase * 0.85f, 0.0f, 0.0f);
                if (entry.OuterFlameMesh != null)
                {
                    entry.OuterFlameMesh.Rotation = new Vector3(-entry.SpinPhase * 1.25f, 0.0f, 0.0f);
                }

                if (entry.OrbitPivot != null)
                {
                    entry.OrbitPivot.Rotation = new Vector3(-entry.SpinPhase * 2.2f, 0.0f, entry.SpinPhase * 0.35f);
                }

                if (entry.Light != null)
                {
                    float twinkle = MathF.Sin(entry.SpinPhase * 2.6f) * 0.14f + MathF.Sin(entry.SpinPhase * 4.3f) * 0.07f;
                    entry.Light.LightEnergy = entry.BaseLightEnergy + twinkle;
                }

                break;
            }

            default:
                entry.Root.Rotation = new Vector3(0.0f, yaw, 0.0f);
                break;
        }
    }

    private void UpdateProjectileTrail(ProjectileVisualEntry entry, Vector3 worldPos, float dt)
    {
        if (!entry.TrailStyle.Enabled || entry.TrailImmediateMesh == null || entry.TrailPoints == null)
        {
            return;
        }

        List<TrailPoint> points = entry.TrailPoints;
        TrailStyle style = entry.TrailStyle;

        // Age existing points and drop expired tail points
        for (int i = points.Count - 1; i >= 0; i--)
        {
            float newAge = points[i].Age + dt;
            if (i > 0 && newAge >= style.PointLifetime)
            {
                points.RemoveAt(i);
            }
            else
            {
                points[i] = new TrailPoint(points[i].Position, newAge);
            }
        }

        if (points.Count == 0)
        {
            points.Add(new TrailPoint(worldPos, 0.0f));
        }
        else
        {
            // Keep index 0 pinned to the live head; insert a new sample once moved enough
            float distSq = points[0].Position.DistanceSquaredTo(worldPos);
            if (distSq >= TrailSampleMinDistSq)
            {
                points.Insert(0, new TrailPoint(worldPos, 0.0f));
                if (points.Count > style.MaxPoints)
                {
                    points.RemoveAt(points.Count - 1);
                }
            }
            else
            {
                points[0] = new TrailPoint(worldPos, 0.0f);
            }
        }

        RebuildRibbonMesh(entry.TrailImmediateMesh, points, style.HalfWidth, 1.0f);
    }

    private void DetachTrailForFadeOut(ProjectileVisualEntry entry)
    {
        if (entry.TrailMeshInstance == null || entry.TrailImmediateMesh == null || entry.TrailPoints == null)
        {
            return;
        }

        if (entry.TrailPoints.Count < 2)
        {
            ReleaseTrail(entry.TrailMeshInstance, entry.TrailImmediateMesh, entry.TrailPoints);
            entry.TrailMeshInstance = null;
            entry.TrailImmediateMesh = null;
            entry.TrailPoints = null;
            return;
        }

        _fadingTrails.Add(new FadingTrail
        {
            MeshInstance = entry.TrailMeshInstance,
            ImmediateMesh = entry.TrailImmediateMesh,
            Points = entry.TrailPoints,
            Style = entry.TrailStyle,
            Elapsed = 0.0f,
            Duration = 0.14f,
        });

        entry.TrailMeshInstance = null;
        entry.TrailImmediateMesh = null;
        entry.TrailPoints = null;
    }

    private void UpdateFadingTrails(float dt)
    {
        for (int i = _fadingTrails.Count - 1; i >= 0; i--)
        {
            FadingTrail ft = _fadingTrails[i];
            ft.Elapsed += dt;
            float t = ft.Elapsed / ft.Duration;
            if (t >= 1.0f)
            {
                ReleaseTrail(ft.MeshInstance, ft.ImmediateMesh, ft.Points);
                _fadingTrails.RemoveAt(i);
                continue;
            }

            float widthScale = 1.0f - t;
            RebuildRibbonMesh(ft.ImmediateMesh, ft.Points, ft.Style.HalfWidth * widthScale, 1.0f - t);
        }
    }

    private static void RebuildRibbonMesh(
        ImmediateMesh mesh,
        List<TrailPoint> points,
        float halfWidth,
        float fadeMultiplier)
    {
        mesh.ClearSurfaces();
        int count = points.Count;
        if (count < 2 || halfWidth <= 0.001f || fadeMultiplier <= 0.01f)
        {
            return;
        }

        mesh.SurfaceBegin(Mesh.PrimitiveType.TriangleStrip);
        for (int i = 0; i < count; i++)
        {
            Vector3 p = points[i].Position;
            Vector3 tangent;
            if (i == 0)
            {
                tangent = points[0].Position - points[1].Position;
            }
            else if (i == count - 1)
            {
                tangent = points[count - 2].Position - points[count - 1].Position;
            }
            else
            {
                tangent = points[i - 1].Position - points[i + 1].Position;
            }

            // Horizontal ribbon perpendicular to travel direction (reads crisply from top-down angled camera)
            Vector3 flatTangent = new(tangent.X, 0.0f, tangent.Z);
            Vector3 side = flatTangent.LengthSquared() > 0.00001f
                ? new Vector3(-flatTangent.Z, 0.0f, flatTangent.X).Normalized()
                : Vector3.Right;

            float u = (float)i / (count - 1);
            float w = halfWidth * Mathf.Lerp(1.0f, 0.16f, u);

            mesh.SurfaceSetUV(new Vector2(u, 0.0f));
            mesh.SurfaceAddVertex(p - side * w);

            mesh.SurfaceSetUV(new Vector2(u, 1.0f));
            mesh.SurfaceAddVertex(p + side * w);
        }

        mesh.SurfaceEnd();
    }

    private void UpdateFlightMotes(ProjectileVisualEntry entry, SimProjectile proj, Vector3 worldPos, float dt)
    {
        if (_vfxContainer == null || _particles.Count >= MaxActiveParticles)
        {
            return;
        }

        float interval;
        switch (proj.Kind)
        {
            case ProjectileKind.Fireball:
                interval = 0.032f;
                break;
            case ProjectileKind.PoisonedDagger:
                interval = 0.042f;
                break;
            case ProjectileKind.StoneShard:
                interval = 0.046f;
                break;
            case ProjectileKind.ImpTurretBolt:
                interval = 0.050f;
                break;
            case ProjectileKind.ImpFelBolt:
                interval = 0.055f;
                break;
            case ProjectileKind.TuskSpear:
                interval = 0.075f;
                break;
            case ProjectileKind.GoblinBomb:
                interval = 0.045f;
                break;
            case ProjectileKind.StarlightBolt:
                interval = 0.036f;
                break;
            default:
                return;
        }

        entry.MoteTimer += dt;
        if (entry.MoteTimer < interval)
        {
            return;
        }

        entry.MoteTimer -= interval;
        uint seed = ++_vfxCounter;
        float jitterX = ((seed * 37 % 100) / 100.0f - 0.5f) * 0.28f;
        float jitterY = ((seed * 53 % 100) / 100.0f - 0.5f) * 0.18f;
        float jitterZ = ((seed * 71 % 100) / 100.0f - 0.5f) * 0.28f;
        Vector3 spawnPos = worldPos + new Vector3(jitterX, jitterY, jitterZ);

        switch (proj.Kind)
        {
            case ProjectileKind.Fireball:
                SpawnSingleParticle(
                    spawnPos,
                    velocity: new Vector3(jitterX * 2.2f, 1.15f + (seed % 3) * 0.35f, jitterZ * 2.2f),
                    angularVelocity: Vector3.Zero,
                    gravity: -0.4f,
                    color: (seed & 1) == 0
                        ? new Color(1.00f, 0.86f, 0.30f, 0.94f)
                        : new Color(1.00f, 0.42f, 0.08f, 0.88f),
                    duration: 0.28f,
                    startScale: 0.65f,
                    endScale: 0.05f,
                    useChip: false);
                break;

            case ProjectileKind.ImpTurretBolt:
                SpawnSingleParticle(
                    spawnPos,
                    velocity: new Vector3(jitterX * 1.8f, 0.95f, jitterZ * 1.8f),
                    angularVelocity: Vector3.Zero,
                    gravity: -0.3f,
                    color: new Color(1.00f, 0.72f, 0.18f, 0.90f),
                    duration: 0.22f,
                    startScale: 0.50f,
                    endScale: 0.05f,
                    useChip: false);
                break;

            case ProjectileKind.ImpFelBolt:
                SpawnSingleParticle(
                    spawnPos,
                    velocity: new Vector3(jitterX * 1.6f, 0.85f, jitterZ * 1.6f),
                    angularVelocity: Vector3.Zero,
                    gravity: -0.25f,
                    color: (seed & 1) == 0
                        ? new Color(0.62f, 1.00f, 0.38f, 0.92f)
                        : new Color(0.16f, 0.88f, 0.24f, 0.86f),
                    duration: 0.20f,
                    startScale: 0.42f,
                    endScale: 0.04f,
                    useChip: false);
                break;

            case ProjectileKind.PoisonedDagger:
                SpawnSingleParticle(
                    spawnPos,
                    velocity: new Vector3(jitterX * 1.5f, -0.35f + (seed % 2) * 0.65f, jitterZ * 1.5f),
                    angularVelocity: Vector3.Zero,
                    gravity: 2.2f,
                    color: (seed & 1) == 0
                        ? new Color(0.38f, 1.00f, 0.46f, 0.92f)
                        : new Color(0.16f, 0.78f, 0.24f, 0.84f),
                    duration: 0.24f,
                    startScale: 0.52f,
                    endScale: 0.06f,
                    useChip: false);
                break;

            case ProjectileKind.StoneShard:
            {
                // Mostly tumbling jagged granite pebbles that drop and bounce, plus occasional dust/rune sparks
                uint variant = seed % 3;
                if (variant < 2)
                {
                    SpawnSingleParticle(
                        spawnPos,
                        velocity: new Vector3(jitterX * 2.8f, 0.65f + (seed % 3) * 0.25f, jitterZ * 2.8f),
                        angularVelocity: new Vector3(7.0f, 9.0f, 6.0f),
                        gravity: 7.5f,
                        color: variant == 0
                            ? new Color(0.40f, 0.42f, 0.46f, 0.96f)
                            : new Color(0.58f, 0.60f, 0.64f, 0.96f),
                        duration: 0.30f,
                        startScale: 0.68f,
                        endScale: 0.18f,
                        useChip: true);
                }
                else
                {
                    SpawnSingleParticle(
                        spawnPos,
                        velocity: new Vector3(jitterX * 2.0f, 0.55f, jitterZ * 2.0f),
                        angularVelocity: Vector3.Zero,
                        gravity: 1.4f,
                        color: (seed & 1) == 0
                            ? new Color(0.36f, 0.74f, 1.00f, 0.88f)
                            : new Color(0.62f, 0.65f, 0.70f, 0.72f),
                        duration: 0.24f,
                        startScale: 0.52f,
                        endScale: 0.08f,
                        useChip: false);
                }

                break;
            }

            case ProjectileKind.TuskSpear:
                SpawnSingleParticle(
                    spawnPos,
                    velocity: new Vector3(jitterX * 1.8f, 0.55f, jitterZ * 1.8f),
                    angularVelocity: Vector3.Zero,
                    gravity: 1.8f,
                    color: new Color(1.00f, 0.58f, 0.28f, 0.82f),
                    duration: 0.20f,
                    startScale: 0.46f,
                    endScale: 0.05f,
                    useChip: false);
                break;

            case ProjectileKind.GoblinBomb:
                SpawnSingleParticle(
                    spawnPos + new Vector3(0.0f, 0.20f, 0.0f),
                    velocity: new Vector3(jitterX * 3.2f, 1.85f + (seed % 3) * 0.45f, jitterZ * 3.2f),
                    angularVelocity: Vector3.Zero,
                    gravity: 4.5f,
                    color: (seed & 1) == 0
                        ? new Color(1.00f, 0.92f, 0.36f, 0.96f)
                        : new Color(1.00f, 0.48f, 0.10f, 0.90f),
                    duration: 0.24f,
                    startScale: 0.55f,
                    endScale: 0.06f,
                    useChip: false);
                break;

            case ProjectileKind.StarlightBolt:
            {
                // Sparkling fairy dust wake alternating between crisp 4-point star twinkles and soft lunar wisps
                bool isStarTwinkle = (seed % 3) == 0;
                Color moteColor = (seed % 3) switch
                {
                    0 => new Color(0.92f, 1.00f, 1.00f, 0.96f),
                    1 => new Color(0.36f, 0.98f, 0.95f, 0.92f),
                    _ => new Color(0.54f, 0.88f, 1.00f, 0.86f),
                };
                SpawnSingleParticle(
                    spawnPos,
                    velocity: new Vector3(jitterX * 2.0f, 0.55f + (seed % 3) * 0.28f, jitterZ * 2.0f),
                    angularVelocity: Vector3.Zero,
                    gravity: -0.35f,
                    color: moteColor,
                    duration: isStarTwinkle ? 0.24f : 0.32f,
                    startScale: isStarTwinkle ? 0.36f : 0.42f,
                    endScale: 0.04f,
                    useChip: false,
                    spriteMode: isStarTwinkle ? 0.0f : 2.0f);
                break;
            }
        }
    }

    private void SpawnBurstParticles(
        Vector3 origin,
        int count,
        Color colorA,
        Color colorB,
        float minSpeed,
        float maxSpeed,
        float upBias,
        float gravity,
        float duration,
        float startScale,
        float endScale,
        bool useChips)
    {
        for (int i = 0; i < count; i++)
        {
            if (_particles.Count >= MaxActiveParticles)
            {
                break;
            }

            uint seed = ++_vfxCounter;
            float angle = (Mathf.Tau / count) * i + ((seed % 11) * 0.05f);
            float speed = Mathf.Lerp(minSpeed, maxSpeed, ((seed * 29) % 100) / 100.0f);
            float up = upBias * (0.65f + ((seed * 17) % 70) / 100.0f);

            Vector3 vel = new(MathF.Cos(angle) * speed, up, MathF.Sin(angle) * speed);
            Vector3 angVel = useChips
                ? new Vector3(8.0f + (seed % 5) * 2.0f, 6.0f + (seed % 4) * 2.5f, 9.0f)
                : Vector3.Zero;

            SpawnSingleParticle(
                origin + new Vector3(MathF.Cos(angle) * 0.12f, 0.0f, MathF.Sin(angle) * 0.12f),
                vel,
                angVel,
                gravity,
                (i & 1) == 0 ? colorA : colorB,
                duration * (0.85f + ((seed * 13) % 30) / 100.0f),
                startScale * (0.82f + ((seed * 19) % 36) / 100.0f),
                endScale,
                useChips);
        }
    }

    private void SpawnSingleParticle(
        Vector3 position,
        Vector3 velocity,
        Vector3 angularVelocity,
        float gravity,
        Color color,
        float duration,
        float startScale,
        float endScale,
        bool useChip,
        float spriteMode = 2.0f)
    {
        if (_vfxContainer == null)
        {
            return;
        }

        Mesh mesh;
        StandardMaterial3D? stdMat = null;
        ShaderMaterial? shaderMat = null;
        Material overrideMat;
        float drag = 0.0f;
        if (useChip)
        {
            _rockChipMesh ??= BuildRockChipMesh();
            mesh = _rockChipMesh;
            stdMat = new StandardMaterial3D
            {
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                AlbedoColor = color,
                EmissionEnabled = true,
                Emission = color,
                EmissionEnergyMultiplier = 0.20f,
                Roughness = 0.90f,
                Metallic = 0.04f,
            };
            overrideMat = stdMat;
        }
        else if (_impactSpriteShader != null)
        {
            _billboardQuadMesh ??= new QuadMesh { Size = new Vector2(1.0f, 1.0f) };
            mesh = _billboardQuadMesh;
            shaderMat = new ShaderMaterial { Shader = _impactSpriteShader };
            shaderMat.SetShaderParameter("mode", spriteMode); // Default 2.0 = pinpoint glowing ember/wisp; 0.0 = crisp 4-point starburst twinkle
            shaderMat.SetShaderParameter("tint_color", color);
            shaderMat.SetShaderParameter("core_color", new Color(1.0f, 0.98f, 0.90f, 1.0f));
            shaderMat.SetShaderParameter("progress", 0.0f);
            shaderMat.SetShaderParameter("seed", (++_vfxCounter % 1000U) * 0.013f);
            shaderMat.SetShaderParameter("spin", spriteMode < 0.5f ? (_vfxCounter % 360U) * Mathf.Pi / 180.0f : 0.0f);
            overrideMat = shaderMat;
            drag = 4.2f;
        }
        else
        {
            _moteSphereMesh ??= new SphereMesh
            {
                Radius = 0.075f,
                Height = 0.15f,
                RadialSegments = 6,
                Rings = 4,
            };
            mesh = _moteSphereMesh;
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

        var meshInst = new MeshInstance3D
        {
            Name = "ProjMote",
            Mesh = mesh,
            MaterialOverride = overrideMat,
            Position = position,
            Scale = Vector3.One * startScale,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _vfxContainer.AddChild(meshInst);

        _particles.Add(new VfxParticle
        {
            Mesh = meshInst,
            Material = stdMat,
            ShaderMat = shaderMat,
            Velocity = velocity,
            AngularVelocity = angularVelocity,
            Gravity = gravity,
            Drag = drag,
            BaseColor = color,
            Elapsed = 0.0f,
            Duration = MathF.Max(0.05f, duration),
            StartScale = startScale,
            EndScale = endScale,
        });
    }

    private void SpawnSmokePuffs(
        Vector3 position,
        int count,
        Color smokeColor,
        Color emberColor,
        float emberStrength,
        float duration)
    {
        if (_vfxContainer == null || _smokePuffShader == null || count <= 0)
        {
            return;
        }

        _billboardQuadMesh ??= new QuadMesh { Size = new Vector2(1.0f, 1.0f) };
        int spawnCount = Math.Min(count, MaxActiveParticles - _particles.Count);
        uint seedBase = ++_vfxCounter * 2654435761U;

        for (int i = 0; i < spawnCount; i++)
        {
            float angle = ((float)i / spawnCount) * Mathf.Tau + ((seedBase + (uint)i * 4099U) % 100U) * 0.01f;
            float speed = 0.9f + ((seedBase + (uint)i * 2203U) % 100U) * 0.012f;
            float upSpeed = 1.25f + ((seedBase + (uint)i * 997U) % 100U) * 0.010f;

            var shaderMat = new ShaderMaterial { Shader = _smokePuffShader };
            shaderMat.SetShaderParameter("smoke_color", smokeColor);
            shaderMat.SetShaderParameter("ember_color", emberColor);
            shaderMat.SetShaderParameter("ember_strength", emberStrength);
            shaderMat.SetShaderParameter("progress", 0.0f);
            shaderMat.SetShaderParameter("seed", ((seedBase + (uint)i * 173U) % 1000U) * 0.017f);
            shaderMat.SetShaderParameter("spin", (angle * 0.7f));

            var meshInst = new MeshInstance3D
            {
                Name = "ProjSmokePuff",
                Mesh = _billboardQuadMesh,
                MaterialOverride = shaderMat,
                Position = position + new Vector3(MathF.Cos(angle) * 0.16f, -0.05f + (i % 2) * 0.10f, MathF.Sin(angle) * 0.16f),
                Scale = Vector3.One * 0.42f,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            _vfxContainer.AddChild(meshInst);

            _particles.Add(new VfxParticle
            {
                Mesh = meshInst,
                Material = null,
                ShaderMat = shaderMat,
                Velocity = new Vector3(MathF.Cos(angle) * speed, upSpeed, MathF.Sin(angle) * speed),
                AngularVelocity = Vector3.Zero,
                Gravity = -0.8f,
                Drag = 3.2f,
                BaseColor = smokeColor,
                Elapsed = 0.0f,
                Duration = duration * (0.85f + (i % 3) * 0.12f),
                StartScale = 0.42f,
                EndScale = 1.15f,
            });
        }
    }

    private void SpawnFlash(Vector3 position, Color color, float startScale, float endScale, float duration)
    {
        if (_vfxContainer == null)
        {
            return;
        }

        Mesh mesh;
        StandardMaterial3D? stdMat = null;
        ShaderMaterial? shaderMat = null;
        Material overrideMat;

        if (_impactSpriteShader != null)
        {
            _billboardQuadMesh ??= new QuadMesh { Size = new Vector2(1.0f, 1.0f) };
            mesh = _billboardQuadMesh;
            shaderMat = new ShaderMaterial { Shader = _impactSpriteShader };
            shaderMat.SetShaderParameter("mode", 0.0f); // Crisp starburst impact flare
            shaderMat.SetShaderParameter("tint_color", color);
            shaderMat.SetShaderParameter("core_color", new Color(1.0f, 0.99f, 0.92f, 1.0f));
            shaderMat.SetShaderParameter("progress", 0.0f);
            shaderMat.SetShaderParameter("seed", (++_vfxCounter % 1000U) * 0.019f);
            shaderMat.SetShaderParameter("spin", (_vfxCounter % 360U) * Mathf.Pi / 180.0f);
            overrideMat = shaderMat;
        }
        else
        {
            _impactFlashMesh ??= new SphereMesh
            {
                Radius = 0.45f,
                Height = 0.90f,
                RadialSegments = 10,
                Rings = 6,
            };
            mesh = _impactFlashMesh;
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

        var meshInst = new MeshInstance3D
        {
            Name = "ProjImpactFlash",
            Mesh = mesh,
            MaterialOverride = overrideMat,
            Position = position,
            Scale = Vector3.One * startScale,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _vfxContainer.AddChild(meshInst);

        _flashes.Add(new ImpactFlash
        {
            Mesh = meshInst,
            Material = stdMat,
            ShaderMat = shaderMat,
            BaseColor = color,
            Elapsed = 0.0f,
            Duration = duration,
            StartScale = startScale,
            EndScale = endScale,
        });
    }

    private void SpawnSplashRing(
        Vector2 position,
        Color color,
        float splashRadius,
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
            shaderMat.SetShaderParameter("core_color", new Color(1.0f, 0.97f, 0.88f, 1.0f));
            shaderMat.SetShaderParameter("progress", 0.0f);
            shaderMat.SetShaderParameter("ring_thickness", ringThickness);
            shaderMat.SetShaderParameter("noise_strength", noiseStrength);
            shaderMat.SetShaderParameter("seed", (++_vfxCounter % 1000U) * 0.023f);
            overrideMat = shaderMat;
        }
        else
        {
            _splashRingMesh ??= new TorusMesh
            {
                InnerRadius = 0.78f,
                OuterRadius = 1.00f,
                Rings = 24,
                RingSegments = 10,
            };
            mesh = _splashRingMesh;
            stdMat = new StandardMaterial3D
            {
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = color,
                RenderPriority = 3,
            };
            overrideMat = stdMat;
        }

        float endScale = MathF.Max(0.55f, splashRadius);
        var meshInst = new MeshInstance3D
        {
            Name = "ProjSplashRing",
            Mesh = mesh,
            MaterialOverride = overrideMat,
            Position = new Vector3(position.X, 0.08f, position.Y),
            Scale = new Vector3(0.24f, 1.0f, 0.24f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _vfxContainer.AddChild(meshInst);

        _splashRings.Add(new SplashRing
        {
            Mesh = meshInst,
            Material = stdMat,
            ShaderMat = shaderMat,
            BaseColor = color,
            Elapsed = 0.0f,
            Duration = duration,
            StartScale = 0.24f,
            EndScale = endScale,
        });
    }

    private void UpdateParticles(float dt)
    {
        for (int i = _particles.Count - 1; i >= 0; i--)
        {
            VfxParticle p = _particles[i];
            p.Elapsed += dt;
            float t = p.Elapsed / p.Duration;
            if (t >= 1.0f)
            {
                if (GodotObject.IsInstanceValid(p.Mesh))
                {
                    p.Mesh.QueueFree();
                }

                _particles.RemoveAt(i);
                continue;
            }

            Vector3 vel = p.Velocity;
            if (p.Drag > 0.0f)
            {
                vel *= MathF.Exp(-p.Drag * dt);
            }

            vel.Y -= p.Gravity * dt;
            p.Velocity = vel;
            Vector3 nextPos = p.Mesh.Position + p.Velocity * dt;
            if (nextPos.Y < 0.06f && p.Velocity.Y < 0.0f)
            {
                nextPos.Y = 0.06f;
                p.Velocity = new Vector3(p.Velocity.X * 0.55f, -p.Velocity.Y * 0.35f, p.Velocity.Z * 0.55f);
            }

            p.Mesh.Position = nextPos;
            if (p.AngularVelocity != Vector3.Zero)
            {
                p.Mesh.Rotation += p.AngularVelocity * dt;
            }

            float scale = Mathf.Lerp(p.StartScale, p.EndScale, t);
            p.Mesh.Scale = Vector3.One * scale;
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

    private void UpdateFlashes(float dt)
    {
        for (int i = _flashes.Count - 1; i >= 0; i--)
        {
            ImpactFlash f = _flashes[i];
            f.Elapsed += dt;
            float t = f.Elapsed / f.Duration;
            if (t >= 1.0f)
            {
                if (GodotObject.IsInstanceValid(f.Mesh))
                {
                    f.Mesh.QueueFree();
                }

                _flashes.RemoveAt(i);
                continue;
            }

            float easeOut = 1.0f - (1.0f - t) * (1.0f - t);
            float scale = Mathf.Lerp(f.StartScale, f.EndScale, easeOut);
            f.Mesh.Scale = Vector3.One * scale;
            if (f.ShaderMat != null)
            {
                f.ShaderMat.SetShaderParameter(ParamProgress, t);
            }
            else if (f.Material != null)
            {
                Color c = f.BaseColor;
                f.Material.AlbedoColor = new Color(c.R, c.G, c.B, c.A * (1.0f - t));
            }
        }
    }

    private void UpdateSplashRings(float dt)
    {
        for (int i = _splashRings.Count - 1; i >= 0; i--)
        {
            SplashRing ring = _splashRings[i];
            ring.Elapsed += dt;
            float t = ring.Elapsed / ring.Duration;
            if (t >= 1.0f)
            {
                if (GodotObject.IsInstanceValid(ring.Mesh))
                {
                    ring.Mesh.QueueFree();
                }

                _splashRings.RemoveAt(i);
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
                ring.Mesh.Scale = new Vector3(scale, 0.18f, scale);
                if (ring.Material != null)
                {
                    Color c = ring.BaseColor;
                    ring.Material.AlbedoColor = new Color(c.R, c.G, c.B, c.A * (1.0f - t));
                }
            }
        }
    }

    private ProjectileVisualPart[] GetOrCreateProjectileParts(ProjectileKind kind)
    {
        if (_partCache.TryGetValue(kind, out ProjectileVisualPart[]? cached))
        {
            return cached;
        }

        ProjectileVisualPart[] parts = kind switch
        {
            ProjectileKind.TuskSpear => BuildTuskSpearParts(),
            ProjectileKind.StoneShard => BuildStoneShardParts(),
            ProjectileKind.Fireball => BuildFireballParts(),
            ProjectileKind.ImpTurretBolt => BuildImpTurretBoltParts(),
            ProjectileKind.ImpFelBolt => BuildImpFelBoltParts(),
            ProjectileKind.PoisonedDagger => BuildPoisonedDaggerParts(),
            ProjectileKind.EnemyFireball => BuildEnemyFireballParts(),
            ProjectileKind.GoblinBomb => BuildGoblinBombParts(),
            ProjectileKind.EnemyHexBolt => BuildEnemyHexBoltParts(),
            ProjectileKind.DragonBreath => BuildDragonBreathParts(),
            ProjectileKind.StarlightBolt => BuildStarlightBoltParts(),
            _ =>
            [
                new ProjectileVisualPart(
                    new SphereMesh { Radius = 0.20f, Height = 0.40f },
                    CreateStandardMaterial(Colors.White, Colors.Orange, 1.2f),
                    Vector3.Zero,
                    Vector3.Zero,
                    Vector3.One),
            ],
        };

        _partCache[kind] = parts;
        return parts;
    }

    private ProjectileVisualPart[] BuildStarlightBoltParts()
    {
        _starlightLanceMesh ??= BuildStarlightLanceMesh();
        _starSparkMesh ??= BuildStarSparkMesh();

        Material coreLanceMat = CreateStarlightMaterial(
            coreColor: new Color(0.96f, 1.00f, 1.00f, 1.0f),
            midColor: new Color(0.36f, 0.98f, 0.95f, 1.0f),
            edgeColor: new Color(0.10f, 0.50f, 0.82f, 1.0f),
            emissionStrength: 2.35f,
            scrollSpeed: 8.5f,
            shimmerFreq: 10.0f,
            baseAlpha: 1.0f,
            tailFade: 0.0f);

        StandardMaterial3D coronaSheathMat = new()
        {
            AlbedoColor = new Color(0.46f, 0.98f, 0.96f, 0.44f),
            EmissionEnabled = true,
            Emission = new Color(0.32f, 0.96f, 0.95f),
            EmissionEnergyMultiplier = 2.1f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
        };

        Material cometPlumeMat = CreateStarlightMaterial(
            coreColor: new Color(0.86f, 1.00f, 1.00f, 1.0f),
            midColor: new Color(0.28f, 0.95f, 0.94f, 1.0f),
            edgeColor: new Color(0.08f, 0.44f, 0.78f, 1.0f),
            emissionStrength: 2.0f,
            scrollSpeed: 11.5f,
            shimmerFreq: 12.0f,
            baseAlpha: 0.78f,
            tailFade: 1.0f);

        StandardMaterial3D starletWhiteMat = CreateStandardMaterial(
            new Color(0.96f, 1.00f, 1.00f),
            new Color(0.76f, 1.00f, 0.99f),
            2.9f,
            roughness: 0.15f);

        StandardMaterial3D starletCyanMat = CreateStandardMaterial(
            new Color(0.42f, 0.98f, 0.96f),
            new Color(0.28f, 0.96f, 0.95f),
            2.5f,
            roughness: 0.20f);

        StandardMaterial3D starletIceMat = CreateStandardMaterial(
            new Color(0.68f, 0.92f, 1.00f),
            new Color(0.42f, 0.84f, 1.00f),
            2.4f,
            roughness: 0.20f);

        return
        [
            // Sculpted faceted 4-fin celestial starlight lance pointing along +X
            new ProjectileVisualPart(
                _starlightLanceMesh,
                coreLanceMat,
                Vector3.Zero,
                Vector3.Zero,
                Vector3.One),

            // Translucent additive moonlight corona sheath (counter-rotates for ethereal shimmer)
            new ProjectileVisualPart(
                _starlightLanceMesh,
                coronaSheathMat,
                new Vector3(0.02f, 0.0f, 0.0f),
                new Vector3(Mathf.Pi * 0.25f, 0.0f, 0.0f),
                new Vector3(1.12f, 1.36f, 1.36f),
                IsOuterFlame: true),

            // Animated wispy starlight comet tail plume trailing along -X
            new ProjectileVisualPart(
                new CylinderMesh
                {
                    TopRadius = 0.13f,
                    BottomRadius = 0.01f,
                    Height = 0.62f,
                    RadialSegments = 10,
                    Rings = 4,
                },
                cometPlumeMat,
                new Vector3(-0.34f, 0.0f, 0.0f),
                new Vector3(0.0f, 0.0f, -Mathf.Pi * 0.5f),
                Vector3.One),

            // Three orbiting faceted 4-point starlets spiraling around the bolt
            new ProjectileVisualPart(
                _starSparkMesh,
                starletWhiteMat,
                new Vector3(0.06f, 0.22f, 0.14f),
                Vector3.Zero,
                Vector3.One * 1.05f,
                IsOrbitPart: true),
            new ProjectileVisualPart(
                _starSparkMesh,
                starletCyanMat,
                new Vector3(-0.14f, -0.19f, -0.17f),
                new Vector3(0.4f, 0.8f, 0.2f),
                Vector3.One * 0.88f,
                IsOrbitPart: true),
            new ProjectileVisualPart(
                _starSparkMesh,
                starletIceMat,
                new Vector3(-0.28f, 0.11f, -0.20f),
                new Vector3(-0.5f, 0.3f, 0.9f),
                Vector3.One * 0.72f,
                IsOrbitPart: true),
        ];
    }

    private ProjectileVisualPart[] BuildTuskSpearParts()
    {
        _tuskSpearheadMesh ??= BuildTuskSpearheadMesh();

        StandardMaterial3D woodMat = CreateStandardMaterial(
            new Color(0.36f, 0.21f, 0.11f),
            new Color(0.18f, 0.08f, 0.04f),
            0.28f,
            roughness: 0.78f);

        StandardMaterial3D leatherMat = CreateStandardMaterial(
            new Color(0.74f, 0.14f, 0.12f),
            new Color(0.92f, 0.22f, 0.14f),
            0.65f,
            roughness: 0.60f);

        StandardMaterial3D tuskMat = CreateStandardMaterial(
            new Color(0.96f, 0.91f, 0.80f),
            new Color(1.00f, 0.44f, 0.18f),
            0.78f,
            roughness: 0.35f,
            metallic: 0.12f);

        StandardMaterial3D fletchMat = new()
        {
            AlbedoColor = new Color(0.96f, 0.30f, 0.16f, 0.90f),
            EmissionEnabled = true,
            Emission = new Color(1.00f, 0.38f, 0.14f),
            EmissionEnergyMultiplier = 1.15f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            Roughness = 0.55f,
        };

        var fletchQuad = new QuadMesh { Size = new Vector2(0.34f, 0.22f) };

        return
        [
            // Tapered gnarled dark-oak shaft
            new ProjectileVisualPart(
                new CylinderMesh
                {
                    TopRadius = 0.052f,
                    BottomRadius = 0.038f,
                    Height = 1.02f,
                    RadialSegments = 8,
                },
                woodMat,
                new Vector3(-0.18f, 0.0f, 0.0f),
                new Vector3(0.0f, 0.0f, -Mathf.Pi * 0.5f),
                Vector3.One),

            // Crimson war-leather binding collar behind spearhead
            new ProjectileVisualPart(
                new CylinderMesh
                {
                    TopRadius = 0.078f,
                    BottomRadius = 0.068f,
                    Height = 0.16f,
                    RadialSegments = 8,
                },
                leatherMat,
                new Vector3(0.28f, 0.0f, 0.0f),
                new Vector3(0.0f, 0.0f, -Mathf.Pi * 0.5f),
                Vector3.One),

            // Mid-shaft crimson grip wrap
            new ProjectileVisualPart(
                new CylinderMesh
                {
                    TopRadius = 0.058f,
                    BottomRadius = 0.056f,
                    Height = 0.22f,
                    RadialSegments = 8,
                },
                leatherMat,
                new Vector3(-0.22f, 0.0f, 0.0f),
                new Vector3(0.0f, 0.0f, -Mathf.Pi * 0.5f),
                Vector3.One),

            // Bone pommel cap at tail
            new ProjectileVisualPart(
                new SphereMesh
                {
                    Radius = 0.058f,
                    Height = 0.116f,
                    RadialSegments = 8,
                    Rings = 5,
                },
                tuskMat,
                new Vector3(-0.70f, 0.0f, 0.0f),
                Vector3.Zero,
                Vector3.One),

            // Sculpted faceted barbed ivory tusk spearhead
            new ProjectileVisualPart(
                _tuskSpearheadMesh,
                tuskMat,
                new Vector3(0.30f, 0.0f, 0.0f),
                Vector3.Zero,
                Vector3.One),

            // Crossed crimson feather fletching fins at the tail
            new ProjectileVisualPart(
                fletchQuad,
                fletchMat,
                new Vector3(-0.54f, 0.0f, 0.0f),
                new Vector3(0.0f, 0.0f, 0.0f),
                Vector3.One),
            new ProjectileVisualPart(
                fletchQuad,
                fletchMat,
                new Vector3(-0.54f, 0.0f, 0.0f),
                new Vector3(Mathf.Pi * 0.5f, 0.0f, 0.0f),
                Vector3.One),
        ];
    }

    private ProjectileVisualPart[] BuildStoneShardParts()
    {
        _stoneShardMesh ??= BuildStoneShardMesh();
        _rockChipMesh ??= BuildRockChipMesh();

        Material mainRockMat = CreateStoneMaterial(
            rockDark: new Color(0.18f, 0.19f, 0.22f, 1.0f),
            rockMid: new Color(0.38f, 0.40f, 0.43f, 1.0f),
            rockLight: new Color(0.58f, 0.59f, 0.61f, 1.0f),
            veinColor: new Color(0.32f, 0.74f, 1.00f, 1.0f),
            veinEmission: 2.5f,
            veinWidth: 0.055f,
            rockScale: 5.5f,
            pulseSpeed: 4.5f);

        StandardMaterial3D pebbleDarkMat = CreateStandardMaterial(
            new Color(0.34f, 0.36f, 0.40f),
            new Color(0.16f, 0.20f, 0.26f),
            0.22f,
            roughness: 0.92f,
            metallic: 0.04f);

        StandardMaterial3D pebbleLightMat = CreateStandardMaterial(
            new Color(0.52f, 0.54f, 0.57f),
            new Color(0.24f, 0.34f, 0.46f),
            0.28f,
            roughness: 0.88f,
            metallic: 0.05f);

        StandardMaterial3D runeChipMat = CreateStandardMaterial(
            new Color(0.38f, 0.44f, 0.52f),
            new Color(0.30f, 0.70f, 1.00f),
            0.75f,
            roughness: 0.78f,
            metallic: 0.08f);

        return
        [
            // Main sculpted craggy granite boulder with glowing arcane fissures
            new ProjectileVisualPart(
                _stoneShardMesh,
                mainRockMat,
                Vector3.Zero,
                Vector3.Zero,
                Vector3.One),

            // Fused off-center jagged stone ridge to break silhouette symmetry
            new ProjectileVisualPart(
                _stoneShardMesh,
                mainRockMat,
                new Vector3(-0.08f, 0.07f, 0.06f),
                new Vector3(1.1f, 0.7f, -0.6f),
                new Vector3(0.58f, 0.64f, 0.54f)),

            // Three orbiting jagged rock pebbles caught in the projectile's kinetic wake
            new ProjectileVisualPart(
                _rockChipMesh,
                pebbleDarkMat,
                new Vector3(0.06f, 0.26f, 0.22f),
                new Vector3(0.5f, 0.9f, 0.3f),
                Vector3.One * 1.15f,
                IsOrbitPart: true),
            new ProjectileVisualPart(
                _rockChipMesh,
                pebbleLightMat,
                new Vector3(-0.12f, -0.22f, -0.24f),
                new Vector3(-0.8f, 0.4f, 1.1f),
                Vector3.One * 0.92f,
                IsOrbitPart: true),
            new ProjectileVisualPart(
                _rockChipMesh,
                runeChipMat,
                new Vector3(-0.18f, 0.14f, -0.20f),
                new Vector3(1.3f, -0.6f, 0.5f),
                Vector3.One * 0.76f,
                IsOrbitPart: true),
        ];
    }

    private ProjectileVisualPart[] BuildFireballParts()
    {
        Material coreMat = CreateFireballMaterial(
            coreColor: new Color(1.00f, 0.98f, 0.78f, 1.0f),
            midColor: new Color(1.00f, 0.52f, 0.08f, 1.0f),
            edgeColor: new Color(0.84f, 0.12f, 0.02f, 1.0f),
            emissionStrength: 2.7f,
            scrollSpeed: 6.2f,
            noiseScale: 4.8f,
            displaceAmount: 0.055f,
            alphaClip: 0.0f,
            baseAlpha: 1.0f,
            tailFade: 0.0f);

        Material outerShellMat = CreateFireballMaterial(
            coreColor: new Color(1.00f, 0.86f, 0.28f, 1.0f),
            midColor: new Color(1.00f, 0.36f, 0.04f, 1.0f),
            edgeColor: new Color(0.66f, 0.06f, 0.02f, 1.0f),
            emissionStrength: 2.1f,
            scrollSpeed: 8.0f,
            noiseScale: 5.5f,
            displaceAmount: 0.085f,
            alphaClip: 0.40f,
            baseAlpha: 0.85f,
            tailFade: 0.0f);

        Material flameTailMat = CreateFireballMaterial(
            coreColor: new Color(1.00f, 0.84f, 0.26f, 1.0f),
            midColor: new Color(1.00f, 0.34f, 0.04f, 1.0f),
            edgeColor: new Color(0.62f, 0.06f, 0.02f, 1.0f),
            emissionStrength: 2.0f,
            scrollSpeed: 9.5f,
            noiseScale: 5.0f,
            displaceAmount: 0.065f,
            alphaClip: 0.30f,
            baseAlpha: 0.90f,
            tailFade: 1.0f);

        StandardMaterial3D sparkMat = CreateStandardMaterial(
            new Color(1.00f, 0.96f, 0.62f),
            new Color(1.00f, 0.72f, 0.18f),
            2.8f);

        var sparkMesh = new SphereMesh { Radius = 0.065f, Height = 0.13f, RadialSegments = 6, Rings = 4 };

        return
        [
            // Boiling incandescent molten core
            new ProjectileVisualPart(
                new SphereMesh { Radius = 0.25f, Height = 0.50f, RadialSegments = 16, Rings = 10 },
                coreMat,
                Vector3.Zero,
                Vector3.Zero,
                Vector3.One),

            // Roaring alpha-eroded outer flame aura shell
            new ProjectileVisualPart(
                new SphereMesh { Radius = 0.37f, Height = 0.74f, RadialSegments = 16, Rings = 10 },
                outerShellMat,
                Vector3.Zero,
                Vector3.Zero,
                Vector3.One,
                IsOuterFlame: true),

            // Animated trailing flame plume
            new ProjectileVisualPart(
                new CylinderMesh { TopRadius = 0.25f, BottomRadius = 0.02f, Height = 0.78f, RadialSegments = 12, Rings = 6 },
                flameTailMat,
                new Vector3(-0.42f, 0.0f, 0.0f),
                new Vector3(0.0f, 0.0f, -Mathf.Pi * 0.5f),
                Vector3.One),

            // Orbiting hot ember sparks
            new ProjectileVisualPart(
                sparkMesh,
                sparkMat,
                new Vector3(0.04f, 0.32f, 0.22f),
                Vector3.Zero,
                Vector3.One,
                IsOrbitPart: true),
            new ProjectileVisualPart(
                sparkMesh,
                sparkMat,
                new Vector3(-0.14f, -0.28f, -0.26f),
                Vector3.Zero,
                Vector3.One * 0.8f,
                IsOrbitPart: true),
        ];
    }

    private ProjectileVisualPart[] BuildImpTurretBoltParts()
    {
        Material coreMat = CreateFireballMaterial(
            coreColor: new Color(1.00f, 0.96f, 0.58f, 1.0f),
            midColor: new Color(1.00f, 0.62f, 0.10f, 1.0f),
            edgeColor: new Color(0.86f, 0.22f, 0.02f, 1.0f),
            emissionStrength: 2.5f,
            scrollSpeed: 7.5f,
            noiseScale: 5.5f,
            displaceAmount: 0.048f,
            alphaClip: 0.0f,
            baseAlpha: 1.0f,
            tailFade: 0.0f);

        Material tailMat = CreateFireballMaterial(
            coreColor: new Color(1.00f, 0.86f, 0.30f, 1.0f),
            midColor: new Color(1.00f, 0.44f, 0.06f, 1.0f),
            edgeColor: new Color(0.74f, 0.14f, 0.02f, 1.0f),
            emissionStrength: 1.9f,
            scrollSpeed: 9.0f,
            noiseScale: 5.5f,
            displaceAmount: 0.05f,
            alphaClip: 0.32f,
            baseAlpha: 0.88f,
            tailFade: 1.0f);

        StandardMaterial3D sparkMat = CreateStandardMaterial(
            new Color(1.00f, 0.92f, 0.46f),
            new Color(1.00f, 0.64f, 0.12f),
            2.4f);

        return
        [
            new ProjectileVisualPart(
                new SphereMesh { Radius = 0.20f, Height = 0.40f, RadialSegments = 12, Rings = 8 },
                coreMat,
                Vector3.Zero,
                Vector3.Zero,
                Vector3.One),
            new ProjectileVisualPart(
                new CylinderMesh { TopRadius = 0.17f, BottomRadius = 0.01f, Height = 0.56f, RadialSegments = 10, Rings = 4 },
                tailMat,
                new Vector3(-0.32f, 0.0f, 0.0f),
                new Vector3(0.0f, 0.0f, -Mathf.Pi * 0.5f),
                Vector3.One),
            new ProjectileVisualPart(
                new SphereMesh { Radius = 0.05f, Height = 0.10f, RadialSegments = 6, Rings = 4 },
                sparkMat,
                new Vector3(0.0f, 0.22f, 0.16f),
                Vector3.Zero,
                Vector3.One,
                IsOrbitPart: true),
        ];
    }

    private ProjectileVisualPart[] BuildImpFelBoltParts()
    {
        Material coreMat = CreateFireballMaterial(
            coreColor: new Color(0.80f, 1.00f, 0.48f, 1.0f),
            midColor: new Color(0.22f, 0.96f, 0.28f, 1.0f),
            edgeColor: new Color(0.04f, 0.48f, 0.12f, 1.0f),
            emissionStrength: 2.6f,
            scrollSpeed: 8.5f,
            noiseScale: 6.0f,
            displaceAmount: 0.036f,
            alphaClip: 0.0f,
            baseAlpha: 1.0f,
            tailFade: 0.0f);

        Material outerShellMat = CreateFireballMaterial(
            coreColor: new Color(0.58f, 1.00f, 0.36f, 1.0f),
            midColor: new Color(0.14f, 0.88f, 0.22f, 1.0f),
            edgeColor: new Color(0.03f, 0.36f, 0.08f, 1.0f),
            emissionStrength: 1.9f,
            scrollSpeed: 10.0f,
            noiseScale: 6.5f,
            displaceAmount: 0.045f,
            alphaClip: 0.36f,
            baseAlpha: 0.78f,
            tailFade: 0.0f);

        Material tailMat = CreateFireballMaterial(
            coreColor: new Color(0.56f, 1.00f, 0.38f, 1.0f),
            midColor: new Color(0.14f, 0.84f, 0.20f, 1.0f),
            edgeColor: new Color(0.03f, 0.38f, 0.08f, 1.0f),
            emissionStrength: 1.8f,
            scrollSpeed: 10.0f,
            noiseScale: 6.0f,
            displaceAmount: 0.038f,
            alphaClip: 0.32f,
            baseAlpha: 0.86f,
            tailFade: 1.0f);

        StandardMaterial3D sparkMat = CreateStandardMaterial(
            new Color(0.76f, 1.00f, 0.50f),
            new Color(0.24f, 0.96f, 0.32f),
            2.4f);

        return
        [
            new ProjectileVisualPart(
                new SphereMesh { Radius = 0.13f, Height = 0.26f, RadialSegments = 12, Rings = 8 },
                coreMat,
                Vector3.Zero,
                Vector3.Zero,
                Vector3.One),
            new ProjectileVisualPart(
                new SphereMesh { Radius = 0.19f, Height = 0.38f, RadialSegments = 12, Rings = 8 },
                outerShellMat,
                Vector3.Zero,
                Vector3.Zero,
                Vector3.One,
                IsOuterFlame: true),
            new ProjectileVisualPart(
                new CylinderMesh { TopRadius = 0.12f, BottomRadius = 0.01f, Height = 0.42f, RadialSegments = 10, Rings = 4 },
                tailMat,
                new Vector3(-0.24f, 0.0f, 0.0f),
                new Vector3(0.0f, 0.0f, -Mathf.Pi * 0.5f),
                Vector3.One),
            new ProjectileVisualPart(
                new SphereMesh { Radius = 0.038f, Height = 0.076f, RadialSegments = 6, Rings = 4 },
                sparkMat,
                new Vector3(0.0f, 0.15f, 0.12f),
                Vector3.Zero,
                Vector3.One,
                IsOrbitPart: true),
        ];
    }

    private ProjectileVisualPart[] BuildPoisonedDaggerParts()
    {
        _daggerBladeMesh ??= BuildDaggerBladeMesh();

        StandardMaterial3D darkSteelMat = CreateStandardMaterial(
            new Color(0.16f, 0.19f, 0.24f),
            new Color(0.08f, 0.34f, 0.16f),
            0.45f,
            roughness: 0.28f,
            metallic: 0.78f);

        StandardMaterial3D venomBladeMat = CreateStandardMaterial(
            new Color(0.24f, 0.88f, 0.38f),
            new Color(0.26f, 1.00f, 0.38f),
            1.65f,
            roughness: 0.22f,
            metallic: 0.55f);

        StandardMaterial3D venomGlowSheathMat = new()
        {
            AlbedoColor = new Color(0.36f, 1.00f, 0.48f, 0.42f),
            EmissionEnabled = true,
            Emission = new Color(0.24f, 1.00f, 0.36f),
            EmissionEnergyMultiplier = 2.0f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        };

        StandardMaterial3D pommelMat = CreateStandardMaterial(
            new Color(0.42f, 0.96f, 0.52f),
            new Color(0.28f, 1.00f, 0.42f),
            1.4f,
            roughness: 0.30f,
            metallic: 0.45f);

        return
        [
            // Sculpted venom-drenched leaf/tanto dagger blade
            new ProjectileVisualPart(
                _daggerBladeMesh,
                venomBladeMat,
                new Vector3(0.02f, 0.0f, 0.0f),
                Vector3.Zero,
                Vector3.One),

            // Additive toxic venom edge shimmer sheath
            new ProjectileVisualPart(
                _daggerBladeMesh,
                venomGlowSheathMat,
                new Vector3(0.04f, 0.0f, 0.0f),
                Vector3.Zero,
                new Vector3(1.06f, 1.25f, 1.18f)),

            // Dark shadow-steel fuller spine running down blade center
            new ProjectileVisualPart(
                new BoxMesh { Size = new Vector3(0.42f, 0.055f, 0.055f) },
                darkSteelMat,
                new Vector3(0.20f, 0.0f, 0.0f),
                Vector3.Zero,
                Vector3.One),

            // Swept-back assassin crossguard wings
            new ProjectileVisualPart(
                new BoxMesh { Size = new Vector3(0.07f, 0.06f, 0.20f) },
                darkSteelMat,
                new Vector3(-0.02f, 0.0f, 0.11f),
                new Vector3(0.0f, -0.45f, 0.0f),
                Vector3.One),
            new ProjectileVisualPart(
                new BoxMesh { Size = new Vector3(0.07f, 0.06f, 0.20f) },
                darkSteelMat,
                new Vector3(-0.02f, 0.0f, -0.11f),
                new Vector3(0.0f, 0.45f, 0.0f),
                Vector3.One),

            // Wrapped leather grip
            new ProjectileVisualPart(
                new CylinderMesh { TopRadius = 0.038f, BottomRadius = 0.034f, Height = 0.26f, RadialSegments = 6 },
                darkSteelMat,
                new Vector3(-0.18f, 0.0f, 0.0f),
                new Vector3(0.0f, 0.0f, -Mathf.Pi * 0.5f),
                Vector3.One),

            // Glowing venom-emerald pommel ring
            new ProjectileVisualPart(
                new TorusMesh { InnerRadius = 0.032f, OuterRadius = 0.062f, Rings = 10, RingSegments = 6 },
                pommelMat,
                new Vector3(-0.34f, 0.0f, 0.0f),
                Vector3.Zero,
                Vector3.One),
        ];
    }

    private ProjectileVisualPart[] BuildEnemyFireballParts()
    {
        return
        [
            new ProjectileVisualPart(
                new SphereMesh { Radius = 0.25f, Height = 0.50f, RadialSegments = 10, Rings = 6 },
                CreateStandardMaterial(new Color(1.00f, 0.44f, 0.10f), new Color(1.00f, 0.30f, 0.04f), 2.3f),
                Vector3.Zero,
                Vector3.Zero,
                Vector3.One),
            new ProjectileVisualPart(
                new CylinderMesh { TopRadius = 0.20f, BottomRadius = 0.0f, Height = 0.58f, RadialSegments = 8 },
                CreateStandardMaterial(new Color(1.00f, 0.62f, 0.14f, 0.80f), new Color(1.00f, 0.42f, 0.06f), 1.7f, transparent: true),
                new Vector3(-0.34f, 0.0f, 0.0f),
                new Vector3(0.0f, 0.0f, -Mathf.Pi * 0.5f),
                Vector3.One),
        ];
    }

    private ProjectileVisualPart[] BuildGoblinBombParts()
    {
        return
        [
            new ProjectileVisualPart(
                new SphereMesh { Radius = 0.26f, Height = 0.52f, RadialSegments = 10, Rings = 6 },
                CreateStandardMaterial(new Color(0.18f, 0.18f, 0.22f), new Color(0.28f, 0.14f, 0.06f), 0.4f),
                Vector3.Zero,
                Vector3.Zero,
                Vector3.One),
            new ProjectileVisualPart(
                new SphereMesh { Radius = 0.11f, Height = 0.22f, RadialSegments = 8, Rings = 5 },
                CreateStandardMaterial(new Color(1.00f, 0.86f, 0.32f), new Color(1.00f, 0.58f, 0.10f), 2.6f),
                new Vector3(0.0f, 0.28f, 0.0f),
                Vector3.Zero,
                Vector3.One),
        ];
    }

    private ProjectileVisualPart[] BuildEnemyHexBoltParts()
    {
        return
        [
            new ProjectileVisualPart(
                new SphereMesh { Radius = 0.24f, Height = 0.48f, RadialSegments = 10, Rings = 6 },
                CreateStandardMaterial(new Color(0.76f, 0.34f, 1.00f), new Color(0.68f, 0.22f, 1.00f), 2.4f),
                Vector3.Zero,
                Vector3.Zero,
                Vector3.One),
            new ProjectileVisualPart(
                new CylinderMesh { TopRadius = 0.19f, BottomRadius = 0.0f, Height = 0.60f, RadialSegments = 6 },
                CreateStandardMaterial(new Color(0.88f, 0.54f, 1.00f, 0.78f), new Color(0.72f, 0.28f, 1.00f), 1.8f, transparent: true),
                new Vector3(-0.34f, 0.0f, 0.0f),
                new Vector3(0.0f, 0.0f, -Mathf.Pi * 0.5f),
                Vector3.One),
        ];
    }

    private ProjectileVisualPart[] BuildDragonBreathParts()
    {
        return
        [
            new ProjectileVisualPart(
                new SphereMesh { Radius = 0.32f, Height = 0.64f, RadialSegments = 10, Rings = 6 },
                CreateStandardMaterial(new Color(0.46f, 0.98f, 0.72f), new Color(0.30f, 0.95f, 0.62f), 2.5f),
                Vector3.Zero,
                Vector3.Zero,
                Vector3.One),
            new ProjectileVisualPart(
                new CylinderMesh { TopRadius = 0.28f, BottomRadius = 0.0f, Height = 0.78f, RadialSegments = 8 },
                CreateStandardMaterial(new Color(0.92f, 0.88f, 0.58f, 0.78f), new Color(0.56f, 0.96f, 0.68f), 1.85f, transparent: true),
                new Vector3(-0.42f, 0.0f, 0.0f),
                new Vector3(0.0f, 0.0f, -Mathf.Pi * 0.5f),
                Vector3.One),
        ];
    }

    private Material CreateFireballMaterial(
        Color coreColor,
        Color midColor,
        Color edgeColor,
        float emissionStrength,
        float scrollSpeed,
        float noiseScale,
        float displaceAmount,
        float alphaClip,
        float baseAlpha,
        float tailFade)
    {
        if (_fireballShader == null)
        {
            return CreateStandardMaterial(midColor, coreColor, emissionStrength, transparent: baseAlpha < 0.99f || alphaClip > 0.0f);
        }

        var mat = new ShaderMaterial { Shader = _fireballShader };
        mat.SetShaderParameter("core_color", coreColor);
        mat.SetShaderParameter("mid_color", midColor);
        mat.SetShaderParameter("edge_color", edgeColor);
        mat.SetShaderParameter("emission_strength", emissionStrength);
        mat.SetShaderParameter("scroll_speed", scrollSpeed);
        mat.SetShaderParameter("noise_scale", noiseScale);
        mat.SetShaderParameter("displace_amount", displaceAmount);
        mat.SetShaderParameter("alpha_clip", alphaClip);
        mat.SetShaderParameter("base_alpha", baseAlpha);
        mat.SetShaderParameter("tail_fade", tailFade);
        return mat;
    }

    private Material CreateStoneMaterial(
        Color rockDark,
        Color rockMid,
        Color rockLight,
        Color veinColor,
        float veinEmission,
        float veinWidth,
        float rockScale,
        float pulseSpeed)
    {
        if (_stoneShader == null)
        {
            return CreateStandardMaterial(rockMid, veinColor, 0.25f, roughness: 0.90f, metallic: 0.05f);
        }

        var mat = new ShaderMaterial { Shader = _stoneShader };
        mat.SetShaderParameter("rock_dark", rockDark);
        mat.SetShaderParameter("rock_mid", rockMid);
        mat.SetShaderParameter("rock_light", rockLight);
        mat.SetShaderParameter("vein_color", veinColor);
        mat.SetShaderParameter("vein_emission", veinEmission);
        mat.SetShaderParameter("vein_width", veinWidth);
        mat.SetShaderParameter("rock_scale", rockScale);
        mat.SetShaderParameter("pulse_speed", pulseSpeed);
        return mat;
    }

    private Material CreateStarlightMaterial(
        Color coreColor,
        Color midColor,
        Color edgeColor,
        float emissionStrength,
        float scrollSpeed,
        float shimmerFreq,
        float baseAlpha,
        float tailFade)
    {
        if (_starlightShader == null)
        {
            return CreateStandardMaterial(midColor, coreColor, emissionStrength, transparent: baseAlpha < 0.99f || tailFade > 0.0f);
        }

        var mat = new ShaderMaterial { Shader = _starlightShader };
        mat.SetShaderParameter("core_color", coreColor);
        mat.SetShaderParameter("mid_color", midColor);
        mat.SetShaderParameter("edge_color", edgeColor);
        mat.SetShaderParameter("emission_strength", emissionStrength);
        mat.SetShaderParameter("scroll_speed", scrollSpeed);
        mat.SetShaderParameter("shimmer_freq", shimmerFreq);
        mat.SetShaderParameter("base_alpha", baseAlpha);
        mat.SetShaderParameter("tail_fade", tailFade);
        return mat;
    }

    private ShaderMaterial? CreateTrailMaterial(TrailStyle style)
    {
        if (_trailShader == null)
        {
            return null;
        }

        var mat = new ShaderMaterial { Shader = _trailShader };
        mat.SetShaderParameter("head_color", style.HeadColor);
        mat.SetShaderParameter("tail_color", style.TailColor);
        mat.SetShaderParameter("intensity", style.Intensity);
        mat.SetShaderParameter("scroll_speed", style.ScrollSpeed);
        mat.SetShaderParameter("streak_freq", style.StreakFreq);
        return mat;
    }

    private static StandardMaterial3D CreateStandardMaterial(
        Color albedo,
        Color emission,
        float emissionEnergy,
        bool transparent = false,
        float roughness = 0.45f,
        float metallic = 0.0f)
    {
        return new StandardMaterial3D
        {
            AlbedoColor = albedo,
            EmissionEnabled = true,
            Emission = emission,
            EmissionEnergyMultiplier = emissionEnergy,
            Roughness = roughness,
            Metallic = metallic,
            Transparency = transparent
                ? BaseMaterial3D.TransparencyEnum.Alpha
                : BaseMaterial3D.TransparencyEnum.Disabled,
        };
    }

    /// <summary>
    /// Builds a faceted barbed ivory tusk spearhead pointing along +X.
    /// </summary>
    private static ArrayMesh BuildTuskSpearheadMesh()
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);

        Vector3 tip = new(0.56f, 0.0f, 0.0f);
        Vector3 baseCenter = new(0.0f, 0.0f, 0.0f);
        Vector3 topRidge = new(0.14f, 0.075f, 0.0f);
        Vector3 botRidge = new(0.14f, -0.075f, 0.0f);
        Vector3 leftBarb = new(-0.04f, 0.0f, 0.16f);
        Vector3 rightBarb = new(-0.04f, 0.0f, -0.16f);
        Vector3 leftShoulder = new(0.18f, 0.0f, 0.135f);
        Vector3 rightShoulder = new(0.18f, 0.0f, -0.135f);

        // Front faceted diamond blade (+Y faces)
        AddFlatTri(st, tip, leftShoulder, topRidge);
        AddFlatTri(st, tip, topRidge, rightShoulder);
        AddFlatTri(st, topRidge, leftShoulder, leftBarb);
        AddFlatTri(st, topRidge, rightBarb, rightShoulder);
        AddFlatTri(st, topRidge, leftBarb, baseCenter);
        AddFlatTri(st, topRidge, baseCenter, rightBarb);

        // Underside faceted diamond blade (-Y faces)
        AddFlatTri(st, tip, botRidge, leftShoulder);
        AddFlatTri(st, tip, rightShoulder, botRidge);
        AddFlatTri(st, botRidge, leftBarb, leftShoulder);
        AddFlatTri(st, botRidge, rightShoulder, rightBarb);
        AddFlatTri(st, botRidge, baseCenter, leftBarb);
        AddFlatTri(st, botRidge, rightBarb, baseCenter);

        return st.Commit();
    }

    /// <summary>
    /// Builds a sculpted, craggy, flat-faceted granite boulder/rock chunk (subdivided icosahedron
    /// with deterministic rugged displacement and outward-facing normals).
    /// </summary>
    private static ArrayMesh BuildStoneShardMesh()
    {
        const float phi = 1.61803398875f;
        Vector3[] baseVerts =
        [
            new Vector3(-1, phi, 0).Normalized(),
            new Vector3(1, phi, 0).Normalized(),
            new Vector3(-1, -phi, 0).Normalized(),
            new Vector3(1, -phi, 0).Normalized(),
            new Vector3(0, -1, phi).Normalized(),
            new Vector3(0, 1, phi).Normalized(),
            new Vector3(0, -1, -phi).Normalized(),
            new Vector3(0, 1, -phi).Normalized(),
            new Vector3(phi, 0, -1).Normalized(),
            new Vector3(phi, 0, 1).Normalized(),
            new Vector3(-phi, 0, -1).Normalized(),
            new Vector3(-phi, 0, 1).Normalized(),
        ];

        int[,] baseFaces =
        {
            { 0, 11, 5 }, { 0, 5, 1 }, { 0, 1, 7 }, { 0, 7, 10 }, { 0, 10, 11 },
            { 1, 5, 9 }, { 5, 11, 4 }, { 11, 10, 2 }, { 10, 7, 6 }, { 7, 1, 8 },
            { 3, 9, 4 }, { 3, 4, 2 }, { 3, 2, 6 }, { 3, 6, 8 }, { 3, 8, 9 },
            { 4, 9, 5 }, { 2, 4, 11 }, { 6, 2, 10 }, { 8, 6, 7 }, { 9, 8, 1 },
        };

        static Vector3 DisplaceRockVertex(Vector3 dir)
        {
            // Deterministic multi-frequency craggy rock displacement
            float n1 = MathF.Sin(dir.X * 4.3f + dir.Y * 3.1f) * MathF.Cos(dir.Z * 3.7f - dir.X * 2.1f);
            float n2 = MathF.Sin(dir.Y * 7.1f - dir.Z * 5.9f + 1.4f) * MathF.Cos(dir.X * 6.3f + 0.8f);
            float ridge = 1.0f - MathF.Abs(MathF.Sin(dir.X * 3.2f + dir.Z * 4.1f - dir.Y * 2.4f));
            float radius = 0.245f + n1 * 0.048f + n2 * 0.022f + (ridge - 0.5f) * 0.036f;

            // Slightly chunky/angular proportions so it reads as a broken hunk of gargoyle stone
            return new Vector3(
                dir.X * radius * 1.18f,
                dir.Y * radius * 0.92f,
                dir.Z * radius * 0.96f);
        }

        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);

        int faceCount = baseFaces.GetLength(0);
        for (int i = 0; i < faceCount; i++)
        {
            Vector3 v0 = baseVerts[baseFaces[i, 0]];
            Vector3 v1 = baseVerts[baseFaces[i, 1]];
            Vector3 v2 = baseVerts[baseFaces[i, 2]];

            // 1x midpoint subdivision (20 -> 80 craggy flat-shaded rock facets)
            Vector3 m01 = (v0 + v1).Normalized();
            Vector3 m12 = (v1 + v2).Normalized();
            Vector3 m20 = (v2 + v0).Normalized();

            Vector3 p0 = DisplaceRockVertex(v0);
            Vector3 p1 = DisplaceRockVertex(v1);
            Vector3 p2 = DisplaceRockVertex(v2);
            Vector3 pm01 = DisplaceRockVertex(m01);
            Vector3 pm12 = DisplaceRockVertex(m12);
            Vector3 pm20 = DisplaceRockVertex(m20);

            AddOutwardFlatTri(st, p0, pm01, pm20);
            AddOutwardFlatTri(st, p1, pm12, pm01);
            AddOutwardFlatTri(st, p2, pm20, pm12);
            AddOutwardFlatTri(st, pm01, pm12, pm20);
        }

        return st.Commit();
    }

    /// <summary>
    /// Builds a small irregular jagged rock pebble/chip for orbiting debris and shatter particles.
    /// </summary>
    private static ArrayMesh BuildRockChipMesh()
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);

        Vector3 top = new(0.015f, 0.072f, -0.010f);
        Vector3 bot = new(-0.018f, -0.062f, 0.014f);
        Vector3[] ring =
        [
            new Vector3(0.088f, 0.014f, 0.018f),
            new Vector3(0.012f, -0.018f, 0.076f),
            new Vector3(-0.074f, 0.020f, 0.012f),
            new Vector3(-0.010f, -0.012f, -0.072f),
        ];

        for (int i = 0; i < ring.Length; i++)
        {
            Vector3 a = ring[i];
            Vector3 b = ring[(i + 1) % ring.Length];
            AddOutwardFlatTri(st, top, a, b);
            AddOutwardFlatTri(st, bot, b, a);
        }

        return st.Commit();
    }

    /// <summary>
    /// Builds a sleek flat diamond-beveled assassin throwing dagger blade pointing along +X.
    /// </summary>
    private static ArrayMesh BuildDaggerBladeMesh()
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);

        Vector3 tip = new(0.62f, 0.0f, 0.0f);
        Vector3 root = new(0.0f, 0.0f, 0.0f);
        Vector3 midTop = new(0.24f, 0.038f, 0.0f);
        Vector3 midBot = new(0.24f, -0.038f, 0.0f);
        Vector3 leftEdge = new(0.20f, 0.0f, 0.115f);
        Vector3 rightEdge = new(0.20f, 0.0f, -0.115f);
        Vector3 rootLeft = new(0.0f, 0.0f, 0.075f);
        Vector3 rootRight = new(0.0f, 0.0f, -0.075f);

        // Top bevels
        AddFlatTri(st, tip, leftEdge, midTop);
        AddFlatTri(st, tip, midTop, rightEdge);
        AddFlatTri(st, midTop, leftEdge, rootLeft);
        AddFlatTri(st, midTop, rootLeft, root);
        AddFlatTri(st, midTop, root, rootRight);
        AddFlatTri(st, midTop, rootRight, rightEdge);

        // Bottom bevels
        AddFlatTri(st, tip, midBot, leftEdge);
        AddFlatTri(st, tip, rightEdge, midBot);
        AddFlatTri(st, midBot, rootLeft, leftEdge);
        AddFlatTri(st, midBot, root, rootLeft);
        AddFlatTri(st, midBot, rootRight, root);
        AddFlatTri(st, midBot, rightEdge, rootRight);

        return st.Commit();
    }

    /// <summary>
    /// Builds a sculpted, faceted 4-fin celestial starlight lance pointing along +X
    /// with crisp star-point ridges and pinched inner valleys.
    /// </summary>
    private static ArrayMesh BuildStarlightLanceMesh()
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);

        Vector3 frontTip = new(0.46f, 0.0f, 0.0f);
        Vector3 rearTip = new(-0.26f, 0.0f, 0.0f);

        const float ringX = 0.08f;
        const float outerR = 0.145f;
        const float innerR = 0.056f;
        const float diag = 0.70710678f;

        Vector3[] starRing =
        [
            new Vector3(ringX, outerR, 0.0f),
            new Vector3(ringX, innerR * diag, innerR * diag),
            new Vector3(ringX, 0.0f, outerR),
            new Vector3(ringX, -innerR * diag, innerR * diag),
            new Vector3(ringX, -outerR, 0.0f),
            new Vector3(ringX, -innerR * diag, -innerR * diag),
            new Vector3(ringX, 0.0f, -outerR),
            new Vector3(ringX, innerR * diag, -innerR * diag),
        ];

        for (int i = 0; i < starRing.Length; i++)
        {
            Vector3 a = starRing[i];
            Vector3 b = starRing[(i + 1) % starRing.Length];
            AddOutwardFlatTri(st, frontTip, a, b);
            AddOutwardFlatTri(st, rearTip, b, a);
        }

        return st.Commit();
    }

    /// <summary>
    /// Builds a miniature 3D faceted star crystal for Mythic's orbiting starlight motes.
    /// </summary>
    private static ArrayMesh BuildStarSparkMesh()
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);

        const float arm = 0.085f;
        const float pinch = 0.022f;

        Vector3 px = new(arm, 0.0f, 0.0f);
        Vector3 nx = new(-arm, 0.0f, 0.0f);
        Vector3 py = new(0.0f, arm, 0.0f);
        Vector3 ny = new(0.0f, -arm, 0.0f);
        Vector3 pz = new(0.0f, 0.0f, arm);
        Vector3 nz = new(0.0f, 0.0f, -arm);

        // Pinched 4-point star waist in the YZ plane, plus sharp +X/-X crystal tips
        Vector3[] ring =
        [
            py,
            new Vector3(0.0f, pinch, pinch),
            pz,
            new Vector3(0.0f, -pinch, pinch),
            ny,
            new Vector3(0.0f, -pinch, -pinch),
            nz,
            new Vector3(0.0f, pinch, -pinch),
        ];

        for (int i = 0; i < ring.Length; i++)
        {
            Vector3 a = ring[i];
            Vector3 b = ring[(i + 1) % ring.Length];
            AddOutwardFlatTri(st, px, a, b);
            AddOutwardFlatTri(st, nx, b, a);
        }

        return st.Commit();
    }

    private static void AddFlatTri(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c)
    {
        Vector3 n = (b - a).Cross(c - a).Normalized();
        st.SetNormal(n);
        st.AddVertex(a);
        st.SetNormal(n);
        st.AddVertex(b);
        st.SetNormal(n);
        st.AddVertex(c);
    }

    /// <summary>
    /// Adds a flat-shaded triangle guaranteed to use Godot's outward clockwise front-face winding
    /// and outward-pointing surface normal for origin-centered convex/star-shaped rock meshes.
    /// </summary>
    private static void AddOutwardFlatTri(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c)
    {
        Vector3 center = (a + b + c) * (1.0f / 3.0f);
        Vector3 outward = (c - a).Cross(b - a);
        if (outward.Dot(center) < 0.0f)
        {
            (b, c) = (c, b);
            outward = (c - a).Cross(b - a);
        }

        Vector3 n = outward.Normalized();
        st.SetNormal(n);
        st.AddVertex(a);
        st.SetNormal(n);
        st.AddVertex(b);
        st.SetNormal(n);
        st.AddVertex(c);
    }
}
