using System;
using System.Collections.Generic;
using ArcaneGuantlet.Combat;
using ArcaneGuantlet.Core;
using ArcaneGuantlet.Entities;
using Godot;

namespace ArcaneGuantlet.Levels;

/// <summary>
/// Purely visual 3D presentation renderer for procedural <see cref="DungeonMap"/> floors.
/// Instantiates the 2.0m-grid dark-fantasy .glb dungeon kit, textured stone floor,
/// flickering wall torches, and animated arcane floor rings without any gameplay logic.
/// </summary>
public partial class DungeonRenderer : Node3D
{
    public const string FloorTexturePath = "res://assets/textures/dungeon_floor.png";
    public const string WallSegmentPath = "res://assets/models/wall_segment.glb";
    public const string WallCrackedPath = "res://assets/models/wall_cracked.glb";
    public const string PillarPath = "res://assets/models/pillar.glb";
    public const string LockedDoorPath = "res://assets/models/locked_door.glb";
    public const string TeleporterPadPath = "res://assets/models/teleporter_pad.glb";
    public const string ExitStairsPath = "res://assets/models/exit_stairs.glb";
    public const string WallTorchPath = "res://assets/models/wall_torch.glb";
    public const string WallOccluderShaderPath = "res://assets/shaders/wall_occluder.gdshader";
    public const string HazardSporeMushroomPath = "res://assets/models/hazard_spore_mushroom.glb";
    public const string HazardLavaRimPath = "res://assets/models/hazard_lava_rim.glb";
    public const string HazardArcaneRunePath = "res://assets/models/hazard_arcane_rune.glb";
    public const string HazardBoneClusterPath = "res://assets/models/hazard_bone_cluster.glb";
    public const string HazardSporeMossShaderPath = "res://assets/shaders/hazard_spore_moss.gdshader";
    public const string HazardLavaPoolShaderPath = "res://assets/shaders/hazard_lava_pool.gdshader";
    public const string HazardArcaneRuneShaderPath = "res://assets/shaders/hazard_arcane_rune.gdshader";
    public const string HazardBoneAshShaderPath = "res://assets/shaders/hazard_bone_ash.gdshader";

    public const int MaxTorchLights = 16;

    /// <summary>
    /// Target screen-space Bayer dither fade (0 = opaque, 1 = invisible) for
    /// walls/pillars/doors occluding a hero, creature, or object on their North side.
    /// At 0.75 (12/16 pixels cleared), heroes/enemies/objects behind even thick multi-tile walls
    /// show through crisply without alpha stacking, while ~25% of the stone wall stays visible.
    /// </summary>
    public const float OccludedWallTransparency = 0.75f;

    /// <summary>
    /// Gentler max Bayer dither fade for freestanding interior pillars so they remain
    /// clearly readable as solid obstacles while still revealing entities behind them.
    /// </summary>
    public const float OccludedPillarTransparency = 0.45f;

    /// <summary>
    /// World-Y height (in meters) below which a fading pillar's stepped stone plinth
    /// remains 100% opaque so its floor footprint is always clearly visible.
    /// </summary>
    public const float PillarOpaqueBaseHeight = 0.55f;

    private static readonly StringName ParamAlbedoColor = new("albedo_color");
    private static readonly StringName ParamAlbedoTex = new("albedo_tex");
    private static readonly StringName ParamUseAlbedoTex = new("use_albedo_tex");
    private static readonly StringName ParamRoughnessVal = new("roughness_val");
    private static readonly StringName ParamMetallicVal = new("metallic_val");
    private static readonly StringName ParamEmissionColor = new("emission_color");
    private static readonly StringName ParamEmissionEnergy = new("emission_energy");
    private static readonly StringName ParamWallFade = new("wall_fade");
    private static readonly StringName ParamFadeMinY = new("fade_min_y");
    private static readonly StringName ParamHazardPhase = new("phase");
    private static readonly StringName ParamHazardArmed = new("armed");

    private const float WallFadeOutSpeed = 12.0f;
    private const float WallFadeInSpeed = 7.0f;
    private const float WallOccluderHeight = 3.4f;
    private const float PillarOccluderHeight = 3.75f;
    private const float MaxOccluderHeight = 3.75f;
    private const float OcclusionCullHalfWidthX = 18.0f;
    private const float OcclusionCullHalfDepthZ = 14.0f;
    private const int BatchChunkTiles = 8;

    private enum BatchKind : byte
    {
        None = 0,
        Wall = 1,
        Pillar = 2,
    }

    private sealed class GlbSubMesh
    {
        public required Mesh Mesh { get; init; }
        public required Transform3D LocalTransform { get; init; }
    }

    private sealed class MultiMeshBatch
    {
        public required List<MultiMeshInstance3D> Instances { get; init; }
        public required List<Transform3D> SubMeshLocalTransforms { get; init; }
    }

    private sealed class PooledFadeNode
    {
        public required Node3D Root { get; init; }
        public required List<MeshInstance3D> Meshes { get; init; }
    }

    private sealed class SwappableOccluderMesh
    {
        public required MeshInstance3D Mesh { get; init; }
        public Material? OriginalOverride { get; init; }
        public ShaderMaterial? FadeOverride { get; init; }
        public Material?[]? OriginalSurfaceMaterials { get; init; }
        public ShaderMaterial?[]? FadeSurfaceMaterials { get; init; }
    }

    private sealed class OccludableWallEntry
    {
        public required int GridX { get; init; }
        public required int GridZ { get; init; }
        public required Vector2 WorldCenter { get; init; }
        public required float HalfExtent { get; init; }
        public required float Height { get; init; }
        public required bool IsSecretWall { get; init; }
        public bool IsPillar { get; init; }
        public required List<SwappableOccluderMesh> Meshes { get; init; }
        public BatchKind BatchKind { get; init; } = BatchKind.None;
        public MultiMeshBatch? Batch { get; set; }
        public int BatchIndex { get; init; } = -1;
        public Transform3D TileTransform { get; init; } = Transform3D.Identity;
        public PooledFadeNode? ActiveFadeNode { get; set; }
        public bool UsingFadeMaterials { get; set; }
        public float CurrentTransparency { get; set; }
        public float TargetTransparency { get; set; }
        public bool IsRemoved { get; set; }
    }

    private sealed class TorchVisual
    {
        public OmniLight3D? Light { get; init; }
        public MeshInstance3D? Flame { get; init; }
        public required Vector2 WorldXZ { get; init; }
        public required float Phase { get; init; }
        public required float BaseEnergy { get; init; }
    }

    private sealed class AnimatedRingVisual
    {
        public required MeshInstance3D Mesh { get; init; }
        public required StandardMaterial3D Material { get; init; }
        public required Color BaseColor { get; init; }
        public required float Phase { get; init; }
        public required float BaseEnergy { get; init; }
        public required float BaseScale { get; init; }
        public bool IsTeleporter { get; init; }
    }

    private sealed class HazardMoteVisual
    {
        public required MeshInstance3D Mesh { get; init; }
        public required float BaseX { get; init; }
        public required float BaseZ { get; init; }
        public required float PhaseOffset { get; init; }
        public required float MaxHeight { get; init; }
        public required float BaseScale { get; init; }
    }

    private sealed class FloorHazardVisual
    {
        public required int Index { get; init; }
        public required BiomeHazardKind Kind { get; init; }
        public required Vector2 WorldXZ { get; init; }
        public required Node3D Root { get; init; }
        public Node3D? PropNode { get; init; }
        public Vector3 BasePropScale { get; init; } = Vector3.One;
        public ShaderMaterial? SplotchShaderMaterial { get; init; }
        public List<StandardMaterial3D>? GlowMaterials { get; init; }
        public List<Color>? BaseEmissions { get; init; }
        public List<float>? BaseEmissionEnergies { get; init; }
        public List<HazardMoteVisual>? Motes { get; init; }
        public float Phase { get; init; }
        public bool IsArmed { get; set; }
        public bool LastAppliedArmed { get; set; }
    }

    private sealed class ExitPortalVisual
    {
        public required bool IsWarp { get; init; }
        public bool IsLocked { get; set; }
        public ShaderMaterial? VortexMaterial { get; init; }
        public ShaderMaterial? BeamMaterial { get; init; }
        public MeshInstance3D? BeamMesh { get; init; }
        public MeshInstance3D? KeystoneMesh { get; init; }
        public StandardMaterial3D? KeystoneMaterial { get; init; }
        public MeshInstance3D? HaloRingMesh { get; init; }
        public StandardMaterial3D? HaloRingMaterial { get; init; }
        public StandardMaterial3D? GroundRingMaterial { get; init; }
        public OmniLight3D? Light { get; init; }
        public List<HazardMoteVisual>? Motes { get; init; }
        public StandardMaterial3D? MoteMaterial { get; init; }
        public float KeystoneBaseY { get; init; }
        public float HaloBaseY { get; init; }
    }

    private bool _assetsLoaded;
    private bool _environmentBuilt;
    private Godot.Environment? _environment;
    private DirectionalLight3D? _directionalLight;
    private BiomeTheme _currentTheme = BiomeTheme.ForBiome(DungeonBiome.SunkenKeep);
    private Texture2D? _floorTexture;
    private PackedScene? _wallSegmentScene;
    private PackedScene? _wallCrackedScene;
    private PackedScene? _pillarScene;
    private PackedScene? _lockedDoorScene;
    private PackedScene? _teleporterPadScene;
    private PackedScene? _exitStairsScene;
    private PackedScene? _wallTorchScene;
    private Shader? _wallOccluderShader;
    private PackedScene? _hazardSporeMushroomScene;
    private PackedScene? _hazardLavaRimScene;
    private PackedScene? _hazardArcaneRuneScene;
    private PackedScene? _hazardBoneClusterScene;
    private Shader? _hazardSporeMossShader;
    private Shader? _hazardLavaPoolShader;
    private Shader? _hazardArcaneRuneShader;
    private Shader? _hazardBoneAshShader;
    private Shader? _exitVortexShader;
    private Shader? _exitBeamShader;
    private SphereMesh? _hazardMoteMesh;
    private readonly Dictionary<StandardMaterial3D, ShaderMaterial> _wallFadeMaterialCache = new();
    private readonly Dictionary<(StandardMaterial3D Source, Color Tint), StandardMaterial3D> _biomeTintedMaterialCache = new();
    private readonly Dictionary<(Mesh Source, Color Tint), Mesh> _biomeTintedMeshCache = new();

    private BoxMesh? _fallbackWallMesh;
    private BoxMesh? _fallbackDoorMesh;
    private CylinderMesh? _fallbackPillarMesh;
    private CylinderMesh? _fallbackPadMesh;
    private TorusMesh? _floorRingMesh;
    private SphereMesh? _flameMesh;
    private StandardMaterial3D? _fallbackStoneMat;
    private StandardMaterial3D? _fallbackDoorMat;
    private StandardMaterial3D? _flameMat;
    private StandardMaterial3D? _secretHintMat;

    private DungeonMap? _currentMap;
    private Node3D? _floorGeometryRoot;
    private Node3D? _fadePoolRoot;
    private Node3D? _bossExitBarrier;

    private List<GlbSubMesh>? _wallTemplate;
    private List<GlbSubMesh>? _pillarTemplate;
    private readonly Stack<PooledFadeNode> _wallFadePool = new(16);
    private readonly Stack<PooledFadeNode> _pillarFadePool = new(8);
    private Vector2 _lastCameraFocusXZ;
    private bool _hasLastCameraFocus;

    private readonly List<TorchVisual> _torches = new(24);
    private readonly List<AnimatedRingVisual> _animatedRings = new(16);
    private float _teleporterCooldownRemaining;
    private readonly List<ExitPortalVisual> _exitVisuals = new(4);
    private readonly List<FloorHazardVisual> _floorHazardVisuals = new(16);
    private readonly Dictionary<Vector2I, Node3D> _crackedWallNodes = new(8);
    private readonly Dictionary<Vector2I, Node3D> _secretWallNodes = new(8);
    private readonly Dictionary<int, List<Node3D>> _doorGroupNodes = new(8);
    private readonly List<OccludableWallEntry> _occludableWalls = new(256);
    private readonly List<Vector2> _staticFloorObjectPositions = new(16);
    private readonly List<DungeonRoomRect> _secretRooms = new(4);
    private readonly List<bool> _secretRoomRevealed = new(4);
    private OccludableWallEntry?[]? _wallGrid;
    private int _wallGridWidth;
    private int _wallGridHeight;

    private float _elapsedTime;
    private float _exitWaitingRatio;
    private float _exitEntryPulseTimer;

    public override void _Ready()
    {
        EnsureInitialized();
    }

    public override void _Process(double delta)
    {
        _elapsedTime += (float)delta;

        for (int i = 0; i < _torches.Count; i++)
        {
            TorchVisual torch = _torches[i];
            if (_hasLastCameraFocus)
            {
                float dx = torch.WorldXZ.X - _lastCameraFocusXZ.X;
                float dz = torch.WorldXZ.Y - _lastCameraFocusXZ.Y;
                if (dx * dx + dz * dz > 28.0f * 28.0f)
                {
                    continue;
                }
            }

            float ph = torch.Phase;
            float flicker = Mathf.Sin(_elapsedTime * 11.0f + ph) * 0.18f
                + Mathf.Sin(_elapsedTime * 23.0f + ph * 1.7f) * 0.10f;

            if (torch.Light != null)
            {
                torch.Light.LightEnergy = torch.BaseEnergy + flicker;
            }

            if (torch.Flame != null)
            {
                float flameScale = 1.0f + flicker * 0.35f;
                torch.Flame.Scale = new Vector3(flameScale, flameScale * 1.15f, flameScale);
            }
        }

        if (_teleporterCooldownRemaining > 0.0f)
        {
            _teleporterCooldownRemaining = MathF.Max(0.0f, _teleporterCooldownRemaining - (float)delta);
        }

        float teleporterRecharge = _teleporterCooldownRemaining > 0.0f
            ? 1.0f - Math.Clamp(_teleporterCooldownRemaining / GameSimulation.TeleporterCooldownSeconds, 0.0f, 1.0f)
            : 1.0f;

        for (int i = 0; i < _animatedRings.Count; i++)
        {
            AnimatedRingVisual ring = _animatedRings[i];
            if (!GodotObject.IsInstanceValid(ring.Mesh))
            {
                continue;
            }

            if (ring.IsTeleporter && _teleporterCooldownRemaining > 0.0f)
            {
                // Dim and shrink teleporter rings while on cooldown so players can see them recharging.
                float energyFactor = Mathf.Lerp(0.12f, 0.50f, teleporterRecharge);
                float alphaFactor = Mathf.Lerp(0.22f, 0.55f, teleporterRecharge);
                float scaleFactor = Mathf.Lerp(0.76f, 0.92f, teleporterRecharge);
                ring.Material.EmissionEnergyMultiplier = ring.BaseEnergy * energyFactor;
                ring.Material.AlbedoColor = new Color(
                    ring.BaseColor.R,
                    ring.BaseColor.G,
                    ring.BaseColor.B,
                    ring.BaseColor.A * alphaFactor);
                float cooldownScale = ring.BaseScale * scaleFactor;
                ring.Mesh.Scale = new Vector3(cooldownScale, 0.18f, cooldownScale);
                continue;
            }

            float pulse = Mathf.Sin(_elapsedTime * 3.2f + ring.Phase);
            ring.Material.EmissionEnergyMultiplier = ring.BaseEnergy + pulse * 0.45f;
            ring.Material.AlbedoColor = ring.BaseColor;
            float scale = ring.BaseScale * (1.0f + pulse * 0.04f);
            ring.Mesh.Scale = new Vector3(scale, 0.18f, scale);
        }

        AnimateFloorHazards();
        AnimateExitPortals((float)delta);
    }

