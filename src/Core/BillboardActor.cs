using Godot;

namespace ArcaneGuantlet.Core;

/// <summary>
/// Four cardinal screen-space facing directions for 2.5D billboard characters.
/// In world XZ / sim XY: East = +X, West = -X, South = +Y/+Z (toward camera), North = -Y/-Z (away).
/// </summary>
public enum CardinalDirection : byte
{
    South = 0,
    North = 1,
    East = 2,
    West = 3,
}

/// <summary>
/// Purely visual 2.5D character/enemy actor: Y-billboard cutout quad with dark-fantasy shader,
/// grounded shadow disc, optional player identity ring, procedural walk/squash animation,
/// and shader-driven status effects (hit-flash, tier rim/tint, Bloodrage, Petrify, Venom,
/// Shadowstep, and Cultist Shade shimmer). Contains no simulation or gameplay state.
/// </summary>
public partial class BillboardActor : Node3D
{
    public const string CharacterShaderPath = "res://assets/shaders/character_25d.gdshader";

    private static readonly StringName ParamAlbedoTex = new("albedo_tex");
    private static readonly StringName ParamTintColor = new("tint_color");
    private static readonly StringName ParamFlashAmount = new("flash_amount");
    private static readonly StringName ParamPetrifyAmount = new("petrify_amount");
    private static readonly StringName ParamVenomAmount = new("venom_amount");
    private static readonly StringName ParamBloodrageAmount = new("bloodrage_amount");
    private static readonly StringName ParamShadowstepAmount = new("shadowstep_amount");
    private static readonly StringName ParamInvisShimmer = new("invis_shimmer");
    private static readonly StringName ParamTierRimColor = new("tier_rim_color");
    private static readonly StringName ParamTierRimAmount = new("tier_rim_amount");
    private static readonly StringName ParamFlipH = new("flip_h");
    private static readonly StringName ParamDeathTilt = new("death_tilt");
    private static readonly StringName ParamDissolveAmount = new("dissolve_amount");
    private static readonly StringName ParamDissolveEdgeColor = new("dissolve_edge_color");
    private static readonly StringName ParamDissolveSeed = new("dissolve_seed");
    private static readonly StringName ParamDissolveStyle = new("dissolve_style");

    private static Shader? _cachedCharacterShader;
    private static CylinderMesh? _sharedShadowMesh;
    private static StandardMaterial3D? _sharedShadowMaterial;
    private static TorusMesh? _sharedPlayerRingMesh;

    private MeshInstance3D? _spriteMesh;
    private QuadMesh? _quadMesh;
    private ShaderMaterial? _shaderMaterial;
    private MeshInstance3D? _shadowDisc;
    private MeshInstance3D? _playerRing;
    private float _shadowBaseRadius = 0.75f;
    private bool _shadowUsingUniqueMat;
    private Texture2D? _currentTexture;
    private Vector3 _lastAppliedSpritePos = new(float.NaN, float.NaN, float.NaN);
    private Vector3 _lastAppliedSpriteScale = new(float.NaN, float.NaN, float.NaN);
    private float _lastAppliedFlash = -1.0f;

    private bool _initialized;
    private float _heightUnits = 2.25f;
    private float _tierScaleMultiplier = 1.0f;
    private Vector3 _manualSquashStretch = Vector3.One;
    private Vector3 _walkAnimScale = Vector3.One;
    private float _walkOffsetY;
    private float _deathOffsetY;
    private float _hitFlashRemaining;
    private float _hitFlashDuration = 0.12f;

    private Color _tintColor = Colors.White;
    private Color _tierRimColor = Colors.White;
    private float _tierRimAmount;
    private float _bloodrageAmount;
    private float _petrifyAmount;
    private float _venomAmount;
    private float _shadowstepAmount;
    private float _invisShimmer;
    private float _deathTilt;
    private float _dissolveAmount;
    private Color _dissolveEdgeColor = new(1.0f, 0.72f, 0.32f, 1.0f);
    private float _dissolveSeed;
    private float _dissolveStyle;

