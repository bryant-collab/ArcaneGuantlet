using System;
using System.Collections.Generic;
using ArcaneGuantlet.Core;
using ArcaneGuantlet.Entities;
using Godot;

namespace ArcaneGuantlet.Combat;

/// <summary>
/// Purely visual Node3D presentation controller for a hero's melee attack VFX.
/// Builds class-specific animated slash/claw/thrust/cross-slash meshes, dynamic swing flash lighting,
/// and no-gore impact sparks while keeping reach and arc faithful to the deterministic hitbox.
/// </summary>
public partial class HeroMeleeVisual : Node3D
{
    private const string MeleeSlashShaderPath = "res://assets/shaders/melee_slash.gdshader";
    private const int ArcSegments = 18;
    private const int MaxSparks = 28;
    private const float BaseHeightY = 0.92f;

    private Shader? _slashShader;
    private HeroProfile _profile = HeroData.Grokk;

    private Node3D? _swingPivot;
    private OmniLight3D? _swingLight;
    private Node3D? _sparkContainer;

    private readonly List<SlashLayer> _layers = new(4);
    private MeshInstance3D? _thrustRingMesh;
    private StandardMaterial3D? _thrustRingMaterial;

    private readonly List<MeleeSpark> _sparks = new(24);
    private SphereMesh? _moteMesh;
    private BoxMesh? _chipMesh;

    private float _prevSwingTimer;
    private bool _comboFlip;
    private uint _sparkSeed;

    private sealed class SlashLayer
    {
        public required MeshInstance3D Mesh { get; init; }
        public ShaderMaterial? ShaderMat { get; init; }
        public StandardMaterial3D? FallbackMat { get; init; }
        public required Color BaseColor { get; init; }
        public float BaseIntensity { get; init; }
        public float Delay { get; init; }
        public float RadialScale { get; init; } = 1.0f;
        public float HeightOffsetY { get; init; }
        public Vector3 BaseLocalRotation { get; init; }
        public bool InvertSweep { get; init; }
        public bool IsThrustLance { get; init; }
    }

    private sealed class MeleeSpark
    {
        public required MeshInstance3D Mesh { get; init; }
        public required StandardMaterial3D Material { get; init; }
        public Vector3 Velocity { get; set; }
        public Vector3 AngularVelocity { get; init; }
        public float Gravity { get; init; }
        public Color BaseColor { get; init; }
        public float Elapsed { get; set; }
        public float Duration { get; init; }
        public float StartScale { get; init; }
        public float EndScale { get; init; }
    }

    public override void _Ready()
    {
        EnsureInitialized();
    }

    private void EnsureInitialized()
    {
        if (_swingPivot != null)
        {
            return;
        }

        _slashShader = ResourceLoader.Load<Shader>(MeleeSlashShaderPath);

        _swingPivot = new Node3D
        {
            Name = "MeleeSwingPivot",
            Position = new Vector3(0.0f, BaseHeightY, 0.0f),
            Visible = false,
        };
        AddChild(_swingPivot);

        _swingLight = new OmniLight3D
        {
            Name = "MeleeFlashLight",
            Position = new Vector3(0.0f, BaseHeightY + 0.15f, 0.0f),
            OmniRange = 3.8f,
            OmniAttenuation = 1.5f,
            ShadowEnabled = false,
            Visible = false,
        };
        AddChild(_swingLight);

        _sparkContainer = new Node3D { Name = "MeleeSparks" };
        AddChild(_sparkContainer);
    }

    /// <summary>
    /// Rebuilds the melee visual rig for the specified hero class.
    /// </summary>
    public void ConfigureForHero(HeroProfile profile)
    {
        EnsureInitialized();
        _profile = profile;
        _prevSwingTimer = 0.0f;
        _comboFlip = false;

        ClearLayers();
        ClearSparks();

        if (_swingPivot == null)
        {
            return;
        }

        switch (profile.HeroClass)
        {
            case HeroClass.Grokk:
                BuildGrokkHeavyCleave(profile);
                break;

            case HeroClass.Vesper:
                BuildVesperClawSwipe(profile);
                break;

            case HeroClass.Malachar:
                BuildMalacharStaffJab(profile);
                break;

            case HeroClass.Nyx:
                BuildNyxShadowDash(profile);
                break;

            case HeroClass.Mythic:
                BuildMythicWingGust(profile);
                break;
        }

        if (_swingLight != null)
        {
            _swingLight.LightColor = profile.HeroClass switch
            {
                HeroClass.Grokk => new Color(1.00f, 0.42f, 0.16f),
                HeroClass.Vesper => new Color(0.46f, 0.82f, 1.00f),
                HeroClass.Malachar => new Color(1.00f, 0.80f, 0.24f),
                HeroClass.Nyx => new Color(0.30f, 1.00f, 0.44f),
                HeroClass.Mythic => new Color(0.38f, 0.98f, 0.94f),
                _ => Colors.White,
            };
            _swingLight.Visible = false;
        }

        _swingPivot.Visible = false;
    }

