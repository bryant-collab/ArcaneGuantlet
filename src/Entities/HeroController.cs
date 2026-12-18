using System;
using System.Collections.Generic;
using ArcaneGuantlet.Combat;
using ArcaneGuantlet.Core;
using Godot;

namespace ArcaneGuantlet.Entities;

/// <summary>
/// Godot 3D presentation controller for a single playable hero slot.
/// Wraps a <see cref="Hero3DActor"/>, manages 3D animations, weapon attachments, Vesper's Stone Form
/// crumbling rock transition, Malachar's floating 3D shoulder imp familiar, and procedural 3D melee slash arc VFX.
/// Contains no gameplay simulation state.
/// </summary>
public partial class HeroController : Node3D
{
    private const float ImpHoverBaseY = 1.62f;
    private const float ImpFetchHoverBaseY = 1.05f;
    private const float NameplateHeightOffset = 0.34f;
    private const string FaeAuraShaderPath = "res://assets/shaders/fae_aura_ring.gdshader";
    private const string StoneDustShaderPath = "res://assets/shaders/vfx_smoke_puff.gdshader";
    private const string StoneRingShaderPath = "res://assets/shaders/vfx_shockwave_ring.gdshader";
    private const float FaeAuraHeightY = 0.036f;

    private static readonly StringName ParamSanctuaryBoost = new("sanctuary_boost");
    private static readonly StringName ParamSmokeColor = new("smoke_color");
    private static readonly StringName ParamEmberColor = new("ember_color");
    private static readonly StringName ParamEmberStrength = new("ember_strength");
    private static readonly StringName ParamProgress = new("progress");
    private static readonly StringName ParamSeed = new("seed");
    private static readonly StringName ParamSpin = new("spin");
    private static readonly StringName ParamRingColor = new("ring_color");
    private static readonly StringName ParamCoreColor = new("core_color");
    private static readonly StringName ParamRingThickness = new("ring_thickness");
    private static readonly StringName ParamNoiseStrength = new("noise_strength");

    private static Shader? _cachedFaeAuraShader;
    private static Shader? _cachedStoneDustShader;
    private static Shader? _cachedStoneRingShader;
    private static PlaneMesh? _sharedFaeAuraQuadMesh;
    private static QuadMesh? _sharedStoneDustQuadMesh;
    private static ArrayMesh[]? _sharedRockShardMeshes;
    private static StandardMaterial3D[]? _sharedRockMaterials;

    public int SlotIndex { get; private set; }
    public HeroClass HeroClass { get; private set; } = HeroClass.Grokk;
    public Hero3DActor? Body3DActor { get; private set; }
    public Hero3DActor? Imp3DActor { get; private set; }
    public CardinalDirection Facing => _facing;

    private HeroMeleeVisual? _meleeVisual;
    private Label3D? _nameplateLabel;
    private string _nameplateDisplayName = string.Empty;
    private bool _nameplateVisible;

    private HeroProfile _profile = HeroData.Grokk;
    private HeroClothingColors _clothingColors = HeroClothingColors.Default;
    private bool _initialized;
    private CardinalDirection _facing = CardinalDirection.East;
    private Vector2 _lastAimDirection = Vector2.Right;
    private float _impBobTime;
    private float _impCurrentY = ImpHoverBaseY;
    private float _statusPulseTime;
    private bool _wasStoneForm;

    private readonly List<StonePebbleParticle> _pebbles = new(32);
    private readonly List<StoneDustPuff> _stoneDust = new(24);
    private readonly List<StoneShockwaveRing> _stoneRings = new(4);
    private uint _stoneVfxSeed = 4242u;

    private readonly List<FairyDustMote> _fairyDust = new(72);
    private SphereMesh? _fairyDustMesh;
    private float _fairyDustSpawnTimer;
    private uint _fairyDustSeed = 1337u;

    private MeshInstance3D? _faeAuraRing;
    private ShaderMaterial? _faeAuraMaterial;
    private float _lastFaeAuraRadius = -1.0f;
    private float _lastFaeAuraBoost = -1.0f;

    private sealed class FairyDustMote
    {
        public required MeshInstance3D Mesh { get; init; }
        public required StandardMaterial3D Material { get; init; }
        public Vector3 WorldPosition { get; set; }
        public Vector3 Velocity { get; init; }
        public float Elapsed { get; set; }
        public float Duration { get; init; }
        public float BaseScale { get; init; }
        public float MaxAlpha { get; init; }
    }

    private sealed class StonePebbleParticle
    {
        public required MeshInstance3D Mesh { get; init; }
        public Vector3 Velocity { get; set; }
        public Vector3 AngularVelocity { get; set; }
        public float Elapsed { get; set; }
        public float Duration { get; init; }
        public Vector3 BaseScale { get; init; }
    }

    private sealed class StoneDustPuff
    {
        public required MeshInstance3D Mesh { get; init; }
        public required ShaderMaterial Material { get; init; }
        public Vector3 Velocity { get; init; }
        public float Elapsed { get; set; }
        public float Duration { get; init; }
        public float StartScale { get; init; }
        public float EndScale { get; init; }
        public float SpinRate { get; init; }
        public float SpinAngle { get; set; }
    }

    private sealed class StoneShockwaveRing
    {
        public required MeshInstance3D Mesh { get; init; }
        public required ShaderMaterial Material { get; init; }
        public float Elapsed { get; set; }
        public float Duration { get; init; }
        public float StartDiameter { get; init; }
        public float EndDiameter { get; init; }
    }

