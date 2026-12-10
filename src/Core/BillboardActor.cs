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

    private MeshInstance3D? _spriteMesh;
    private QuadMesh? _quadMesh;
    private ShaderMaterial? _shaderMaterial;
    private MeshInstance3D? _shadowDisc;
    private MeshInstance3D? _playerRing;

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
        _shaderMaterial.SetShaderParameter(ParamFlashAmount, normalized);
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
    /// Triggers a bright warm-white impact flash that decays smoothly over duration seconds.
    /// </summary>
    public void TriggerHitFlash(float duration = 0.12f)
    {
        _hitFlashDuration = Mathf.Max(0.001f, duration);
        _hitFlashRemaining = _hitFlashDuration;
        _shaderMaterial?.SetShaderParameter(ParamFlashAmount, 1.0f);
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
        _tierScaleMultiplier = Mathf.Max(0.1f, scaleMultiplier);
        _tintColor = tintColor;
        if (rimColor.HasValue)
        {
            _tierRimColor = rimColor.Value;
        }

        _tierRimAmount = Mathf.Clamp(rimAmount, 0f, 1f);

        if (_shaderMaterial != null)
        {
            _shaderMaterial.SetShaderParameter(ParamTintColor, _tintColor);
            _shaderMaterial.SetShaderParameter(ParamTierRimColor, _tierRimColor);
            _shaderMaterial.SetShaderParameter(ParamTierRimAmount, _tierRimAmount);
        }

        ApplySpriteTransform();
    }

    public void SetBloodrage(float amount)
    {
        _bloodrageAmount = Mathf.Clamp(amount, 0f, 1f);
        _shaderMaterial?.SetShaderParameter(ParamBloodrageAmount, _bloodrageAmount);
    }

    public void SetPetrify(float amount)
    {
        _petrifyAmount = Mathf.Clamp(amount, 0f, 1f);
        _shaderMaterial?.SetShaderParameter(ParamPetrifyAmount, _petrifyAmount);
    }

    public void SetVenom(float amount)
    {
        _venomAmount = Mathf.Clamp(amount, 0f, 1f);
        _shaderMaterial?.SetShaderParameter(ParamVenomAmount, _venomAmount);
    }

    public void SetShadowstep(float amount)
    {
        _shadowstepAmount = Mathf.Clamp(amount, 0f, 1f);
        _shaderMaterial?.SetShaderParameter(ParamShadowstepAmount, _shadowstepAmount);
    }

    public void SetInvisShimmer(float amount)
    {
        _invisShimmer = Mathf.Clamp(amount, 0f, 1f);
        _shaderMaterial?.SetShaderParameter(ParamInvisShimmer, _invisShimmer);
    }

    /// <summary>
    /// Sets the death flash amount directly (cancelling any active hit-flash countdown).
    /// </summary>
    public void SetFlashAmount(float amount)
    {
        _hitFlashRemaining = 0f;
        _shaderMaterial?.SetShaderParameter(ParamFlashAmount, Mathf.Clamp(amount, 0f, 1f));
    }

    /// <summary>
    /// Tilts the billboard sprite in the camera-facing plane around its feet pivot (in radians).
    /// </summary>
    public void SetDeathTilt(float radians)
    {
        _deathTilt = radians;
        _shaderMaterial?.SetShaderParameter(ParamDeathTilt, _deathTilt);
    }

    /// <summary>
    /// Sets an additional vertical offset on the sprite quad while keeping the ground shadow anchored.
    /// </summary>
    public void SetDeathOffsetY(float offsetY)
    {
        _deathOffsetY = offsetY;
        ApplySpriteTransform();
    }

    /// <summary>
    /// Drives the procedural death dissolve shader (style: 0 = ash/ember, 1 = spectral vaporize, 2 = arcane shatter).
    /// </summary>
    public void SetDeathDissolve(float amount, Color edgeColor, float seed, int style = 0)
    {
        _dissolveAmount = Mathf.Clamp(amount, 0f, 1f);
        _dissolveEdgeColor = edgeColor;
        _dissolveSeed = seed;
        _dissolveStyle = style;

        if (_shaderMaterial != null)
        {
            _shaderMaterial.SetShaderParameter(ParamDissolveAmount, _dissolveAmount);
            _shaderMaterial.SetShaderParameter(ParamDissolveEdgeColor, _dissolveEdgeColor);
            _shaderMaterial.SetShaderParameter(ParamDissolveSeed, _dissolveSeed);
            _shaderMaterial.SetShaderParameter(ParamDissolveStyle, _dissolveStyle);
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
        _shadowDisc.Scale = new Vector3(clampedScale, 1.0f, clampedScale);
        if (_shadowDisc.MaterialOverride is StandardMaterial3D mat)
        {
            mat.AlbedoColor = new Color(0.0f, 0.0f, 0.0f, 0.52f * clampedAlpha);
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

        _spriteMesh.Position = new Vector3(0f, _walkOffsetY + _deathOffsetY, 0f);
        _spriteMesh.Scale = new Vector3(
            _walkAnimScale.X * _manualSquashStretch.X * _tierScaleMultiplier,
            _walkAnimScale.Y * _manualSquashStretch.Y * _tierScaleMultiplier,
            _walkAnimScale.Z * _manualSquashStretch.Z * _tierScaleMultiplier);
    }

    private static ShaderMaterial CreateCharacterShaderMaterial()
    {
        Shader? shader = ResourceLoader.Load<Shader>(CharacterShaderPath);
        if (shader == null)
        {
            GD.PushWarning($"BillboardActor: Could not load shader at '{CharacterShaderPath}'.");
        }

        var mat = new ShaderMaterial
        {
            Shader = shader,
        };
        mat.SetShaderParameter(ParamTintColor, Colors.White);
        mat.SetShaderParameter(ParamFlashAmount, 0.0f);
        mat.SetShaderParameter(ParamPetrifyAmount, 0.0f);
        mat.SetShaderParameter(ParamVenomAmount, 0.0f);
        mat.SetShaderParameter(ParamBloodrageAmount, 0.0f);
        mat.SetShaderParameter(ParamShadowstepAmount, 0.0f);
        mat.SetShaderParameter(ParamInvisShimmer, 0.0f);
        mat.SetShaderParameter(ParamTierRimColor, Colors.White);
        mat.SetShaderParameter(ParamTierRimAmount, 0.0f);
        mat.SetShaderParameter(ParamFlipH, 0.0f);
        mat.SetShaderParameter(ParamDeathTilt, 0.0f);
        mat.SetShaderParameter(ParamDissolveAmount, 0.0f);
        mat.SetShaderParameter(ParamDissolveEdgeColor, new Color(1.0f, 0.72f, 0.32f, 1.0f));
        mat.SetShaderParameter(ParamDissolveSeed, 0.0f);
        mat.SetShaderParameter(ParamDissolveStyle, 0.0f);
        return mat;
    }

    private static MeshInstance3D CreateShadowDisc(float radius)
    {
        var disc = new CylinderMesh
        {
            TopRadius = radius,
            BottomRadius = radius,
            Height = 0.02f,
            RadialSegments = 16,
        };

        var mat = new StandardMaterial3D
        {
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = new Color(0.0f, 0.0f, 0.0f, 0.52f),
            RenderPriority = 0,
        };

        return new MeshInstance3D
        {
            Name = "ShadowDisc",
            Mesh = disc,
            MaterialOverride = mat,
            Position = new Vector3(0f, 0.025f, 0f),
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
        if (_shadowDisc.Mesh is CylinderMesh disc)
        {
            disc.TopRadius = radius;
            disc.BottomRadius = radius;
        }
    }

    private static MeshInstance3D CreatePlayerRing(float radius, Color ringColor)
    {
        var torus = new TorusMesh
        {
            InnerRadius = radius * 0.82f,
            OuterRadius = radius,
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
            Mesh = torus,
            MaterialOverride = mat,
            Position = new Vector3(0f, 0.028f, 0f),
            Scale = new Vector3(1.0f, 0.12f, 1.0f),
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
        if (_playerRing.Mesh is TorusMesh torus)
        {
            torus.InnerRadius = radius * 0.82f;
            torus.OuterRadius = radius;
        }

        if (_playerRing.MaterialOverride is StandardMaterial3D mat)
        {
            mat.AlbedoColor = playerRingColor.Value;
        }
    }
}
