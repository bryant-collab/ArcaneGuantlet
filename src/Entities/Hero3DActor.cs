using System;
using System.Collections.Generic;
using ArcaneGuantlet.Core;
using Godot;

namespace ArcaneGuantlet.Entities;

/// <summary>
/// Configuration describing a weapon mesh attached to a hero's hand bone via <see cref="BoneAttachment3D"/>.
/// </summary>
public readonly struct HeroWeaponAttachment
{
    public string ModelPath { get; init; }
    public string BoneName { get; init; }
    public Vector3 LocalPosition { get; init; }
    public Vector3 LocalRotationDegrees { get; init; }
    public float LocalScale { get; init; }
}

/// <summary>
/// Purely visual 3D rigged character actor for Arcane Gauntlet's playable heroes and companions.
/// Loads a Meshy/Blender <c>.glb</c> scene, attaches weapons via <see cref="BoneAttachment3D"/>,
/// plays looping/one-shot skeletal animations, manages Vesper's Stone Form mesh swap,
/// renders grounded shadow disc + player identity ring, and drives PBR status effects
/// (hit-flash, Bloodrage, Shadowstep transparency, Venom/Regen shimmer, and amulet/buff glows).
/// Contains no gameplay or simulation state.
/// </summary>
public partial class Hero3DActor : Node3D
{
    private const float ReferenceModelHeight = 1.90f;
    private const string ClothingRecolorShaderPath = "res://assets/shaders/hero_clothing_recolor.gdshader";

    private static readonly StringName ParamAlbedoTexture = new("albedo_texture");
    private static readonly StringName ParamClothingMaskTexture = new("clothing_mask_texture");
    private static readonly StringName ParamMetallicRoughnessTexture = new("metallic_roughness_texture");
    private static readonly StringName ParamNormalTexture = new("normal_texture");
    private static readonly StringName ParamHasMetallicRoughnessTexture = new("has_metallic_roughness_texture");
    private static readonly StringName ParamHasNormalTexture = new("has_normal_texture");
    private static readonly StringName ParamMetallicFactor = new("metallic_factor");
    private static readonly StringName ParamRoughnessFactor = new("roughness_factor");
    private static readonly StringName ParamRoughnessFloor = new("roughness_floor");
    private static readonly StringName ParamNormalScale = new("normal_scale");
    private static readonly StringName ParamAlbedoTint = new("albedo_tint");
    private static readonly StringName ParamAlphaMult = new("alpha_mult");
    private static readonly StringName ParamPrimaryColor = new("primary_color");
    private static readonly StringName ParamPrimaryStrength = new("primary_strength");
    private static readonly StringName ParamPrimaryBaseLuma = new("primary_base_luma");
    private static readonly StringName ParamSecondaryColor = new("secondary_color");
    private static readonly StringName ParamSecondaryStrength = new("secondary_strength");
    private static readonly StringName ParamSecondaryBaseLuma = new("secondary_base_luma");
    private static readonly StringName ParamEmissionColor = new("emission_color");
    private static readonly StringName ParamEmissionEnergy = new("emission_energy");

    private static readonly Dictionary<string, PackedScene?> SceneCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Texture2D?> MaskTextureCache = new(StringComparer.OrdinalIgnoreCase);
    private static Shader? _cachedClothingShader;
    private static CylinderMesh? _sharedShadowMesh;
    private static StandardMaterial3D? _sharedShadowMaterial;
    private static TorusMesh? _sharedPlayerRingMesh;

    private Node3D? _modelPivot;
    private Node3D? _primaryModelRoot;
    private Node3D? _stoneModelRoot;
    private AnimationPlayer? _animPlayer;
    private AnimationPlayer? _stoneAnimPlayer;
    private MeshInstance3D? _shadowDisc;
    private MeshInstance3D? _playerRing;

    private readonly List<MaterialEntry> _materials = new(4);
    private readonly List<BoneAttachment3D> _weaponAttachments = new(2);

    private string? _idleAnimName;
    private string? _moveAnimName;
    private string? _attackAnimName;
    private string _currentAnimName = string.Empty;
    private bool _currentAnimPaused;
    private bool _isStoneFormVisible;
    private bool _isAlwaysFlying;

    private float _heightUnits = 2.20f;
    private float _baseModelScale = 1.0f;
    private float _shadowBaseRadius = 0.72f;
    private float _currentYaw;
    private bool _hasYaw;
    private float _hoverOffsetY;
    private float _flightBobTime;
    private Vector3 _manualSquash = Vector3.One;
    private Vector3 _lungeOffset = Vector3.Zero;
    private float _lungePitchRad;