    /// <summary>
    /// Clears any lingering transient spark particles (e.g. when a hero dies or resets).
    /// </summary>
    public void ClearSparks()
    {
        for (int i = 0; i < _sparks.Count; i++)
        {
            if (GodotObject.IsInstanceValid(_sparks[i].Mesh))
            {
                _sparks[i].Mesh.QueueFree();
            }
        }

        _sparks.Clear();
    }

    /// <summary>
    /// Updates active melee swing visuals, flash lighting, and sparks from simulation state.
    /// </summary>
    public void SyncFromSimulation(SimHeroState state, float delta)
    {
        float dt = MathF.Max(0.0f, delta);
        UpdateSparks(dt);

        if (_swingPivot == null)
        {
            return;
        }

        bool isSwinging = state.MeleeSwingTimer > 0.0f && state.MeleeSwingDuration > 0.0001f;
        if (!isSwinging)
        {
            _swingPivot.Visible = false;
            if (_swingLight != null)
            {
                _swingLight.Visible = false;
            }

            _prevSwingTimer = 0.0f;
            return;
        }

        Vector2 dir = state.MeleeSwingDirection.LengthSquared() > 0.0001f
            ? state.MeleeSwingDirection.Normalized()
            : Vector2.Right;
        float baseYaw = Mathf.Atan2(-dir.Y, dir.X);

        // Detect the start of a new melee swing to alternate combo handedness and spawn burst sparks
        if (_prevSwingTimer <= 0.0001f || state.MeleeSwingTimer > _prevSwingTimer + 0.015f)
        {
            _comboFlip = !_comboFlip;
            SpawnSwingSparks(dir, baseYaw, state.IsBloodrageActive);
        }

        _prevSwingTimer = state.MeleeSwingTimer;

        float progress = 1.0f - Mathf.Clamp(state.MeleeSwingTimer / state.MeleeSwingDuration, 0.0f, 1.0f);
        float sweepSign = _comboFlip ? -1.0f : 1.0f;
        float sweepOffset = (_profile.HeroClass == HeroClass.Malachar || _profile.IsMeleeDash)
            ? 0.0f
            : Mathf.Lerp(-HeroData.MeleeArcSweepHalfRadians, HeroData.MeleeArcSweepHalfRadians, progress) * sweepSign;

        float scale = _profile.IsMeleeDash
            ? 1.45f * state.StatBoosts.MeleeRadiusMultiplier * Mathf.Lerp(0.85f, 1.12f, progress)
            : _profile.MeleeRange * state.StatBoosts.MeleeRadiusMultiplier * Mathf.Lerp(HeroData.MeleeArcStartScale, HeroData.MeleeArcEndScale, progress);

        _swingPivot.Visible = true;
        _swingPivot.Rotation = new Vector3(0.0f, baseYaw + sweepOffset, 0.0f);
        _swingPivot.Scale = new Vector3(scale, 1.0f, scale);

        bool bloodrageBoost = _profile.HeroClass == HeroClass.Grokk && state.IsBloodrageActive;
        float intensityMult = bloodrageBoost ? 1.42f : 1.0f;

        for (int i = 0; i < _layers.Count; i++)
        {
            SlashLayer layer = _layers[i];
            float layerProgress = Mathf.Clamp((progress - layer.Delay) / MathF.Max(0.15f, 1.0f - layer.Delay), 0.0f, 1.0f);
            bool layerVisible = progress >= layer.Delay * 0.6f;
            layer.Mesh.Visible = layerVisible;

            if (!layerVisible)
            {
                continue;
            }

            bool flip = layer.InvertSweep ? !_comboFlip : _comboFlip;
            float rollSign = _comboFlip ? -1.0f : 1.0f;
            layer.Mesh.Rotation = new Vector3(
                layer.BaseLocalRotation.X * rollSign,
                layer.BaseLocalRotation.Y,
                layer.BaseLocalRotation.Z * rollSign);

            if (layer.IsThrustLance)
            {
                float thrustForward = Mathf.Lerp(-0.14f, 0.12f, layerProgress);
                layer.Mesh.Position = new Vector3(thrustForward, layer.HeightOffsetY, 0.0f);
                layer.Mesh.Scale = new Vector3(layer.RadialScale, 1.0f, layer.RadialScale);
            }
            else
            {
                layer.Mesh.Position = new Vector3(0.0f, layer.HeightOffsetY, 0.0f);
                layer.Mesh.Scale = new Vector3(layer.RadialScale, 1.0f, layer.RadialScale);
            }

            if (layer.ShaderMat != null)
            {
                layer.ShaderMat.SetShaderParameter("swing_progress", layerProgress);
                layer.ShaderMat.SetShaderParameter("flip_sweep", flip ? 1.0f : 0.0f);
                layer.ShaderMat.SetShaderParameter("intensity", layer.BaseIntensity * intensityMult);
            }
            else if (layer.FallbackMat != null)
            {
                float fade = (1.0f - layerProgress) * (1.0f - layerProgress * 0.30f);
                Color c = layer.BaseColor;
                layer.FallbackMat.AlbedoColor = new Color(c.R, c.G, c.B, c.A * fade);
            }
        }

        // Update Malachar's expanding vertical staff-jab shock ring
        if (_thrustRingMesh != null && _thrustRingMaterial != null)
        {
            _thrustRingMesh.Visible = true;
            float ringX = Mathf.Lerp(0.42f, 0.96f, progress);
            float ringScale = Mathf.Lerp(0.14f, 0.42f, progress);
            _thrustRingMesh.Position = new Vector3(ringX, 0.0f, 0.0f);
            _thrustRingMesh.Scale = new Vector3(0.16f, ringScale, ringScale);
            float ringAlpha = (1.0f - progress) * 0.88f;
            _thrustRingMaterial.AlbedoColor = new Color(1.00f, 0.86f, 0.34f, ringAlpha);
        }

        // Dynamic swing flash light positioned forward along the strike
        if (_swingLight != null)
        {
            float lightFade = MathF.Sin(Mathf.Clamp(progress, 0.0f, 1.0f) * Mathf.Pi);
            float peakEnergy = _profile.HeroClass switch
            {
                HeroClass.Grokk => bloodrageBoost ? 2.35f : 1.55f,
                HeroClass.Vesper => 1.35f,
                HeroClass.Malachar => 1.45f,
                HeroClass.Nyx => 1.25f,
                HeroClass.Mythic => 1.40f,
                _ => 1.10f,
            };

            _swingLight.Visible = lightFade > 0.02f;
            _swingLight.LightEnergy = peakEnergy * lightFade;
            float lightDist = _profile.IsMeleeDash ? 0.45f : _profile.MeleeRange * 0.65f;
            _swingLight.Position = new Vector3(dir.X * lightDist, BaseHeightY + 0.12f, dir.Y * lightDist);
        }
    }

