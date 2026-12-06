using System;
using System.Collections.Generic;
using ArcaneGuantlet.Core;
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

    public const int MaxTorchLights = 16;

    private sealed class TorchVisual
    {
        public OmniLight3D? Light { get; init; }
        public MeshInstance3D? Flame { get; init; }
        public required float Phase { get; init; }
        public required float BaseEnergy { get; init; }
    }

    private sealed class AnimatedRingVisual
    {
        public required MeshInstance3D Mesh { get; init; }
        public required StandardMaterial3D Material { get; init; }
        public required float Phase { get; init; }
        public required float BaseEnergy { get; init; }
        public required float BaseScale { get; init; }
    }

    private bool _assetsLoaded;
    private bool _environmentBuilt;
    private Texture2D? _floorTexture;
    private PackedScene? _wallSegmentScene;
    private PackedScene? _wallCrackedScene;
    private PackedScene? _pillarScene;
    private PackedScene? _lockedDoorScene;
    private PackedScene? _teleporterPadScene;
    private PackedScene? _exitStairsScene;
    private PackedScene? _wallTorchScene;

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
    private Node3D? _bossExitBarrier;

    private readonly List<TorchVisual> _torches = new(24);
    private readonly List<AnimatedRingVisual> _animatedRings = new(16);
    private readonly Dictionary<Vector2I, Node3D> _crackedWallNodes = new(8);
    private readonly Dictionary<Vector2I, Node3D> _secretWallNodes = new(8);
    private readonly Dictionary<int, List<Node3D>> _doorGroupNodes = new(8);

    private float _elapsedTime;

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

        for (int i = 0; i < _animatedRings.Count; i++)
        {
            AnimatedRingVisual ring = _animatedRings[i];
            if (!GodotObject.IsInstanceValid(ring.Mesh))
            {
                continue;
            }

            float pulse = Mathf.Sin(_elapsedTime * 3.2f + ring.Phase);
            ring.Material.EmissionEnergyMultiplier = ring.BaseEnergy + pulse * 0.45f;
            float scale = ring.BaseScale * (1.0f + pulse * 0.04f);
            ring.Mesh.Scale = new Vector3(scale, 0.18f, scale);
        }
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
        ClearCurrentFloorGeometry();

        _floorGeometryRoot = new Node3D { Name = $"DungeonFloor_{map.FloorNumber}" };
        AddChild(_floorGeometryRoot);

        BuildStoneFloor(_floorGeometryRoot, map);
        BuildTileGeometry(_floorGeometryRoot, map);
        BuildTorches(_floorGeometryRoot, map);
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

                    _secretWallNodes.Remove(tileCoord);
                }

                break;
            }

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

        if (_floorTexture == null)
        {
            GD.PushWarning($"DungeonRenderer: Could not load floor texture at '{FloorTexturePath}'.");
        }
    }

    private void BuildEnvironmentAndLighting()
    {
        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color(0.03f, 0.035f, 0.055f),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color(0.22f, 0.25f, 0.36f),
            AmbientLightEnergy = 0.75f,
            TonemapMode = Godot.Environment.ToneMapper.Aces,
            GlowEnabled = true,
            GlowIntensity = 0.45f,
            GlowBloom = 0.15f,
            FogEnabled = true,
            FogLightColor = new Color(0.06f, 0.07f, 0.11f),
            FogDensity = 0.014f,
        };

        var worldEnv = new WorldEnvironment
        {
            Name = "WorldEnvironment",
            Environment = env,
        };
        AddChild(worldEnv);

        var dirLight = new DirectionalLight3D
        {
            Name = "Moonlight",
            LightColor = new Color(0.62f, 0.70f, 0.92f),
            LightEnergy = 0.55f,
            ShadowEnabled = true,
            RotationDegrees = new Vector3(-55.0f, -25.0f, 0.0f),
        };
        AddChild(dirLight);
    }

    private void ClearCurrentFloorGeometry()
    {
        if (_floorGeometryRoot != null && GodotObject.IsInstanceValid(_floorGeometryRoot))
        {
            _floorGeometryRoot.QueueFree();
        }

        _floorGeometryRoot = null;
        _bossExitBarrier = null;
        _torches.Clear();
        _animatedRings.Clear();
        _crackedWallNodes.Clear();
        _secretWallNodes.Clear();
        _doorGroupNodes.Clear();
    }

    private void BuildStoneFloor(Node3D parent, DungeonMap map)
    {
        float floorWidth = map.Width * DungeonMap.TileSize;
        float floorDepth = map.Height * DungeonMap.TileSize;

        var floorMat = new StandardMaterial3D
        {
            AlbedoTexture = _floorTexture,
            AlbedoColor = _floorTexture != null ? Colors.White : new Color(0.18f, 0.18f, 0.22f),
            Uv1Scale = new Vector3(map.Width * 0.64f, map.Height * 0.64f, 1.0f),
            Roughness = 0.88f,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps,
        };

        var floorInst = new MeshInstance3D
        {
            Name = "StoneFloor",
            Mesh = new PlaneMesh { Size = new Vector2(floorWidth, floorDepth) },
            MaterialOverride = floorMat,
            Position = Vector3.Zero,
        };
        parent.AddChild(floorInst);
    }

    private void BuildTileGeometry(Node3D parent, DungeonMap map)
    {
        var tilesRoot = new Node3D { Name = "Tiles" };
        parent.AddChild(tilesRoot);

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

                        Node3D wallNode = InstantiateGlbOrFallback(
                            _wallSegmentScene,
                            $"Wall_{gx}_{gz}",
                            tilePos,
                            CreateFallbackWallMesh,
                            modelScale: new Vector3(1.0f, 1.0f, 2.0f));
                        tilesRoot.AddChild(wallNode);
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

                        tilesRoot.AddChild(crackedNode);
                        _crackedWallNodes[new Vector2I(gx, gz)] = crackedNode;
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
                        AddSecretWallSubtleHint(secretNode);
                        tilesRoot.AddChild(secretNode);
                        _secretWallNodes[new Vector2I(gx, gz)] = secretNode;
                        break;
                    }

                    case DungeonTileKind.Pillar:
                    {
                        Node3D pillarNode = InstantiateGlbOrFallback(
                            _pillarScene,
                            $"Pillar_{gx}_{gz}",
                            tilePos,
                            CreateFallbackPillarMesh);
                        tilesRoot.AddChild(pillarNode);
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
                        break;
                    }

                    case DungeonTileKind.Teleporter:
                    {
                        Node3D padNode = InstantiateGlbOrFallback(
                            _teleporterPadScene,
                            $"Teleporter_{tile.TeleporterPairId}_{gx}_{gz}",
                            tilePos,
                            CreateFallbackPadMesh);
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
                            phase: ringIndex++ * 1.1f);
                        break;
                    }

                    case DungeonTileKind.ExitStairs:
                    {
                        Node3D exitNode = InstantiateGlbOrFallback(
                            _exitStairsScene,
                            $"ExitStairs_{gx}_{gz}",
                            tilePos,
                            CreateFallbackPadMesh);
                        tilesRoot.AddChild(exitNode);

                        if (map.IsExitLocked)
                        {
                            _bossExitBarrier = AddAnimatedFloorRing(
                                tilesRoot,
                                "BossExitLockBarrier",
                                tilePos + new Vector3(0.0f, 0.06f, 0.0f),
                                new Color(0.96f, 0.24f, 0.36f, 0.92f),
                                baseScale: 1.05f,
                                baseEnergy: 2.4f,
                                phase: ringIndex++ * 1.1f);
                        }

                        break;
                    }

                    case DungeonTileKind.ExitWarp:
                    {
                        AddAnimatedFloorRing(
                            tilesRoot,
                            $"ExitWarpRing_{gx}_{gz}",
                            tilePos,
                            new Color(0.84f, 0.48f, 1.00f, 0.92f),
                            baseScale: 0.86f,
                            baseEnergy: 2.2f,
                            phase: ringIndex++ * 1.1f);
                        AddAnimatedFloorRing(
                            tilesRoot,
                            $"ExitWarpInner_{gx}_{gz}",
                            tilePos + new Vector3(0.0f, 0.03f, 0.0f),
                            new Color(1.00f, 0.72f, 0.26f, 0.88f),
                            baseScale: 0.52f,
                            baseEnergy: 2.4f,
                            phase: ringIndex++ * 1.1f);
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
                        break;
                    }
                }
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
            AlbedoColor = new Color(1.0f, 0.72f, 0.22f),
            EmissionEnabled = true,
            Emission = new Color(1.0f, 0.52f, 0.12f),
            EmissionEnergyMultiplier = 3.2f,
        };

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

            const float baseEnergy = 2.4f;
            OmniLight3D? light = null;
            if (activeLights < MaxTorchLights)
            {
                light = new OmniLight3D
                {
                    Name = "TorchLight",
                    LightColor = new Color(1.0f, 0.62f, 0.26f),
                    LightEnergy = baseEnergy,
                    OmniRange = 8.0f,
                    OmniAttenuation = 1.35f,
                    Position = new Vector3(0.0f, 0.48f, 0.35f),
                };
                torchRoot.AddChild(light);
                activeLights++;
            }

            _torches.Add(new TorchVisual
            {
                Light = light,
                Flame = flame,
                Phase = i * 1.37f,
                BaseEnergy = baseEnergy,
            });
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
        float phase)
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
            Phase = phase,
            BaseEnergy = baseEnergy,
            BaseScale = baseScale,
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
}