    /// <summary>
    /// Initializes this controller for a player slot and hero class.
    /// </summary>
    public void Initialize(int slotIndex, HeroClass heroClass, HeroClothingColors? clothingColors = null)
    {
        SlotIndex = slotIndex;

        if (!_initialized)
        {
            Body3DActor = new Hero3DActor
            {
                Name = "Hero3DModel",
            };
            AddChild(Body3DActor);

            _meleeVisual = new HeroMeleeVisual
            {
                Name = "HeroMeleeVisual",
            };
            AddChild(_meleeVisual);

            _nameplateLabel = CreateNameplateLabel(slotIndex);
            AddChild(_nameplateLabel);

            _initialized = true;
        }

        ConfigureHeroClass(heroClass, clothingColors);
        RefreshNameplate();
    }

    /// <summary>
    /// Sets the overhead multiplayer nameplate text and visibility for this hero slot.
    /// </summary>
    public void SetNameplate(string? displayName, bool visible)
    {
        _nameplateDisplayName = displayName?.Trim() ?? string.Empty;
        _nameplateVisible = visible;
        RefreshNameplate();
    }

    /// <summary>
    /// Applies a hero class's 3D model, weapons, scale, ring color, clothing colors, companion imp, and slash arc visuals.
    /// </summary>
    public void ConfigureHeroClass(HeroClass heroClass, HeroClothingColors? clothingColors = null)
    {
        HeroClass = heroClass;
        _profile = HeroData.GetProfile(heroClass);
        if (clothingColors.HasValue)
        {
            _clothingColors = clothingColors.Value;
        }
        Name = $"HeroSlot{SlotIndex}_{_profile.DisplayName}";

        _facing = CardinalDirection.East;
        _lastAimDirection = Vector2.Right;

        if (Body3DActor != null)
        {
            bool loaded = Body3DActor.Initialize(
                modelPath: _profile.ModelPath,
                heightUnits: _profile.VisualHeightUnits,
                shadowRadius: _profile.ShadowRadius,
                playerRingColor: HeroData.GetSlotRingColor(SlotIndex),
                isAlwaysFlying: _profile.IsAlwaysFlying,
                stoneFormModelPath: _profile.StoneFormModelPath,
                weapons: _profile.Weapons,
                preferredIdleAnims: _profile.PreferredIdleAnims,
                preferredMoveAnims: _profile.PreferredMoveAnims,
                preferredAttackAnims: _profile.PreferredAttackAnims,
                clothingMaskPath: _profile.ClothingMaskPath,
                primaryClothingBaseLuma: _profile.PrimaryClothingBaseLuma,
                secondaryClothingBaseLuma: _profile.SecondaryClothingBaseLuma,
                clothingColors: _clothingColors);
            Body3DActor.Visible = loaded;
        }

        if (_nameplateLabel != null)
        {
            _nameplateLabel.Position = new Vector3(0.0f, _profile.VisualHeightUnits + _profile.HoverHeightUnits + NameplateHeightOffset, 0.0f);
        }

        ConfigureImpFamiliar();
        ConfigureFaeAura();
        _meleeVisual?.ConfigureForHero(_profile);
        _wasStoneForm = false;
        ClearStonePebbles();
        ClearFairyDust();
    }

    public void SetClothingColors(HeroClothingColors colors)
    {
        _clothingColors = colors;
        Body3DActor?.SetClothingColors(colors);
    }

    /// <summary>
    /// Syncs visual position, facing, walk animation, attack pose, shoulder imp,
    /// and melee slash arc from the deterministic simulation state.
    /// </summary>
    public void SyncFromSimulation(SimHeroState state, float alpha, float delta)
    {
        if (!_initialized || Body3DActor == null)
        {
            return;
        }

        bool isVisible = state.IsInPlay;
        Visible = isVisible;
        if (!isVisible)
        {
            _wasStoneForm = false;
            ClearStonePebbles();
            ClearFairyDust();
            _meleeVisual?.ClearSparks();
            return;
        }

        if (state.HeroClass != HeroClass)
        {
            ConfigureHeroClass(state.HeroClass);
        }

        Vector2 interpPos = state.PrevPosition.Lerp(state.Position, alpha);
        Position = new Vector3(interpPos.X, 0.0f, interpPos.Y);

        if (state.IsStoneForm != _wasStoneForm)
        {
            _wasStoneForm = state.IsStoneForm;
            if (HeroClass == HeroClass.Vesper)
            {
                TriggerStoneFormTransitionEffect(enteringStoneForm: state.IsStoneForm);
            }
        }

        UpdateCardinalFacing(state);

        Vector2 faceDir = Resolve3DFacingDirection(state);
        bool isAttacking = state.AttackPoseTimer > 0.0f || state.MeleeSwingTimer > 0.0f;
        Body3DActor.SetFacingDirection(faceDir, delta, instant: isAttacking);
        Body3DActor.UpdateAnimationState(
            isMoving: state.IsMoving,
            isAttacking: isAttacking,
            isStoneForm: state.IsStoneForm,
            attackPoseTimer: MathF.Max(state.AttackPoseTimer, state.MeleeSwingTimer),
            hoverHeightUnits: _profile.HoverHeightUnits,
            delta: delta,
            isBloodrage: state.IsBloodrageActive);

        UpdateStatusShaders(state, delta);
        UpdateImpFamiliar(state, interpPos, alpha, delta);
        _meleeVisual?.SyncFromSimulation(state, delta);
        UpdateStonePebbles(delta);
        UpdateStoneDust(delta);
        UpdateFairyDust(state, delta);
        UpdateFaeAura(state);
    }

    /// <summary>
    /// Triggers the bright warm-white impact flash on the hero's 3D model.
    /// </summary>
    public void TriggerHitFlash(float duration = 0.14f)
    {
        Body3DActor?.TriggerHitFlash(duration);
    }