    private float _hitFlashRemaining;
    private float _hitFlashDuration = 0.14f;
    private float _stoneTransitionTimer;
    private float _stoneTransitionDuration = 0.28f;
    private bool _stoneTransitionEntering;
    private float _bloodrageAmount;
    private float _shadowstepAmount;
    private float _invisShimmer;
    private float _venomAmount;
    private Color _rimColor = Colors.White;
    private float _rimAmount;
    private HeroClothingColors _clothingColors = HeroClothingColors.Default;
    private float _primaryClothingBaseLuma = 0.30f;
    private float _secondaryClothingBaseLuma = 0.30f;
    private bool _materialsDirty = true;

    public bool HasLoadedModel => _primaryModelRoot != null;

    private sealed class MaterialEntry
    {
        public StandardMaterial3D? StandardMaterial { get; init; }
        public ShaderMaterial? ClothingShaderMaterial { get; init; }
        public required Color BaseAlbedo { get; init; }
        public required Color BaseEmission { get; init; }
        public required float BaseEmissionEnergy { get; init; }
        public required BaseMaterial3D.TransparencyEnum BaseTransparency { get; init; }
        public required bool IsStoneForm { get; init; }
    }

    public override void _Process(double delta)
    {
        if (_hitFlashRemaining > 0.0f)
        {
            _hitFlashRemaining = MathF.Max(0.0f, _hitFlashRemaining - (float)delta);
            _materialsDirty = true;
        }

        if (_stoneTransitionTimer > 0.0f)
        {
            _stoneTransitionTimer = MathF.Max(0.0f, _stoneTransitionTimer - (float)delta);
            _materialsDirty = true;
        }

        if (_materialsDirty)
        {
            ApplyMaterialEffects();
            _materialsDirty = false;
        }
    }

    /// <summary>
    /// Loads and configures the 3D hero model, optional Stone Form variant, weapon attachments,
    /// ground shadow disc, and player identity ring. Returns <c>true</c> if the primary model loaded.
    /// </summary>
    public bool Initialize(
        string modelPath,
        float heightUnits,
        float shadowRadius,
        Color? playerRingColor,
        bool isAlwaysFlying,
        string? stoneFormModelPath = null,
        IReadOnlyList<HeroWeaponAttachment>? weapons = null,
        string[]? preferredIdleAnims = null,
        string[]? preferredMoveAnims = null,
        string[]? preferredAttackAnims = null,
        string? clothingMaskPath = null,
        float primaryClothingBaseLuma = 0.30f,
        float secondaryClothingBaseLuma = 0.30f,
        HeroClothingColors? clothingColors = null)
    {
        ClearLoadedModels();

        _heightUnits = MathF.Max(0.25f, heightUnits);
        _baseModelScale = _heightUnits / ReferenceModelHeight;
        _shadowBaseRadius = MathF.Max(0.0f, shadowRadius);
        _isAlwaysFlying = isAlwaysFlying;
        _isStoneFormVisible = false;
        _currentAnimName = string.Empty;
        _currentAnimPaused = false;
        _manualSquash = Vector3.One;
        _lungeOffset = Vector3.Zero;
        _lungePitchRad = 0.0f;
        _hoverOffsetY = 0.0f;
        _flightBobTime = 0.0f;
        _hasYaw = false;
        _currentYaw = 0.0f;
        _primaryClothingBaseLuma = MathF.Max(0.08f, primaryClothingBaseLuma);
        _secondaryClothingBaseLuma = MathF.Max(0.08f, secondaryClothingBaseLuma);
        _clothingColors = clothingColors ?? HeroClothingColors.Default;

        EnsureGroundElements(playerRingColor);

        _modelPivot ??= new Node3D { Name = "ModelPivot" };
        if (_modelPivot.GetParent() == null)
        {
            AddChild(_modelPivot);
        }

        _primaryModelRoot = InstantiateGlb(modelPath, "PrimaryModel");
        if (_primaryModelRoot == null)
        {
            return false;
        }

        _modelPivot.AddChild(_primaryModelRoot);
        Texture2D? clothingMask = LoadMaskTexture(clothingMaskPath);
        CollectAndPrepareMaterials(_primaryModelRoot, isStoneForm: false, clothingMask: clothingMask);

        _animPlayer = FindFirstChildOfType<AnimationPlayer>(_primaryModelRoot);
        ResolveAnimations(_animPlayer, preferredIdleAnims, preferredMoveAnims, preferredAttackAnims);

        if (weapons != null && weapons.Count > 0)
        {
            Skeleton3D? skeleton = FindFirstChildOfType<Skeleton3D>(_primaryModelRoot);
            if (skeleton != null)
            {
                foreach (HeroWeaponAttachment weapon in weapons)
                {
                    AttachWeapon(skeleton, weapon);
                }
            }
            else
            {
                GD.PushWarning($"Hero3DActor: No Skeleton3D found in '{modelPath}' for weapon attachment.");
            }
        }

        if (!string.IsNullOrEmpty(stoneFormModelPath))
        {
            _stoneModelRoot = InstantiateGlb(stoneFormModelPath, "StoneFormModel");
            if (_stoneModelRoot != null)
            {
                _stoneModelRoot.Visible = false;
                _modelPivot.AddChild(_stoneModelRoot);
                CollectAndPrepareMaterials(_stoneModelRoot, isStoneForm: true);
                _stoneAnimPlayer = FindFirstChildOfType<AnimationPlayer>(_stoneModelRoot);
                ConfigureLoopModes(_stoneAnimPlayer);
            }
        }

        ApplyPivotTransform();
        if (!string.IsNullOrEmpty(_idleAnimName))
        {
            PlayAnimation(_idleAnimName, loop: true, speed: 1.0f, blend: 0.0f);
        }

        _materialsDirty = true;
        return true;
    }