    public MeshInstance3D? SpriteMesh => _spriteMesh;
    public ShaderMaterial? ShaderMaterial => _shaderMaterial;
    public float HeightUnits => _heightUnits;
    public bool IsFlippedH { get; private set; }

    public override void _Process(double delta)
    {
        if (_hitFlashRemaining <= 0f || _shaderMaterial == null)
        {
            return;
        }

        _hitFlashRemaining = Mathf.Max(0f, _hitFlashRemaining - (float)delta);
        float normalized = _hitFlashDuration > 0.0001f
            ? Mathf.Clamp(_hitFlashRemaining / _hitFlashDuration, 0f, 1f)
            : 0f;
        if (Mathf.Abs(normalized - _lastAppliedFlash) > 0.001f)
        {
            _lastAppliedFlash = normalized;
            _shaderMaterial.SetShaderParameter(ParamFlashAmount, normalized);
        }
    }

    /// <summary>
    /// Resets transient animation/status/death state when recycling a pooled <see cref="BillboardActor"/>.
    /// </summary>
    public void ResetForPool(
        Texture2D? texture,
        float heightUnits,
        float shadowRadius,
        Color? playerRingColor = null)
    {
        _tierScaleMultiplier = 1.0f;
        _manualSquashStretch = Vector3.One;
        _walkAnimScale = Vector3.One;
        _walkOffsetY = 0f;
        _deathOffsetY = 0f;
        _hitFlashRemaining = 0f;
        _hitFlashDuration = 0.12f;
        _tintColor = Colors.White;
        _tierRimColor = Colors.White;
        _tierRimAmount = 0f;
        _bloodrageAmount = 0f;
        _petrifyAmount = 0f;
        _venomAmount = 0f;
        _shadowstepAmount = 0f;
        _invisShimmer = 0f;
        _deathTilt = 0f;
        _dissolveAmount = 0f;
        _dissolveEdgeColor = new Color(1.0f, 0.72f, 0.32f, 1.0f);
        _dissolveSeed = 0f;
        _dissolveStyle = 0f;
        IsFlippedH = false;
        _lastAppliedFlash = -1.0f;
        _lastAppliedSpritePos = new Vector3(float.NaN, float.NaN, float.NaN);
        _lastAppliedSpriteScale = new Vector3(float.NaN, float.NaN, float.NaN);
        _currentTexture = null;

        if (_shadowDisc != null && _shadowUsingUniqueMat && _sharedShadowMaterial != null)
        {
            _shadowDisc.MaterialOverride = _sharedShadowMaterial;
            _shadowUsingUniqueMat = false;
        }

        Initialize(texture, heightUnits, shadowRadius, playerRingColor);
    }