    /// <summary>
    /// Rebuilds all 3D floor geometry, walls, doors, teleporters, exits, and flickering torches
    /// from the given <see cref="DungeonMap"/>.
    /// </summary>
    public void BuildFromMap(DungeonMap map)
    {
        ArgumentNullException.ThrowIfNull(map);
        EnsureInitialized();

        _currentMap = map;
        _currentTheme = BiomeTheme.ForFloor(map.FloorNumber, map.IsTreasureRoom);
        ApplyBiomeEnvironment(_currentTheme);
        ClearCurrentFloorGeometry();

        _wallGridWidth = map.Width;
        _wallGridHeight = map.Height;
        _wallGrid = new OccludableWallEntry?[map.Width * map.Height];

        IReadOnlyList<DungeonRoomRect> rooms = map.Rooms;
        for (int i = 0; i < rooms.Count; i++)
        {
            if (rooms[i].IsSecretRoom)
            {
                _secretRooms.Add(rooms[i]);
                _secretRoomRevealed.Add(false);
            }
        }

        _floorGeometryRoot = new Node3D { Name = $"DungeonFloor_{map.FloorNumber}" };
        AddChild(_floorGeometryRoot);

        BuildStoneFloor(_floorGeometryRoot, map);
        BuildTileGeometry(_floorGeometryRoot, map);
        BuildTorches(_floorGeometryRoot, map);
        BuildFloorHazards(_floorGeometryRoot, map);
    }

    /// <summary>
    /// Synchronizes procedural biome floor splotches with deterministic simulation state
    /// (hiding destroyed mushrooms/runes/bones and triggering armed rune telegraph flashes).
    /// </summary>
    public void SyncFloorHazards(IReadOnlyList<SimFloorHazard> hazards)
    {
        int count = Math.Min(_floorHazardVisuals.Count, hazards.Count);
        for (int i = 0; i < count; i++)
        {
            FloorHazardVisual vis = _floorHazardVisuals[i];
            SimFloorHazard sim = hazards[i];
            if (!GodotObject.IsInstanceValid(vis.Root))
            {
                continue;
            }

            vis.Root.Visible = !sim.IsDestroyed;
            vis.IsArmed = sim.IsArmed;
        }
    }

    /// <summary>
    /// Smoothly fades walls, pillars, doors, and mounted wall torches that visually occlude
    /// living heroes, active enemies, generators, pickups, turrets, soul stones, or floor objects
    /// on their North side from the angled 2.5D camera's viewpoint.
    /// </summary>
    public void UpdateWallTransparency(
        Camera3D? camera,
        GameSimulation? simulation,
        float alpha,
        float delta)
    {
        if (_currentMap == null
            || _wallGrid == null
            || _occludableWalls.Count == 0
            || camera == null
            || !camera.IsInsideTree()
            || simulation == null)
        {
            return;
        }

        float dt = MathF.Max(0.0f, delta);
        Vector3 camPos = camera.GlobalPosition;
        if (camPos.Y <= 0.5f)
        {
            return;
        }

        Vector2 camFocusXZ = camera is SharedCamera sharedCam
            ? new Vector2(sharedCam.CurrentFocus.X, sharedCam.CurrentFocus.Z)
            : new Vector2(camPos.X, camPos.Z - GameSimulation.DefaultCameraOffset.Z);
        _lastCameraFocusXZ = camFocusXZ;
        _hasLastCameraFocus = true;

        // Reset all wall targets to opaque for this frame.
        for (int i = 0; i < _occludableWalls.Count; i++)
        {
            _occludableWalls[i].TargetTransparency = 0.0f;
        }

        UpdateSecretRoomRevealStates(_currentMap, simulation);

        // 1. Living heroes (always reveal occluding walls, even an unrevealed SecretWall if a hero is behind it).
        IReadOnlyList<SimHeroState> heroes = simulation.Heroes;
        for (int i = 0; i < heroes.Count; i++)
        {
            SimHeroState hero = heroes[i];
            if (!hero.IsInPlay)
            {
                continue;
            }

            Vector2 heroPos = hero.PrevPosition.Lerp(hero.Position, alpha);
            MarkOccludingWallsForEntity(
                _currentMap,
                camPos,
                camFocusXZ,
                heroPos,
                entityBaseY: 0.30f,
                entityRadius: 0.72f,
                allowSecretWallFade: true);
        }

        // 2. Active enemies / creatures.
        IReadOnlyList<SimEnemyState> enemies = simulation.Enemies.Enemies;
        for (int i = 0; i < enemies.Count; i++)
        {
            SimEnemyState enemy = enemies[i];
            if (!enemy.IsAlive)
            {
                continue;
            }

            Vector2 enemyPos = enemy.PrevPosition.Lerp(enemy.Position, alpha);
            if (IsInsideUnrevealedSecretRoom(_currentMap, enemyPos))
            {
                continue;
            }

            float radius = MathF.Max(0.60f, enemy.CollisionRadius * 1.15f);
            MarkOccludingWallsForEntity(
                _currentMap,
                camPos,
                camFocusXZ,
                enemyPos,
                entityBaseY: 0.30f,
                entityRadius: radius,
                allowSecretWallFade: false);
        }

        // 3. Active enemy generators.
        IReadOnlyList<SimGeneratorState> generators = simulation.Generators.Generators;
        for (int i = 0; i < generators.Count; i++)
        {
            SimGeneratorState gen = generators[i];
            if (!gen.IsAlive || IsInsideUnrevealedSecretRoom(_currentMap, gen.Position))
            {
                continue;
            }

            MarkOccludingWallsForEntity(
                _currentMap,
                camPos,
                camFocusXZ,
                gen.Position,
                entityBaseY: 0.35f,
                entityRadius: 0.85f,
                allowSecretWallFade: false);
        }

        // 4. Active floor pickups (food, potions, gold, keys, upgrades, amulets, chests).
        IReadOnlyList<SimFloorPickup> pickups = simulation.Potions.FloorPickups;
        for (int i = 0; i < pickups.Count; i++)
        {
            SimFloorPickup pickup = pickups[i];
            if (!pickup.IsActive || IsInsideUnrevealedSecretRoom(_currentMap, pickup.Position))
            {
                continue;
            }

            MarkOccludingWallsForEntity(
                _currentMap,
                camPos,
                camFocusXZ,
                pickup.Position,
                entityBaseY: 0.20f,
                entityRadius: 0.55f,
                allowSecretWallFade: false);
        }

        // 5. Active Imp Turrets.
        IReadOnlyList<SimImpTurret> turrets = simulation.Potions.ImpTurrets;
        for (int i = 0; i < turrets.Count; i++)
        {
            SimImpTurret turret = turrets[i];
            if (!turret.IsActive)
            {
                continue;
            }

            MarkOccludingWallsForEntity(
                _currentMap,
                camPos,
                camFocusXZ,
                turret.Position,
                entityBaseY: 0.25f,
                entityRadius: 0.60f,
                allowSecretWallFade: false);
        }

        // 6. Active Soul Stones (fallen co-op heroes).
        IReadOnlyList<SimSoulStone> soulStones = simulation.SoulStones;
        for (int i = 0; i < soulStones.Count; i++)
        {
            SimSoulStone stone = soulStones[i];
            if (!stone.IsActive)
            {
                continue;
            }

            MarkOccludingWallsForEntity(
                _currentMap,
                camPos,
                camFocusXZ,
                stone.Position,
                entityBaseY: 0.20f,
                entityRadius: 0.65f,
                allowSecretWallFade: true);
        }

        // 7. Static interactive floor objects (teleporters, exit stairs, warps, treasure portals).
        for (int i = 0; i < _staticFloorObjectPositions.Count; i++)
        {
            Vector2 objPos = _staticFloorObjectPositions[i];
            if (IsInsideUnrevealedSecretRoom(_currentMap, objPos))
            {
                continue;
            }

            MarkOccludingWallsForEntity(
                _currentMap,
                camPos,
                camFocusXZ,
                objPos,
                entityBaseY: 0.15f,
                entityRadius: 0.80f,
                allowSecretWallFade: false);
        }

        // Smoothly interpolate each wall's transparency and apply to its MeshInstance3D descendants.
        float fadeOutAlpha = 1.0f - MathF.Exp(-WallFadeOutSpeed * dt);
        float fadeInAlpha = 1.0f - MathF.Exp(-WallFadeInSpeed * dt);

        for (int i = 0; i < _occludableWalls.Count; i++)
        {
            OccludableWallEntry entry = _occludableWalls[i];
            if (entry.IsRemoved)
            {
                continue;
            }

            float target = entry.TargetTransparency;
            float current = entry.CurrentTransparency;
            if (MathF.Abs(target - current) < 0.0005f)
            {
                continue;
            }

            float blend = target > current ? fadeOutAlpha : fadeInAlpha;
            float next = Mathf.Lerp(current, target, blend);
            if (target == 0.0f && next < 0.005f)
            {
                next = 0.0f;
            }
            else if (MathF.Abs(target - next) < 0.005f)
            {
                next = target;
            }

            entry.CurrentTransparency = next;
            ApplyEntryTransparency(entry, next);
        }
    }

    /// <summary>
    /// Updates visual intensity of floor exits based on how many living players are currently waiting at the exit.
    /// </summary>
    public void UpdateExitProgress(int exitedCount, int livingCount)
    {
        _exitWaitingRatio = livingCount > 0
            ? Mathf.Clamp((float)exitedCount / livingCount, 0.0f, 1.0f)
            : 0.0f;
    }

    /// <summary>
    /// Triggers a bright celebratory flare on the exit portal when a hero enters it.
    /// </summary>
    public void TriggerExitEntryPulse()
    {
        _exitEntryPulseTimer = 0.85f;
    }

    /// <summary>
    /// Hides and frees the boss-lock barrier ring around the exit stairs once the boss is defeated.
    /// </summary>
    public void UnlockBossExitVisual()
    {
        if (_bossExitBarrier != null && GodotObject.IsInstanceValid(_bossExitBarrier))
        {
            _bossExitBarrier.Visible = false;
            _bossExitBarrier.QueueFree();
        }

        _bossExitBarrier = null;

        for (int i = 0; i < _exitVisuals.Count; i++)
        {
            ExitPortalVisual exit = _exitVisuals[i];
            if (!exit.IsWarp && exit.IsLocked)
            {
                exit.IsLocked = false;
                ApplyExitLockStateVisual(exit);
            }
        }
    }

    /// <summary>
    /// Reconciles 3D door, cracked-wall, secret-wall, and boss-exit visuals against the current
    /// <see cref="DungeonMap"/> state (used on network clients after applying host dungeon mutations).
    /// </summary>
    public void SyncMutationsFromMap(DungeonMap map)
    {
        if (map == null || !ReferenceEquals(_currentMap, map))
        {
            return;
        }

        if (!map.IsExitLocked)
        {
            UnlockBossExitVisual();
        }

        if (_doorGroupNodes.Count > 0)
        {
            List<int>? openedGroups = null;
            for (int gz = 0; gz < map.Height; gz++)
            {
                for (int gx = 0; gx < map.Width; gx++)
                {
                    DungeonTile tile = map.GetTile(gx, gz);
                    if (tile.Kind == DungeonTileKind.LockedDoor
                        && tile.IsOpen
                        && tile.DoorGroupId > 0
                        && _doorGroupNodes.ContainsKey(tile.DoorGroupId))
                    {
                        openedGroups ??= new List<int>();
                        if (!openedGroups.Contains(tile.DoorGroupId))
                        {
                            openedGroups.Add(tile.DoorGroupId);
                        }
                    }
                }
            }

            if (openedGroups != null)
            {
                for (int i = 0; i < openedGroups.Count; i++)
                {
                    int groupId = openedGroups[i];
                    if (_doorGroupNodes.TryGetValue(groupId, out List<Node3D>? nodes))
                    {
                        for (int n = 0; n < nodes.Count; n++)
                        {
                            if (GodotObject.IsInstanceValid(nodes[n]))
                            {
                                RemoveOccludableWallAtWorld(map, nodes[n].Position);
                                nodes[n].Visible = false;
                                nodes[n].QueueFree();
                            }
                        }

                        _doorGroupNodes.Remove(groupId);
                    }
                }
            }
        }

        if (_crackedWallNodes.Count > 0)
        {
            List<Vector2I>? brokenWalls = null;
            foreach (Vector2I cell in _crackedWallNodes.Keys)
            {
                if (map.GetTile(cell.X, cell.Y).IsOpen)
                {
                    brokenWalls ??= new List<Vector2I>();
                    brokenWalls.Add(cell);
                }
            }

            if (brokenWalls != null)
            {
                for (int i = 0; i < brokenWalls.Count; i++)
                {
                    Vector2I cell = brokenWalls[i];
                    if (_crackedWallNodes.TryGetValue(cell, out Node3D? node))
                    {
                        if (GodotObject.IsInstanceValid(node))
                        {
                            node.Visible = false;
                            node.QueueFree();
                        }

                        RemoveOccludableWall(cell.X, cell.Y);
                        _crackedWallNodes.Remove(cell);
                    }
                }
            }
        }

        if (_secretWallNodes.Count > 0)
        {
            List<Vector2I>? revealedSecrets = null;
            foreach (Vector2I cell in _secretWallNodes.Keys)
            {
                if (map.GetTile(cell.X, cell.Y).IsOpen)
                {
                    revealedSecrets ??= new List<Vector2I>();
                    revealedSecrets.Add(cell);
                }
            }

            if (revealedSecrets != null)
            {
                for (int i = 0; i < revealedSecrets.Count; i++)
                {
                    Vector2I cell = revealedSecrets[i];
                    if (_secretWallNodes.TryGetValue(cell, out Node3D? node))
                    {
                        if (GodotObject.IsInstanceValid(node))
                        {
                            node.Visible = false;
                            node.QueueFree();
                        }

                        RemoveOccludableWall(cell.X, cell.Y);
                        _secretWallNodes.Remove(cell);
                    }
                }
            }
        }
    }

    /// <summary>
    /// Reacts to discrete dungeon simulation events (doors unlocked, cracked walls broken, secret walls revealed).
    /// </summary>
    public void HandleSimulationEvent(SimEvent ev)
    {
        switch (ev.Kind)
        {
            case SimEventKind.DoorUnlocked:
            {
                if (_doorGroupNodes.TryGetValue(ev.Value, out List<Node3D>? doorNodes))
                {
                    for (int i = 0; i < doorNodes.Count; i++)
                    {
                        Node3D doorNode = doorNodes[i];
                        if (GodotObject.IsInstanceValid(doorNode))
                        {
                            if (_currentMap != null)
                            {
                                RemoveOccludableWallAtWorld(_currentMap, doorNode.Position);
                            }

                            doorNode.Visible = false;
                            doorNode.QueueFree();
                        }
                    }

                    _doorGroupNodes.Remove(ev.Value);
                }

                break;
            }

            case SimEventKind.WallBroken:
            {
                if (_currentMap == null)
                {
                    break;
                }

                Vector2I tileCoord = _currentMap.WorldToGrid(ev.Position);
                if (_crackedWallNodes.TryGetValue(tileCoord, out Node3D? wallNode))
                {
                    if (GodotObject.IsInstanceValid(wallNode))
                    {
                        wallNode.Visible = false;
                        wallNode.QueueFree();
                    }

                    RemoveOccludableWall(tileCoord.X, tileCoord.Y);
                    _crackedWallNodes.Remove(tileCoord);
                }

                break;
            }

            case SimEventKind.SecretWallRevealed:
            {
                if (_currentMap == null)
                {
                    break;
                }

                Vector2I tileCoord = _currentMap.WorldToGrid(ev.Position);
                if (_secretWallNodes.TryGetValue(tileCoord, out Node3D? secretNode))
                {
                    if (GodotObject.IsInstanceValid(secretNode))
                    {
                        secretNode.Visible = false;
                        secretNode.QueueFree();
                    }

                    RemoveOccludableWall(tileCoord.X, tileCoord.Y);
                    _secretWallNodes.Remove(tileCoord);
                }

                break;
            }

            case SimEventKind.HeroTeleported:
                _teleporterCooldownRemaining = GameSimulation.TeleporterCooldownSeconds;
                break;

            case SimEventKind.BossDefeated:
                UnlockBossExitVisual();
                break;
        }
    }