    private void ClearLayers()
    {
        for (int i = 0; i < _layers.Count; i++)
        {
            if (GodotObject.IsInstanceValid(_layers[i].Mesh))
            {
                _layers[i].Mesh.QueueFree();
            }
        }

        _layers.Clear();

        if (_thrustRingMesh != null && GodotObject.IsInstanceValid(_thrustRingMesh))
        {
            _thrustRingMesh.QueueFree();
        }

        _thrustRingMesh = null;
        _thrustRingMaterial = null;
    }

    private void BuildGrokkHeavyCleave(HeroProfile profile)
    {
        // Primary broad brutal crimson-molten cleave arc
        AddArcLayer(
            name: "GrokkPrimaryCleave",
            halfAngle: profile.MeleeArcHalfAngleRadians,
            innerRMin: 0.34f,
            innerRMax: 0.90f,
            outerR: 1.00f,
            edgeColor: new Color(1.00f, 0.94f, 0.66f, 1.0f),
            midColor: new Color(1.00f, 0.34f, 0.12f, 1.0f),
            tailColor: new Color(0.62f, 0.06f, 0.04f, 0.0f),
            intensity: 2.30f,
            streakFreq: 8.5f,
            edgeSharpness: 0.24f,
            heightOffsetY: 0.06f,
            baseRotation: new Vector3(0.08f, 0.0f, -0.04f),
            delay: 0.0f,
            radialScale: 1.00f);

        // Secondary lagging outer shock-rim for weighty club momentum
        AddArcLayer(
            name: "GrokkShockRim",
            halfAngle: profile.MeleeArcHalfAngleRadians * 0.94f,
            innerRMin: 0.72f,
            innerRMax: 0.96f,
            outerR: 1.04f,
            edgeColor: new Color(1.00f, 0.80f, 0.36f, 1.0f),
            midColor: new Color(0.96f, 0.22f, 0.08f, 1.0f),
            tailColor: new Color(0.42f, 0.04f, 0.02f, 0.0f),
            intensity: 1.85f,
            streakFreq: 12.0f,
            edgeSharpness: 0.18f,
            heightOffsetY: -0.14f,
            baseRotation: new Vector3(-0.06f, 0.0f, 0.0f),
            delay: 0.08f,
            radialScale: 1.02f);

        // Ground-hugging dust/ember shockwave arc
        AddArcLayer(
            name: "GrokkGroundShock",
            halfAngle: profile.MeleeArcHalfAngleRadians * 0.88f,
            innerRMin: 0.58f,
            innerRMax: 0.94f,
            outerR: 1.02f,
            edgeColor: new Color(1.00f, 0.64f, 0.28f, 1.0f),
            midColor: new Color(0.76f, 0.28f, 0.14f, 1.0f),
            tailColor: new Color(0.34f, 0.16f, 0.10f, 0.0f),
            intensity: 1.25f,
            streakFreq: 7.0f,
            edgeSharpness: 0.30f,
            heightOffsetY: -BaseHeightY + 0.16f,
            baseRotation: Vector3.Zero,
            delay: 0.05f,
            radialScale: 0.98f);
    }