    /// <summary>
    /// Builds the 2.5D cutout quad, grounded shadow disc, and optional player-color ring.
    /// Safe to call once; subsequent calls update dimensions and visuals without duplicating nodes.
    /// </summary>
    public void Initialize(
        Texture2D? texture,
        float heightUnits = 2.25f,
        float shadowRadius = 0.75f,
        Color? playerRingColor = null)
    {
        _heightUnits = Mathf.Max(0.1f, heightUnits);
        float safeShadowRadius = Mathf.Max(0.0f, shadowRadius);
        float ringRadius = (safeShadowRadius > 0.001f ? safeShadowRadius : 0.55f) + 0.11f;

        if (!_initialized)
        {
            _shadowBaseRadius = safeShadowRadius;
            if (safeShadowRadius > 0.001f)
            {
                _shadowDisc = CreateShadowDisc(safeShadowRadius);
                AddChild(_shadowDisc);
            }

            if (playerRingColor.HasValue)
            {
                _playerRing = CreatePlayerRing(ringRadius, playerRingColor.Value);
                AddChild(_playerRing);
            }

            _quadMesh = new QuadMesh();
            _shaderMaterial = CreateCharacterShaderMaterial();

            _spriteMesh = new MeshInstance3D
            {
                Name = "SpriteQuad",
                Mesh = _quadMesh,
                MaterialOverride = _shaderMaterial,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            AddChild(_spriteMesh);

            _initialized = true;
        }
        else
        {
            _shadowBaseRadius = safeShadowRadius;
            UpdateShadowDisc(safeShadowRadius);
            UpdatePlayerRing(ringRadius, playerRingColor);
        }

        SetTexture(texture);
        ApplyAllShaderParameters();
        ApplySpriteTransform();
    }

    /// <summary>
    /// Updates the sprite texture and recalculates the billboard quad's aspect ratio.
    /// </summary>
    public void SetTexture(Texture2D? texture)
    {
        if (_quadMesh == null || _shaderMaterial == null)
        {
            return;
        }

        if (ReferenceEquals(texture, _currentTexture) && texture != null)
        {
            return;
        }

        _currentTexture = texture;
        float aspect = 1.0f;
        if (texture != null)
        {
            float height = Mathf.Max(1.0f, texture.GetHeight());
            aspect = texture.GetWidth() / height;
            _shaderMaterial.SetShaderParameter(ParamAlbedoTex, texture);
        }

        _quadMesh.Size = new Vector2(_heightUnits * aspect, _heightUnits);
        _quadMesh.CenterOffset = new Vector3(0f, _heightUnits * 0.5f, 0f);
    }

    public void SetFlipH(bool flipH)
    {
        if (IsFlippedH == flipH)
        {
            return;
        }

        IsFlippedH = flipH;
        _shaderMaterial?.SetShaderParameter(ParamFlipH, flipH ? 1.0f : 0.0f);
    }

    /// <summary>
    /// Updates horizontal facing only when |dx| > 0.01 to avoid flickering on tiny inputs.
    /// </summary>
    public void SetFacingFromX(float dx)
    {
        if (Mathf.Abs(dx) > 0.01f)
        {
            SetFlipH(dx < 0f);
        }
    }

    /// <summary>
    /// Resolves a 2D aim/movement direction into one of the 4 cardinal directions
    /// (North = -Y, South = +Y, East = +X, West = -X) with diagonal hysteresis so
    /// aiming near 45 degrees does not flicker between adjacent facings.
    /// </summary>
    public static CardinalDirection ResolveCardinalDirection(Vector2 direction, CardinalDirection current)
    {
        if (direction.LengthSquared() < 0.0001f)
        {
            return current;
        }

        const float axisHysteresis = 1.12f;
        float ax = Mathf.Abs(direction.X);
        float ay = Mathf.Abs(direction.Y);

        bool currentlyHorizontal = current == CardinalDirection.East || current == CardinalDirection.West;
        bool preferHorizontal = currentlyHorizontal
            ? ay <= ax * axisHysteresis
            : ax > ay * axisHysteresis;

        if (preferHorizontal)
        {
            return direction.X < 0.0f ? CardinalDirection.West : CardinalDirection.East;
        }

        return direction.Y < 0.0f ? CardinalDirection.North : CardinalDirection.South;
    }

    /// <summary>
    /// Sets a multiplicative squash-and-stretch scale (e.g., for attack lunges or impacts).
    /// Pass Vector3.One to clear.
    /// </summary>
    public void SetSquashStretch(Vector3 scale)
    {
        if (_manualSquashStretch.IsEqualApprox(scale))
        {
            return;
        }

        _manualSquashStretch = scale;
        ApplySpriteTransform();
    }

    /// <summary>
    /// Applies procedural dark-fantasy walk hop and idle breathing squash-and-stretch.
    /// When <paramref name="hasWalkFrames"/> is true, uses a subtler grounded bob so
    /// sprite-frame leg strides read cleanly without excessive bouncing.
    /// </summary>
    public void UpdateWalkAnimation(float walkTime, bool isMoving, float delta, bool hasWalkFrames = false)
    {
        if (isMoving)
        {
            float hop = Mathf.Abs(Mathf.Sin(walkTime));
            float hopHeight = hasWalkFrames ? 0.06f : 0.22f;
            float stretchAmt = hasWalkFrames ? 0.025f : 0.10f;
            float squashAmt = hasWalkFrames ? 0.015f : 0.06f;
            float stretch = 1.0f + hop * stretchAmt;
            float squash = 1.0f - hop * squashAmt;
            _walkOffsetY = hop * hopHeight;
            _walkAnimScale = new Vector3(squash, stretch, 1.0f);
        }
        else
        {
            float decay = 1.0f - Mathf.Exp(-14.0f * Mathf.Max(0f, delta));
            _walkOffsetY = Mathf.Lerp(_walkOffsetY, 0f, decay);
            float breath = Mathf.Sin(walkTime) * 0.025f;
            _walkAnimScale = new Vector3(1.0f - breath, 1.0f + breath, 1.0f);
        }

        ApplySpriteTransform();
    }

    /// <summary>
    /// Applies continuous elevated hover-bob and subtle wing-beat squash for always-flying heroes (e.g. Mythic).
    /// Keeps the sprite hovering above the ground shadow disc while gently pulsing the shadow scale.
    /// </summary>
    public void UpdateFlightAnimation(float walkTime, bool isMoving, float hoverHeightUnits, float delta)
    {
        float bobAmp = isMoving ? 0.08f : 0.11f;
        float bob = Mathf.Sin(walkTime) * bobAmp;
        float targetY = Mathf.Max(0.0f, hoverHeightUnits) + bob;
        float blend = 1.0f - Mathf.Exp(-18.0f * Mathf.Max(0f, delta));
        _walkOffsetY = Mathf.Lerp(_walkOffsetY, targetY, blend);

        float beat = Mathf.Cos(walkTime) * (isMoving ? 0.03f : 0.02f);
        _walkAnimScale = new Vector3(1.0f + beat, 1.0f - beat * 0.7f, 1.0f);

        if (_shadowDisc != null)
        {
            float shadowScale = Mathf.Clamp(1.0f - (_walkOffsetY * 0.22f), 0.72f, 1.0f);
            _shadowDisc.Scale = new Vector3(_shadowBaseRadius * shadowScale, 1.0f, _shadowBaseRadius * shadowScale);
        }

        ApplySpriteTransform();
    }

    /// <summary>
    /// Triggers a bright warm-white impact flash that decays smoothly over duration seconds.
    /// </summary>
    public void TriggerHitFlash(float duration = 0.12f)
    {
        _hitFlashDuration = Mathf.Max(0.001f, duration);
        _hitFlashRemaining = _hitFlashDuration;
        if (Mathf.Abs(1.0f - _lastAppliedFlash) > 0.001f)
        {
            _lastAppliedFlash = 1.0f;
            _shaderMaterial?.SetShaderParameter(ParamFlashAmount, 1.0f);
        }
    }

    /// <summary>
    /// Configures enemy tier tint, scale multiplier, and optional silhouette rim accent.
    /// </summary>
    public void SetTierVisuals(
        Color tintColor,
        float scaleMultiplier = 1.0f,
        Color? rimColor = null,
        float rimAmount = 0.0f)
    {
        float nextScale = Mathf.Max(0.1f, scaleMultiplier);
        Color nextRimColor = rimColor ?? _tierRimColor;
        float nextRimAmount = Mathf.Clamp(rimAmount, 0f, 1f);

        bool scaleChanged = Mathf.Abs(nextScale - _tierScaleMultiplier) > 0.0005f;
        bool tintChanged = !tintColor.IsEqualApprox(_tintColor);
        bool rimColorChanged = !nextRimColor.IsEqualApprox(_tierRimColor);
        bool rimAmountChanged = Mathf.Abs(nextRimAmount - _tierRimAmount) > 0.0005f;

        if (!scaleChanged && !tintChanged && !rimColorChanged && !rimAmountChanged)
        {
            return;
        }

        _tierScaleMultiplier = nextScale;
        _tintColor = tintColor;
        _tierRimColor = nextRimColor;
        _tierRimAmount = nextRimAmount;

        if (_shaderMaterial != null)
        {
            if (tintChanged)
            {
                _shaderMaterial.SetShaderParameter(ParamTintColor, _tintColor);
            }

            if (rimColorChanged)
            {
                _shaderMaterial.SetShaderParameter(ParamTierRimColor, _tierRimColor);
            }

            if (rimAmountChanged)
            {
                _shaderMaterial.SetShaderParameter(ParamTierRimAmount, _tierRimAmount);
            }
        }

        if (scaleChanged)
        {
            ApplySpriteTransform();
        }
    }

    public void SetBloodrage(float amount)
    {
        float clamped = Mathf.Clamp(amount, 0f, 1f);
        if (Mathf.Abs(clamped - _bloodrageAmount) < 0.0005f)
        {
            return;
        }

        _bloodrageAmount = clamped;
        _shaderMaterial?.SetShaderParameter(ParamBloodrageAmount, _bloodrageAmount);
    }

    public void SetPetrify(float amount)
    {
        float clamped = Mathf.Clamp(amount, 0f, 1f);
        if (Mathf.Abs(clamped - _petrifyAmount) < 0.0005f)
        {
            return;
        }

        _petrifyAmount = clamped;
        _shaderMaterial?.SetShaderParameter(ParamPetrifyAmount, _petrifyAmount);
    }

    public void SetVenom(float amount)
    {
        float clamped = Mathf.Clamp(amount, 0f, 1f);
        if (Mathf.Abs(clamped - _venomAmount) < 0.0005f)
        {
            return;
        }

        _venomAmount = clamped;
        _shaderMaterial?.SetShaderParameter(ParamVenomAmount, _venomAmount);
    }

    public void SetShadowstep(float amount)
    {
        float clamped = Mathf.Clamp(amount, 0f, 1f);
        if (Mathf.Abs(clamped - _shadowstepAmount) < 0.0005f)
        {
            return;
        }

        _shadowstepAmount = clamped;
        _shaderMaterial?.SetShaderParameter(ParamShadowstepAmount, _shadowstepAmount);
    }

    public void SetInvisShimmer(float amount)
    {
        float clamped = Mathf.Clamp(amount, 0f, 1f);
        if (Mathf.Abs(clamped - _invisShimmer) < 0.0005f)
        {
            return;
        }

        _invisShimmer = clamped;
        _shaderMaterial?.SetShaderParameter(ParamInvisShimmer, _invisShimmer);
    }

    /// <summary>
    /// Sets the death flash amount directly (cancelling any active hit-flash countdown).
    /// </summary>
    public void SetFlashAmount(float amount)
    {
        _hitFlashRemaining = 0f;
        float clamped = Mathf.Clamp(amount, 0f, 1f);
        if (Mathf.Abs(clamped - _lastAppliedFlash) < 0.0005f)
        {
            return;
        }

        _lastAppliedFlash = clamped;
        _shaderMaterial?.SetShaderParameter(ParamFlashAmount, clamped);
    }

    /// <summary>
    /// Tilts the billboard sprite in the camera-facing plane around its feet pivot (in radians).
    /// </summary>
    public void SetDeathTilt(float radians)
    {
        if (Mathf.Abs(radians - _deathTilt) < 0.0005f)
        {
            return;
        }

        _deathTilt = radians;
        _shaderMaterial?.SetShaderParameter(ParamDeathTilt, _deathTilt);
    }

    /// <summary>
    /// Sets an additional vertical offset on the sprite quad while keeping the ground shadow anchored.
    /// </summary>
    public void SetDeathOffsetY(float offsetY)
    {
        if (Mathf.Abs(offsetY - _deathOffsetY) < 0.0005f)
        {
            return;
        }

        _deathOffsetY = offsetY;
        ApplySpriteTransform();
    }

    /// <summary>
    /// Drives the procedural death dissolve shader (style: 0 = ash/ember, 1 = spectral vaporize, 2 = arcane shatter).
    /// </summary>
    public void SetDeathDissolve(float amount, Color edgeColor, float seed, int style = 0)
    {
        float clamped = Mathf.Clamp(amount, 0f, 1f);
        bool amtChanged = Mathf.Abs(clamped - _dissolveAmount) > 0.0005f;
        bool colorChanged = !edgeColor.IsEqualApprox(_dissolveEdgeColor);
        bool seedChanged = Mathf.Abs(seed - _dissolveSeed) > 0.0005f;
        bool styleChanged = Mathf.Abs(style - _dissolveStyle) > 0.0005f;

        if (!amtChanged && !colorChanged && !seedChanged && !styleChanged)
        {
            return;
        }

        _dissolveAmount = clamped;
        _dissolveEdgeColor = edgeColor;
        _dissolveSeed = seed;
        _dissolveStyle = style;

        if (_shaderMaterial != null)
        {
            if (amtChanged) _shaderMaterial.SetShaderParameter(ParamDissolveAmount, _dissolveAmount);
            if (colorChanged) _shaderMaterial.SetShaderParameter(ParamDissolveEdgeColor, _dissolveEdgeColor);
            if (seedChanged) _shaderMaterial.SetShaderParameter(ParamDissolveSeed, _dissolveSeed);
            if (styleChanged) _shaderMaterial.SetShaderParameter(ParamDissolveStyle, _dissolveStyle);
        }
    }

    /// <summary>
    /// Smoothly fades and scales the grounded shadow disc during death animations.
    /// </summary>
    public void SetShadowFade(float alphaMultiplier, float scaleMultiplier = 1.0f)
    {
        if (_shadowDisc == null)
        {
            return;
        }

        float clampedAlpha = Mathf.Clamp(alphaMultiplier, 0f, 1f);
        float clampedScale = Mathf.Max(0.01f, scaleMultiplier);
        _shadowDisc.Visible = clampedAlpha > 0.01f;
        float finalRadius = _shadowBaseRadius * clampedScale;
        _shadowDisc.Scale = new Vector3(finalRadius, 1.0f, finalRadius);
        if (clampedAlpha < 0.99f)
        {
            if (!_shadowUsingUniqueMat)
            {
                _shadowDisc.MaterialOverride = new StandardMaterial3D
                {
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    AlbedoColor = new Color(0.0f, 0.0f, 0.0f, 0.52f * clampedAlpha),
                    RenderPriority = 0,
                };
                _shadowUsingUniqueMat = true;
            }
            else if (_shadowDisc.MaterialOverride is StandardMaterial3D mat)
            {
                mat.AlbedoColor = new Color(0.0f, 0.0f, 0.0f, 0.52f * clampedAlpha);
            }
        }
        else if (_shadowUsingUniqueMat && _sharedShadowMaterial != null)
        {
            _shadowDisc.MaterialOverride = _sharedShadowMaterial;
            _shadowUsingUniqueMat = false;
        }
    }

    private void ApplyAllShaderParameters()
    {
        if (_shaderMaterial == null)
        {
            return;
        }

        float flashNorm = (_hitFlashRemaining > 0f && _hitFlashDuration > 0.0001f)
            ? Mathf.Clamp(_hitFlashRemaining / _hitFlashDuration, 0f, 1f)
            : 0f;
        _lastAppliedFlash = flashNorm;

        _shaderMaterial.SetShaderParameter(ParamTintColor, _tintColor);
        _shaderMaterial.SetShaderParameter(ParamFlashAmount, flashNorm);
        _shaderMaterial.SetShaderParameter(ParamPetrifyAmount, _petrifyAmount);
        _shaderMaterial.SetShaderParameter(ParamVenomAmount, _venomAmount);
        _shaderMaterial.SetShaderParameter(ParamBloodrageAmount, _bloodrageAmount);
        _shaderMaterial.SetShaderParameter(ParamShadowstepAmount, _shadowstepAmount);
        _shaderMaterial.SetShaderParameter(ParamInvisShimmer, _invisShimmer);
        _shaderMaterial.SetShaderParameter(ParamTierRimColor, _tierRimColor);
        _shaderMaterial.SetShaderParameter(ParamTierRimAmount, _tierRimAmount);
        _shaderMaterial.SetShaderParameter(ParamFlipH, IsFlippedH ? 1.0f : 0.0f);
        _shaderMaterial.SetShaderParameter(ParamDeathTilt, _deathTilt);
        _shaderMaterial.SetShaderParameter(ParamDissolveAmount, _dissolveAmount);
        _shaderMaterial.SetShaderParameter(ParamDissolveEdgeColor, _dissolveEdgeColor);
        _shaderMaterial.SetShaderParameter(ParamDissolveSeed, _dissolveSeed);
        _shaderMaterial.SetShaderParameter(ParamDissolveStyle, _dissolveStyle);
    }

    private void ApplySpriteTransform()
    {
        if (_spriteMesh == null)
        {
            return;
        }

        Vector3 nextPos = new(0f, _walkOffsetY + _deathOffsetY, 0f);
        Vector3 nextScale = new(
            _walkAnimScale.X * _manualSquashStretch.X * _tierScaleMultiplier,
            _walkAnimScale.Y * _manualSquashStretch.Y * _tierScaleMultiplier,
            _walkAnimScale.Z * _manualSquashStretch.Z * _tierScaleMultiplier);

        if (!_lastAppliedSpritePos.IsEqualApprox(nextPos))
        {
            _lastAppliedSpritePos = nextPos;
            _spriteMesh.Position = nextPos;
        }

        if (!_lastAppliedSpriteScale.IsEqualApprox(nextScale))
        {
            _lastAppliedSpriteScale = nextScale;
            _spriteMesh.Scale = nextScale;
        }
    }

    private static ShaderMaterial CreateCharacterShaderMaterial()
    {
        if (_cachedCharacterShader == null)
        {
            _cachedCharacterShader = ResourceLoader.Load<Shader>(CharacterShaderPath);
            if (_cachedCharacterShader == null)
            {
                GD.PushWarning($"BillboardActor: Could not load shader at '{CharacterShaderPath}'.");
            }
        }

        return new ShaderMaterial
        {
            Shader = _cachedCharacterShader,
        };
    }

    private static MeshInstance3D CreateShadowDisc(float radius)
    {
        _sharedShadowMesh ??= new CylinderMesh
        {
            TopRadius = 1.0f,
            BottomRadius = 1.0f,
            Height = 0.02f,
            RadialSegments = 16,
        };

        _sharedShadowMaterial ??= new StandardMaterial3D
        {
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = new Color(0.0f, 0.0f, 0.0f, 0.52f),
            RenderPriority = 0,
        };

        return new MeshInstance3D
        {
            Name = "ShadowDisc",
            Mesh = _sharedShadowMesh,
            MaterialOverride = _sharedShadowMaterial,
            Position = new Vector3(0f, 0.025f, 0f),
            Scale = new Vector3(radius, 1.0f, radius),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
    }

    private void UpdateShadowDisc(float radius)
    {
        if (radius <= 0.001f)
        {
            if (_shadowDisc != null)
            {
                _shadowDisc.Visible = false;
            }

            return;
        }

        if (_shadowDisc == null)
        {
            _shadowDisc = CreateShadowDisc(radius);
            AddChild(_shadowDisc);
            return;
        }

        _shadowDisc.Visible = true;
        _shadowDisc.Scale = new Vector3(radius, 1.0f, radius);
    }

    private static MeshInstance3D CreatePlayerRing(float radius, Color ringColor)
    {
        _sharedPlayerRingMesh ??= new TorusMesh
        {
            InnerRadius = 0.82f,
            OuterRadius = 1.0f,
            Rings = 16,
            RingSegments = 6,
        };

        var mat = new StandardMaterial3D
        {
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = ringColor,
            RenderPriority = 1,
        };

        return new MeshInstance3D
        {
            Name = "PlayerRing",
            Mesh = _sharedPlayerRingMesh,
            MaterialOverride = mat,
            Position = new Vector3(0f, 0.028f, 0f),
            Scale = new Vector3(radius, 0.12f, radius),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
    }

    private void UpdatePlayerRing(float radius, Color? playerRingColor)
    {
        if (!playerRingColor.HasValue)
        {
            if (_playerRing != null)
            {
                _playerRing.Visible = false;
            }

            return;
        }

        if (_playerRing == null)
        {
            _playerRing = CreatePlayerRing(radius, playerRingColor.Value);
            AddChild(_playerRing);
            return;
        }

        _playerRing.Visible = true;
        _playerRing.Scale = new Vector3(radius, 0.12f, radius);

        if (_playerRing.MaterialOverride is StandardMaterial3D mat)
        {
            mat.AlbedoColor = playerRingColor.Value;
        }
    }
}