    /// <summary>
    /// Smoothly rotates the 3D hero to face a 2D world direction (sim X -> +X, sim Y -> +Z).
    /// Meshy models face +Z in local space, so yaw = atan2(dir.X, dir.Y).
    /// </summary>
    public void SetFacingDirection(Vector2 worldDir, float delta, bool instant = false)
    {
        if (worldDir.LengthSquared() < 0.0001f)
        {
            return;
        }

        float targetYaw = MathF.Atan2(worldDir.X, worldDir.Y);
        if (!_hasYaw || instant || delta <= 0.0f)
        {
            _currentYaw = targetYaw;
            _hasYaw = true;
        }
        else
        {
            float weight = 1.0f - MathF.Exp(-18.0f * delta);
            _currentYaw = Mathf.LerpAngle(_currentYaw, targetYaw, weight);
        }

        ApplyPivotTransform();
    }

    /// <summary>
    /// Updates animation playback, hovering bob, Stone Form mesh swap, and attack lunge feel.
    /// </summary>
    public void UpdateAnimationState(
        bool isMoving,
        bool isAttacking,
        bool isStoneForm,
        float attackPoseTimer,
        float hoverHeightUnits,
        float delta,
        bool isBloodrage)
    {
        if (_primaryModelRoot == null)
        {
            return;
        }

        float dt = MathF.Max(0.0f, delta);

        // Hover bob for always-flying characters (Mythic & Imp)
        if (_isAlwaysFlying)
        {
            float bobRate = isMoving ? 5.2f : 3.4f;
            _flightBobTime = (_flightBobTime + dt * bobRate) % Mathf.Tau;
            _hoverOffsetY = hoverHeightUnits + MathF.Sin(_flightBobTime) * 0.085f;
        }
        else
        {
            _hoverOffsetY = 0.0f;
        }

        // Vesper Stone Form mesh swap
        bool showStone = isStoneForm && _stoneModelRoot != null;
        if (showStone != _isStoneFormVisible)
        {
            _isStoneFormVisible = showStone;
            _stoneTransitionEntering = showStone;
            _stoneTransitionDuration = showStone ? 0.30f : 0.22f;
            _stoneTransitionTimer = _stoneTransitionDuration;

            _primaryModelRoot.Visible = !showStone;
            if (_stoneModelRoot != null)
            {
                _stoneModelRoot.Visible = showStone;
            }

            if (showStone && _stoneAnimPlayer != null)
            {
                string? stonePose = FindBestAnimation(_stoneAnimPlayer, ["Idle", "Idle_03", "Idle_02"]);
                if (!string.IsNullOrEmpty(stonePose))
                {
                    _stoneAnimPlayer.Play(stonePose, customBlend: 0.0);
                    _stoneAnimPlayer.Seek(0.0, true);
                    _stoneAnimPlayer.Pause();
                }
            }

            _materialsDirty = true;
        }

        // Squash/lunge feedback
        Vector3 squash = Vector3.One;
        _lungePitchRad = 0.0f;
        _lungeOffset = Vector3.Zero;

        if (isStoneForm)
        {
            squash = new Vector3(1.04f, 0.94f, 1.04f);
        }
        else if (isAttacking)
        {
            float lunge = Mathf.Clamp(attackPoseTimer / 0.18f, 0.0f, 1.0f);
            if (string.IsNullOrEmpty(_attackAnimName))
            {
                // Heroes without a dedicated attack clip (e.g. Nyx) get a crisp forward lunge & lean.
                _lungePitchRad = 0.24f * lunge;
                _lungeOffset = new Vector3(0.0f, 0.0f, 0.16f * lunge);
            }

            squash = new Vector3(1.0f + lunge * 0.06f, 1.0f - lunge * 0.04f, 1.0f + lunge * 0.06f);
        }

        // Heavy stone lock-in tremor / break-free pop during Stone Form transitions
        if (_stoneTransitionTimer > 0.0f && _stoneTransitionDuration > 0.001f)
        {
            float t = Mathf.Clamp(_stoneTransitionTimer / _stoneTransitionDuration, 0.0f, 1.0f);
            float tremor = MathF.Sin(t * MathF.PI * 5.0f) * 0.045f * t;
            _lungeOffset += new Vector3(tremor, 0.0f, tremor * 0.5f);
            if (_stoneTransitionEntering)
            {
                // Heavy settle squash as stone hardens
                squash *= new Vector3(1.0f + 0.08f * t, 1.0f - 0.09f * t, 1.0f + 0.08f * t);
            }
            else
            {
                // Crisp outward pop as the stone shell shatters off
                squash *= new Vector3(1.0f - 0.05f * t, 1.0f + 0.07f * t, 1.0f - 0.05f * t);
            }
        }

        if (isBloodrage)
        {
            float ragePulse = 1.04f + 0.03f * MathF.Sin(_flightBobTime * 2.5f + (float)Time.GetTicksMsec() * 0.008f);
            squash *= new Vector3(ragePulse, ragePulse, ragePulse);
        }

        _manualSquash = squash;

        // Skeletal animation selection
        if (!showStone && _animPlayer != null)
        {
            if (isAttacking && !string.IsNullOrEmpty(_attackAnimName))
            {
                PlayAnimation(_attackAnimName, loop: false, speed: 2.0f, blend: 0.08f);
            }
            else if (isMoving && !string.IsNullOrEmpty(_moveAnimName))
            {
                PlayAnimation(_moveAnimName, loop: true, speed: isBloodrage ? 1.35f : 1.08f, blend: 0.14f);
            }
            else if (!string.IsNullOrEmpty(_idleAnimName))
            {
                PlayAnimation(_idleAnimName, loop: true, speed: 1.0f, blend: 0.16f);
            }
        }

        ApplyPivotTransform();
        UpdateShadowForHover();
    }