    private void BuildVesperClawSwipe(HeroProfile profile)
    {
        // Three parallel curved gargoyle stone-claw rake ribbons stacked vertically
        float[] heights = [-0.22f, 0.02f, 0.25f];
        float[] scales = [0.93f, 1.02f, 0.91f];
        float[] delays = [0.00f, 0.04f, 0.08f];
        float[] tilts = [0.10f, 0.02f, -0.09f];

        for (int i = 0; i < 3; i++)
        {
            AddArcLayer(
                name: $"VesperClawRake_{i}",
                halfAngle: profile.MeleeArcHalfAngleRadians * (i == 1 ? 1.02f : 0.92f),
                innerRMin: 0.72f,
                innerRMax: 0.96f,
                outerR: 1.00f,
                edgeColor: new Color(0.92f, 0.98f, 1.00f, 1.0f),
                midColor: new Color(0.36f, 0.76f, 1.00f, 1.0f),
                tailColor: new Color(0.22f, 0.36f, 0.58f, 0.0f),
                intensity: i == 1 ? 2.45f : 2.05f,
                streakFreq: 13.0f,
                edgeSharpness: 0.16f,
                heightOffsetY: heights[i],
                baseRotation: new Vector3(tilts[i], 0.0f, 0.0f),
                delay: delays[i],
                radialScale: scales[i]);
        }
    }

    private void BuildMythicWingGust(HeroProfile profile)
    {
        // Dual billowing moonlight-cyan wind ribbons sweeping outward for Mythic's knockback Wing Gust.
        float[] heights = [-0.14f, 0.18f];
        float[] scales = [0.96f, 1.06f];
        float[] delays = [0.00f, 0.05f];

        for (int i = 0; i < 2; i++)
        {
            AddArcLayer(
                name: $"MythicWingGust_{i}",
                halfAngle: profile.MeleeArcHalfAngleRadians * (i == 0 ? 1.00f : 1.08f),
                innerRMin: 0.58f,
                innerRMax: 0.92f,
                outerR: 1.02f,
                edgeColor: new Color(0.90f, 1.00f, 0.99f, 1.0f),
                midColor: new Color(0.32f, 0.96f, 0.92f, 0.92f),
                tailColor: new Color(0.14f, 0.62f, 0.74f, 0.0f),
                intensity: i == 0 ? 2.20f : 1.85f,
                streakFreq: 10.0f,
                edgeSharpness: 0.12f,
                heightOffsetY: heights[i],
                baseRotation: new Vector3(i == 0 ? 0.08f : -0.08f, 0.0f, 0.0f),
                delay: delays[i],
                radialScale: scales[i]);
        }
    }

