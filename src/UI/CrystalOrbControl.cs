using System;
using Godot;

namespace ArcaneGuantlet.UI;

/// <summary>
/// Diablo-style animated crystal orb gauge used in the bottom HUD for
/// Health (red), Magic (blue), and Stamina (green).
/// </summary>
public partial class CrystalOrbControl : Control
{
    private const string OrbShaderPath = "res://assets/shaders/crystal_orb.gdshader";

    private static readonly StringName ParamFillRatio = new("fill_ratio");
    private static readonly StringName ParamWarningPulse = new("warning_pulse");
    private static readonly StringName ParamIsInactive = new("is_inactive");
    private static readonly StringName ThemeFontColor = new("font_color");

    private static Shader? _cachedShader;

    private ColorRect? _orbSurface;
    private ShaderMaterial? _orbMaterial;
    private Label? _valueLabel;
    private Label? _tagLabel;

    private float _targetFillRatio = 1.0f;
    private float _displayedFillRatio = 1.0f;
    private float _warningPulse;
    private bool _isInactive;
    private bool _isBuilt;
    private int _lastDisplayedInt = int.MinValue;
    private string? _lastDisplayText;
    private Color _lastLabelColor = new(float.NaN, float.NaN, float.NaN, float.NaN);

    private string _shortTag = "HP";
    private Color _liquidColor = new(0.84f, 0.14f, 0.18f, 1.0f);
    private Color _deepColor = new(0.28f, 0.03f, 0.06f, 1.0f);
    private Color _highlightColor = new(1.00f, 0.54f, 0.48f, 1.0f);
    private Color _bezelColor = new(0.70f, 0.54f, 0.25f, 1.0f);
    private float _timeOffset;

    public float FillRatio => _targetFillRatio;

    public override void _Ready()
    {
        EnsureBuilt();
    }

    public override void _Process(double delta)
    {
        if (!_isBuilt)
        {
            return;
        }

        float dt = delta > 0.0 && double.IsFinite(delta) ? (float)Math.Min(delta, 0.25) : 0.0f;
        if (MathF.Abs(_displayedFillRatio - _targetFillRatio) > 0.0005f)
        {
            float blend = 1.0f - MathF.Exp(-10.0f * dt);
            _displayedFillRatio = Mathf.Lerp(_displayedFillRatio, _targetFillRatio, blend);
            _orbMaterial?.SetShaderParameter(ParamFillRatio, _displayedFillRatio);
        }
    }

    public void ConfigureTheme(
        string shortTag,
        Color liquidColor,
        Color deepColor,
        Color highlightColor,
        Color bezelColor,
        float timeOffset = 0.0f)
    {
        _shortTag = shortTag;
        _liquidColor = liquidColor;
        _deepColor = deepColor;
        _highlightColor = highlightColor;
        _bezelColor = bezelColor;
        _timeOffset = timeOffset;

        EnsureBuilt();
        ApplyThemeParameters();
    }

    public void SetOrbDiameter(float diameterPx)
    {
        float clamped = Mathf.Clamp(Mathf.Round(diameterPx), 62.0f, 132.0f);
        CustomMinimumSize = new Vector2(clamped, clamped);

        if (_valueLabel != null && _tagLabel != null)
        {
            int valueFont = Mathf.Clamp((int)Mathf.Round(clamped * 0.22f), 14, 26);
            int tagFont = Mathf.Clamp((int)Mathf.Round(clamped * 0.12f), 9, 14);
            _valueLabel.AddThemeFontSizeOverride("font_size", valueFont);
            _tagLabel.AddThemeFontSizeOverride("font_size", tagFont);
        }
    }

    public void SetValue(float current, float max, string? displayText = null, bool snap = false)
    {
        EnsureBuilt();

        float safeMax = MathF.Max(0.0001f, max);
        float clampedCurrent = MathF.Max(0.0f, current);
        _targetFillRatio = Mathf.Clamp(clampedCurrent / safeMax, 0.0f, 1.0f);

        if (snap)
        {
            _displayedFillRatio = _targetFillRatio;
            _orbMaterial?.SetShaderParameter(ParamFillRatio, _displayedFillRatio);
        }

        if (_valueLabel != null)
        {
            if (displayText != null)
            {
                if (!string.Equals(_lastDisplayText, displayText, StringComparison.Ordinal))
                {
                    _lastDisplayText = displayText;
                    _lastDisplayedInt = int.MinValue;
                    _valueLabel.Text = displayText;
                }
            }
            else
            {
                int rounded = (int)MathF.Round(clampedCurrent);
                if (rounded != _lastDisplayedInt || _lastDisplayText != null)
                {
                    _lastDisplayedInt = rounded;
                    _lastDisplayText = null;
                    _valueLabel.Text = rounded.ToString();
                }
            }
        }
    }