    private void EnsureInitialized()
    {
        if (!_assetsLoaded)
        {
            PreloadAssets();
            _assetsLoaded = true;
        }

        if (!_environmentBuilt)
        {
            BuildEnvironmentAndLighting();
            _environmentBuilt = true;
        }
    }

    private void PreloadAssets()
    {
        _floorTexture = ResourceLoader.Load<Texture2D>(FloorTexturePath);
        _wallSegmentScene = ResourceLoader.Load<PackedScene>(WallSegmentPath);
        _wallCrackedScene = ResourceLoader.Load<PackedScene>(WallCrackedPath);
        _pillarScene = ResourceLoader.Load<PackedScene>(PillarPath);
        _lockedDoorScene = ResourceLoader.Load<PackedScene>(LockedDoorPath);
        _teleporterPadScene = ResourceLoader.Load<PackedScene>(TeleporterPadPath);
        _exitStairsScene = ResourceLoader.Load<PackedScene>(ExitStairsPath);
        _wallTorchScene = ResourceLoader.Load<PackedScene>(WallTorchPath);
        _wallOccluderShader = ResourceLoader.Load<Shader>(WallOccluderShaderPath);
        _hazardSporeMushroomScene = ResourceLoader.Load<PackedScene>(HazardSporeMushroomPath);
        _hazardLavaRimScene = ResourceLoader.Load<PackedScene>(HazardLavaRimPath);
        _hazardArcaneRuneScene = ResourceLoader.Load<PackedScene>(HazardArcaneRunePath);
        _hazardBoneClusterScene = ResourceLoader.Load<PackedScene>(HazardBoneClusterPath);
        _hazardSporeMossShader = ResourceLoader.Load<Shader>(HazardSporeMossShaderPath);
        _hazardLavaPoolShader = ResourceLoader.Load<Shader>(HazardLavaPoolShaderPath);
        _hazardArcaneRuneShader = ResourceLoader.Load<Shader>(HazardArcaneRuneShaderPath);
        _hazardBoneAshShader = ResourceLoader.Load<Shader>(HazardBoneAshShaderPath);

        if (_wallOccluderShader == null)
        {
            GD.PushWarning($"DungeonRenderer: Could not load wall occluder shader at '{WallOccluderShaderPath}'.");
        }

        if (_floorTexture == null)
        {
            GD.PushWarning($"DungeonRenderer: Could not load floor texture at '{FloorTexturePath}'.");
        }
    }

    private void BuildEnvironmentAndLighting()
    {
        _environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            TonemapMode = Godot.Environment.ToneMapper.Aces,
            GlowEnabled = true,
            FogEnabled = true,
        };

        var worldEnv = new WorldEnvironment
        {
            Name = "WorldEnvironment",
            Environment = _environment,
        };
        AddChild(worldEnv);

        _directionalLight = new DirectionalLight3D
        {
            Name = "Moonlight",
            ShadowEnabled = true,
            DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel2Splits,
            DirectionalShadowMaxDistance = 42.0f,
            DirectionalShadowFadeStart = 0.85f,
            RotationDegrees = new Vector3(-55.0f, -25.0f, 0.0f),
        };
        AddChild(_directionalLight);