    /// <summary>
    /// Spawns a burst of jagged 3D stone chips when Vesper blocks damage in Stone Form (no gore).
    /// </summary>
    public void TriggerStoneFormHitEffect()
    {
        EnsureStoneVfxResources();
        if (_sharedRockShardMeshes == null || _sharedRockMaterials == null)
        {
            return;
        }

        const int pebbleCount = 8;
        for (int i = 0; i < pebbleCount; i++)
        {
            float angle = (Mathf.Tau / pebbleCount) * i + NextStoneRand() * 0.45f;
            float speed = 2.0f + NextStoneRand() * 1.4f;
            float upSpeed = 2.6f + NextStoneRand() * 1.4f;
            float s = 0.72f + NextStoneRand() * 0.42f;
            Vector3 baseScale = new(s * (0.85f + NextStoneRand() * 0.35f), s * (0.75f + NextStoneRand() * 0.35f), s);

            ArrayMesh shardMesh = _sharedRockShardMeshes[i % _sharedRockShardMeshes.Length];
            StandardMaterial3D shardMat = _sharedRockMaterials[(i == 0) ? 3 : (i % 3)];

            var mesh = new MeshInstance3D
            {
                Name = "StonePebble",
                Mesh = shardMesh,
                MaterialOverride = shardMat,
                Position = new Vector3(
                    Mathf.Cos(angle) * 0.24f,
                    0.85f + NextStoneRand() * 0.45f,
                    Mathf.Sin(angle) * 0.24f),
                Rotation = new Vector3(NextStoneRand() * Mathf.Tau, NextStoneRand() * Mathf.Tau, NextStoneRand() * Mathf.Tau),
                Scale = baseScale,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            AddChild(mesh);

            _pebbles.Add(new StonePebbleParticle
            {
                Mesh = mesh,
                Velocity = new Vector3(Mathf.Cos(angle) * speed, upSpeed, Mathf.Sin(angle) * speed),
                AngularVelocity = new Vector3(6.5f + NextStoneRand() * 5.0f, 5.0f + NextStoneRand() * 4.0f, 6.0f - NextStoneRand() * 8.0f),
                Elapsed = 0.0f,
                Duration = 0.48f + NextStoneRand() * 0.14f,
                BaseScale = baseScale,
            });
        }
    }

    /// <summary>
    /// Spawns a rich 3D crumbling rock shard, painterly dust cloud, and ground shockwave burst
    /// when Vesper enters or exits Stone Form.
    /// </summary>
    public void TriggerStoneFormTransitionEffect(bool enteringStoneForm)
    {
        EnsureStoneVfxResources();

        // 1. Faceted jagged rock chunks & glowing cyan rune-stone chips
        if (_sharedRockShardMeshes != null && _sharedRockMaterials != null)
        {
            int chunkCount = enteringStoneForm ? 16 : 24;
            for (int i = 0; i < chunkCount; i++)
            {
                float angle = (Mathf.Tau / chunkCount) * i + (NextStoneRand() - 0.5f) * 0.32f;
                float radialOffset = 0.20f + NextStoneRand() * 0.38f;
                float heightY = 0.24f + NextStoneRand() * 1.65f;
                float outSpeed = enteringStoneForm
                    ? (1.10f + NextStoneRand() * 1.45f)
                    : (2.20f + NextStoneRand() * 2.35f);
                float upSpeed = enteringStoneForm
                    ? (1.40f + NextStoneRand() * 1.85f)
                    : (2.40f + NextStoneRand() * 2.40f);

                float s = (enteringStoneForm ? 0.78f : 0.96f) + NextStoneRand() * 0.65f;
                Vector3 baseScale = new(
                    s * (0.80f + NextStoneRand() * 0.48f),
                    s * (0.68f + NextStoneRand() * 0.42f),
                    s * (0.80f + NextStoneRand() * 0.45f));

                bool isRuneChip = (i % 4) == 0;
                ArrayMesh shardMesh = _sharedRockShardMeshes[(i + (int)(NextStoneRand() * 3.0f)) % _sharedRockShardMeshes.Length];
                StandardMaterial3D shardMat = isRuneChip
                    ? _sharedRockMaterials[3]
                    : _sharedRockMaterials[i % 3];

                var mesh = new MeshInstance3D
                {
                    Name = "StoneCrumbleChunk",
                    Mesh = shardMesh,
                    MaterialOverride = shardMat,
                    Position = new Vector3(
                        Mathf.Cos(angle) * radialOffset,
                        heightY,
                        Mathf.Sin(angle) * radialOffset),
                    Rotation = new Vector3(
                        NextStoneRand() * Mathf.Tau,
                        NextStoneRand() * Mathf.Tau,
                        NextStoneRand() * Mathf.Tau),
                    Scale = baseScale,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
                };
                AddChild(mesh);

                _pebbles.Add(new StonePebbleParticle
                {
                    Mesh = mesh,
                    Velocity = new Vector3(Mathf.Cos(angle) * outSpeed, upSpeed, Mathf.Sin(angle) * outSpeed),
                    AngularVelocity = new Vector3(
                        (NextStoneRand() - 0.5f) * 16.0f,
                        (NextStoneRand() - 0.5f) * 14.0f,
                        (NextStoneRand() - 0.5f) * 16.0f),
                    Elapsed = 0.0f,
                    Duration = (enteringStoneForm ? 0.56f : 0.72f) + NextStoneRand() * 0.22f,
                    BaseScale = baseScale,
                });
            }
        }

        // 2. Painterly billowing stone-dust clouds using vfx_smoke_puff.gdshader
        if (_cachedStoneDustShader != null && _sharedStoneDustQuadMesh != null)
        {
            int puffCount = enteringStoneForm ? 10 : 14;
            for (int i = 0; i < puffCount; i++)
            {
                float angle = (Mathf.Tau / puffCount) * i + (NextStoneRand() - 0.5f) * 0.35f;
                float radius = 0.22f + NextStoneRand() * 0.34f;
                float speed = enteringStoneForm
                    ? (0.95f + NextStoneRand() * 0.75f)
                    : (1.50f + NextStoneRand() * 1.15f);
                float startScale = 0.58f + NextStoneRand() * 0.34f;
                float endScale = startScale * (enteringStoneForm ? 2.25f : 2.75f);

                var mat = new ShaderMaterial
                {
                    Shader = _cachedStoneDustShader,
                };
                Color dustCol = (i % 2 == 0)
                    ? new Color(0.56f, 0.61f, 0.68f, enteringStoneForm ? 0.72f : 0.80f)
                    : new Color(0.42f, 0.47f, 0.54f, enteringStoneForm ? 0.68f : 0.76f);
                mat.SetShaderParameter(ParamSmokeColor, dustCol);
                mat.SetShaderParameter(ParamEmberColor, new Color(0.32f, 0.86f, 1.00f, 1.0f));
                mat.SetShaderParameter(ParamEmberStrength, enteringStoneForm ? 0.52f : 0.36f);
                mat.SetShaderParameter(ParamProgress, 0.0f);
                mat.SetShaderParameter(ParamSeed, NextStoneRand() * 19.0f);
                mat.SetShaderParameter(ParamSpin, NextStoneRand() * Mathf.Tau);

                var mesh = new MeshInstance3D
                {
                    Name = "StoneDustPuff",
                    Mesh = _sharedStoneDustQuadMesh,
                    MaterialOverride = mat,
                    Position = new Vector3(
                        Mathf.Cos(angle) * radius,
                        0.28f + NextStoneRand() * 1.15f,
                        Mathf.Sin(angle) * radius),
                    Scale = Vector3.One * startScale,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                };
                AddChild(mesh);

                _stoneDust.Add(new StoneDustPuff
                {
                    Mesh = mesh,
                    Material = mat,
                    Velocity = new Vector3(Mathf.Cos(angle) * speed, 0.45f + NextStoneRand() * 0.55f, Mathf.Sin(angle) * speed),
                    Elapsed = 0.0f,
                    Duration = (enteringStoneForm ? 0.50f : 0.60f) + NextStoneRand() * 0.16f,
                    StartScale = startScale,
                    EndScale = endScale,
                    SpinRate = (NextStoneRand() - 0.5f) * 2.4f,
                    SpinAngle = NextStoneRand() * Mathf.Tau,
                });
            }
        }

        // 3. Ground stone-crack / rune shockwave ring using vfx_shockwave_ring.gdshader
        if (_cachedStoneRingShader != null && _sharedFaeAuraQuadMesh != null)
        {
            var ringMat = new ShaderMaterial
            {
                Shader = _cachedStoneRingShader,
            };
            ringMat.SetShaderParameter(ParamRingColor, enteringStoneForm
                ? new Color(0.34f, 0.84f, 1.00f, 0.88f)
                : new Color(0.68f, 0.84f, 0.96f, 0.85f));
            ringMat.SetShaderParameter(ParamCoreColor, new Color(0.88f, 0.97f, 1.00f, 1.0f));
            ringMat.SetShaderParameter(ParamProgress, 0.0f);
            ringMat.SetShaderParameter(ParamRingThickness, enteringStoneForm ? 0.16f : 0.20f);
            ringMat.SetShaderParameter(ParamNoiseStrength, 0.65f);
            ringMat.SetShaderParameter(ParamSeed, NextStoneRand() * 13.0f);

            float startDia = enteringStoneForm ? 0.65f : 0.80f;
            float endDia = enteringStoneForm ? 2.35f : 2.85f;

            var ringMesh = new MeshInstance3D
            {
                Name = "StoneFormRing",
                Mesh = _sharedFaeAuraQuadMesh,
                MaterialOverride = ringMat,
                Position = new Vector3(0.0f, 0.048f, 0.0f),
                Scale = new Vector3(startDia, 1.0f, startDia),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            AddChild(ringMesh);

            _stoneRings.Add(new StoneShockwaveRing
            {
                Mesh = ringMesh,
                Material = ringMat,
                Elapsed = 0.0f,
                Duration = enteringStoneForm ? 0.34f : 0.38f,
                StartDiameter = startDia,
                EndDiameter = endDia,
            });
        }
    }

    private float NextStoneRand()
    {
        _stoneVfxSeed = _stoneVfxSeed * 1664525u + 1013904223u;
        return ((_stoneVfxSeed >> 8) & 0xFFFF) / 65535.0f;
    }

    private static void EnsureStoneVfxResources()
    {
        _sharedFaeAuraQuadMesh ??= new PlaneMesh { Size = Vector2.One };
        _sharedStoneDustQuadMesh ??= new QuadMesh { Size = Vector2.One };
        _cachedStoneDustShader ??= ResourceLoader.Load<Shader>(StoneDustShaderPath);
        _cachedStoneRingShader ??= ResourceLoader.Load<Shader>(StoneRingShaderPath);

        if (_sharedRockShardMeshes == null)
        {
            _sharedRockShardMeshes =
            [
                BuildFacetedRockMesh(0.11f, 0.09f, 0.10f, 0.38f, 11),
                BuildFacetedRockMesh(0.15f, 0.06f, 0.08f, 0.42f, 29),
                BuildFacetedRockMesh(0.13f, 0.05f, 0.12f, 0.34f, 47),
            ];
        }

        if (_sharedRockMaterials == null)
        {
            _sharedRockMaterials =
            [
                new StandardMaterial3D
                {
                    AlbedoColor = new Color(0.56f, 0.60f, 0.66f),
                    Roughness = 0.88f,
                    Metallic = 0.04f,
                },
                new StandardMaterial3D
                {
                    AlbedoColor = new Color(0.40f, 0.45f, 0.52f),
                    Roughness = 0.92f,
                    Metallic = 0.05f,
                },
                new StandardMaterial3D
                {
                    AlbedoColor = new Color(0.68f, 0.72f, 0.78f),
                    Roughness = 0.84f,
                    Metallic = 0.03f,
                },
                new StandardMaterial3D
                {
                    AlbedoColor = new Color(0.44f, 0.56f, 0.66f),
                    Roughness = 0.72f,
                    Metallic = 0.10f,
                    EmissionEnabled = true,
                    Emission = new Color(0.28f, 0.86f, 1.00f),
                    EmissionEnergyMultiplier = 1.65f,
                },
            ];
        }
    }

    private static ArrayMesh BuildFacetedRockMesh(float rx, float ry, float rz, float jaggedness, int seed)
    {
        // Build an asymmetric chiseled octahedron-like 3D rock shard with flat per-face normals.
        Vector3 Jitter(Vector3 basePt, int idx)
        {
            int h = (seed * 73856093) ^ (idx * 19349663);
            float fx = (((h & 0xFF) / 255.0f) - 0.5f) * jaggedness;
            float fy = ((((h >> 8) & 0xFF) / 255.0f) - 0.5f) * jaggedness;
            float fz = ((((h >> 16) & 0xFF) / 255.0f) - 0.5f) * jaggedness;
            return new Vector3(basePt.X * (1.0f + fx), basePt.Y * (1.0f + fy), basePt.Z * (1.0f + fz));
        }

        Vector3 top = Jitter(new Vector3(0.0f, ry, 0.0f), 1);
        Vector3 bot = Jitter(new Vector3(0.0f, -ry, 0.0f), 2);
        Vector3 p0 = Jitter(new Vector3(rx, ry * 0.12f, 0.0f), 3);
        Vector3 p1 = Jitter(new Vector3(0.0f, -ry * 0.08f, rz), 4);
        Vector3 p2 = Jitter(new Vector3(-rx, ry * 0.06f, 0.0f), 5);
        Vector3 p3 = Jitter(new Vector3(0.0f, -ry * 0.14f, -rz), 6);

        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);

        void AddTri(Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 n = (c - a).Cross(b - a).Normalized();
            st.SetNormal(n);
            st.AddVertex(a);
            st.SetNormal(n);
            st.AddVertex(b);
            st.SetNormal(n);
            st.AddVertex(c);
        }

        // Upper cap
        AddTri(top, p0, p1);
        AddTri(top, p1, p2);
        AddTri(top, p2, p3);
        AddTri(top, p3, p0);

        // Lower cap
        AddTri(bot, p1, p0);
        AddTri(bot, p2, p1);
        AddTri(bot, p3, p2);
        AddTri(bot, p0, p3);

        return st.Commit();
    }

    private void UpdateStatusShaders(SimHeroState state, float delta)
    {
        _statusPulseTime = (_statusPulseTime + MathF.Max(0.0f, delta) * 7.5f) % Mathf.Tau;

        float bloodrage = state.IsBloodrageActive ? 1.0f : 0.0f;
        float shadowstep = state.IsInvisibleToEnemies ? 1.0f : 0.0f;
        float invisShimmer = state.IsBlinkStoneActive ? 0.65f : 0.0f;

        Color tint = Colors.White;
        Color rimColor = Colors.White;
        float rimAmount = 0.0f;

        if (state.IsConfused)
        {
            float confusePulse = 0.5f + 0.5f * MathF.Sin(_statusPulseTime * 1.8f);
            tint = new Color(0.82f, 1.0f, 0.94f, 1.0f);
            rimColor = new Color(0.24f, 0.98f, 0.82f, 1.0f).Lerp(new Color(0.86f, 0.36f, 1.0f, 1.0f), confusePulse);
            rimAmount = 0.85f;
        }
        else if (state.IsAegisWardActive)
        {
            rimColor = new Color(1.00f, 0.84f, 0.24f, 1.0f);
            rimAmount = 0.78f;
        }
        else if (state.IsInfernoSigilActive)
        {
            rimColor = new Color(1.00f, 0.44f, 0.12f, 1.0f);
            rimAmount = 0.72f;
        }
        else if (state.IsMirrorRuneActive)
        {
            rimColor = new Color(0.58f, 0.92f, 1.00f, 1.0f);
            rimAmount = 0.68f;
        }
        else if (state.IsStenchCharmActive)
        {
            rimColor = new Color(0.56f, 0.92f, 0.22f, 1.0f);
            rimAmount = 0.68f;
        }
        else if (state.IsSanctuaryDrainPaused)
        {
            rimColor = new Color(0.32f, 0.98f, 0.94f, 1.0f);
            rimAmount = 0.55f + 0.25f * MathF.Sin(_statusPulseTime * 1.4f);
        }

        float venom = 0.0f;
        if (state.RegenShimmerTimer > 0.0f)
        {
            float fade = Mathf.Clamp(state.RegenShimmerTimer / PotionConstants.RegenShimmerDuration, 0.0f, 1.0f);
            float pulse = 0.45f + 0.40f * (0.5f + 0.5f * Mathf.Sin(state.RegenShimmerTimer * 18.0f));
            venom = fade * pulse;
        }

        if (Body3DActor == null)
        {
            return;
        }

        Body3DActor.SetBloodrage(bloodrage);
        Body3DActor.SetShadowstep(shadowstep);
        Body3DActor.SetInvisShimmer(invisShimmer);
        Body3DActor.SetRimGlow(rimColor, rimAmount);
        Body3DActor.SetVenom(venom);
    }

    private void ClearStonePebbles()
    {
        for (int i = 0; i < _pebbles.Count; i++)
        {
            _pebbles[i].Mesh.QueueFree();
        }

        _pebbles.Clear();

        for (int i = 0; i < _stoneDust.Count; i++)
        {
            _stoneDust[i].Mesh.QueueFree();
        }

        _stoneDust.Clear();

        for (int i = 0; i < _stoneRings.Count; i++)
        {
            _stoneRings[i].Mesh.QueueFree();
        }

        _stoneRings.Clear();
    }

    private void UpdateStoneDust(float delta)
    {
        float dt = MathF.Max(0.0f, delta);

        for (int i = _stoneDust.Count - 1; i >= 0; i--)
        {
            StoneDustPuff puff = _stoneDust[i];
            puff.Elapsed += dt;
            float t = Mathf.Clamp(puff.Elapsed / puff.Duration, 0.0f, 1.0f);
            if (t >= 1.0f)
            {
                puff.Mesh.QueueFree();
                _stoneDust.RemoveAt(i);
                continue;
            }

            float easeOut = 1.0f - (1.0f - t) * (1.0f - t);
            puff.Mesh.Position += puff.Velocity * (dt * (1.0f - t * 0.65f));
            puff.Mesh.Scale = Vector3.One * Mathf.Lerp(puff.StartScale, puff.EndScale, easeOut);
            puff.SpinAngle += puff.SpinRate * dt;
            puff.Material.SetShaderParameter(ParamProgress, t);
            puff.Material.SetShaderParameter(ParamSpin, puff.SpinAngle);
        }

        for (int i = _stoneRings.Count - 1; i >= 0; i--)
        {
            StoneShockwaveRing ring = _stoneRings[i];
            ring.Elapsed += dt;
            float t = Mathf.Clamp(ring.Elapsed / ring.Duration, 0.0f, 1.0f);
            if (t >= 1.0f)
            {
                ring.Mesh.QueueFree();
                _stoneRings.RemoveAt(i);
                continue;
            }

            float easeOut = 1.0f - (1.0f - t) * (1.0f - t);
            float diameter = Mathf.Lerp(ring.StartDiameter, ring.EndDiameter, easeOut);
            ring.Mesh.Scale = new Vector3(diameter, 1.0f, diameter);
            ring.Material.SetShaderParameter(ParamProgress, t);
        }
    }

    private void UpdateStonePebbles(float delta)
    {
        if (_pebbles.Count == 0)
        {
            return;
        }

        float dt = MathF.Max(0.0f, delta);
        for (int i = _pebbles.Count - 1; i >= 0; i--)
        {
            StonePebbleParticle p = _pebbles[i];
            p.Elapsed += dt;
            float t = Mathf.Clamp(p.Elapsed / p.Duration, 0.0f, 1.0f);
            if (t >= 1.0f)
            {
                p.Mesh.QueueFree();
                _pebbles.RemoveAt(i);
                continue;
            }

            Vector3 vel = p.Velocity;
            vel.Y -= 14.5f * dt;
            p.Velocity = vel;

            Vector3 pos = p.Mesh.Position + vel * dt;
            if (pos.Y < 0.06f)
            {
                pos.Y = 0.06f;
                p.Velocity = new Vector3(vel.X * 0.42f, -vel.Y * 0.28f, vel.Z * 0.42f);
                p.AngularVelocity *= 0.55f;
            }

            p.Mesh.Position = pos;
            p.Mesh.Rotation += p.AngularVelocity * dt;
            // Stay solid through bounce, then crumble/shrink in the final 35% of lifetime.
            float crumble = t > 0.65f ? 1.0f - ((t - 0.65f) / 0.35f) : 1.0f;
            p.Mesh.Scale = p.BaseScale * MathF.Max(0.02f, crumble);
        }
    }

    private Vector2 Resolve3DFacingDirection(SimHeroState state)
    {
        if (state.MeleeSwingTimer > 0.0f && state.MeleeSwingDirection.LengthSquared() > 0.0001f)
        {
            return state.MeleeSwingDirection;
        }

        if (state.AttackPoseTimer > 0.0f && state.AimDirection.LengthSquared() > 0.0001f)
        {
            return state.AimDirection;
        }

        if (state.IsMoving)
        {
            Vector2 moveDir = state.MoveDirection.LengthSquared() > 0.0001f
                ? state.MoveDirection
                : (state.Position - state.PrevPosition);
            if (moveDir.LengthSquared() > 0.000001f)
            {
                return moveDir;
            }
        }

        if (state.AimDirection.LengthSquared() > 0.0001f)
        {
            return state.AimDirection;
        }

        return _facing switch
        {
            CardinalDirection.North => new Vector2(0.0f, -1.0f),
            CardinalDirection.West => new Vector2(-1.0f, 0.0f),
            CardinalDirection.South => new Vector2(0.0f, 1.0f),
            _ => new Vector2(1.0f, 0.0f),
        };
    }

    private void UpdateCardinalFacing(SimHeroState state)
    {
        bool isAttacking = state.AttackPoseTimer > 0.0f || state.MeleeSwingTimer > 0.0f;
        if (isAttacking)
        {
            Vector2 faceDir = state.MeleeSwingTimer > 0.0f && state.MeleeSwingDirection.LengthSquared() > 0.0001f
                ? state.MeleeSwingDirection
                : state.AimDirection;
            _facing = BillboardActor.ResolveCardinalDirection(faceDir, _facing);
            _lastAimDirection = state.AimDirection;
            return;
        }

        if (state.IsMoving)
        {
            Vector2 moveDir = state.MoveDirection.LengthSquared() > 0.0001f
                ? state.MoveDirection
                : (state.Position - state.PrevPosition);
            if (moveDir.LengthSquared() > 0.000001f)
            {
                _facing = BillboardActor.ResolveCardinalDirection(moveDir, _facing);
            }

            // Track latest aim so releasing WASD doesn't snap back to a stationary mouse cursor.
            _lastAimDirection = state.AimDirection;
            return;
        }

        // Standing still and not attacking: only turn to aim when the player actively moves the mouse/stick.
        if (state.AimDirection.LengthSquared() > 0.0001f && _lastAimDirection.LengthSquared() > 0.0001f)
        {
            float dot = state.AimDirection.Normalized().Dot(_lastAimDirection.Normalized());
            if (dot < 0.996f)
            {
                _facing = BillboardActor.ResolveCardinalDirection(state.AimDirection, _facing);
                _lastAimDirection = state.AimDirection;
            }
        }
    }

    private void ConfigureImpFamiliar()
    {
        if (string.IsNullOrEmpty(_profile.CompanionModelPath))
        {
            if (Imp3DActor != null)
            {
                Imp3DActor.Visible = false;
            }

            return;
        }

        if (Imp3DActor == null)
        {
            Imp3DActor = new Hero3DActor
            {
                Name = "ShoulderImp3D",
            };
            AddChild(Imp3DActor);
        }

        bool loaded3D = Imp3DActor.Initialize(
            modelPath: _profile.CompanionModelPath,
            heightUnits: 0.88f,
            shadowRadius: 0.0f,
            playerRingColor: null,
            isAlwaysFlying: true,
            preferredIdleAnims: ["Fly_Idle", "Idle_3"],
            preferredMoveAnims: ["Fly_Idle"],
            preferredAttackAnims: ["Fly_Attack", "mage_soell_cast_4"]);
        Imp3DActor.Visible = loaded3D;
    }

    private void UpdateImpFamiliar(SimHeroState state, Vector2 interpHeroPos, float alpha, float delta)
    {
        if (Imp3DActor == null || !Imp3DActor.Visible)
        {
            return;
        }

        float safeDelta = MathF.Max(0.0f, delta);
        float bobRate = state.IsShoulderImpDetached ? 8.5f : 4.5f;
        _impBobTime = (_impBobTime + safeDelta * bobRate) % Mathf.Tau;
        float bobY = Mathf.Sin(_impBobTime) * 0.12f;

        float targetY = state.IsShoulderImpDetached ? ImpFetchHoverBaseY : ImpHoverBaseY;
        float lerpWeight = safeDelta > 0.0f ? 1.0f - MathF.Exp(-12.0f * safeDelta) : 1.0f;
        _impCurrentY = Mathf.Lerp(_impCurrentY, targetY, lerpWeight);

        Vector3 impPos;
        Vector2 impFaceDir;

        if (state.IsShoulderImpDetached)
        {
            Vector2 interpImpWorld = state.PrevShoulderImpPosition.Lerp(state.ShoulderImpPosition, alpha);
            Vector2 localOffset = interpImpWorld - interpHeroPos;

            impPos = new Vector3(
                localOffset.X,
                _impCurrentY + bobY,
                localOffset.Y);

            Vector2 moveDelta = state.ShoulderImpPosition - state.PrevShoulderImpPosition;
            impFaceDir = moveDelta.LengthSquared() > 0.000025f ? moveDelta : state.AimDirection;
        }
        else
        {
            (float sideX, float offsetZ) = _facing switch
            {
                CardinalDirection.West => (0.58f, -0.08f),
                CardinalDirection.North => (-0.56f, 0.12f),
                CardinalDirection.South => (-0.56f, -0.14f),
                _ => (-0.58f, -0.08f),
            };

            Vector2 lungeOffset = Vector2.Zero;
            if (state.AttackPoseTimer > 0.0f)
            {
                float lunge = Mathf.Clamp(state.AttackPoseTimer / 0.16f, 0.0f, 1.0f);
                lungeOffset = state.AimDirection * (0.28f * lunge);
            }

            impPos = new Vector3(
                sideX + lungeOffset.X,
                _impCurrentY + bobY,
                offsetZ + lungeOffset.Y);
            impFaceDir = state.AimDirection;
        }

        Imp3DActor.Position = impPos;
        Imp3DActor.SetFacingDirection(impFaceDir, safeDelta);
        Imp3DActor.UpdateAnimationState(
            isMoving: state.IsShoulderImpDetached || state.IsMoving,
            isAttacking: state.AttackPoseTimer > 0.0f,
            isStoneForm: false,
            attackPoseTimer: state.AttackPoseTimer,
            hoverHeightUnits: 0.0f,
            delta: safeDelta,
            isBloodrage: false);
    }

    private static Label3D CreateNameplateLabel(int slotIndex)
    {
        Color slotColor = HeroData.GetSlotRingColor(slotIndex) with { A = 1.0f };
        return new Label3D
        {
            Name = "OverheadNameplate",
            Text = $"P{slotIndex + 1}",
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            NoDepthTest = true,
            RenderPriority = 10,
            OutlineRenderPriority = 9,
            FontSize = 36,
            OutlineSize = 10,
            PixelSize = 0.0085f,
            Modulate = slotColor,
            OutlineModulate = new Color(0.03f, 0.02f, 0.04f, 0.96f),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Visible = false,
        };
    }

    private void RefreshNameplate()
    {
        if (_nameplateLabel == null)
        {
            return;
        }

        string slotTag = $"P{SlotIndex + 1}";
        _nameplateLabel.Text = string.IsNullOrEmpty(_nameplateDisplayName)
            ? slotTag
            : $"{slotTag} · {_nameplateDisplayName}";
        _nameplateLabel.Modulate = HeroData.GetSlotRingColor(SlotIndex) with { A = 1.0f };
        _nameplateLabel.Position = new Vector3(0.0f, _profile.VisualHeightUnits + _profile.HoverHeightUnits + NameplateHeightOffset, 0.0f);
        _nameplateLabel.Visible = _nameplateVisible;
    }

    private void ClearFairyDust()
    {
        for (int i = 0; i < _fairyDust.Count; i++)
        {
            _fairyDust[i].Mesh.QueueFree();
        }

        _fairyDust.Clear();
        _fairyDustSpawnTimer = 0.0f;
    }

    private void UpdateFairyDust(SimHeroState state, float delta)
    {
        float dt = MathF.Max(0.0f, delta);

        // Spawn faint moonlight-cyan fairy dust trail while Mythic flies.
        if (_profile.IsAlwaysFlying && state.IsInPlay)
        {
            _fairyDustSpawnTimer -= dt;
            float interval = state.IsMoving ? 0.045f : 0.14f;
            if (_fairyDustSpawnTimer <= 0.0f && _fairyDust.Count < 66)
            {
                _fairyDustSpawnTimer = interval;
                SpawnFairyDustMote(state.IsMoving);
            }
        }

        for (int i = _fairyDust.Count - 1; i >= 0; i--)
        {
            FairyDustMote mote = _fairyDust[i];
            mote.Elapsed += dt;
            if (mote.Elapsed >= mote.Duration)
            {
                mote.Mesh.QueueFree();
                _fairyDust.RemoveAt(i);
                continue;
            }

            mote.WorldPosition += mote.Velocity * dt;
            mote.Mesh.Position = mote.WorldPosition - GlobalPosition;

            float t = mote.Elapsed / mote.Duration;
            float fade = (1.0f - t) * (1.0f - t);
            float scale = mote.BaseScale * (1.0f - t * 0.65f);
            mote.Mesh.Scale = Vector3.One * MathF.Max(0.01f, scale);
            Color c = mote.Material.AlbedoColor;
            c.A = mote.MaxAlpha * fade;
            mote.Material.AlbedoColor = c;
        }
    }

    private void SpawnFairyDustMote(bool isMoving)
    {
        _fairyDustMesh ??= new SphereMesh
        {
            Radius = 0.045f,
            Height = 0.09f,
            RadialSegments = 6,
            Rings = 3,
        };

        _fairyDustSeed = _fairyDustSeed * 1664525u + 1013904223u;
        float r1 = ((_fairyDustSeed >> 8) & 0xFF) / 255.0f;
        float r2 = ((_fairyDustSeed >> 16) & 0xFF) / 255.0f;
        float r3 = ((_fairyDustSeed >> 24) & 0xFF) / 255.0f;

        float angle = r1 * Mathf.Tau;
        float spread = isMoving ? 0.28f : 0.34f;
        Vector3 worldPos = GlobalPosition + new Vector3(
            MathF.Cos(angle) * spread * r2,
            0.62f + r3 * 0.72f,
            MathF.Sin(angle) * spread * r2);

        Color tint = r1 > 0.45f
            ? new Color(0.46f, 0.99f, 0.96f, 0.42f)
            : new Color(0.84f, 1.00f, 0.99f, 0.38f);

        var mat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = tint,
            NoDepthTest = false,
            BillboardMode = BaseMaterial3D.BillboardModeEnum.Disabled,
        };

        float baseScale = 0.65f + r2 * 0.60f;
        var mesh = new MeshInstance3D
        {
            Name = "FairyDustMote",
            Mesh = _fairyDustMesh,
            MaterialOverride = mat,
            Position = worldPos - GlobalPosition,
            Scale = Vector3.One * baseScale,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(mesh);

        _fairyDust.Add(new FairyDustMote
        {
            Mesh = mesh,
            Material = mat,
            WorldPosition = worldPos,
            Velocity = new Vector3((r1 - 0.5f) * 0.25f, -0.22f - r3 * 0.18f, (r2 - 0.5f) * 0.25f),
            Elapsed = 0.0f,
            Duration = isMoving ? 1.14f : 0.75f,
            BaseScale = baseScale,
            MaxAlpha = isMoving ? 0.42f : 0.30f,
        });
    }

    private void ConfigureFaeAura()
    {
        if (HeroClass != HeroClass.Mythic)
        {
            if (_faeAuraRing != null)
            {
                _faeAuraRing.Visible = false;
            }

            return;
        }

        if (_faeAuraRing == null)
        {
            _sharedFaeAuraQuadMesh ??= new PlaneMesh
            {
                Size = Vector2.One,
            };

            _cachedFaeAuraShader ??= ResourceLoader.Load<Shader>(FaeAuraShaderPath);
            if (_cachedFaeAuraShader == null)
            {
                GD.PushWarning($"HeroController: Could not load Fae Aura shader at '{FaeAuraShaderPath}'.");
                return;
            }

            _faeAuraMaterial = new ShaderMaterial
            {
                Shader = _cachedFaeAuraShader,
            };

            _faeAuraRing = new MeshInstance3D
            {
                Name = "FaeAuraRing",
                Mesh = _sharedFaeAuraQuadMesh,
                MaterialOverride = _faeAuraMaterial,
                Position = new Vector3(0.0f, FaeAuraHeightY, 0.0f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            AddChild(_faeAuraRing);
        }

        float baseDiameter = GameSimulation.MythicFaeAuraBaseRadius * 2.0f;
        _faeAuraRing.Scale = new Vector3(baseDiameter, 1.0f, baseDiameter);
        _faeAuraRing.Visible = true;
        _lastFaeAuraRadius = GameSimulation.MythicFaeAuraBaseRadius;
        _lastFaeAuraBoost = -1.0f;
    }

    private void UpdateFaeAura(SimHeroState state)
    {
        if (_faeAuraRing == null || _faeAuraMaterial == null)
        {
            return;
        }

        bool shouldShow = HeroClass == HeroClass.Mythic && state.IsInPlay;
        _faeAuraRing.Visible = shouldShow;
        if (!shouldShow)
        {
            return;
        }

        float radius = GameSimulation.GetMythicFaeAuraRadius(state);
        if (MathF.Abs(radius - _lastFaeAuraRadius) > 0.001f)
        {
            _lastFaeAuraRadius = radius;
            float diameter = radius * 2.0f;
            _faeAuraRing.Scale = new Vector3(diameter, 1.0f, diameter);
        }

        float boost = state.IsSanctuaryDrainPaused ? 1.0f : 0.0f;
        if (MathF.Abs(boost - _lastFaeAuraBoost) > 0.001f)
        {
            _lastFaeAuraBoost = boost;
            _faeAuraMaterial.SetShaderParameter(ParamSanctuaryBoost, boost);
        }
    }
}