    public void TriggerHitFlash(float duration = 0.14f)
    {
        _hitFlashDuration = MathF.Max(0.02f, duration);
        _hitFlashRemaining = _hitFlashDuration;
        _materialsDirty = true;
    }

    public void SetBloodrage(float amount)
    {
        float clamped = Mathf.Clamp(amount, 0.0f, 1.0f);
        if (MathF.Abs(clamped - _bloodrageAmount) > 0.005f)
        {
            _bloodrageAmount = clamped;
            _materialsDirty = true;
        }
    }

    public void SetShadowstep(float amount)
    {
        float clamped = Mathf.Clamp(amount, 0.0f, 1.0f);
        if (MathF.Abs(clamped - _shadowstepAmount) > 0.005f)
        {
            _shadowstepAmount = clamped;
            _materialsDirty = true;
        }
    }

    public void SetInvisShimmer(float amount)
    {
        float clamped = Mathf.Clamp(amount, 0.0f, 1.0f);
        if (MathF.Abs(clamped - _invisShimmer) > 0.005f)
        {
            _invisShimmer = clamped;
            _materialsDirty = true;
        }
    }

    public void SetVenom(float amount)
    {
        float clamped = Mathf.Clamp(amount, 0.0f, 1.0f);
        if (MathF.Abs(clamped - _venomAmount) > 0.005f)
        {
            _venomAmount = clamped;
            _materialsDirty = true;
        }
    }

    public void SetRimGlow(Color color, float amount)
    {
        float clamped = Mathf.Clamp(amount, 0.0f, 1.0f);
        if (MathF.Abs(clamped - _rimAmount) > 0.005f || color != _rimColor)
        {
            _rimColor = color;
            _rimAmount = clamped;
            _materialsDirty = true;
        }
    }

    public void SetClothingColors(HeroClothingColors colors)
    {
        if (_clothingColors != colors)
        {
            _clothingColors = colors;
            _materialsDirty = true;
        }
    }

    private void ApplyPivotTransform()
    {
        if (_modelPivot == null)
        {
            return;
        }

        Vector3 rotatedLunge = _lungeOffset.Rotated(Vector3.Up, _currentYaw);
        _modelPivot.Position = new Vector3(rotatedLunge.X, _hoverOffsetY, rotatedLunge.Z);
        _modelPivot.Rotation = new Vector3(_lungePitchRad, _currentYaw, 0.0f);
        _modelPivot.Scale = _manualSquash * _baseModelScale;
    }

    private void UpdateShadowForHover()
    {
        if (_shadowDisc == null || _shadowBaseRadius <= 0.001f)
        {
            return;
        }

        float shrink = MathF.Max(0.62f, 1.0f - _hoverOffsetY * 0.35f);
        float radius = _shadowBaseRadius * shrink;
        _shadowDisc.Scale = new Vector3(radius, 1.0f, radius);
    }