        ApplyBiomeEnvironment(_currentTheme);
    }

    private void ApplyBiomeEnvironment(BiomeTheme theme)
    {
        if (_environment != null)
        {
            _environment.BackgroundColor = theme.BackgroundColor;
            _environment.AmbientLightColor = theme.AmbientLightColor;
            _environment.AmbientLightEnergy = theme.AmbientLightEnergy;
            _environment.FogLightColor = theme.FogLightColor;
            _environment.FogDensity = theme.FogDensity;
            _environment.GlowIntensity = theme.GlowIntensity;
            _environment.GlowBloom = theme.GlowBloom;
        }

        if (_directionalLight != null)
        {
            _directionalLight.LightColor = theme.DirectionalLightColor;
            _directionalLight.LightEnergy = theme.DirectionalLightEnergy;
        }
    }

    private void ClearCurrentFloorGeometry()
    {
        if (_floorGeometryRoot != null && GodotObject.IsInstanceValid(_floorGeometryRoot))
        {
            _floorGeometryRoot.QueueFree();
        }

        _floorGeometryRoot = null;
        _fadePoolRoot = null;
        _bossExitBarrier = null;
        _wallFadePool.Clear();
        _pillarFadePool.Clear();
        _hasLastCameraFocus = false;
        _torches.Clear();
        _animatedRings.Clear();
        _teleporterCooldownRemaining = 0.0f;
        _exitVisuals.Clear();
        _exitWaitingRatio = 0.0f;
        _exitEntryPulseTimer = 0.0f;
        _floorHazardVisuals.Clear();
        _crackedWallNodes.Clear();
        _secretWallNodes.Clear();
        _doorGroupNodes.Clear();
        _occludableWalls.Clear();
        _staticFloorObjectPositions.Clear();
        _secretRooms.Clear();
        _secretRoomRevealed.Clear();
        _wallGrid = null;
        _wallGridWidth = 0;
        _wallGridHeight = 0;
    }

    private void BuildStoneFloor(Node3D parent, DungeonMap map)
    {
        float floorWidth = map.Width * DungeonMap.TileSize;
        float floorDepth = map.Height * DungeonMap.TileSize;

        var floorMat = new StandardMaterial3D
        {
            AlbedoTexture = _floorTexture,
            AlbedoColor = _floorTexture != null
                ? _currentTheme.FloorTint
                : _currentTheme.FloorTint * new Color(0.18f, 0.18f, 0.22f),
            Uv1Scale = new Vector3(map.Width * 0.64f, map.Height * 0.64f, 1.0f),
            Roughness = _currentTheme.FloorRoughness,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps,
        };

        var floorInst = new MeshInstance3D
        {
            Name = "StoneFloor",
            Mesh = new PlaneMesh { Size = new Vector2(floorWidth, floorDepth) },
            MaterialOverride = floorMat,
            Position = Vector3.Zero,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        parent.AddChild(floorInst);
    }

    private void BuildTileGeometry(Node3D parent, DungeonMap map)
    {
        var tilesRoot = new Node3D { Name = "Tiles" };
        parent.AddChild(tilesRoot);

        _fadePoolRoot = new Node3D { Name = "WallFadePool" };
        parent.AddChild(_fadePoolRoot);

        List<GlbSubMesh>? wallTemplate = GetOrExtractTemplate(ref _wallTemplate, _wallSegmentScene);
        List<GlbSubMesh>? pillarTemplate = GetOrExtractTemplate(ref _pillarTemplate, _pillarScene);
        bool canBatchWalls = wallTemplate != null && wallTemplate.Count > 0;
        bool canBatchPillars = pillarTemplate != null && pillarTemplate.Count > 0;

        var wallChunks = canBatchWalls ? new Dictionary<Vector2I, List<(Transform3D Transform, OccludableWallEntry Entry)>>(32) : null;
        var pillarChunks = canBatchPillars ? new Dictionary<Vector2I, List<(Transform3D Transform, OccludableWallEntry Entry)>>(16) : null;

        int ringIndex = 0;

        for (int gz = 0; gz < map.Height; gz++)
        {
            for (int gx = 0; gx < map.Width; gx++)
            {
                DungeonTile tile = map.GetTile(gx, gz);
                Vector2 worldXZ = map.GridToWorld(gx, gz);
                Vector3 tilePos = new(worldXZ.X, 0.0f, worldXZ.Y);

                switch (tile.Kind)
                {
                    case DungeonTileKind.Wall:
                    {
                        if (IsFullyEnclosedWall(map, gx, gz))
                        {
                            continue;
                        }

                        if (canBatchWalls && wallChunks != null)
                        {
                            Vector2I chunkKey = new(gx / BatchChunkTiles, gz / BatchChunkTiles);
                            if (!wallChunks.TryGetValue(chunkKey, out var chunkList))
                            {
                                chunkList = new List<(Transform3D, OccludableWallEntry)>(24);
                                wallChunks[chunkKey] = chunkList;
                            }

                            int batchIdx = chunkList.Count;
                            Transform3D tileXform = new(Basis.FromScale(new Vector3(1.0f, 1.0f, 2.0f)), tilePos);
                            OccludableWallEntry? entry = RegisterBatchedOccludableWall(
                                gx,
                                gz,
                                worldXZ,
                                halfExtent: DungeonMap.TileSize * 0.5f,
                                height: WallOccluderHeight,
                                batchKind: BatchKind.Wall,
                                batchIndex: batchIdx,
                                tileTransform: tileXform);
                            if (entry != null)
                            {
                                chunkList.Add((tileXform, entry));
                            }
                        }
                        else
                        {
                            Node3D wallNode = InstantiateGlbOrFallback(
                                _wallSegmentScene,
                                $"Wall_{gx}_{gz}",
                                tilePos,
                                CreateFallbackWallMesh,
                                modelScale: new Vector3(1.0f, 1.0f, 2.0f));
                            ApplyBiomeTintRecursive(wallNode, _currentTheme.WallTint);
                            tilesRoot.AddChild(wallNode);
                            RegisterOccludableWall(
                                gx,
                                gz,
                                worldXZ,
                                halfExtent: DungeonMap.TileSize * 0.5f,
                                height: WallOccluderHeight,
                                isSecretWall: false,
                                wallNode);
                        }

                        break;
                    }

                    case DungeonTileKind.CrackedWall:
                    {
                        if (tile.IsOpen)
                        {
                            continue;
                        }

                        Node3D crackedNode = InstantiateGlbOrFallback(
                            _wallCrackedScene,
                            $"CrackedWall_{gx}_{gz}",
                            tilePos,
                            CreateFallbackWallMesh,
                            modelScale: new Vector3(1.0f, 1.0f, 2.0f));
                        if (IsDoorAlignedNorthSouth(map, gx, gz))
                        {
                            crackedNode.Rotation = new Vector3(0.0f, Mathf.Pi * 0.5f, 0.0f);
                        }

                        ApplyBiomeTintRecursive(crackedNode, _currentTheme.WallTint);
                        tilesRoot.AddChild(crackedNode);
                        _crackedWallNodes[new Vector2I(gx, gz)] = crackedNode;
                        RegisterOccludableWall(
                            gx,
                            gz,
                            worldXZ,
                            halfExtent: DungeonMap.TileSize * 0.5f,
                            height: WallOccluderHeight,
                            isSecretWall: false,
                            crackedNode);
                        break;
                    }

                    case DungeonTileKind.SecretWall:
                    {
                        if (tile.IsOpen)
                        {
                            continue;
                        }

                        Node3D secretNode = InstantiateGlbOrFallback(
                            _wallSegmentScene,
                            $"SecretWall_{gx}_{gz}",
                            tilePos,
                            CreateFallbackWallMesh,
                            modelScale: new Vector3(1.0f, 1.0f, 2.0f));

                        // Subtle recessed scale and cool-stone seam glint so attentive players can spot false walls.
                        secretNode.Scale = new Vector3(0.97f, 0.99f, 0.97f);
                        ApplyBiomeTintRecursive(secretNode, _currentTheme.WallTint);
                        AddSecretWallSubtleHint(secretNode);
                        tilesRoot.AddChild(secretNode);
                        _secretWallNodes[new Vector2I(gx, gz)] = secretNode;
                        RegisterOccludableWall(
                            gx,
                            gz,
                            worldXZ,
                            halfExtent: DungeonMap.TileSize * 0.5f,
                            height: WallOccluderHeight,
                            isSecretWall: true,
                            secretNode);
                        break;
                    }

                    case DungeonTileKind.Pillar:
                    {
                        if (canBatchPillars && pillarChunks != null)
                        {
                            Vector2I chunkKey = new(gx / BatchChunkTiles, gz / BatchChunkTiles);
                            if (!pillarChunks.TryGetValue(chunkKey, out var chunkList))
                            {
                                chunkList = new List<(Transform3D, OccludableWallEntry)>(8);
                                pillarChunks[chunkKey] = chunkList;
                            }

                            int batchIdx = chunkList.Count;
                            Transform3D tileXform = new(Basis.Identity, tilePos);
                            OccludableWallEntry? entry = RegisterBatchedOccludableWall(
                                gx,
                                gz,
                                worldXZ,
                                halfExtent: 0.62f,
                                height: PillarOccluderHeight,
                                batchKind: BatchKind.Pillar,
                                batchIndex: batchIdx,
                                tileTransform: tileXform);
                            if (entry != null)
                            {
                                chunkList.Add((tileXform, entry));
                            }
                        }
                        else
                        {
                            Node3D pillarNode = InstantiateGlbOrFallback(
                                _pillarScene,
                                $"Pillar_{gx}_{gz}",
                                tilePos,
                                CreateFallbackPillarMesh);
                            ApplyBiomeTintRecursive(pillarNode, _currentTheme.PillarTint);
                            tilesRoot.AddChild(pillarNode);
                            RegisterOccludableWall(
                                gx,
                                gz,
                                worldXZ,
                                halfExtent: 0.62f,
                                height: PillarOccluderHeight,
                                isSecretWall: false,
                                pillarNode,
                                isPillar: true);
                        }

                        break;
                    }

                    case DungeonTileKind.LockedDoor:
                    {
                        if (tile.IsOpen)
                        {
                            continue;
                        }

                        Node3D doorNode = InstantiateGlbOrFallback(
                            _lockedDoorScene,
                            $"LockedDoor_{tile.DoorGroupId}_{gx}_{gz}",
                            tilePos,
                            CreateFallbackDoorMesh);

                        // Align door face across the corridor: if N/S neighbors are solid, rotate 90 degrees.
                        if (IsDoorAlignedNorthSouth(map, gx, gz))
                        {
                            doorNode.Rotation = new Vector3(0.0f, Mathf.Pi * 0.5f, 0.0f);
                        }

                        tilesRoot.AddChild(doorNode);

                        if (!_doorGroupNodes.TryGetValue(tile.DoorGroupId, out List<Node3D>? groupList))
                        {
                            groupList = new List<Node3D>(4);
                            _doorGroupNodes[tile.DoorGroupId] = groupList;
                        }

                        groupList.Add(doorNode);
                        RegisterOccludableWall(
                            gx,
                            gz,
                            worldXZ,
                            halfExtent: DungeonMap.TileSize * 0.5f,
                            height: WallOccluderHeight,
                            isSecretWall: false,
                            doorNode);
                        break;
                    }

                    case DungeonTileKind.Teleporter:
                    {
                        Node3D padNode = InstantiateGlbOrFallback(
                            _teleporterPadScene,
                            $"Teleporter_{tile.TeleporterPairId}_{gx}_{gz}",
                            tilePos,
                            CreateFallbackPadMesh);
                        DisableShadowsRecursive(padNode);
                        tilesRoot.AddChild(padNode);

                        Color padColor = (tile.TeleporterPairId & 1) == 1
                            ? new Color(0.42f, 0.86f, 1.00f, 0.88f)
                            : new Color(0.76f, 0.44f, 1.00f, 0.88f);
                        AddAnimatedFloorRing(
                            tilesRoot,
                            $"TeleporterRing_{gx}_{gz}",
                            tilePos,
                            padColor,
                            baseScale: 0.78f,
                            baseEnergy: 1.8f,
                            phase: ringIndex++ * 1.1f,
                            isTeleporter: true);
                        _staticFloorObjectPositions.Add(worldXZ);
                        break;
                    }

                    case DungeonTileKind.ExitStairs:
                    {
                        Node3D exitNode = InstantiateGlbOrFallback(
                            _exitStairsScene,
                            $"ExitStairs_{gx}_{gz}",
                            tilePos,
                            CreateFallbackPadMesh);
                        DisableShadowsRecursive(exitNode);
                        tilesRoot.AddChild(exitNode);

                        BuildEnhancedExitVisuals(
                            tilesRoot,
                            $"ExitPortalVfx_{gx}_{gz}",
                            tilePos,
                            isWarp: false,
                            isLocked: map.IsExitLocked);

                        if (map.IsExitLocked)
                        {
                            _bossExitBarrier = AddAnimatedFloorRing(
                                tilesRoot,
                                "BossExitLockBarrier",
                                tilePos + new Vector3(0.0f, 0.06f, 0.0f),
                                new Color(0.96f, 0.24f, 0.36f, 0.92f),
                                baseScale: 1.08f,
                                baseEnergy: 2.6f,
                                phase: ringIndex++ * 1.1f);
                        }

                        _staticFloorObjectPositions.Add(worldXZ);
                        break;
                    }

                    case DungeonTileKind.ExitWarp:
                    {
                        BuildEnhancedExitVisuals(
                            tilesRoot,
                            $"ExitWarpVfx_{gx}_{gz}",
                            tilePos,
                            isWarp: true,
                            isLocked: false);
                        AddAnimatedFloorRing(
                            tilesRoot,
                            $"ExitWarpRing_{gx}_{gz}",
                            tilePos,
                            new Color(0.84f, 0.48f, 1.00f, 0.92f),
                            baseScale: 0.90f,
                            baseEnergy: 2.3f,
                            phase: ringIndex++ * 1.1f);
                        AddAnimatedFloorRing(
                            tilesRoot,
                            $"ExitWarpInner_{gx}_{gz}",
                            tilePos + new Vector3(0.0f, 0.03f, 0.0f),
                            new Color(1.00f, 0.72f, 0.26f, 0.88f),
                            baseScale: 0.54f,
                            baseEnergy: 2.5f,
                            phase: ringIndex++ * 1.1f);
                        _staticFloorObjectPositions.Add(worldXZ);
                        break;
                    }

                    case DungeonTileKind.TreasurePortal:
                    {
                        AddAnimatedFloorRing(
                            tilesRoot,
                            $"TreasurePortalRing_{gx}_{gz}",
                            tilePos,
                            new Color(1.00f, 0.84f, 0.24f, 0.94f),
                            baseScale: 0.88f,
                            baseEnergy: 2.4f,
                            phase: ringIndex++ * 1.1f);
                        _staticFloorObjectPositions.Add(worldXZ);
                        break;
                    }
                }
            }
        }

        if (canBatchWalls && wallTemplate != null && wallChunks != null)
        {
            foreach (KeyValuePair<Vector2I, List<(Transform3D Transform, OccludableWallEntry Entry)>> kv in wallChunks)
            {
                BuildChunkMultiMeshBatch(tilesRoot, $"WallChunk_{kv.Key.X}_{kv.Key.Y}", wallTemplate, kv.Value, _currentTheme.WallTint);
            }
        }

        if (canBatchPillars && pillarTemplate != null && pillarChunks != null)
        {
            foreach (KeyValuePair<Vector2I, List<(Transform3D Transform, OccludableWallEntry Entry)>> kv in pillarChunks)
            {
                BuildChunkMultiMeshBatch(tilesRoot, $"PillarChunk_{kv.Key.X}_{kv.Key.Y}", pillarTemplate, kv.Value, _currentTheme.PillarTint);
            }
        }
    }

    private void BuildTorches(Node3D parent, DungeonMap map)
    {
        IReadOnlyList<DungeonTorchPlacement> placements = map.TorchPlacements;
        if (placements.Count == 0)
        {
            return;
        }

        var torchesRoot = new Node3D { Name = "Torches" };
        parent.AddChild(torchesRoot);

        _flameMesh ??= new SphereMesh
        {
            Radius = 0.14f,
            Height = 0.32f,
            RadialSegments = 6,
            Rings = 4,
        };

        _flameMat ??= new StandardMaterial3D
        {
            EmissionEnabled = true,
        };
        _flameMat.AlbedoColor = _currentTheme.TorchFlameAlbedo;
        _flameMat.Emission = _currentTheme.TorchFlameEmission;
        _flameMat.EmissionEnergyMultiplier = _currentTheme.TorchFlameEmissionEnergy;

        int activeLights = 0;
        for (int i = 0; i < placements.Count; i++)
        {
            DungeonTorchPlacement tp = placements[i];
            Vector2 normal = tp.FacingNormal.LengthSquared() > 0.0001f
                ? tp.FacingNormal.Normalized()
                : new Vector2(0.0f, 1.0f);

            float yaw = Mathf.Atan2(normal.X, normal.Y);
            var torchRoot = new Node3D
            {
                Name = $"WallTorch_{i}",
                Position = new Vector3(tp.Position.X, 1.55f, tp.Position.Y),
                Rotation = new Vector3(0.0f, yaw, 0.0f),
            };
            torchesRoot.AddChild(torchRoot);

            MeshInstance3D? flame = null;
            if (_wallTorchScene != null)
            {
                Node model = _wallTorchScene.Instantiate();
                DisableShadowsRecursive(model);
                ApplyTorchFlameThemeRecursive(model, _currentTheme);
                torchRoot.AddChild(model);
            }
            else
            {
                flame = new MeshInstance3D
                {
                    Name = "Flame",
                    Mesh = _flameMesh,
                    MaterialOverride = _flameMat,
                    Position = new Vector3(0.0f, 0.44f, 0.32f),
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                };
                torchRoot.AddChild(flame);
            }

            float baseEnergy = _currentTheme.TorchBaseEnergy;
            OmniLight3D? light = null;
            if (activeLights < MaxTorchLights)
            {
                light = new OmniLight3D
                {
                    Name = "TorchLight",
                    LightColor = _currentTheme.TorchLightColor,
                    LightEnergy = baseEnergy,
                    OmniRange = _currentTheme.TorchOmniRange,
                    OmniAttenuation = 1.35f,
                    DistanceFadeEnabled = true,
                    DistanceFadeBegin = 24.0f,
                    DistanceFadeLength = 6.0f,
                    Position = new Vector3(0.0f, 0.48f, 0.35f),
                };
                torchRoot.AddChild(light);
                activeLights++;
            }

            if (light != null || flame != null)
            {
                _torches.Add(new TorchVisual
                {
                    Light = light,
                    Flame = flame,
                    WorldXZ = tp.Position,
                    Phase = i * 1.37f,
                    BaseEnergy = baseEnergy,
                });
            }

            // Link torch meshes to the wall tile they are mounted on so torches fade with their wall.
            Vector2 wallCenterApprox = tp.Position - normal * (DungeonMap.TileSize * 0.48f);
            Vector2I wallCell = map.WorldToGrid(wallCenterApprox);
            AttachMeshesToWallCell(wallCell.X, wallCell.Y, torchRoot);
        }
    }

    private Node3D InstantiateGlbOrFallback(
        PackedScene? scene,
        string name,
        Vector3 position,
        Func<MeshInstance3D> fallbackFactory,
        Vector3? modelScale = null)
    {
        var root = new Node3D
        {
            Name = name,
            Position = position,
        };

        if (scene != null)
        {
            Node instance = scene.Instantiate();
            if (modelScale.HasValue && instance is Node3D modelNode)
            {
                modelNode.Scale = modelScale.Value;
            }

            root.AddChild(instance);
        }
        else
        {
            root.AddChild(fallbackFactory());
        }

        return root;
    }

    private void AddSecretWallSubtleHint(Node3D secretNode)
    {
        _secretHintMat ??= new StandardMaterial3D
        {
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = new Color(0.50f, 0.78f, 0.96f, 0.22f),
            EmissionEnabled = true,
            Emission = new Color(0.45f, 0.72f, 0.95f),
            EmissionEnergyMultiplier = 0.65f,
        };

        var hintTrim = new MeshInstance3D
        {
            Name = "SecretSeamHint",
            Mesh = new BoxMesh { Size = new Vector3(1.94f, 0.08f, 1.94f) },
            MaterialOverride = _secretHintMat,
            Position = new Vector3(0.0f, 0.05f, 0.0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        secretNode.AddChild(hintTrim);
    }

    private MeshInstance3D AddAnimatedFloorRing(
        Node3D parent,
        string name,
        Vector3 position,
        Color color,
        float baseScale,
        float baseEnergy,
        float phase,
        bool isTeleporter = false)
    {
        _floorRingMesh ??= new TorusMesh
        {
            InnerRadius = 0.74f,
            OuterRadius = 0.94f,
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
            EmissionEnergyMultiplier = baseEnergy,
            RenderPriority = 2,
        };

        var meshInst = new MeshInstance3D
        {
            Name = name,
            Mesh = _floorRingMesh,
            MaterialOverride = mat,
            Position = new Vector3(position.X, position.Y + 0.05f, position.Z),
            Scale = new Vector3(baseScale, 0.18f, baseScale),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        parent.AddChild(meshInst);

        _animatedRings.Add(new AnimatedRingVisual
        {
            Mesh = meshInst,
            Material = mat,
            BaseColor = color,
            Phase = phase,
            BaseEnergy = baseEnergy,
            BaseScale = baseScale,
            IsTeleporter = isTeleporter,
        });

        return meshInst;
    }

    private MeshInstance3D CreateFallbackWallMesh()
    {
        _fallbackWallMesh ??= new BoxMesh { Size = new Vector3(DungeonMap.TileSize, 2.8f, DungeonMap.TileSize) };
        _fallbackStoneMat ??= new StandardMaterial3D
        {
            AlbedoColor = new Color(0.24f, 0.23f, 0.27f),
            Roughness = 0.92f,
        };

        return new MeshInstance3D
        {
            Name = "FallbackWall",
            Mesh = _fallbackWallMesh,
            MaterialOverride = _fallbackStoneMat,
            Position = new Vector3(0.0f, 1.4f, 0.0f),
        };
    }

    private MeshInstance3D CreateFallbackDoorMesh()
    {
        _fallbackDoorMesh ??= new BoxMesh { Size = new Vector3(DungeonMap.TileSize, 2.6f, 0.55f) };
        _fallbackDoorMat ??= new StandardMaterial3D
        {
            AlbedoColor = new Color(0.45f, 0.34f, 0.20f),
            Metallic = 0.35f,
            Roughness = 0.65f,
        };

        return new MeshInstance3D
        {
            Name = "FallbackDoor",
            Mesh = _fallbackDoorMesh,
            MaterialOverride = _fallbackDoorMat,
            Position = new Vector3(0.0f, 1.3f, 0.0f),
        };
    }

    private MeshInstance3D CreateFallbackPillarMesh()
    {
        _fallbackPillarMesh ??= new CylinderMesh { TopRadius = 0.52f, BottomRadius = 0.62f, Height = 3.0f, RadialSegments = 8 };
        _fallbackStoneMat ??= new StandardMaterial3D
        {
            AlbedoColor = new Color(0.24f, 0.23f, 0.27f),
            Roughness = 0.92f,
        };

        return new MeshInstance3D
        {
            Name = "FallbackPillar",
            Mesh = _fallbackPillarMesh,
            MaterialOverride = _fallbackStoneMat,
            Position = new Vector3(0.0f, 1.5f, 0.0f),
        };
    }

    private MeshInstance3D CreateFallbackPadMesh()
    {
        _fallbackPadMesh ??= new CylinderMesh { TopRadius = 0.78f, BottomRadius = 0.86f, Height = 0.14f, RadialSegments = 12 };
        _fallbackStoneMat ??= new StandardMaterial3D
        {
            AlbedoColor = new Color(0.24f, 0.23f, 0.27f),
            Roughness = 0.92f,
        };

        return new MeshInstance3D
        {
            Name = "FallbackPad",
            Mesh = _fallbackPadMesh,
            MaterialOverride = _fallbackStoneMat,
            Position = new Vector3(0.0f, 0.07f, 0.0f),
        };
    }

    private static bool IsFullyEnclosedWall(DungeonMap map, int gx, int gz)
    {
        for (int dz = -1; dz <= 1; dz++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dz == 0)
                {
                    continue;
                }

                DungeonTileKind neighborKind = map.GetTile(gx + dx, gz + dz).Kind;
                if (neighborKind != DungeonTileKind.Wall && neighborKind != DungeonTileKind.Void)
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool IsDoorAlignedNorthSouth(DungeonMap map, int gx, int gz)
    {
        bool northSolid = IsDoorFrameSolid(map.GetTile(gx, gz - 1).Kind);
        bool southSolid = IsDoorFrameSolid(map.GetTile(gx, gz + 1).Kind);
        return northSolid && southSolid;
    }

    private static bool IsDoorFrameSolid(DungeonTileKind kind)
    {
        return kind == DungeonTileKind.Wall
            || kind == DungeonTileKind.Void
            || kind == DungeonTileKind.LockedDoor;
    }

    private OccludableWallEntry? RegisterBatchedOccludableWall(
        int gx,
        int gz,
        Vector2 worldCenter,
        float halfExtent,
        float height,
        BatchKind batchKind,
        int batchIndex,
        Transform3D tileTransform)
    {
        if (_wallGrid == null || (uint)gx >= (uint)_wallGridWidth || (uint)gz >= (uint)_wallGridHeight)
        {
            return null;
        }

        var entry = new OccludableWallEntry
        {
            GridX = gx,
            GridZ = gz,
            WorldCenter = worldCenter,
            HalfExtent = halfExtent,
            Height = height,
            IsSecretWall = false,
            IsPillar = batchKind == BatchKind.Pillar,
            Meshes = new List<SwappableOccluderMesh>(2),
            BatchKind = batchKind,
            BatchIndex = batchIndex,
            TileTransform = tileTransform,
        };

        _wallGrid[gz * _wallGridWidth + gx] = entry;
        _occludableWalls.Add(entry);
        return entry;
    }

    private void RegisterOccludableWall(
        int gx,
        int gz,
        Vector2 worldCenter,
        float halfExtent,
        float height,
        bool isSecretWall,
        Node3D root,
        bool isPillar = false)
    {
        if (_wallGrid == null || (uint)gx >= (uint)_wallGridWidth || (uint)gz >= (uint)_wallGridHeight)
        {
            return;
        }

        var meshes = new List<SwappableOccluderMesh>(4);
        CollectSwappableOccluderMeshes(root, meshes);
        if (meshes.Count == 0)
        {
            return;
        }

        var entry = new OccludableWallEntry
        {
            GridX = gx,
            GridZ = gz,
            WorldCenter = worldCenter,
            HalfExtent = halfExtent,
            Height = height,
            IsSecretWall = isSecretWall,
            IsPillar = isPillar,
            Meshes = meshes,
        };

        _wallGrid[gz * _wallGridWidth + gx] = entry;
        _occludableWalls.Add(entry);
    }

    private void AttachMeshesToWallCell(int gx, int gz, Node3D root)
    {
        if (_wallGrid == null || (uint)gx >= (uint)_wallGridWidth || (uint)gz >= (uint)_wallGridHeight)
        {
            return;
        }

        OccludableWallEntry? entry = _wallGrid[gz * _wallGridWidth + gx];
        if (entry == null || entry.IsRemoved)
        {
            return;
        }

        CollectSwappableOccluderMeshes(root, entry.Meshes);
    }

    private void RemoveOccludableWallAtWorld(DungeonMap map, Vector3 worldPos)
    {
        Vector2I cell = map.WorldToGrid(new Vector2(worldPos.X, worldPos.Z));
        RemoveOccludableWall(cell.X, cell.Y);
    }

    private void RemoveOccludableWall(int gx, int gz)
    {
        if (_wallGrid == null || (uint)gx >= (uint)_wallGridWidth || (uint)gz >= (uint)_wallGridHeight)
        {
            return;
        }

        int idx = gz * _wallGridWidth + gx;
        OccludableWallEntry? entry = _wallGrid[idx];
        if (entry != null)
        {
            if (entry.ActiveFadeNode != null)
            {
                ReleaseFadeNode(entry.BatchKind, entry.ActiveFadeNode);
                entry.ActiveFadeNode = null;
            }

            if (entry.BatchKind != BatchKind.None)
            {
                SetBatchedInstanceVisible(entry.Batch, entry.BatchIndex, visible: false, entry.TileTransform);
            }

            entry.IsRemoved = true;
            _wallGrid[idx] = null;
        }
    }

    private static void DisableShadowsRecursive(Node node)
    {
        if (node is GeometryInstance3D geom)
        {
            geom.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        }

        int childCount = node.GetChildCount();
        for (int i = 0; i < childCount; i++)
        {
            DisableShadowsRecursive(node.GetChild(i));
        }
    }

    private List<GlbSubMesh>? GetOrExtractTemplate(ref List<GlbSubMesh>? cache, PackedScene? scene)
    {
        if (cache != null)
        {
            return cache;
        }

        if (scene == null)
        {
            return null;
        }

        Node tempRoot = scene.Instantiate();
        var subMeshes = new List<GlbSubMesh>(4);
        ExtractGlbSubMeshes(tempRoot, Transform3D.Identity, subMeshes);
        tempRoot.Free();
        cache = subMeshes;
        return cache;
    }

    private static void ExtractGlbSubMeshes(Node node, Transform3D parentTransform, List<GlbSubMesh> results)
    {
        Transform3D local = node is Node3D n3d ? parentTransform * n3d.Transform : parentTransform;
        if (node is MeshInstance3D meshInst && meshInst.Mesh != null)
        {
            results.Add(new GlbSubMesh
            {
                Mesh = meshInst.Mesh,
                LocalTransform = local,
            });
        }

        int childCount = node.GetChildCount();
        for (int i = 0; i < childCount; i++)
        {
            ExtractGlbSubMeshes(node.GetChild(i), local, results);
        }
    }

    private void BuildChunkMultiMeshBatch(
        Node3D parent,
        string namePrefix,
        List<GlbSubMesh> template,
        List<(Transform3D Transform, OccludableWallEntry Entry)> items,
        Color tint)
    {
        var instances = new List<MultiMeshInstance3D>(template.Count);
        var locals = new List<Transform3D>(template.Count);
        int count = items.Count;

        for (int s = 0; s < template.Count; s++)
        {
            GlbSubMesh sub = template[s];
            Mesh mesh = GetOrCreateTintedMesh(sub.Mesh, tint);
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                Mesh = mesh,
                InstanceCount = count,
            };

            for (int i = 0; i < count; i++)
            {
                mm.SetInstanceTransform(i, items[i].Transform * sub.LocalTransform);
            }

            var mmi = new MultiMeshInstance3D
            {
                Name = $"{namePrefix}_{s}",
                Multimesh = mm,
            };
            parent.AddChild(mmi);
            instances.Add(mmi);
            locals.Add(sub.LocalTransform);
        }

        var batch = new MultiMeshBatch
        {
            Instances = instances,
            SubMeshLocalTransforms = locals,
        };

        for (int i = 0; i < count; i++)
        {
            items[i].Entry.Batch = batch;
        }
    }

    private static void SetBatchedInstanceVisible(MultiMeshBatch? batch, int batchIndex, bool visible, Transform3D tileTransform)
    {
        if (batch == null || batchIndex < 0)
        {
            return;
        }

        for (int s = 0; s < batch.Instances.Count; s++)
        {
            MultiMesh? mm = batch.Instances[s].Multimesh;
            if (mm == null || batchIndex >= mm.InstanceCount)
            {
                continue;
            }

            Transform3D xform = visible
                ? tileTransform * batch.SubMeshLocalTransforms[s]
                : new Transform3D(Basis.FromScale(Vector3.Zero), tileTransform.Origin);
            mm.SetInstanceTransform(batchIndex, xform);
        }
    }

    private PooledFadeNode? AcquireFadeNode(BatchKind kind, Transform3D tileTransform)
    {
        Stack<PooledFadeNode> pool = kind == BatchKind.Wall ? _wallFadePool : _pillarFadePool;
        if (pool.Count > 0)
        {
            PooledFadeNode reused = pool.Pop();
            if (GodotObject.IsInstanceValid(reused.Root))
            {
                reused.Root.Position = tileTransform.Origin;
                reused.Root.Visible = true;
                return reused;
            }
        }

        if (_fadePoolRoot == null || !GodotObject.IsInstanceValid(_fadePoolRoot))
        {
            return null;
        }

        Node3D fadeRoot = kind == BatchKind.Wall
            ? InstantiateGlbOrFallback(
                _wallSegmentScene,
                "FadeWallPooled",
                tileTransform.Origin,
                CreateFallbackWallMesh,
                modelScale: new Vector3(1.0f, 1.0f, 2.0f))
            : InstantiateGlbOrFallback(
                _pillarScene,
                "FadePillarPooled",
                tileTransform.Origin,
                CreateFallbackPillarMesh);

        Color fadeTint = kind == BatchKind.Wall ? _currentTheme.WallTint : _currentTheme.PillarTint;
        ApplyBiomeTintRecursive(fadeRoot, fadeTint);
        _fadePoolRoot.AddChild(fadeRoot);
        var fadeMeshes = new List<MeshInstance3D>(4);
        CollectAndPrepareOccluderMeshes(fadeRoot, fadeMeshes);
        return new PooledFadeNode
        {
            Root = fadeRoot,
            Meshes = fadeMeshes,
        };
    }

    private void ReleaseFadeNode(BatchKind kind, PooledFadeNode node)
    {
        if (!GodotObject.IsInstanceValid(node.Root))
        {
            return;
        }

        for (int i = 0; i < node.Meshes.Count; i++)
        {
            MeshInstance3D mesh = node.Meshes[i];
            if (GodotObject.IsInstanceValid(mesh))
            {
                mesh.SetInstanceShaderParameter(ParamWallFade, 0.0f);
            }
        }

        node.Root.Visible = false;
        Stack<PooledFadeNode> pool = kind == BatchKind.Wall ? _wallFadePool : _pillarFadePool;
        pool.Push(node);
    }

    private void CollectSwappableOccluderMeshes(Node node, List<SwappableOccluderMesh> results)
    {
        if (node is MeshInstance3D meshInst && _wallOccluderShader != null)
        {
            if (meshInst.MaterialOverride is StandardMaterial3D overrideStd
                && overrideStd.Transparency == BaseMaterial3D.TransparencyEnum.Disabled)
            {
                results.Add(new SwappableOccluderMesh
                {
                    Mesh = meshInst,
                    OriginalOverride = overrideStd,
                    FadeOverride = GetOrCreateWallFadeMaterial(overrideStd),
                });
            }
            else if (meshInst.Mesh != null)
            {
                int surfaceCount = meshInst.Mesh.GetSurfaceCount();
                Material?[]? origMats = null;
                ShaderMaterial?[]? fadeMats = null;
                bool any = false;

                for (int s = 0; s < surfaceCount; s++)
                {
                    Material? activeMat = meshInst.GetActiveMaterial(s);
                    if (activeMat is StandardMaterial3D stdMat
                        && stdMat.Transparency == BaseMaterial3D.TransparencyEnum.Disabled)
                    {
                        origMats ??= new Material?[surfaceCount];
                        fadeMats ??= new ShaderMaterial?[surfaceCount];
                        origMats[s] = meshInst.GetSurfaceOverrideMaterial(s);
                        fadeMats[s] = GetOrCreateWallFadeMaterial(stdMat);
                        any = true;
                    }
                }

                if (any)
                {
                    results.Add(new SwappableOccluderMesh
                    {
                        Mesh = meshInst,
                        OriginalSurfaceMaterials = origMats,
                        FadeSurfaceMaterials = fadeMats,
                    });
                }
            }
        }

        int childCount = node.GetChildCount();
        for (int i = 0; i < childCount; i++)
        {
            CollectSwappableOccluderMeshes(node.GetChild(i), results);
        }
    }

    private void CollectAndPrepareOccluderMeshes(Node node, List<MeshInstance3D> results)
    {
        if (node is MeshInstance3D meshInst && ApplyWallOccluderShader(meshInst))
        {
            results.Add(meshInst);
        }

        int childCount = node.GetChildCount();
        for (int i = 0; i < childCount; i++)
        {
            CollectAndPrepareOccluderMeshes(node.GetChild(i), results);
        }
    }

    private bool ApplyWallOccluderShader(MeshInstance3D meshInst)
    {
        if (_wallOccluderShader == null)
        {
            return false;
        }

        bool convertedAny = false;

        if (meshInst.MaterialOverride is StandardMaterial3D overrideStd
            && overrideStd.Transparency == BaseMaterial3D.TransparencyEnum.Disabled)
        {
            meshInst.MaterialOverride = GetOrCreateWallFadeMaterial(overrideStd);
            convertedAny = true;
        }
        else if (meshInst.Mesh != null)
        {
            int surfaceCount = meshInst.Mesh.GetSurfaceCount();
            for (int s = 0; s < surfaceCount; s++)
            {
                Material? activeMat = meshInst.GetActiveMaterial(s);
                if (activeMat is StandardMaterial3D stdMat
                    && stdMat.Transparency == BaseMaterial3D.TransparencyEnum.Disabled)
                {
                    meshInst.SetSurfaceOverrideMaterial(s, GetOrCreateWallFadeMaterial(stdMat));
                    convertedAny = true;
                }
            }
        }

        if (convertedAny)
        {
            meshInst.SetInstanceShaderParameter(ParamWallFade, 0.0f);
        }

        return convertedAny;
    }

    private ShaderMaterial GetOrCreateWallFadeMaterial(StandardMaterial3D source)
    {
        if (_wallFadeMaterialCache.TryGetValue(source, out ShaderMaterial? cached))
        {
            return cached;
        }

        var mat = new ShaderMaterial
        {
            Shader = _wallOccluderShader,
        };
        mat.SetShaderParameter(ParamAlbedoColor, source.AlbedoColor);
        if (source.AlbedoTexture != null)
        {
            mat.SetShaderParameter(ParamAlbedoTex, source.AlbedoTexture);
            mat.SetShaderParameter(ParamUseAlbedoTex, 1.0f);
        }
        else
        {
            mat.SetShaderParameter(ParamUseAlbedoTex, 0.0f);
        }

        mat.SetShaderParameter(ParamRoughnessVal, source.Roughness);
        mat.SetShaderParameter(ParamMetallicVal, source.Metallic);
        if (source.EmissionEnabled)
        {
            mat.SetShaderParameter(ParamEmissionColor, source.Emission);
            mat.SetShaderParameter(ParamEmissionEnergy, source.EmissionEnergyMultiplier);
        }
        else
        {
            mat.SetShaderParameter(ParamEmissionColor, Colors.Black);
            mat.SetShaderParameter(ParamEmissionEnergy, 0.0f);
        }

        _wallFadeMaterialCache[source] = mat;
        return mat;
    }

    private void UpdateSecretRoomRevealStates(DungeonMap map, GameSimulation simulation)
    {
        for (int r = 0; r < _secretRooms.Count; r++)
        {
            if (_secretRoomRevealed[r])
            {
                continue;
            }

            DungeonRoomRect room = _secretRooms[r];
            bool revealed = false;

            // Check if any living hero is inside the secret room.
            IReadOnlyList<SimHeroState> heroes = simulation.Heroes;
            for (int h = 0; h < heroes.Count; h++)
            {
                SimHeroState hero = heroes[h];
                if (!hero.IsInPlay)
                {
                    continue;
                }

                Vector2I hc = map.WorldToGrid(hero.Position);
                if (hc.X >= room.X && hc.X < room.X + room.Width
                    && hc.Y >= room.Z && hc.Y < room.Z + room.Height)
                {
                    revealed = true;
                    break;
                }
            }

            // Or check if any secret wall bordering this room has been opened.
            if (!revealed)
            {
                int minX = Math.Max(0, room.X - 1);
                int maxX = Math.Min(map.Width - 1, room.X + room.Width);
                int minZ = Math.Max(0, room.Z - 1);
                int maxZ = Math.Min(map.Height - 1, room.Z + room.Height);

                for (int gz = minZ; gz <= maxZ && !revealed; gz++)
                {
                    for (int gx = minX; gx <= maxX; gx++)
                    {
                        DungeonTile tile = map.GetTile(gx, gz);
                        if (tile.Kind == DungeonTileKind.SecretWall && tile.IsOpen)
                        {
                            revealed = true;
                            break;
                        }
                    }
                }
            }

            if (revealed)
            {
                _secretRoomRevealed[r] = true;
            }
        }
    }

    private bool IsInsideUnrevealedSecretRoom(DungeonMap map, Vector2 worldPos)
    {
        if (_secretRooms.Count == 0)
        {
            return false;
        }

        Vector2I cell = map.WorldToGrid(worldPos);
        for (int i = 0; i < _secretRooms.Count; i++)
        {
            if (_secretRoomRevealed[i])
            {
                continue;
            }

            DungeonRoomRect room = _secretRooms[i];
            if (cell.X >= room.X && cell.X < room.X + room.Width
                && cell.Y >= room.Z && cell.Y < room.Z + room.Height)
            {
                return true;
            }
        }

        return false;
    }

    private void MarkOccludingWallsForEntity(
        DungeonMap map,
        Vector3 camPos,
        Vector2 camFocusXZ,
        Vector2 entityPos,
        float entityBaseY,
        float entityRadius,
        bool allowSecretWallFade)
    {
        if (_wallGrid == null)
        {
            return;
        }

        // Skip entities far outside the visible camera neighborhood.
        if (MathF.Abs(entityPos.X - camFocusXZ.X) > OcclusionCullHalfWidthX
            || MathF.Abs(entityPos.Y - camFocusXZ.Y) > OcclusionCullHalfDepthZ)
        {
            return;
        }

        Vector3 rayOrigin = new(entityPos.X, entityBaseY, entityPos.Y);
        Vector3 rayDelta = camPos - rayOrigin;
        if (rayDelta.Y <= 0.1f)
        {
            return;
        }

        float tTop = Math.Clamp((MaxOccluderHeight - entityBaseY) / rayDelta.Y, 0.0f, 1.0f);
        Vector2 rayEndXZ = new(
            entityPos.X + rayDelta.X * tTop,
            entityPos.Y + rayDelta.Z * tTop);

        float padWorld = entityRadius + DungeonMap.TileSize * 0.5f;
        float minWorldX = MathF.Min(entityPos.X, rayEndXZ.X) - padWorld;
        float maxWorldX = MathF.Max(entityPos.X, rayEndXZ.X) + padWorld;
        float minWorldZ = entityPos.Y;
        float maxWorldZ = MathF.Max(entityPos.Y, rayEndXZ.Y) + DungeonMap.TileSize * 0.5f;

        Vector2I minCell = map.WorldToGrid(new Vector2(minWorldX, minWorldZ));
        Vector2I maxCell = map.WorldToGrid(new Vector2(maxWorldX, maxWorldZ));

        int gxStart = Math.Clamp(minCell.X, 0, _wallGridWidth - 1);
        int gxEnd = Math.Clamp(maxCell.X, 0, _wallGridWidth - 1);
        int gzStart = Math.Clamp(minCell.Y, 0, _wallGridHeight - 1);
        int gzEnd = Math.Clamp(maxCell.Y, 0, _wallGridHeight - 1);

        for (int gz = gzStart; gz <= gzEnd; gz++)
        {
            int rowOffset = gz * _wallGridWidth;
            for (int gx = gxStart; gx <= gxEnd; gx++)
            {
                OccludableWallEntry? entry = _wallGrid[rowOffset + gx];
                if (entry == null || entry.IsRemoved)
                {
                    continue;
                }

                float maxTransparency = entry.IsPillar ? OccludedPillarTransparency : OccludedWallTransparency;
                if (entry.TargetTransparency >= maxTransparency)
                {
                    continue;
                }

                if (entry.IsSecretWall && !allowSecretWallFade)
                {
                    continue;
                }

                // Only fade walls/pillars that lie South of (in front of) the entity toward the camera.
                if (entry.WorldCenter.Y <= entityPos.Y)
                {
                    continue;
                }

                float padX = entry.IsPillar
                    ? entry.HalfExtent + entityRadius * 0.35f
                    : entry.HalfExtent + entityRadius;
                float padZ = entry.IsPillar
                    ? entry.HalfExtent * 0.85f
                    : entry.HalfExtent + 0.15f;
                float minY = entry.IsPillar ? PillarOpaqueBaseHeight : 0.0f;
                if (RayIntersectsWallBox(rayOrigin, rayDelta, entry.WorldCenter, padX, padZ, minY, entry.Height))
                {
                    entry.TargetTransparency = maxTransparency;
                }
            }
        }
    }

    private static bool RayIntersectsWallBox(
        Vector3 rayOrigin,
        Vector3 rayDelta,
        Vector2 wallCenter,
        float padX,
        float padZ,
        float minY,
        float wallHeight)
    {
        float tMin = 0.0f;
        float tMax = 1.0f;

        if (!ClipSlab(rayOrigin.X, rayDelta.X, wallCenter.X - padX, wallCenter.X + padX, ref tMin, ref tMax))
        {
            return false;
        }

        if (!ClipSlab(rayOrigin.Y, rayDelta.Y, minY, wallHeight, ref tMin, ref tMax))
        {
            return false;
        }

        if (!ClipSlab(rayOrigin.Z, rayDelta.Z, wallCenter.Y - padZ, wallCenter.Y + padZ, ref tMin, ref tMax))
        {
            return false;
        }

        return tMax > tMin;
    }

    private static bool ClipSlab(float origin, float delta, float minB, float maxB, ref float tMin, ref float tMax)
    {
        if (MathF.Abs(delta) < 1e-6f)
        {
            return origin >= minB && origin <= maxB;
        }

        float invD = 1.0f / delta;
        float t1 = (minB - origin) * invD;
        float t2 = (maxB - origin) * invD;
        if (t1 > t2)
        {
            (t1, t2) = (t2, t1);
        }

        if (t1 > tMin)
        {
            tMin = t1;
        }

        if (t2 < tMax)
        {
            tMax = t2;
        }

        return tMin <= tMax;
    }

    private void ApplyEntryTransparency(OccludableWallEntry entry, float transparency)
    {
        bool fading = transparency > 0.001f;

        if (entry.BatchKind != BatchKind.None)
        {
            if (fading)
            {
                if (entry.ActiveFadeNode == null)
                {
                    SetBatchedInstanceVisible(entry.Batch, entry.BatchIndex, visible: false, entry.TileTransform);
                    entry.ActiveFadeNode = AcquireFadeNode(entry.BatchKind, entry.TileTransform);
                }

                if (entry.ActiveFadeNode != null)
                {
                    float fadeMinY = entry.IsPillar ? PillarOpaqueBaseHeight : 0.0f;
                    List<MeshInstance3D> fadeMeshes = entry.ActiveFadeNode.Meshes;
                    for (int i = 0; i < fadeMeshes.Count; i++)
                    {
                        MeshInstance3D mesh = fadeMeshes[i];
                        if (GodotObject.IsInstanceValid(mesh))
                        {
                            mesh.SetInstanceShaderParameter(ParamWallFade, transparency);
                            mesh.SetInstanceShaderParameter(ParamFadeMinY, fadeMinY);
                        }
                    }
                }
            }
            else if (entry.ActiveFadeNode != null)
            {
                ReleaseFadeNode(entry.BatchKind, entry.ActiveFadeNode);
                entry.ActiveFadeNode = null;
                SetBatchedInstanceVisible(entry.Batch, entry.BatchIndex, visible: true, entry.TileTransform);
            }
        }

        List<SwappableOccluderMesh> meshes = entry.Meshes;
        if (meshes.Count == 0)
        {
            return;
        }

        if (fading != entry.UsingFadeMaterials)
        {
            entry.UsingFadeMaterials = fading;
            for (int i = 0; i < meshes.Count; i++)
            {
                SwappableOccluderMesh item = meshes[i];
                if (!GodotObject.IsInstanceValid(item.Mesh))
                {
                    continue;
                }

                if (item.FadeOverride != null)
                {
                    item.Mesh.MaterialOverride = fading ? item.FadeOverride : item.OriginalOverride;
                }
                else if (item.FadeSurfaceMaterials != null && item.OriginalSurfaceMaterials != null)
                {
                    for (int s = 0; s < item.FadeSurfaceMaterials.Length; s++)
                    {
                        if (item.FadeSurfaceMaterials[s] != null)
                        {
                            item.Mesh.SetSurfaceOverrideMaterial(
                                s,
                                fading ? item.FadeSurfaceMaterials[s] : item.OriginalSurfaceMaterials[s]);
                        }
                    }
                }
            }
        }

        if (fading)
        {
            float fadeMinY = entry.IsPillar ? PillarOpaqueBaseHeight : 0.0f;
            for (int i = 0; i < meshes.Count; i++)
            {
                SwappableOccluderMesh item = meshes[i];
                if (GodotObject.IsInstanceValid(item.Mesh))
                {
                    item.Mesh.SetInstanceShaderParameter(ParamWallFade, transparency);
                    item.Mesh.SetInstanceShaderParameter(ParamFadeMinY, fadeMinY);
                }
            }
        }
    }

    private StandardMaterial3D GetOrCreateTintedMaterial(StandardMaterial3D source, Color tint)
    {
        if (tint == Colors.White)
        {
            return source;
        }

        (StandardMaterial3D Source, Color Tint) key = (source, tint);
        if (_biomeTintedMaterialCache.TryGetValue(key, out StandardMaterial3D? cached))
        {
            return cached;
        }

        var copy = (StandardMaterial3D)source.Duplicate(false);
        Color baseColor = source.AlbedoColor;
        copy.AlbedoColor = new Color(
            baseColor.R * tint.R,
            baseColor.G * tint.G,
            baseColor.B * tint.B,
            baseColor.A);
        _biomeTintedMaterialCache[key] = copy;
        return copy;
    }

    private Mesh GetOrCreateTintedMesh(Mesh source, Color tint)
    {
        if (tint == Colors.White)
        {
            return source;
        }

        (Mesh Source, Color Tint) key = (source, tint);
        if (_biomeTintedMeshCache.TryGetValue(key, out Mesh? cached))
        {
            return cached;
        }

        var meshCopy = (Mesh)source.Duplicate(false);
        int surfaceCount = meshCopy.GetSurfaceCount();
        for (int s = 0; s < surfaceCount; s++)
        {
            if (meshCopy.SurfaceGetMaterial(s) is StandardMaterial3D std)
            {
                meshCopy.SurfaceSetMaterial(s, GetOrCreateTintedMaterial(std, tint));
            }
        }

        _biomeTintedMeshCache[key] = meshCopy;
        return meshCopy;
    }

    private void ApplyBiomeTintRecursive(Node node, Color tint)
    {
        if (tint == Colors.White)
        {
            return;
        }

        if (node is MeshInstance3D meshInst)
        {
            if (meshInst.MaterialOverride is StandardMaterial3D overrideStd)
            {
                meshInst.MaterialOverride = GetOrCreateTintedMaterial(overrideStd, tint);
            }
            else if (meshInst.Mesh != null)
            {
                int surfaceCount = meshInst.Mesh.GetSurfaceCount();
                for (int s = 0; s < surfaceCount; s++)
                {
                    Material? active = meshInst.GetSurfaceOverrideMaterial(s) ?? meshInst.Mesh.SurfaceGetMaterial(s);
                    if (active is StandardMaterial3D std && !std.EmissionEnabled)
                    {
                        meshInst.SetSurfaceOverrideMaterial(s, GetOrCreateTintedMaterial(std, tint));
                    }
                }
            }
        }

        int childCount = node.GetChildCount();
        for (int i = 0; i < childCount; i++)
        {
            ApplyBiomeTintRecursive(node.GetChild(i), tint);
        }
    }

    private void ApplyTorchFlameThemeRecursive(Node node, BiomeTheme theme)
    {
        if (theme.Biome == DungeonBiome.SunkenKeep)
        {
            return;
        }

        if (node is MeshInstance3D meshInst && meshInst.Mesh != null)
        {
            int surfaceCount = meshInst.Mesh.GetSurfaceCount();
            for (int s = 0; s < surfaceCount; s++)
            {
                Material? active = meshInst.GetSurfaceOverrideMaterial(s) ?? meshInst.Mesh.SurfaceGetMaterial(s);
                if (active is StandardMaterial3D std && std.EmissionEnabled)
                {
                    meshInst.SetSurfaceOverrideMaterial(s, _flameMat);
                }
            }
        }

        int childCount = node.GetChildCount();
        for (int i = 0; i < childCount; i++)
        {
            ApplyTorchFlameThemeRecursive(node.GetChild(i), theme);
        }
    }

    private void BuildFloorHazards(Node3D parent, DungeonMap map)
    {
        IReadOnlyList<DungeonHazardSpawn> spawns = map.HazardSpawns;
        if (spawns.Count == 0)
        {
            return;
        }

        _hazardMoteMesh ??= new SphereMesh
        {
            Radius = 0.032f,
            Height = 0.064f,
            RadialSegments = 6,
            Rings = 4,
        };

        var hazardsRoot = new Node3D { Name = "BiomeFloorHazards" };
        parent.AddChild(hazardsRoot);

        for (int i = 0; i < spawns.Count; i++)
        {
            DungeonHazardSpawn spawn = spawns[i];
            if (spawn.Kind == BiomeHazardKind.None)
            {
                continue;
            }

            float phase = i * 1.43f;
            var root = new Node3D
            {
                Name = $"FloorHazard_{spawn.Kind}_{i}",
                Position = new Vector3(spawn.Position.X, 0.0f, spawn.Position.Y),
                Rotation = new Vector3(0.0f, (i * 1.17f) % Mathf.Tau, 0.0f),
            };
            hazardsRoot.AddChild(root);

            ShaderMaterial? splotchMat = BuildFloorSplotchQuad(root, spawn.Kind, spawn.Radius, phase);

            Node3D? propNode = null;
            Vector3 basePropScale = Vector3.One;
            var glowMaterials = new List<StandardMaterial3D>(2);
            var baseEmissions = new List<Color>(2);
            var baseEnergies = new List<float>(2);

            PackedScene? propScene = spawn.Kind switch
            {
                BiomeHazardKind.SporeMushroom => _hazardSporeMushroomScene,
                BiomeHazardKind.LavaPool => _hazardLavaRimScene,
                BiomeHazardKind.ArcaneRune => _hazardArcaneRuneScene,
                BiomeHazardKind.BoneCluster => _hazardBoneClusterScene,
                _ => null,
            };

            float defaultRadius = spawn.Kind switch
            {
                BiomeHazardKind.SporeMushroom => 0.62f,
                BiomeHazardKind.LavaPool => 0.86f,
                BiomeHazardKind.ArcaneRune => 0.72f,
                BiomeHazardKind.BoneCluster => 0.68f,
                _ => 0.70f,
            };

            if (propScene != null)
            {
                float scaleFactor = Mathf.Clamp(spawn.Radius / defaultRadius, 0.65f, 1.45f);
                basePropScale = new Vector3(scaleFactor, scaleFactor, scaleFactor);
                propNode = InstantiateHazardProp(
                    root,
                    propScene,
                    basePropScale,
                    glowMaterials,
                    baseEmissions,
                    baseEnergies);
            }
            else
            {
                BuildFallbackFloorHazard(
                    root,
                    spawn.Kind,
                    spawn.Radius,
                    glowMaterials,
                    baseEmissions,
                    baseEnergies);
            }

            List<HazardMoteVisual> motes = AddAmbientHazardMotes(root, spawn.Kind, spawn.Radius, i);

            _floorHazardVisuals.Add(new FloorHazardVisual
            {
                Index = i,
                Kind = spawn.Kind,
                WorldXZ = spawn.Position,
                Root = root,
                PropNode = propNode,
                BasePropScale = basePropScale,
                SplotchShaderMaterial = splotchMat,
                GlowMaterials = glowMaterials.Count > 0 ? glowMaterials : null,
                BaseEmissions = baseEmissions.Count > 0 ? baseEmissions : null,
                BaseEmissionEnergies = baseEnergies.Count > 0 ? baseEnergies : null,
                Motes = motes.Count > 0 ? motes : null,
                Phase = phase,
            });
        }
    }

    private ShaderMaterial? BuildFloorSplotchQuad(Node3D root, BiomeHazardKind kind, float radius, float phase)
    {
        Shader? shader = kind switch
        {
            BiomeHazardKind.SporeMushroom => _hazardSporeMossShader,
            BiomeHazardKind.LavaPool => _hazardLavaPoolShader,
            BiomeHazardKind.ArcaneRune => _hazardArcaneRuneShader,
            BiomeHazardKind.BoneCluster => _hazardBoneAshShader,
            _ => null,
        };

        if (shader == null)
        {
            return null;
        }

        float sizeMult = kind switch
        {
            BiomeHazardKind.SporeMushroom => 2.45f,
            BiomeHazardKind.LavaPool => 2.28f,
            BiomeHazardKind.ArcaneRune => 2.25f,
            BiomeHazardKind.BoneCluster => 2.40f,
            _ => 2.25f,
        };

        var mat = new ShaderMaterial { Shader = shader };
        mat.SetShaderParameter(ParamHazardPhase, phase);
        if (kind == BiomeHazardKind.ArcaneRune)
        {
            mat.SetShaderParameter(ParamHazardArmed, 0.0f);
        }

        float quadSize = radius * sizeMult;
        var quad = new MeshInstance3D
        {
            Name = "SplotchDecal",
            Mesh = new PlaneMesh { Size = new Vector2(quadSize, quadSize) },
            MaterialOverride = mat,
            Position = new Vector3(0.0f, 0.015f, 0.0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        root.AddChild(quad);
        return mat;
    }

    private static Node3D InstantiateHazardProp(
        Node3D root,
        PackedScene scene,
        Vector3 propScale,
        List<StandardMaterial3D> glowMaterials,
        List<Color> baseEmissions,
        List<float> baseEnergies)
    {
        var propRoot = new Node3D
        {
            Name = "HazardProp",
            Scale = propScale,
        };
        root.AddChild(propRoot);

        Node instance = scene.Instantiate();
        propRoot.AddChild(instance);
        PrepareHazardPropRecursive(instance, glowMaterials, baseEmissions, baseEnergies);
        return propRoot;
    }

    private static void PrepareHazardPropRecursive(
        Node node,
        List<StandardMaterial3D> glowMaterials,
        List<Color> baseEmissions,
        List<float> baseEnergies)
    {
        if (node is MeshInstance3D mi && mi.Mesh != null)
        {
            mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            int surfaceCount = mi.Mesh.GetSurfaceCount();
            for (int s = 0; s < surfaceCount; s++)
            {
                Material? mat = mi.GetActiveMaterial(s);
                if (mat is StandardMaterial3D std && std.EmissionEnabled)
                {
                    var copy = (StandardMaterial3D)std.Duplicate();
                    mi.SetSurfaceOverrideMaterial(s, copy);
                    glowMaterials.Add(copy);
                    baseEmissions.Add(copy.Emission);
                    baseEnergies.Add(copy.EmissionEnergyMultiplier);
                }
            }
        }

        int childCount = node.GetChildCount();
        for (int i = 0; i < childCount; i++)
        {
            PrepareHazardPropRecursive(node.GetChild(i), glowMaterials, baseEmissions, baseEnergies);
        }
    }

    private List<HazardMoteVisual> AddAmbientHazardMotes(Node3D root, BiomeHazardKind kind, float radius, int seed)
    {
        (Color albedo, Color emission, float energy, float maxHeight, float moteScale) = kind switch
        {
            BiomeHazardKind.SporeMushroom => (
                new Color(0.45f, 1.0f, 0.88f),
                new Color(0.20f, 0.98f, 0.80f),
                3.2f,
                0.78f,
                1.05f),
            BiomeHazardKind.LavaPool => (
                new Color(1.0f, 0.78f, 0.25f),
                new Color(1.0f, 0.48f, 0.08f),
                4.0f,
                0.85f,
                0.85f),
            BiomeHazardKind.ArcaneRune => (
                new Color(0.95f, 0.65f, 1.0f),
                new Color(0.84f, 0.30f, 1.0f),
                3.8f,
                0.82f,
                0.90f),
            BiomeHazardKind.BoneCluster => (
                new Color(0.65f, 0.95f, 1.0f),
                new Color(0.28f, 0.86f, 1.0f),
                2.8f,
                0.68f,
                0.95f),
            _ => (Colors.White, Colors.White, 2.0f, 0.60f, 0.8f),
        };

        var moteMat = new StandardMaterial3D
        {
            AlbedoColor = albedo,
            EmissionEnabled = true,
            Emission = emission,
            EmissionEnergyMultiplier = energy,
            Roughness = 0.2f,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        };

        const int moteCount = 3;
        var list = new List<HazardMoteVisual>(moteCount);
        for (int m = 0; m < moteCount; m++)
        {
            float ang = (m * Mathf.Tau / moteCount) + seed * 0.73f;
            float dist = radius * (0.28f + 0.34f * ((m + seed) % 3) * 0.5f);
            float bx = Mathf.Cos(ang) * dist;
            float bz = Mathf.Sin(ang) * dist;

            var mesh = new MeshInstance3D
            {
                Mesh = _hazardMoteMesh,
                MaterialOverride = moteMat,
                Position = new Vector3(bx, 0.15f, bz),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            root.AddChild(mesh);
            list.Add(new HazardMoteVisual
            {
                Mesh = mesh,
                BaseX = bx,
                BaseZ = bz,
                PhaseOffset = m * 0.333f + (seed * 0.17f % 1.0f),
                MaxHeight = maxHeight,
                BaseScale = moteScale,
            });
        }

        return list;
    }

    private static void BuildFallbackFloorHazard(
        Node3D root,
        BiomeHazardKind kind,
        float radius,
        List<StandardMaterial3D> glowMaterials,
        List<Color> baseEmissions,
        List<float> baseEnergies)
    {
        Color col = kind switch
        {
            BiomeHazardKind.SporeMushroom => new Color(0.20f, 0.94f, 0.78f),
            BiomeHazardKind.LavaPool => new Color(1.0f, 0.42f, 0.08f),
            BiomeHazardKind.ArcaneRune => new Color(0.84f, 0.32f, 1.0f),
            BiomeHazardKind.BoneCluster => new Color(0.90f, 0.88f, 0.78f),
            _ => Colors.White,
        };

        var mat = new StandardMaterial3D
        {
            AlbedoColor = col,
            EmissionEnabled = kind != BiomeHazardKind.BoneCluster,
            Emission = col,
            EmissionEnergyMultiplier = 2.2f,
            Roughness = 0.5f,
        };
        var disc = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = radius * 0.85f, BottomRadius = radius, Height = 0.04f, RadialSegments = 10 },
            MaterialOverride = mat,
            Position = new Vector3(0.0f, 0.02f, 0.0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        root.AddChild(disc);
        if (mat.EmissionEnabled)
        {
            glowMaterials.Add(mat);
            baseEmissions.Add(col);
            baseEnergies.Add(2.2f);
        }
    }

    private void AnimateFloorHazards()
    {
        for (int i = 0; i < _floorHazardVisuals.Count; i++)
        {
            FloorHazardVisual vis = _floorHazardVisuals[i];
            if (!GodotObject.IsInstanceValid(vis.Root) || !vis.Root.Visible)
            {
                continue;
            }

            if (_hasLastCameraFocus)
            {
                float dx = vis.WorldXZ.X - _lastCameraFocusXZ.X;
                float dz = vis.WorldXZ.Y - _lastCameraFocusXZ.Y;
                if (dx * dx + dz * dz > 30.0f * 30.0f)
                {
                    continue;
                }
            }

            if (vis.Kind == BiomeHazardKind.ArcaneRune)
            {
                if (vis.SplotchShaderMaterial != null && vis.IsArmed != vis.LastAppliedArmed)
                {
                    vis.SplotchShaderMaterial.SetShaderParameter(ParamHazardArmed, vis.IsArmed ? 1.0f : 0.0f);
                    vis.LastAppliedArmed = vis.IsArmed;
                }

                if (vis.IsArmed)
                {
                    float flash = 0.5f + 0.5f * Mathf.Sin(_elapsedTime * 36.0f);
                    if (vis.GlowMaterials != null && vis.BaseEmissions != null)
                    {
                        for (int m = 0; m < vis.GlowMaterials.Count; m++)
                        {
                            vis.GlowMaterials[m].Emission = vis.BaseEmissions[m].Lerp(Colors.White, flash * 0.85f);
                            vis.GlowMaterials[m].EmissionEnergyMultiplier = 4.4f + flash * 4.0f;
                        }
                    }

                    float s = 1.06f + flash * 0.14f;
                    vis.Root.Scale = new Vector3(s, 1.0f, s);
                    if (vis.PropNode != null)
                    {
                        vis.PropNode.Rotation = new Vector3(0.0f, _elapsedTime * 5.2f + vis.Phase, 0.0f);
                    }
                }
                else
                {
                    float pulse = Mathf.Sin(_elapsedTime * 2.8f + vis.Phase);
                    ApplyStandardHazardPulse(vis, pulse, 0.55f);
                    vis.Root.Scale = Vector3.One;
                    if (vis.PropNode != null)
                    {
                        vis.PropNode.Rotation = new Vector3(0.0f, _elapsedTime * 0.45f + vis.Phase, 0.0f);
                    }
                }
            }
            else if (vis.Kind == BiomeHazardKind.SporeMushroom)
            {
                float pulse = Mathf.Sin(_elapsedTime * 2.4f + vis.Phase);
                ApplyStandardHazardPulse(vis, pulse, 0.50f);
                if (vis.PropNode != null)
                {
                    float breatheY = 1.0f + pulse * 0.045f;
                    float breatheXZ = 1.0f - pulse * 0.022f;
                    vis.PropNode.Scale = new Vector3(
                        vis.BasePropScale.X * breatheXZ,
                        vis.BasePropScale.Y * breatheY,
                        vis.BasePropScale.Z * breatheXZ);
                }
            }
            else
            {
                float pulse = Mathf.Sin(_elapsedTime * 2.6f + vis.Phase);
                ApplyStandardHazardPulse(vis, pulse, 0.55f);
            }

            // Animate rising ambient motes (spores / embers / arcane sparks / soul wisps)
            if (vis.Motes != null)
            {
                float speed = vis.Kind switch
                {
                    BiomeHazardKind.ArcaneRune when vis.IsArmed => 1.85f,
                    BiomeHazardKind.LavaPool => 0.62f,
                    BiomeHazardKind.SporeMushroom => 0.36f,
                    BiomeHazardKind.BoneCluster => 0.30f,
                    _ => 0.48f,
                };

                for (int m = 0; m < vis.Motes.Count; m++)
                {
                    HazardMoteVisual mote = vis.Motes[m];
                    float life = (_elapsedTime * speed + mote.PhaseOffset) % 1.0f;
                    float sway = Mathf.Sin(_elapsedTime * 2.4f + vis.Phase + m * 2.1f) * 0.09f;
                    float y = 0.08f + life * mote.MaxHeight;
                    mote.Mesh.Position = new Vector3(mote.BaseX + sway, y, mote.BaseZ - sway * 0.7f);
                    // Smooth fade-in and fade-out via scale envelope
                    float env = Mathf.Sin(life * Mathf.Pi);
                    float sc = mote.BaseScale * (0.25f + env * 0.95f);
                    mote.Mesh.Scale = new Vector3(sc, sc, sc);
                }
            }
        }
    }

    private static void ApplyStandardHazardPulse(FloorHazardVisual vis, float pulse, float amplitude)
    {
        if (vis.GlowMaterials == null || vis.BaseEmissions == null || vis.BaseEmissionEnergies == null)
        {
            return;
        }

        for (int m = 0; m < vis.GlowMaterials.Count; m++)
        {
            vis.GlowMaterials[m].Emission = vis.BaseEmissions[m];
            vis.GlowMaterials[m].EmissionEnergyMultiplier = MathF.Max(0.2f, vis.BaseEmissionEnergies[m] + pulse * amplitude);
        }
    }

    private Shader GetOrCreateExitVortexShader()
    {
        _exitVortexShader ??= new Shader
        {
            Code = @"
shader_type spatial;
render_mode unshaded, blend_add, cull_disabled, depth_draw_never;

uniform float u_time = 0.0;
uniform float u_locked = 0.0;
uniform float u_charge = 0.0;
uniform vec4 u_primary_color : source_color = vec4(0.14, 0.96, 0.56, 1.0);
uniform vec4 u_secondary_color : source_color = vec4(0.95, 0.92, 0.42, 1.0);
uniform vec4 u_locked_color : source_color = vec4(0.95, 0.18, 0.30, 1.0);

void fragment() {
    vec2 p = UV * 2.0 - vec2(1.0);
    float r = length(p);
    if (r > 1.0) {
        discard;
    }

    float angle = atan(p.y, p.x);
    float spinSpeed = mix(2.2, 4.4, u_charge) * mix(1.0, 0.35, u_locked);
    float spiral = sin(angle * 4.0 - r * 11.0 + u_time * spinSpeed) * 0.5 + 0.5;
    float counterSpiral = sin(angle * 6.0 + r * 8.0 - u_time * (spinSpeed * 0.7)) * 0.5 + 0.5;
    float runeRing = smoothstep(0.66, 0.72, r) * (1.0 - smoothstep(0.77, 0.83, r));
    float runeTicks = step(0.35, sin(angle * 16.0 + u_time * 1.4) * 0.5 + 0.5);
    float core = exp(-r * r * 5.2);
    float edgeFade = smoothstep(1.0, 0.58, r);

    vec3 activeCol = mix(u_primary_color.rgb, u_secondary_color.rgb, clamp(core * 0.85 + counterSpiral * 0.35 + u_charge * 0.25, 0.0, 1.0));
    vec3 col = mix(activeCol, u_locked_color.rgb, u_locked);

    float energy = (0.35 + 0.55 * spiral + 0.28 * counterSpiral) * edgeFade;
    energy += core * (1.15 + u_charge * 0.65);
    energy += runeRing * (0.45 + 0.55 * runeTicks);

    float intensity = mix(1.25 + u_charge * 0.75, 0.70, u_locked);
    ALBEDO = col * energy * intensity;
    ALPHA = clamp(energy * edgeFade * 0.92, 0.0, 1.0);
}
",
        };
        return _exitVortexShader;
    }

    private Shader GetOrCreateExitBeamShader()
    {
        _exitBeamShader ??= new Shader
        {
            Code = @"
shader_type spatial;
render_mode unshaded, blend_add, cull_disabled, depth_draw_never;

uniform float u_time = 0.0;
uniform float u_locked = 0.0;
uniform float u_charge = 0.0;
uniform vec4 u_primary_color : source_color = vec4(0.18, 0.98, 0.60, 1.0);
uniform vec4 u_secondary_color : source_color = vec4(1.00, 0.90, 0.44, 1.0);
uniform vec4 u_locked_color : source_color = vec4(0.96, 0.20, 0.32, 1.0);

void fragment() {
    float v = 1.0 - UV.y;
    float baseFade = smoothstep(0.0, 0.14, v);
    float topFade = pow(1.0 - v, 1.65);
    float fresnel = pow(abs(dot(normalize(NORMAL), normalize(VIEW))), 1.35);

    float ribbon1 = sin(UV.x * 18.84955 + u_time * 2.0 - v * 6.0) * 0.5 + 0.5;
    float ribbon2 = sin(UV.x * 31.4159 - u_time * 1.3 - v * 9.0) * 0.5 + 0.5;
    float streaks = 0.55 + 0.30 * ribbon1 + 0.20 * ribbon2;

    vec3 activeCol = mix(u_primary_color.rgb, u_secondary_color.rgb, clamp(v * 0.55 + u_charge * 0.35, 0.0, 1.0));
    vec3 col = mix(activeCol, u_locked_color.rgb, u_locked);

    float alpha = baseFade * topFade * fresnel * streaks * mix(0.42 + u_charge * 0.24, 0.10, u_locked);
    ALBEDO = col * (1.25 + u_charge * 0.70);
    ALPHA = clamp(alpha, 0.0, 0.85);
}
",
        };
        return _exitBeamShader;
    }

    private void BuildEnhancedExitVisuals(
        Node3D parent,
        string name,
        Vector3 tilePos,
        bool isWarp,
        bool isLocked)
    {
        var root = new Node3D
        {
            Name = name,
            Position = tilePos,
        };
        parent.AddChild(root);

        Color primaryColor = isWarp
            ? new Color(0.76f, 0.38f, 1.00f, 1.0f)
            : new Color(0.14f, 0.96f, 0.56f, 1.0f);
        Color secondaryColor = isWarp
            ? new Color(1.00f, 0.78f, 0.28f, 1.0f)
            : new Color(0.98f, 0.92f, 0.42f, 1.0f);

        // 1. Swirling arcane portal vortex disk sitting over the stairwell pit.
        var vortexMat = new ShaderMaterial
        {
            Shader = GetOrCreateExitVortexShader(),
        };
        vortexMat.SetShaderParameter("u_primary_color", primaryColor);
        vortexMat.SetShaderParameter("u_secondary_color", secondaryColor);
        vortexMat.SetShaderParameter("u_locked", isLocked ? 1.0f : 0.0f);
        vortexMat.SetShaderParameter("u_charge", 0.0f);

        var vortexMesh = new MeshInstance3D
        {
            Name = "ExitPortalVortex",
            Mesh = new PlaneMesh
            {
                Size = isWarp ? new Vector2(1.48f, 1.48f) : new Vector2(1.62f, 1.62f),
            },
            MaterialOverride = vortexMat,
            Position = new Vector3(0.0f, isWarp ? 0.05f : 0.24f, 0.0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        root.AddChild(vortexMesh);

        // 2. Rising volumetric-style beacon light shaft (makes the exit unmistakable across the room).
        var beamMat = new ShaderMaterial
        {
            Shader = GetOrCreateExitBeamShader(),
        };
        beamMat.SetShaderParameter("u_primary_color", primaryColor);
        beamMat.SetShaderParameter("u_secondary_color", secondaryColor);
        beamMat.SetShaderParameter("u_locked", isLocked ? 1.0f : 0.0f);
        beamMat.SetShaderParameter("u_charge", 0.0f);

        float beamHeight = isWarp ? 2.8f : 3.4f;
        var beamMesh = new MeshInstance3D
        {
            Name = "ExitBeaconShaft",
            Mesh = new CylinderMesh
            {
                TopRadius = isWarp ? 0.34f : 0.44f,
                BottomRadius = isWarp ? 0.74f : 0.86f,
                Height = beamHeight,
                RadialSegments = 20,
                Rings = 4,
                CapTop = false,
                CapBottom = false,
            },
            MaterialOverride = beamMat,
            Position = new Vector3(0.0f, beamHeight * 0.5f + 0.10f, 0.0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        root.AddChild(beamMesh);

        // 3. For ExitStairs, frame the stairwell with a carved stone portal archway & hovering keystone crystal.
        MeshInstance3D? keystoneMesh = null;
        StandardMaterial3D? keystoneMat = null;
        StandardMaterial3D? groundRingMat = null;

        if (!isWarp)
        {
            var archStoneMat = new StandardMaterial3D
            {
                AlbedoColor = _currentTheme.PillarTint * new Color(0.56f, 0.58f, 0.62f, 1.0f),
                Roughness = 0.84f,
                Metallic = 0.08f,
            };
            var archTrimMat = new StandardMaterial3D
            {
                AlbedoColor = _currentTheme.PillarTint * new Color(0.74f, 0.72f, 0.66f, 1.0f),
                Roughness = 0.72f,
                Metallic = 0.14f,
            };

            keystoneMat = new StandardMaterial3D
            {
                AlbedoColor = primaryColor,
                EmissionEnabled = true,
                Emission = primaryColor,
                EmissionEnergyMultiplier = 3.2f,
                Roughness = 0.18f,
                Metallic = 0.15f,
            };

            // Flanking archway columns & capitals on the back-left / back-right so the front remains open.
            const float archZ = -0.68f;
            foreach (float sideX in new[] { -0.88f, 0.88f })
            {
                var col = new MeshInstance3D
                {
                    Name = sideX < 0 ? "ArchPillarLeft" : "ArchPillarRight",
                    Mesh = new BoxMesh { Size = new Vector3(0.28f, 1.72f, 0.28f) },
                    MaterialOverride = archStoneMat,
                    Position = new Vector3(sideX, 0.90f, archZ),
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                };
                root.AddChild(col);

                var cap = new MeshInstance3D
                {
                    Name = sideX < 0 ? "ArchCapLeft" : "ArchCapRight",
                    Mesh = new BoxMesh { Size = new Vector3(0.36f, 0.14f, 0.36f) },
                    MaterialOverride = archTrimMat,
                    Position = new Vector3(sideX, 1.76f, archZ),
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                };
                root.AddChild(cap);

                // Vertical glowing rune strip inset into each pillar facing the camera (+Z).
                var runeStrip = new MeshInstance3D
                {
                    Name = sideX < 0 ? "ArchRuneStripLeft" : "ArchRuneStripRight",
                    Mesh = new BoxMesh { Size = new Vector3(0.08f, 1.18f, 0.05f) },
                    MaterialOverride = keystoneMat,
                    Position = new Vector3(sideX, 0.96f, archZ + 0.14f),
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                };
                root.AddChild(runeStrip);
            }

            // Carved stone lintel & crown block spanning the top of the archway.
            var lintel = new MeshInstance3D
            {
                Name = "ArchLintel",
                Mesh = new BoxMesh { Size = new Vector3(2.14f, 0.24f, 0.34f) },
                MaterialOverride = archStoneMat,
                Position = new Vector3(0.0f, 1.92f, archZ),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            root.AddChild(lintel);

            var crown = new MeshInstance3D
            {
                Name = "ArchCrown",
                Mesh = new BoxMesh { Size = new Vector3(0.76f, 0.18f, 0.38f) },
                MaterialOverride = archTrimMat,
                Position = new Vector3(0.0f, 2.08f, archZ),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            root.AddChild(crown);

            // Hovering faceted diamond crystal above the arch crown.
            keystoneMesh = new MeshInstance3D
            {
                Name = "ExitKeystoneCrystal",
                Mesh = new SphereMesh
                {
                    Radius = 0.22f,
                    Height = 0.56f,
                    RadialSegments = 4,
                    Rings = 2,
                },
                MaterialOverride = keystoneMat,
                Position = new Vector3(0.0f, 2.52f, archZ),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            root.AddChild(keystoneMesh);

            // Outer ground rune ring framing the plinth.
            _floorRingMesh ??= new TorusMesh
            {
                InnerRadius = 0.78f,
                OuterRadius = 0.96f,
                Rings = 24,
                RingSegments = 10,
            };
            groundRingMat = new StandardMaterial3D
            {
                AlbedoColor = primaryColor with { A = 0.86f },
                EmissionEnabled = true,
                Emission = primaryColor,
                EmissionEnergyMultiplier = 2.4f,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                Roughness = 0.22f,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            };
            var groundRing = new MeshInstance3D
            {
                Name = "ExitGroundRing",
                Mesh = _floorRingMesh,
                MaterialOverride = groundRingMat,
                Position = new Vector3(0.0f, 0.06f, 0.0f),
                Scale = new Vector3(1.12f, 0.18f, 1.12f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            root.AddChild(groundRing);
        }

        // 4. Floating inner halo ring hovering above the portal.
        _floorRingMesh ??= new TorusMesh
        {
            InnerRadius = 0.78f,
            OuterRadius = 0.96f,
            Rings = 24,
            RingSegments = 10,
        };
        var haloMat = new StandardMaterial3D
        {
            AlbedoColor = secondaryColor with { A = 0.82f },
            EmissionEnabled = true,
            Emission = secondaryColor,
            EmissionEnergyMultiplier = 2.6f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        };
        float haloBaseY = isWarp ? 0.55f : 0.74f;
        var haloRing = new MeshInstance3D
        {
            Name = "ExitFloatingHalo",
            Mesh = _floorRingMesh,
            MaterialOverride = haloMat,
            Position = new Vector3(0.0f, haloBaseY, 0.0f),
            Scale = new Vector3(0.64f, 0.15f, 0.64f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        root.AddChild(haloRing);

        // 5. Rising luminous energy motes drifting up through the beacon shaft.
        _hazardMoteMesh ??= new SphereMesh
        {
            Radius = 0.065f,
            Height = 0.13f,
            RadialSegments = 6,
            Rings = 4,
        };
        var moteMat = new StandardMaterial3D
        {
            AlbedoColor = secondaryColor,
            EmissionEnabled = true,
            Emission = primaryColor,
            EmissionEnergyMultiplier = 3.2f,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        };
        int moteCount = isWarp ? 6 : 8;
        var motes = new List<HazardMoteVisual>(moteCount);
        for (int m = 0; m < moteCount; m++)
        {
            float ang = (Mathf.Tau / moteCount) * m;
            float rad = 0.34f + (m % 3) * 0.18f;
            float baseScale = 0.72f + (m % 3) * 0.24f;
            var moteMesh = new MeshInstance3D
            {
                Name = $"ExitMote_{m}",
                Mesh = _hazardMoteMesh,
                MaterialOverride = moteMat,
                Position = new Vector3(Mathf.Cos(ang) * rad, 0.25f, Mathf.Sin(ang) * rad),
                Scale = Vector3.One * baseScale,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            root.AddChild(moteMesh);
            motes.Add(new HazardMoteVisual
            {
                Mesh = moteMesh,
                BaseX = Mathf.Cos(ang) * rad,
                BaseZ = Mathf.Sin(ang) * rad,
                PhaseOffset = (float)m / moteCount,
                MaxHeight = isWarp ? 2.15f : 2.65f,
                BaseScale = baseScale,
            });
        }

        // 6. Dedicated dynamic point light bathing the exit area in emerald-gold (or violet-gold) light.
        var light = new OmniLight3D
        {
            Name = "ExitBeaconLight",
            Position = new Vector3(0.0f, 1.40f, 0.0f),
            LightColor = primaryColor,
            LightEnergy = isLocked ? 1.35f : 2.65f,
            OmniRange = isWarp ? 6.8f : 8.2f,
            OmniAttenuation = 1.35f,
            ShadowEnabled = false,
        };
        root.AddChild(light);

        var exitVis = new ExitPortalVisual
        {
            IsWarp = isWarp,
            IsLocked = isLocked,
            VortexMaterial = vortexMat,
            BeamMaterial = beamMat,
            BeamMesh = beamMesh,
            KeystoneMesh = keystoneMesh,
            KeystoneMaterial = keystoneMat,
            HaloRingMesh = haloRing,
            HaloRingMaterial = haloMat,
            GroundRingMaterial = groundRingMat,
            Light = light,
            Motes = motes,
            MoteMaterial = moteMat,
            KeystoneBaseY = 2.52f,
            HaloBaseY = haloBaseY,
        };
        ApplyExitLockStateVisual(exitVis);
        _exitVisuals.Add(exitVis);
    }

    private static void ApplyExitLockStateVisual(ExitPortalVisual exit)
    {
        Color primaryColor = exit.IsLocked
            ? new Color(0.95f, 0.20f, 0.32f, 1.0f)
            : (exit.IsWarp ? new Color(0.76f, 0.38f, 1.00f, 1.0f) : new Color(0.14f, 0.96f, 0.56f, 1.0f));
        Color secondaryColor = exit.IsLocked
            ? new Color(0.88f, 0.32f, 0.44f, 1.0f)
            : (exit.IsWarp ? new Color(1.00f, 0.78f, 0.28f, 1.0f) : new Color(0.98f, 0.92f, 0.42f, 1.0f));

        float lockedFlag = exit.IsLocked ? 1.0f : 0.0f;
        exit.VortexMaterial?.SetShaderParameter("u_locked", lockedFlag);
        exit.BeamMaterial?.SetShaderParameter("u_locked", lockedFlag);

        if (exit.KeystoneMaterial != null)
        {
            exit.KeystoneMaterial.AlbedoColor = primaryColor;
            exit.KeystoneMaterial.Emission = primaryColor;
        }

        if (exit.GroundRingMaterial != null)
        {
            exit.GroundRingMaterial.AlbedoColor = primaryColor with { A = 0.86f };
            exit.GroundRingMaterial.Emission = primaryColor;
        }

        if (exit.HaloRingMaterial != null)
        {
            exit.HaloRingMaterial.AlbedoColor = secondaryColor with { A = 0.82f };
            exit.HaloRingMaterial.Emission = secondaryColor;
        }

        if (exit.MoteMaterial != null)
        {
            exit.MoteMaterial.AlbedoColor = secondaryColor;
            exit.MoteMaterial.Emission = primaryColor;
        }

        if (exit.Light != null && GodotObject.IsInstanceValid(exit.Light))
        {
            exit.Light.LightColor = primaryColor;
        }
    }

    private void AnimateExitPortals(float dt)
    {
        if (_exitEntryPulseTimer > 0.0f)
        {
            _exitEntryPulseTimer = MathF.Max(0.0f, _exitEntryPulseTimer - dt);
        }

        if (_exitVisuals.Count == 0)
        {
            return;
        }

        float surge = Mathf.Clamp(_exitEntryPulseTimer / 0.85f, 0.0f, 1.0f);
        float charge = Mathf.Clamp(_exitWaitingRatio * 0.75f + surge * 0.85f, 0.0f, 1.4f);

        for (int i = 0; i < _exitVisuals.Count; i++)
        {
            ExitPortalVisual exit = _exitVisuals[i];
            float pulse = Mathf.Sin(_elapsedTime * (exit.IsLocked ? 2.2f : 3.4f));

            exit.VortexMaterial?.SetShaderParameter("u_time", _elapsedTime);
            exit.VortexMaterial?.SetShaderParameter("u_charge", exit.IsLocked ? 0.0f : charge);
            exit.BeamMaterial?.SetShaderParameter("u_time", _elapsedTime);
            exit.BeamMaterial?.SetShaderParameter("u_charge", exit.IsLocked ? 0.0f : charge);

            if (exit.KeystoneMesh != null && GodotObject.IsInstanceValid(exit.KeystoneMesh))
            {
                float bob = Mathf.Sin(_elapsedTime * 2.6f) * 0.11f;
                exit.KeystoneMesh.Position = new Vector3(
                    exit.KeystoneMesh.Position.X,
                    exit.KeystoneBaseY + bob,
                    exit.KeystoneMesh.Position.Z);
                exit.KeystoneMesh.Rotation = new Vector3(0.0f, _elapsedTime * (exit.IsLocked ? 0.45f : 1.45f + charge * 1.1f), 0.0f);
                if (exit.KeystoneMaterial != null)
                {
                    exit.KeystoneMaterial.EmissionEnergyMultiplier = exit.IsLocked
                        ? 1.6f + pulse * 0.35f
                        : 3.1f + pulse * 0.65f + charge * 1.6f;
                }
            }

            if (exit.HaloRingMesh != null && GodotObject.IsInstanceValid(exit.HaloRingMesh))
            {
                float haloBob = Mathf.Sin(_elapsedTime * 2.8f + 1.1f) * 0.10f;
                float haloScale = 0.64f * (1.0f + pulse * 0.05f + surge * 0.14f);
                exit.HaloRingMesh.Position = new Vector3(0.0f, exit.HaloBaseY + haloBob, 0.0f);
                exit.HaloRingMesh.Scale = new Vector3(haloScale, 0.15f, haloScale);
                exit.HaloRingMesh.Rotation = new Vector3(
                    Mathf.Sin(_elapsedTime * 1.7f) * 0.10f,
                    _elapsedTime * (exit.IsLocked ? 0.4f : 1.2f + charge * 0.9f),
                    Mathf.Cos(_elapsedTime * 1.5f) * 0.10f);
                if (exit.HaloRingMaterial != null)
                {
                    exit.HaloRingMaterial.EmissionEnergyMultiplier = exit.IsLocked
                        ? 1.2f + pulse * 0.25f
                        : 2.5f + pulse * 0.55f + charge * 1.4f;
                }
            }

            if (exit.GroundRingMaterial != null)
            {
                exit.GroundRingMaterial.EmissionEnergyMultiplier = exit.IsLocked
                    ? 1.4f + pulse * 0.30f
                    : 2.4f + pulse * 0.55f + charge * 1.3f;
            }

            if (exit.Light != null && GodotObject.IsInstanceValid(exit.Light))
            {
                exit.Light.LightEnergy = exit.IsLocked
                    ? 1.35f + pulse * 0.25f
                    : 2.65f + pulse * 0.45f + charge * 1.45f;
            }

            if (exit.Motes != null)
            {
                float riseSpeed = exit.IsLocked ? 0.18f : (0.48f + charge * 0.32f);
                for (int m = 0; m < exit.Motes.Count; m++)
                {
                    HazardMoteVisual mote = exit.Motes[m];
                    if (!GodotObject.IsInstanceValid(mote.Mesh))
                    {
                        continue;
                    }

                    float life = (_elapsedTime * riseSpeed + mote.PhaseOffset) % 1.0f;
                    float swirlAngle = _elapsedTime * (exit.IsLocked ? 0.5f : 1.6f) + m * 0.9f;
                    float radialShrink = Mathf.Lerp(1.0f, 0.45f, life);
                    float x = (mote.BaseX * Mathf.Cos(swirlAngle * 0.35f) - mote.BaseZ * Mathf.Sin(swirlAngle * 0.35f)) * radialShrink;
                    float z = (mote.BaseX * Mathf.Sin(swirlAngle * 0.35f) + mote.BaseZ * Mathf.Cos(swirlAngle * 0.35f)) * radialShrink;
                    float y = 0.22f + life * mote.MaxHeight;

                    mote.Mesh.Position = new Vector3(x, y, z);
                    float env = Mathf.Sin(life * Mathf.Pi);
                    float sc = mote.BaseScale * (0.20f + env * (0.95f + charge * 0.30f));
                    mote.Mesh.Scale = new Vector3(sc, sc, sc);
                }
            }
        }
    }
}