    public void SetValueLabelColor(Color color)
    {
        EnsureBuilt();
        if (_lastLabelColor.IsEqualApprox(color))
        {
            return;
        }

        _lastLabelColor = color;
        _valueLabel?.AddThemeColorOverride(ThemeFontColor, color);
    }

    public void SetWarningPulse(float intensity)
    {
        EnsureBuilt();
        float clamped = Mathf.Clamp(intensity, 0.0f, 1.0f);
        if (MathF.Abs(clamped - _warningPulse) > 0.001f)
        {
            _warningPulse = clamped;
            _orbMaterial?.SetShaderParameter(ParamWarningPulse, _warningPulse);
        }
    }

    public void SetInactive(bool inactive)
    {
        EnsureBuilt();
        if (_isInactive != inactive)
        {
            _isInactive = inactive;
            _orbMaterial?.SetShaderParameter(ParamIsInactive, inactive ? 1.0f : 0.0f);
        }
    }

    private void EnsureBuilt()
    {
        if (_isBuilt)
        {
            return;
        }

        MouseFilter = MouseFilterEnum.Ignore;
        SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        SizeFlagsVertical = SizeFlags.ShrinkCenter;
        CustomMinimumSize = new Vector2(88.0f, 88.0f);

        _orbSurface = new ColorRect
        {
            Name = "OrbSurface",
            MouseFilter = MouseFilterEnum.Ignore,
            Color = Colors.White,
        };
        _orbSurface.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        Shader? shader = LoadOrbShader();
        if (shader != null)
        {
            _orbMaterial = new ShaderMaterial { Shader = shader };
            _orbSurface.Material = _orbMaterial;
        }
        else
        {
            _orbSurface.Color = _liquidColor;
        }

        AddChild(_orbSurface);

        VBoxContainer labelStack = new()
        {
            Name = "OrbLabels",
            MouseFilter = MouseFilterEnum.Ignore,
            Alignment = BoxContainer.AlignmentMode.Center,
        };
        labelStack.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        labelStack.AddThemeConstantOverride("separation", -2);
        AddChild(labelStack);

        _valueLabel = new Label
        {
            Name = "ValueLabel",
            Text = "100",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _valueLabel.AddThemeFontSizeOverride("font_size", 19);
        _valueLabel.AddThemeColorOverride("font_color", new Color(0.97f, 0.95f, 0.90f, 1.0f));
        _valueLabel.AddThemeColorOverride("font_outline_color", new Color(0.02f, 0.01f, 0.03f, 0.98f));
        _valueLabel.AddThemeConstantOverride("outline_size", 4);
        labelStack.AddChild(_valueLabel);

        _tagLabel = new Label
        {
            Name = "TagLabel",
            Text = _shortTag,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _tagLabel.AddThemeFontSizeOverride("font_size", 10);
        _tagLabel.AddThemeColorOverride("font_color", new Color(0.92f, 0.82f, 0.56f, 0.92f));
        _tagLabel.AddThemeColorOverride("font_outline_color", new Color(0.02f, 0.01f, 0.03f, 0.96f));
        _tagLabel.AddThemeConstantOverride("outline_size", 3);
        labelStack.AddChild(_tagLabel);

        _isBuilt = true;
        ApplyThemeParameters();
    }

    private void ApplyThemeParameters()
    {
        if (_tagLabel != null)
        {
            _tagLabel.Text = _shortTag;
        }

        if (_orbMaterial != null)
        {
            _orbMaterial.SetShaderParameter("fill_ratio", _displayedFillRatio);
            _orbMaterial.SetShaderParameter("liquid_color", _liquidColor);
            _orbMaterial.SetShaderParameter("liquid_deep_color", _deepColor);
            _orbMaterial.SetShaderParameter("liquid_highlight_color", _highlightColor);
            _orbMaterial.SetShaderParameter("bezel_color", _bezelColor);
            _orbMaterial.SetShaderParameter("warning_pulse", _warningPulse);
            _orbMaterial.SetShaderParameter("time_offset", _timeOffset);
            _orbMaterial.SetShaderParameter("is_inactive", _isInactive ? 1.0f : 0.0f);
        }
    }

    private static Shader? LoadOrbShader()
    {
        if (_cachedShader != null)
        {
            return _cachedShader;
        }

        if (ResourceLoader.Exists(OrbShaderPath))
        {
            _cachedShader = GD.Load<Shader>(OrbShaderPath);
        }

        return _cachedShader;
    }
}