    private void PlayAnimation(string animName, bool loop, float speed, float blend)
    {
        if (_animPlayer == null || !_animPlayer.HasAnimation(animName))
        {
            return;
        }

        if (_currentAnimName == animName && !_currentAnimPaused && _animPlayer.IsPlaying())
        {
            _animPlayer.SpeedScale = speed;
            return;
        }

        Animation? anim = _animPlayer.GetAnimation(animName);
        if (anim != null)
        {
            anim.LoopMode = loop ? Animation.LoopModeEnum.Linear : Animation.LoopModeEnum.None;
        }

        _animPlayer.SpeedScale = speed;
        _animPlayer.Play(animName, customBlend: blend);
        _currentAnimName = animName;
        _currentAnimPaused = false;
    }

    private void ResolveAnimations(
        AnimationPlayer? player,
        string[]? preferredIdle,
        string[]? preferredMove,
        string[]? preferredAttack)
    {
        _idleAnimName = null;
        _moveAnimName = null;
        _attackAnimName = null;

        if (player == null)
        {
            return;
        }

        ConfigureLoopModes(player);

        _idleAnimName = FindBestAnimation(player, preferredIdle ?? ["Fly_Idle", "Idle", "Idle_03", "Idle_02", "Idle_3", "Idle_5"]);
        _moveAnimName = FindBestAnimation(player, preferredMove ?? ["Fly_Move", "RunFast", "Run_03", "Running", "Walking"]);
        _attackAnimName = FindBestAnimation(player, preferredAttack ?? ["Fly_Attack", "Axe_Spin_Attack", "mage_soell_cast_8", "mage_soell_cast_4"]);

        // Fallback if a model has animations with unexpected names
        string[] all = player.GetAnimationList();
        if (string.IsNullOrEmpty(_idleAnimName) && all.Length > 0)
        {
            _idleAnimName = all[0];
        }

        if (string.IsNullOrEmpty(_moveAnimName))
        {
            _moveAnimName = _idleAnimName;
        }
    }

    private static void ConfigureLoopModes(AnimationPlayer? player)
    {
        if (player == null)
        {
            return;
        }

        foreach (string name in player.GetAnimationList())
        {
            Animation? anim = player.GetAnimation(name);
            if (anim == null)
            {
                continue;
            }

            string lower = name.ToLowerInvariant();
            bool shouldLoop = lower.Contains("idle") || lower.Contains("walk") || lower.Contains("run") || lower.Contains("fly_idle") || lower.Contains("fly_move");
            anim.LoopMode = shouldLoop ? Animation.LoopModeEnum.Linear : Animation.LoopModeEnum.None;
        }
    }

    private static string? FindBestAnimation(AnimationPlayer player, string[] candidates)
    {
        foreach (string candidate in candidates)
        {
            if (player.HasAnimation(candidate))
            {
                return candidate;
            }
        }

        string[] all = player.GetAnimationList();
        foreach (string candidate in candidates)
        {
            foreach (string existing in all)
            {
                if (existing.Equals(candidate, StringComparison.OrdinalIgnoreCase)
                    || existing.Contains(candidate, StringComparison.OrdinalIgnoreCase))
                {
                    return existing;
                }
            }
        }

        return null;
    }

    private void AttachWeapon(Skeleton3D skeleton, HeroWeaponAttachment config)
    {
        int boneIdx = ResolveBoneIndex(skeleton, config.BoneName);
        if (boneIdx < 0)
        {
            GD.PushWarning($"Hero3DActor: Bone '{config.BoneName}' not found for weapon '{config.ModelPath}'.");
            return;
        }

        string resolvedBoneName = skeleton.GetBoneName(boneIdx);
        Node3D? weaponNode = InstantiateGlb(config.ModelPath, $"Weapon_{resolvedBoneName}");
        if (weaponNode == null)
        {
            return;
        }

        var attachment = new BoneAttachment3D
        {
            Name = $"Attach_{resolvedBoneName}",
            BoneName = resolvedBoneName,
            BoneIdx = boneIdx,
        };
        skeleton.AddChild(attachment);

        weaponNode.Position = config.LocalPosition;
        weaponNode.RotationDegrees = config.LocalRotationDegrees;
        weaponNode.Scale = Vector3.One * config.LocalScale;
        attachment.AddChild(weaponNode);

        CollectAndPrepareMaterials(weaponNode, isStoneForm: false);
        _weaponAttachments.Add(attachment);
    }