    private void BuildMalacharStaffJab(HeroProfile profile)
    {
        // Crossed horizontal & vertical forward sulfur-gold energy lance (thrust_mode = 1.0)
        ArrayMesh lanceMesh = BuildThrustLanceMesh();

        AddCustomLayer(
            name: "MalacharLanceHoriz",
            mesh: lanceMesh,
            edgeColor: new Color(1.00f, 0.98f, 0.76f, 1.0f),
            midColor: new Color(1.00f, 0.68f, 0.14f, 1.0f),
            tailColor: new Color(0.84f, 0.24f, 0.04f, 0.0f),
            intensity: 2.55f,
            streakFreq: 11.0f,
            edgeSharpness: 0.22f,
            heightOffsetY: 0.02f,
            baseRotation: Vector3.Zero,
            delay: 0.0f,
            radialScale: 1.02f,
            invertSweep: false,
            thrustMode: true);

        AddCustomLayer(
            name: "MalacharLanceVert",
            mesh: lanceMesh,
            edgeColor: new Color(1.00f, 0.96f, 0.70f, 1.0f),
            midColor: new Color(1.00f, 0.62f, 0.12f, 1.0f),
            tailColor: new Color(0.78f, 0.20f, 0.04f, 0.0f),
            intensity: 2.25f,
            streakFreq: 11.0f,
            edgeSharpness: 0.22f,
            heightOffsetY: 0.02f,
            baseRotation: new Vector3(Mathf.Pi * 0.5f, 0.0f, 0.0f),
            delay: 0.0f,
            radialScale: 0.98f,
            invertSweep: false,
            thrustMode: true);

        // Narrow front shock crescent matching his 36-degree jab arc
        AddArcLayer(
            name: "MalacharJabCrescent",
            halfAngle: profile.MeleeArcHalfAngleRadians,
            innerRMin: 0.68f,
            innerRMax: 0.95f,
            outerR: 1.02f,
            edgeColor: new Color(1.00f, 0.96f, 0.72f, 1.0f),
            midColor: new Color(1.00f, 0.66f, 0.16f, 1.0f),
            tailColor: new Color(0.78f, 0.26f, 0.04f, 0.0f),
            intensity: 1.95f,
            streakFreq: 10.0f,
            edgeSharpness: 0.20f,
            heightOffsetY: 0.02f,
            baseRotation: Vector3.Zero,
            delay: 0.05f,
            radialScale: 1.00f);

        // Vertical expanding arcane shock ring around the jab axis
        var ringMesh = new TorusMesh
        {
            InnerRadius = 0.72f,
            OuterRadius = 1.00f,
            Rings = 18,
            RingSegments = 8,
        };
        _thrustRingMaterial = new StandardMaterial3D
        {
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = new Color(1.00f, 0.86f, 0.34f, 0.88f),
            RenderPriority = 4,
        };
        _thrustRingMesh = new MeshInstance3D
        {
            Name = "MalacharJabRing",
            Mesh = ringMesh,
            MaterialOverride = _thrustRingMaterial,
            Rotation = new Vector3(0.0f, 0.0f, Mathf.Pi * 0.5f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        _swingPivot?.AddChild(_thrustRingMesh);
    }

    private void BuildNyxShadowDash(HeroProfile profile)
    {
        // Sleek twin crossed shadow-venom dash streaks trailing behind and cutting ahead of Nyx
        ArrayMesh dashMesh = BuildDashStreakMesh();

        AddCustomLayer(
            name: "NyxDashStreakPrimary",
            mesh: dashMesh,
            edgeColor: new Color(0.80f, 1.00f, 0.84f, 1.0f),
            midColor: new Color(0.24f, 0.98f, 0.42f, 1.0f),
            tailColor: new Color(0.26f, 0.10f, 0.54f, 0.0f),
            intensity: 2.55f,
            streakFreq: 14.0f,
            edgeSharpness: 0.16f,
            heightOffsetY: 0.08f,
            baseRotation: new Vector3(0.38f, 0.0f, 0.0f),
            delay: 0.0f,
            radialScale: 1.04f,
            invertSweep: false,
            thrustMode: true);

        AddCustomLayer(
            name: "NyxDashStreakCross",
            mesh: dashMesh,
            edgeColor: new Color(0.74f, 1.00f, 0.80f, 1.0f),
            midColor: new Color(0.18f, 0.92f, 0.38f, 1.0f),
            tailColor: new Color(0.30f, 0.08f, 0.58f, 0.0f),
            intensity: 2.35f,
            streakFreq: 16.0f,
            edgeSharpness: 0.15f,
            heightOffsetY: -0.06f,
            baseRotation: new Vector3(-0.38f, 0.0f, 0.0f),
            delay: 0.04f,
            radialScale: 0.98f,
            invertSweep: false,
            thrustMode: true);

        AddCustomLayer(
            name: "NyxDashGroundTrail",
            mesh: dashMesh,
            edgeColor: new Color(0.56f, 1.00f, 0.66f, 1.0f),
            midColor: new Color(0.20f, 0.72f, 0.36f, 1.0f),
            tailColor: new Color(0.18f, 0.06f, 0.36f, 0.0f),
            intensity: 1.45f,
            streakFreq: 10.0f,
            edgeSharpness: 0.24f,
            heightOffsetY: -BaseHeightY + 0.14f,
            baseRotation: Vector3.Zero,
            delay: 0.02f,
            radialScale: 1.08f,
            invertSweep: false,
            thrustMode: true);
    }

    private void AddArcLayer(
        string name,
        float halfAngle,
        float innerRMin,
        float innerRMax,
        float outerR,
        Color edgeColor,
        Color midColor,
        Color tailColor,
        float intensity,
        float streakFreq,
        float edgeSharpness,
        float heightOffsetY,
        Vector3 baseRotation,
        float delay,
        float radialScale,
        bool invertSweep = false)
    {
        ArrayMesh mesh = BuildUvArcMesh(halfAngle, innerRMin, innerRMax, outerR);
        AddCustomLayer(
            name,
            mesh,
            edgeColor,
            midColor,
            tailColor,
            intensity,
            streakFreq,
            edgeSharpness,
            heightOffsetY,
            baseRotation,
            delay,
            radialScale,
            invertSweep,
            thrustMode: false);
    }

    private void AddCustomLayer(
        string name,
        ArrayMesh mesh,
        Color edgeColor,
        Color midColor,
        Color tailColor,
        float intensity,
        float streakFreq,
        float edgeSharpness,
        float heightOffsetY,
        Vector3 baseRotation,
        float delay,
        float radialScale,
        bool invertSweep,
        bool thrustMode)
    {
        if (_swingPivot == null)
        {
            return;
        }

        ShaderMaterial? shaderMat = null;
        StandardMaterial3D? fallbackMat = null;
        Material mat;

        if (_slashShader != null)
        {
            shaderMat = new ShaderMaterial { Shader = _slashShader };
            shaderMat.SetShaderParameter("edge_color", edgeColor);
            shaderMat.SetShaderParameter("mid_color", midColor);
            shaderMat.SetShaderParameter("tail_color", tailColor);
            shaderMat.SetShaderParameter("intensity", intensity);
            shaderMat.SetShaderParameter("streak_freq", streakFreq);
            shaderMat.SetShaderParameter("edge_sharpness", edgeSharpness);
            shaderMat.SetShaderParameter("thrust_mode", thrustMode ? 1.0f : 0.0f);
            mat = shaderMat;
        }
        else
        {
            fallbackMat = new StandardMaterial3D
            {
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                AlbedoColor = midColor,
                RenderPriority = 3,
            };
            mat = fallbackMat;
        }

        var meshInst = new MeshInstance3D
        {
            Name = name,
            Mesh = mesh,
            MaterialOverride = mat,
            Position = new Vector3(0.0f, heightOffsetY, 0.0f),
            Rotation = baseRotation,
            Scale = new Vector3(radialScale, 1.0f, radialScale),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        _swingPivot.AddChild(meshInst);

        _layers.Add(new SlashLayer
        {
            Mesh = meshInst,
            ShaderMat = shaderMat,
            FallbackMat = fallbackMat,
            BaseColor = midColor,
            BaseIntensity = intensity,
            Delay = delay,
            RadialScale = radialScale,
            HeightOffsetY = heightOffsetY,
            BaseLocalRotation = baseRotation,
            InvertSweep = invertSweep,
            IsThrustLance = thrustMode,
        });
    }

    private void SpawnSwingSparks(Vector2 dir, float baseYaw, bool bloodrageActive)
    {
        if (_sparkContainer == null)
        {
            return;
        }

        int count = _profile.HeroClass switch
        {
            HeroClass.Grokk => bloodrageActive ? 10 : 7,
            HeroClass.Vesper => 6,
            HeroClass.Malachar => 5,
            HeroClass.Nyx => 8,
            HeroClass.Mythic => 8,
            _ => 5,
        };

        float halfArc = _profile.MeleeArcHalfAngleRadians * 0.85f;
        float reach = _profile.MeleeRange * 0.88f;

        for (int i = 0; i < count; i++)
        {
            if (_sparks.Count >= MaxSparks)
            {
                break;
            }

            uint seed = ++_sparkSeed;
            float u = count > 1 ? (float)i / (count - 1) : 0.5f;

            Vector3 radialDir;
            Vector3 spawnPos;
            float yOffset = ((seed * 17) % 100 / 100.0f - 0.5f) * 0.42f;
            if (_profile.IsMeleeDash)
            {
                // Stream shadow-venom sparks backward along the dash line
                float spread = ((seed % 11) / 10.0f - 0.5f) * 0.55f;
                Vector3 fwd = new(dir.X, 0.0f, dir.Y);
                Vector3 perp = new(-dir.Y, 0.0f, dir.X);
                radialDir = (-fwd + perp * spread).Normalized();
                float lateral = (u - 0.5f) * 0.65f;
                float along = 0.25f - u * 0.55f;
                spawnPos = new Vector3(
                    fwd.X * along + perp.X * lateral,
                    BaseHeightY + yOffset,
                    fwd.Z * along + perp.Z * lateral);
            }
            else
            {
                float arcAngle = _profile.HeroClass == HeroClass.Malachar
                    ? ((seed % 11) / 10.0f - 0.5f) * 0.45f
                    : Mathf.Lerp(-halfArc, halfArc, u);

                float worldAngle = -baseYaw + arcAngle;
                radialDir = new Vector3(MathF.Cos(worldAngle), 0.0f, MathF.Sin(worldAngle));
                float spawnDist = _profile.HeroClass == HeroClass.Malachar
                    ? reach * (0.55f + u * 0.42f)
                    : reach * (0.78f + ((seed % 5) * 0.05f));

                spawnPos = new Vector3(radialDir.X * spawnDist, BaseHeightY + yOffset, radialDir.Z * spawnDist);
            }

            bool useChip = _profile.HeroClass == HeroClass.Vesper
                || (_profile.HeroClass == HeroClass.Grokk && (i & 1) == 0);

            Color color = _profile.HeroClass switch
            {
                HeroClass.Grokk => (i & 1) == 0
                    ? (bloodrageActive ? new Color(1.00f, 0.24f, 0.10f, 0.96f) : new Color(1.00f, 0.56f, 0.22f, 0.94f))
                    : new Color(1.00f, 0.88f, 0.42f, 0.94f),
                HeroClass.Vesper => (i & 1) == 0
                    ? new Color(0.58f, 0.66f, 0.78f, 0.96f)
                    : new Color(0.46f, 0.86f, 1.00f, 0.94f),
                HeroClass.Malachar => (i & 1) == 0
                    ? new Color(1.00f, 0.92f, 0.44f, 0.96f)
                    : new Color(1.00f, 0.58f, 0.14f, 0.92f),
                HeroClass.Nyx => (i & 1) == 0
                    ? new Color(0.42f, 1.00f, 0.48f, 0.96f)
                    : new Color(0.20f, 0.78f, 0.30f, 0.88f),
                HeroClass.Mythic => (i & 1) == 0
                    ? new Color(0.76f, 1.00f, 0.99f, 0.96f)
                    : new Color(0.28f, 0.96f, 0.92f, 0.90f),
                _ => Colors.White,
            };

            float speed = 2.4f + ((seed * 23) % 100) / 100.0f * 2.8f;
            float upVel = _profile.HeroClass == HeroClass.Vesper ? 2.1f : 1.45f;
            Vector3 vel = radialDir * speed + new Vector3(0.0f, upVel + ((seed % 3) * 0.4f), 0.0f);
            float gravity = useChip ? 9.5f : 3.2f;
            float duration = _profile.HeroClass == HeroClass.Nyx ? 0.22f : 0.28f;

            SpawnSingleSpark(spawnPos, vel, gravity, color, duration, useChip);
        }
    }

    private void SpawnSingleSpark(
        Vector3 position,
        Vector3 velocity,
        float gravity,
        Color color,
        float duration,
        bool useChip)
    {
        if (_sparkContainer == null)
        {
            return;
        }

        Mesh mesh;
        StandardMaterial3D mat;
        if (useChip)
        {
            _chipMesh ??= new BoxMesh { Size = new Vector3(0.10f, 0.075f, 0.085f) };
            mesh = _chipMesh;
            mat = new StandardMaterial3D
            {
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                AlbedoColor = color,
                EmissionEnabled = true,
                Emission = color,
                EmissionEnergyMultiplier = 0.75f,
                Roughness = 0.72f,
            };
        }
        else
        {
            _moteMesh ??= new SphereMesh
            {
                Radius = 0.068f,
                Height = 0.136f,
                RadialSegments = 6,
                Rings = 4,
            };
            mesh = _moteMesh;
            mat = new StandardMaterial3D
            {
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = color,
                RenderPriority = 4,
            };
        }

        var meshInst = new MeshInstance3D
        {
            Name = "MeleeSpark",
            Mesh = mesh,
            MaterialOverride = mat,
            Position = position,
            Scale = Vector3.One * 0.92f,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _sparkContainer.AddChild(meshInst);

        _sparks.Add(new MeleeSpark
        {
            Mesh = meshInst,
            Material = mat,
            Velocity = velocity,
            AngularVelocity = useChip ? new Vector3(9.0f, 11.0f, 7.0f) : Vector3.Zero,
            Gravity = gravity,
            BaseColor = color,
            Elapsed = 0.0f,
            Duration = duration,
            StartScale = 0.92f,
            EndScale = 0.10f,
        });
    }

    private void UpdateSparks(float dt)
    {
        for (int i = _sparks.Count - 1; i >= 0; i--)
        {
            MeleeSpark s = _sparks[i];
            s.Elapsed += dt;
            float t = s.Elapsed / s.Duration;
            if (t >= 1.0f)
            {
                if (GodotObject.IsInstanceValid(s.Mesh))
                {
                    s.Mesh.QueueFree();
                }

                _sparks.RemoveAt(i);
                continue;
            }

            s.Velocity = new Vector3(s.Velocity.X, s.Velocity.Y - s.Gravity * dt, s.Velocity.Z);
            Vector3 nextPos = s.Mesh.Position + s.Velocity * dt;
            if (nextPos.Y < 0.06f && s.Velocity.Y < 0.0f)
            {
                nextPos.Y = 0.06f;
                s.Velocity = new Vector3(s.Velocity.X * 0.55f, -s.Velocity.Y * 0.30f, s.Velocity.Z * 0.55f);
            }

            s.Mesh.Position = nextPos;
            if (s.AngularVelocity != Vector3.Zero)
            {
                s.Mesh.Rotation += s.AngularVelocity * dt;
            }

            float scale = Mathf.Lerp(s.StartScale, s.EndScale, t);
            s.Mesh.Scale = Vector3.One * scale;
            Color c = s.BaseColor;
            s.Material.AlbedoColor = new Color(c.R, c.G, c.B, c.A * (1.0f - t));
        }
    }

    /// <summary>
    /// Builds a curved slash ribbon mesh with UV.x along the arc (0..1) and UV.y from inner (0) to outer rim (1).
    /// </summary>
    private static ArrayMesh BuildUvArcMesh(float halfAngleRadians, float innerRMin, float innerRMax, float outerR)
    {
        float clampedHalfAngle = Mathf.Clamp(halfAngleRadians, 0.25f, Mathf.Pi * 0.65f);
        int vertCount = (ArcSegments + 1) * 2;
        var vertices = new Vector3[vertCount];
        var uvs = new Vector2[vertCount];
        var indices = new int[ArcSegments * 6];

        for (int i = 0; i <= ArcSegments; i++)
        {
            float u = (float)i / ArcSegments;
            float angle = Mathf.Lerp(-clampedHalfAngle, clampedHalfAngle, u);
            float taper = Mathf.Sin(u * Mathf.Pi);

            float innerR = Mathf.Lerp(innerRMax, innerRMin, taper);
            float cos = Mathf.Cos(angle);
            float sin = Mathf.Sin(angle);

            int baseIdx = i * 2;
            vertices[baseIdx] = new Vector3(cos * innerR, 0.0f, -sin * innerR);
            vertices[baseIdx + 1] = new Vector3(cos * outerR, 0.0f, -sin * outerR);

            uvs[baseIdx] = new Vector2(u, 0.0f);
            uvs[baseIdx + 1] = new Vector2(u, 1.0f);
        }

        int idx = 0;
        for (int i = 0; i < ArcSegments; i++)
        {
            int v0 = i * 2;
            int v1 = v0 + 1;
            int v2 = v0 + 2;
            int v3 = v0 + 3;

            indices[idx++] = v0;
            indices[idx++] = v1;
            indices[idx++] = v3;

            indices[idx++] = v0;
            indices[idx++] = v3;
            indices[idx++] = v2;
        }

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Mesh.ArrayType.TexUV] = uvs;
        arrays[(int)Mesh.ArrayType.Index] = indices;

        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    /// <summary>
    /// Builds a tapered forward-pointing energy lance strip along +X for Malachar's staff jab.
    /// UV.x = 0 at base to 1 at spear tip; UV.y = 0..1 across blade width.
    /// </summary>
    private static ArrayMesh BuildThrustLanceMesh()
    {
        const int segments = 8;
        int vertCount = (segments + 1) * 2;
        var vertices = new Vector3[vertCount];
        var uvs = new Vector2[vertCount];
        var indices = new int[segments * 6];

        for (int i = 0; i <= segments; i++)
        {
            float u = (float)i / segments;
            float x = Mathf.Lerp(0.18f, 1.04f, u);
            // Tapered spearhead width profile: widens near mid-front, narrows to a sharp point at u=1
            float halfW = MathF.Sin(MathF.Pow(u, 0.72f) * Mathf.Pi) * 0.24f;

            int baseIdx = i * 2;
            vertices[baseIdx] = new Vector3(x, 0.0f, -halfW);
            vertices[baseIdx + 1] = new Vector3(x, 0.0f, halfW);

            uvs[baseIdx] = new Vector2(u, 0.0f);
            uvs[baseIdx + 1] = new Vector2(u, 1.0f);
        }

        int idx = 0;
        for (int i = 0; i < segments; i++)
        {
            int v0 = i * 2;
            int v1 = v0 + 1;
            int v2 = v0 + 2;
            int v3 = v0 + 3;

            indices[idx++] = v0;
            indices[idx++] = v1;
            indices[idx++] = v3;

            indices[idx++] = v0;
            indices[idx++] = v3;
            indices[idx++] = v2;
        }

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Mesh.ArrayType.TexUV] = uvs;
        arrays[(int)Mesh.ArrayType.Index] = indices;

        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    /// <summary>
    /// Builds a sleek forward-cutting and trailing shadow-dash streak along +X for Nyx's melee dash.
    /// UV.x = 0 at trailing tail behind Nyx to 1 at cutting tip ahead; UV.y = 0..1 across width.
    /// </summary>
    private static ArrayMesh BuildDashStreakMesh()
    {
        const int segments = 10;
        int vertCount = (segments + 1) * 2;
        var vertices = new Vector3[vertCount];
        var uvs = new Vector2[vertCount];
        var indices = new int[segments * 6];

        for (int i = 0; i <= segments; i++)
        {
            float u = (float)i / segments;
            float x = Mathf.Lerp(-1.15f, 0.55f, u);
            float halfW = MathF.Sin(MathF.Pow(u, 0.78f) * Mathf.Pi) * 0.34f;

            int baseIdx = i * 2;
            vertices[baseIdx] = new Vector3(x, 0.0f, -halfW);
            vertices[baseIdx + 1] = new Vector3(x, 0.0f, halfW);

            uvs[baseIdx] = new Vector2(u, 0.0f);
            uvs[baseIdx + 1] = new Vector2(u, 1.0f);
        }

        int idx = 0;
        for (int i = 0; i < segments; i++)
        {
            int v0 = i * 2;
            int v1 = v0 + 1;
            int v2 = v0 + 2;
            int v3 = v0 + 3;

            indices[idx++] = v0;
            indices[idx++] = v1;
            indices[idx++] = v3;

            indices[idx++] = v0;
            indices[idx++] = v3;
            indices[idx++] = v2;
        }

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Mesh.ArrayType.TexUV] = uvs;
        arrays[(int)Mesh.ArrayType.Index] = indices;

        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }
}
