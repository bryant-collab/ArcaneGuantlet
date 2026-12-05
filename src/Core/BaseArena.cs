using System.Collections.Generic;
using Godot;

namespace ArcaneGuantlet.Core;

/// <summary>
/// Builds the dark-fantasy 2.5D base dungeon room: atmospheric WorldEnvironment,
/// moonlight DirectionalLight3D, textured stone floor, triplanar stone walls,
/// corner/mid pillars, and flickering wall torches.
/// </summary>
public partial class BaseArena : Node3D
{
    public const string FloorTexturePath = "res://assets/textures/dungeon_floor.png";
    public const string WallTexturePath = "res://assets/textures/dungeon_wall.png";

    [Export]
    public float RoomHalfWidth { get; set; } = 9.0f;

    [Export]
    public float RoomHalfDepth { get; set; } = 6.5f;

    [Export]
    public float WallHeight { get; set; } = 3.4f;

    [Export]
    public float PlayableInset { get; set; } = 1.0f;

    /// <summary>
    /// Full interior floor rectangle in XZ (Position = min XZ, Size = width x depth).
    /// </summary>
    public Rect2 InteriorBounds => new(
        -RoomHalfWidth,
        -RoomHalfDepth,
        RoomHalfWidth * 2.0f,
        RoomHalfDepth * 2.0f);

    /// <summary>
    /// Playable floor rectangle inset from walls/pillars, shared by simulation and camera.
    /// </summary>
    public Rect2 PlayableBounds
    {
        get
        {
            float halfW = Mathf.Max(0.5f, RoomHalfWidth - PlayableInset);
            float halfD = Mathf.Max(0.5f, RoomHalfDepth - PlayableInset);
            return new Rect2(-halfW, -halfD, halfW * 2.0f, halfD * 2.0f);
        }
    }

    private sealed class TorchVisual
    {
        public required OmniLight3D Light { get; init; }
        public required MeshInstance3D Flame { get; init; }
        public required float Phase { get; init; }
        public required float BaseEnergy { get; init; }
    }

    private readonly List<TorchVisual> _torches = new();
    private float _elapsedTime;