    private static int ResolveBoneIndex(Skeleton3D skeleton, string requestedName)
    {
        int idx = skeleton.FindBone(requestedName);
        if (idx >= 0)
        {
            return idx;
        }

        // Godot 4's glTF importer replaces ':' with '_' in Mixamo bone names (e.g. mixamorig:RightHand -> mixamorig_RightHand).
        string sanitized = requestedName.Replace(':', '_');
        idx = skeleton.FindBone(sanitized);
        if (idx >= 0)
        {
            return idx;
        }

        // Fallback: match the bare suffix (e.g. "RightHand" / "LeftHand") without matching finger bones like "RightHandMiddle4".
        int colon = requestedName.LastIndexOf(':');
        string bare = colon >= 0 ? requestedName[(colon + 1)..] : requestedName;
        int count = skeleton.GetBoneCount();
        for (int i = 0; i < count; i++)
        {
            string name = skeleton.GetBoneName(i);
            if (name.Equals(bare, StringComparison.OrdinalIgnoreCase)
                || name.EndsWith("_" + bare, StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(":" + bare, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    private void CollectAndPrepareMaterials(Node root, bool isStoneForm, Texture2D? clothingMask = null)
    {
        if (root is MeshInstance3D meshInstance)
        {
            meshInstance.CastShadow = GeometryInstance3D.ShadowCastingSetting.On;
            Mesh? mesh = meshInstance.Mesh;
            int surfaceCount = mesh != null ? mesh.GetSurfaceCount() : 0;

            for (int s = 0; s < surfaceCount; s++)
            {
                Material? mat = meshInstance.GetActiveMaterial(s);
                if (mat is StandardMaterial3D std)
                {
                    float roughnessFloor = isStoneForm ? 0.80f : 0.56f;
                    Shader? recolorShader = (!isStoneForm && clothingMask != null) ? GetClothingRecolorShader() : null;

                    if (recolorShader != null && clothingMask != null && std.AlbedoTexture != null)
                    {
                        var shaderMat = new ShaderMaterial
                        {
                            Shader = recolorShader,
                        };
                        shaderMat.SetShaderParameter(ParamAlbedoTexture, std.AlbedoTexture);
                        shaderMat.SetShaderParameter(ParamClothingMaskTexture, clothingMask);

                        Texture2D? ormTex = std.RoughnessTexture ?? std.MetallicTexture;
                        shaderMat.SetShaderParameter(ParamHasMetallicRoughnessTexture, ormTex != null);
                        if (ormTex != null)
                        {
                            shaderMat.SetShaderParameter(ParamMetallicRoughnessTexture, ormTex);
                        }

                        bool hasNormal = std.NormalEnabled && std.NormalTexture != null;
                        shaderMat.SetShaderParameter(ParamHasNormalTexture, hasNormal);
                        if (hasNormal && std.NormalTexture != null)
                        {
                            shaderMat.SetShaderParameter(ParamNormalTexture, std.NormalTexture);
                        }

                        shaderMat.SetShaderParameter(ParamMetallicFactor, std.Metallic);
                        shaderMat.SetShaderParameter(ParamRoughnessFactor, std.Roughness);
                        shaderMat.SetShaderParameter(ParamRoughnessFloor, roughnessFloor);
                        shaderMat.SetShaderParameter(ParamNormalScale, std.NormalScale);
                        shaderMat.SetShaderParameter(ParamPrimaryBaseLuma, _primaryClothingBaseLuma);
                        shaderMat.SetShaderParameter(ParamSecondaryBaseLuma, _secondaryClothingBaseLuma);

                        meshInstance.SetSurfaceOverrideMaterial(s, shaderMat);
                        _materials.Add(new MaterialEntry
                        {
                            ClothingShaderMaterial = shaderMat,
                            BaseAlbedo = std.AlbedoColor,
                            BaseEmission = std.Emission,
                            BaseEmissionEnergy = std.EmissionEnabled ? std.EmissionEnergyMultiplier : 0.0f,
                            BaseTransparency = std.Transparency,
                            IsStoneForm = isStoneForm,
                        });
                    }
                    else
                    {
                        var unique = (StandardMaterial3D)std.Duplicate();
                        // Keep stylized PBR slightly matte so torchlight doesn't make characters look plastic.
                        unique.Roughness = MathF.Max(unique.Roughness, roughnessFloor);
                        meshInstance.SetSurfaceOverrideMaterial(s, unique);

                        _materials.Add(new MaterialEntry
                        {
                            StandardMaterial = unique,
                            BaseAlbedo = unique.AlbedoColor,
                            BaseEmission = unique.Emission,
                            BaseEmissionEnergy = unique.EmissionEnabled ? unique.EmissionEnergyMultiplier : 0.0f,
                            BaseTransparency = unique.Transparency,
                            IsStoneForm = isStoneForm,
                        });
                    }
                }
            }
        }

        foreach (Node child in root.GetChildren())
        {
            CollectAndPrepareMaterials(child, isStoneForm, clothingMask);
        }
    }

    private void ApplyMaterialEffects()
    {
        float flashNorm = _hitFlashDuration > 0.0001f
            ? Mathf.Clamp(_hitFlashRemaining / _hitFlashDuration, 0.0f, 1.0f)
            : 0.0f;

        bool isGhostly = _shadowstepAmount > 0.01f || _invisShimmer > 0.01f;
        float alpha = 1.0f;
        if (_shadowstepAmount > 0.01f)
        {
            alpha = Mathf.Lerp(1.0f, 0.34f, _shadowstepAmount);
        }
        else if (_invisShimmer > 0.01f)
        {
            alpha = Mathf.Lerp(1.0f, 0.50f, _invisShimmer);
        }

        for (int i = 0; i < _materials.Count; i++)
        {
            MaterialEntry entry = _materials[i];

            Color albedo = entry.BaseAlbedo;
            if (_shadowstepAmount > 0.01f)
            {
                albedo = albedo.Lerp(new Color(0.18f, 0.28f, 0.24f, 1.0f), _shadowstepAmount * 0.55f);
            }

            Color emission = entry.BaseEmission;
            float emissionEnergy = entry.BaseEmissionEnergy;

            if (entry.IsStoneForm)
            {
                emission = new Color(0.24f, 0.72f, 0.96f);
                emissionEnergy = MathF.Max(emissionEnergy, 0.16f);
            }

            if (_stoneTransitionTimer > 0.0f && _stoneTransitionDuration > 0.001f)
            {
                float stonePulse = Mathf.Clamp(_stoneTransitionTimer / _stoneTransitionDuration, 0.0f, 1.0f);
                emission = new Color(0.42f, 0.88f, 1.00f);
                emissionEnergy = MathF.Max(emissionEnergy, stonePulse * (_stoneTransitionEntering ? 1.15f : 0.75f));
            }

            if (_rimAmount > 0.01f)
            {
                emission = emission.Lerp(_rimColor, 0.85f);
                emissionEnergy = MathF.Max(emissionEnergy, _rimAmount * 0.55f);
            }

            if (_venomAmount > 0.01f)
            {
                emission = new Color(0.28f, 0.95f, 0.36f);
                emissionEnergy = MathF.Max(emissionEnergy, _venomAmount * 0.65f);
            }

            if (_bloodrageAmount > 0.01f)
            {
                emission = new Color(1.00f, 0.22f, 0.12f);
                emissionEnergy = MathF.Max(emissionEnergy, _bloodrageAmount * 0.78f);
            }

            if (flashNorm > 0.01f)
            {
                emission = new Color(1.00f, 0.96f, 0.86f);
                emissionEnergy = MathF.Max(emissionEnergy, flashNorm * 1.85f);
            }

            if (entry.ClothingShaderMaterial != null)
            {
                ShaderMaterial sm = entry.ClothingShaderMaterial;
                sm.SetShaderParameter(ParamAlbedoTint, new Color(albedo.R, albedo.G, albedo.B, 1.0f));
                sm.SetShaderParameter(ParamAlphaMult, alpha);
                sm.SetShaderParameter(ParamPrimaryColor, _clothingColors.PrimaryColor);
                sm.SetShaderParameter(ParamPrimaryStrength, _clothingColors.UseCustomPrimary ? 1.0f : 0.0f);
                sm.SetShaderParameter(ParamSecondaryColor, _clothingColors.SecondaryColor);
                sm.SetShaderParameter(ParamSecondaryStrength, _clothingColors.UseCustomSecondary ? 1.0f : 0.0f);
                sm.SetShaderParameter(ParamEmissionColor, emission);
                sm.SetShaderParameter(ParamEmissionEnergy, emissionEnergy > 0.005f ? emissionEnergy : 0.0f);
            }
            else if (entry.StandardMaterial != null)
            {
                StandardMaterial3D mat = entry.StandardMaterial;
                albedo.A = alpha;
                mat.AlbedoColor = albedo;
                mat.Transparency = isGhostly
                    ? BaseMaterial3D.TransparencyEnum.Alpha
                    : entry.BaseTransparency;

                mat.EmissionEnabled = emissionEnergy > 0.005f;
                mat.Emission = emission;
                mat.EmissionEnergyMultiplier = emissionEnergy;
            }
        }
    }

    private static Shader? GetClothingRecolorShader()
    {
        if (_cachedClothingShader != null)
        {
            return _cachedClothingShader;
        }

        if (ResourceLoader.Exists(ClothingRecolorShaderPath))
        {
            _cachedClothingShader = ResourceLoader.Load<Shader>(ClothingRecolorShaderPath);
        }

        return _cachedClothingShader;
    }

    private static Texture2D? LoadMaskTexture(string? resPath)
    {
        if (string.IsNullOrEmpty(resPath))
        {
            return null;
        }

        if (MaskTextureCache.TryGetValue(resPath, out Texture2D? cached))
        {
            return cached;
        }

        Texture2D? tex = null;
        if (ResourceLoader.Exists(resPath))
        {
            tex = ResourceLoader.Load<Texture2D>(resPath);
        }

        if (tex == null)
        {
            string globalPath = ProjectSettings.GlobalizePath(resPath);
            if (System.IO.File.Exists(globalPath))
            {
                var img = new Image();
                if (img.Load(globalPath) == Error.Ok)
                {
                    tex = ImageTexture.CreateFromImage(img);
                }
            }
        }

        MaskTextureCache[resPath] = tex;
        return tex;
    }

    private void EnsureGroundElements(Color? playerRingColor)
    {
        if (_shadowBaseRadius > 0.001f)
        {
            _sharedShadowMesh ??= new CylinderMesh
            {
                TopRadius = 1.0f,
                BottomRadius = 1.0f,
                Height = 0.02f,
                RadialSegments = 24,
                Rings = 1,
            };

            _sharedShadowMaterial ??= new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                AlbedoColor = new Color(0.03f, 0.02f, 0.04f, 0.52f),
                NoDepthTest = false,
            };

            if (_shadowDisc == null)
            {
                _shadowDisc = new MeshInstance3D
                {
                    Name = "ShadowDisc",
                    Mesh = _sharedShadowMesh,
                    MaterialOverride = _sharedShadowMaterial,
                    Position = new Vector3(0.0f, 0.018f, 0.0f),
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                };
                AddChild(_shadowDisc);
            }

            _shadowDisc.Scale = new Vector3(_shadowBaseRadius, 1.0f, _shadowBaseRadius);
            _shadowDisc.Visible = true;
        }
        else if (_shadowDisc != null)
        {
            _shadowDisc.Visible = false;
        }

        if (playerRingColor.HasValue && _shadowBaseRadius > 0.001f)
        {
            _sharedPlayerRingMesh ??= new TorusMesh
            {
                InnerRadius = 0.88f,
                OuterRadius = 1.04f,
                Rings = 32,
                RingSegments = 12,
            };

            if (_playerRing == null)
            {
                _playerRing = new MeshInstance3D
                {
                    Name = "PlayerRing",
                    Mesh = _sharedPlayerRingMesh,
                    Position = new Vector3(0.0f, 0.032f, 0.0f),
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                };
                AddChild(_playerRing);
            }

            _playerRing.MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                AlbedoColor = playerRingColor.Value,
            };
            float ringScale = _shadowBaseRadius * 1.08f;
            _playerRing.Scale = new Vector3(ringScale, 0.25f, ringScale);
            _playerRing.Visible = true;
        }
        else if (_playerRing != null)
        {
            _playerRing.Visible = false;
        }
    }

    private void ClearLoadedModels()
    {
        _materials.Clear();
        _weaponAttachments.Clear();

        if (_primaryModelRoot != null)
        {
            _primaryModelRoot.QueueFree();
            _primaryModelRoot = null;
        }

        if (_stoneModelRoot != null)
        {
            _stoneModelRoot.QueueFree();
            _stoneModelRoot = null;
        }

        _animPlayer = null;
        _stoneAnimPlayer = null;
    }

    private static Node3D? InstantiateGlb(string resPath, string nodeName)
    {
        if (string.IsNullOrEmpty(resPath))
        {
            return null;
        }

        // Fast path: Godot-imported PackedScene
        if (SceneCache.TryGetValue(resPath, out PackedScene? cached) && cached != null)
        {
            Node inst = cached.Instantiate();
            if (inst is Node3D n3d)
            {
                n3d.Name = nodeName;
                return n3d;
            }
            inst.QueueFree();
        }

        if (ResourceLoader.Exists(resPath))
        {
            PackedScene? scene = ResourceLoader.Load<PackedScene>(resPath);
            if (scene != null)
            {
                SceneCache[resPath] = scene;
                Node inst = scene.Instantiate();
                if (inst is Node3D n3d)
                {
                    n3d.Name = nodeName;
                    return n3d;
                }
                inst.QueueFree();
            }
        }

        // Fallback: load raw .glb via GltfDocument if Godot hasn't imported it yet
        string globalPath = ProjectSettings.GlobalizePath(resPath);
        if (System.IO.File.Exists(globalPath))
        {
            var doc = new GltfDocument();
            var state = new GltfState();
            Error err = doc.AppendFromFile(globalPath, state);
            if (err == Error.Ok)
            {
                Node? generated = doc.GenerateScene(state);
                if (generated is Node3D n3d)
                {
                    n3d.Name = nodeName;
                    return n3d;
                }
                generated?.QueueFree();
            }
            else
            {
                GD.PushWarning($"Hero3DActor: GltfDocument failed to load '{resPath}' ({err}).");
            }
        }
        else
        {
            GD.PushWarning($"Hero3DActor: Model file not found at '{resPath}'.");
        }

        return null;
    }

    private static T? FindFirstChildOfType<T>(Node root) where T : Node
    {
        if (root is T match)
        {
            return match;
        }

        foreach (Node child in root.GetChildren())
        {
            T? found = FindFirstChildOfType<T>(child);
            if (found != null)
            {
                return found;
            }
        }

        return null;
    }
}