    public override void _Ready()
    {
        BuildEnvironmentAndLighting();
        BuildDungeonRoom();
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

            torch.Light.LightEnergy = torch.BaseEnergy + flicker;
            float flameScale = 1.0f + flicker * 0.35f;
            torch.Flame.Scale = new Vector3(flameScale, flameScale * 1.15f, flameScale);
        }
    }

    private void BuildEnvironmentAndLighting()
    {
        var env = new Environment
        {
            BackgroundMode = Environment.BGMode.Color,
            BackgroundColor = new Color(0.03f, 0.035f, 0.055f),
            AmbientLightSource = Environment.AmbientSource.Color,
            AmbientLightColor = new Color(0.22f, 0.25f, 0.36f),
            AmbientLightEnergy = 0.75f,
            TonemapMode = Environment.ToneMapper.Aces,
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

    private void BuildDungeonRoom()
    {
        var room = new Node3D { Name = "DungeonRoom" };
        AddChild(room);

        Texture2D? floorTex = ResourceLoader.Load<Texture2D>(FloorTexturePath);
        Texture2D? wallTex = ResourceLoader.Load<Texture2D>(WallTexturePath);

        if (floorTex == null)
        {
            GD.PushWarning($"BaseArena: Could not load floor texture at '{FloorTexturePath}'.");
        }

        if (wallTex == null)
        {
            GD.PushWarning($"BaseArena: Could not load wall texture at '{WallTexturePath}'.");
        }

        // Textured stone floor
        var floorMat = new StandardMaterial3D
        {
            AlbedoTexture = floorTex,
            AlbedoColor = floorTex != null ? Colors.White : new Color(0.18f, 0.18f, 0.22f),
            Uv1Scale = new Vector3(6.0f, 4.5f, 1.0f),
            Roughness = 0.88f,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps,
        };

        var floorMesh = new PlaneMesh
        {
            Size = new Vector2(RoomHalfWidth * 2.0f + 1.0f, RoomHalfDepth * 2.0f + 1.0f),
        };

        var floorInst = new MeshInstance3D
        {
            Name = "Floor",
            Mesh = floorMesh,
            MaterialOverride = floorMat,
        };
        room.AddChild(floorInst);

        // Triplanar stone walls
        var wallMat = new StandardMaterial3D
        {
            AlbedoTexture = wallTex,
            AlbedoColor = wallTex != null ? Colors.White : new Color(0.24f, 0.23f, 0.27f),
            Uv1Triplanar = true,
            Uv1Scale = new Vector3(0.32f, 0.32f, 0.32f),
            Roughness = 0.92f,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps,
        };

        (string Name, Vector3 Pos, Vector3 Size)[] wallDefs =
        {
            ("WallNorth", new Vector3(0.0f, WallHeight * 0.5f, -RoomHalfDepth - 0.5f), new Vector3(RoomHalfWidth * 2.0f + 2.0f, WallHeight, 1.0f)),
            ("WallWest", new Vector3(-RoomHalfWidth - 0.5f, WallHeight * 0.5f, 0.0f), new Vector3(1.0f, WallHeight, RoomHalfDepth * 2.0f + 1.0f)),
            ("WallEast", new Vector3(RoomHalfWidth + 0.5f, WallHeight * 0.5f, 0.0f), new Vector3(1.0f, WallHeight, RoomHalfDepth * 2.0f + 1.0f)),
            ("WallSouthTrim", new Vector3(0.0f, 0.35f, RoomHalfDepth + 0.4f), new Vector3(RoomHalfWidth * 2.0f + 2.0f, 0.7f, 0.8f)),
        };

        foreach ((string name, Vector3 pos, Vector3 size) in wallDefs)
        {
            var wall = new MeshInstance3D
            {
                Name = name,
                Mesh = new BoxMesh { Size = size },
                MaterialOverride = wallMat,
                Position = pos,
            };
            room.AddChild(wall);
        }

        // Corner & mid stone pillars for 3D depth
        Vector3[] pillarPositions =
        {
            new(-RoomHalfWidth + 0.2f, 0.0f, -RoomHalfDepth + 0.2f),
            new(RoomHalfWidth - 0.2f, 0.0f, -RoomHalfDepth + 0.2f),
            new(-3.2f, 0.0f, -RoomHalfDepth + 0.2f),
            new(3.2f, 0.0f, -RoomHalfDepth + 0.2f),
            new(-RoomHalfWidth + 0.2f, 0.0f, 0.0f),
            new(RoomHalfWidth - 0.2f, 0.0f, 0.0f),
        };

        float pillarHeight = WallHeight + 0.35f;
        var pillarMesh = new BoxMesh { Size = new Vector3(1.15f, pillarHeight, 1.15f) };

        for (int i = 0; i < pillarPositions.Length; i++)
        {
            var pillar = new MeshInstance3D
            {
                Name = $"Pillar_{i}",
                Mesh = pillarMesh,
                MaterialOverride = wallMat,
                Position = pillarPositions[i] + new Vector3(0.0f, pillarHeight * 0.5f, 0.0f),
            };
            room.AddChild(pillar);
        }

        // Shared torch materials and meshes
        var ironMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.14f, 0.14f, 0.16f),
            Metallic = 0.65f,
            Roughness = 0.55f,
        };

        var sconceMesh = new CylinderMesh
        {
            TopRadius = 0.11f,
            BottomRadius = 0.05f,
            Height = 0.55f,
        };

        var flameMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(1.0f, 0.72f, 0.22f),
            EmissionEnabled = true,
            Emission = new Color(1.0f, 0.52f, 0.12f),
            EmissionEnergyMultiplier = 3.2f,
        };

        var flameMesh = new SphereMesh
        {
            Radius = 0.16f,
            Height = 0.36f,
            RadialSegments = 6,
            Rings = 4,
        };

        // Flickering dark-fantasy wall torches
        Vector3[] torchPositions =
        {
            new(-5.8f, 2.1f, -RoomHalfDepth + 0.15f),
            new(0.0f, 2.1f, -RoomHalfDepth + 0.15f),
            new(5.8f, 2.1f, -RoomHalfDepth + 0.15f),
            new(-RoomHalfWidth + 0.15f, 2.1f, 2.5f),
            new(RoomHalfWidth - 0.15f, 2.1f, 2.5f),
        };

        for (int i = 0; i < torchPositions.Length; i++)
        {
            AddTorch(room, i, torchPositions[i], sconceMesh, ironMat, flameMesh, flameMat);
        }
    }

    private void AddTorch(
        Node3D parent,
        int index,
        Vector3 pos,
        CylinderMesh sconceMesh,
        StandardMaterial3D ironMat,
        SphereMesh flameMesh,
        StandardMaterial3D flameMat)
    {
        var torchRoot = new Node3D
        {
            Name = $"Torch_{index}",
            Position = pos,
        };
        parent.AddChild(torchRoot);

        var sconce = new MeshInstance3D
        {
            Name = "Sconce",
            Mesh = sconceMesh,
            MaterialOverride = ironMat,
        };
        torchRoot.AddChild(sconce);

        var flame = new MeshInstance3D
        {
            Name = "Flame",
            Mesh = flameMesh,
            MaterialOverride = flameMat,
            Position = new Vector3(0.0f, 0.35f, 0.0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        torchRoot.AddChild(flame);

        const float baseEnergy = 2.6f;
        var light = new OmniLight3D
        {
            Name = "TorchLight",
            LightColor = new Color(1.0f, 0.62f, 0.26f),
            LightEnergy = baseEnergy,
            OmniRange = 8.5f,
            OmniAttenuation = 1.35f,
            Position = new Vector3(0.0f, 0.45f, 0.35f),
        };
        torchRoot.AddChild(light);

        _torches.Add(new TorchVisual
        {
            Light = light,
            Flame = flame,
            Phase = index * 1.37f,
            BaseEnergy = baseEnergy,
        });
    }
}
