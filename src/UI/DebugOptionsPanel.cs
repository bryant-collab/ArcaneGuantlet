using System;
using Godot;

namespace ArcaneGuantlet.UI;

/// <summary>
/// Reusable debug-only options panel containing God Mode and Jump to Level controls.
/// </summary>
public partial class DebugOptionsPanel : VBoxContainer
{
    public event Action<bool>? GodModeToggled;
    public event Action<int>? JumpToLevelRequested;

    private bool _suppressUiEvents;
    private bool _godModeEnabled;
    private int _currentLevel = 1;
    private string _jumpSubtitleText = "Immediately warp to any floor number.";

    private CheckButton? _godModeToggle;
    private SpinBox? _levelSpin;
    private Label? _jumpSubtitleLabel;

    private static readonly Color PanelRecessed = new(0.075f, 0.070f, 0.098f, 0.96f);
    private static readonly Color BorderBronze = new(0.52f, 0.40f, 0.21f, 0.92f);
    private static readonly Color BorderGold = new(0.90f, 0.74f, 0.36f, 1.0f);
    private static readonly Color TextParchment = new(0.94f, 0.90f, 0.82f, 1.0f);
    private static readonly Color TextMuted = new(0.66f, 0.62f, 0.56f, 1.0f);
    private static readonly Color TextGold = new(0.94f, 0.78f, 0.42f, 1.0f);

    public override void _Ready()
    {
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        AddThemeConstantOverride("separation", 12);
        BuildUi();
    }

    public void SetJumpSubtitle(string text)
    {
        _jumpSubtitleText = text;
        if (_jumpSubtitleLabel != null)
        {
            _jumpSubtitleLabel.Text = text;
        }
    }

    public void SetGodMode(bool enabled)
    {
        _godModeEnabled = enabled;
        if (_godModeToggle == null)
        {
            return;
        }

        _suppressUiEvents = true;
        _godModeToggle.SetPressedNoSignal(enabled);
        _suppressUiEvents = false;
    }

    public void SetCurrentLevel(int level)
    {
        _currentLevel = Math.Max(1, level);
        if (_levelSpin != null)
        {
            _levelSpin.Value = _currentLevel;
        }
    }

    private void BuildUi()
    {
        Label noticeLabel = new()
        {
            Text = "Debug-only tools (visible in editor and debug builds only).",
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        noticeLabel.AddThemeFontSizeOverride("font_size", 13);
        noticeLabel.AddThemeColorOverride("font_color", TextMuted);
        AddChild(noticeLabel);

        // God Mode card
        PanelContainer godModePanel = CreateStonePanel(PanelRecessed, BorderBronze, 1, 16, 12);
        AddChild(godModePanel);

        HBoxContainer godModeRow = new()
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        godModeRow.AddThemeConstantOverride("separation", 12);
        godModePanel.AddChild(godModeRow);

        VBoxContainer godModeTextCol = new()
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        godModeTextCol.AddThemeConstantOverride("separation", 2);
        godModeRow.AddChild(godModeTextCol);

        Label godModeTitle = new() { Text = "GOD MODE" };
        godModeTitle.AddThemeFontSizeOverride("font_size", 15);
        godModeTitle.AddThemeColorOverride("font_color", TextGold);
        godModeTextCol.AddChild(godModeTitle);

        Label godModeSubtitle = new()
        {
            Text = "Invincible (no damage or health drain), infinite mana, and infinite energy.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        godModeSubtitle.AddThemeFontSizeOverride("font_size", 12);
        godModeSubtitle.AddThemeColorOverride("font_color", TextMuted);
        godModeTextCol.AddChild(godModeSubtitle);

        _godModeToggle = new CheckButton
        {
            Text = "Enabled",
            ButtonPressed = _godModeEnabled,
            MouseDefaultCursorShape = CursorShape.PointingHand,
        };
        _godModeToggle.AddThemeFontSizeOverride("font_size", 14);
        _godModeToggle.AddThemeColorOverride("font_color", TextParchment);
        _godModeToggle.Toggled += OnGodModeToggled;
        godModeRow.AddChild(_godModeToggle);

        // Jump to Level card
        PanelContainer jumpPanel = CreateStonePanel(PanelRecessed, BorderBronze, 1, 16, 12);
        AddChild(jumpPanel);

        HBoxContainer jumpRow = new()
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        jumpRow.AddThemeConstantOverride("separation", 12);
        jumpPanel.AddChild(jumpRow);

        VBoxContainer jumpTextCol = new()
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        jumpTextCol.AddThemeConstantOverride("separation", 2);
        jumpRow.AddChild(jumpTextCol);

        Label jumpTitle = new() { Text = "JUMP TO LEVEL" };
        jumpTitle.AddThemeFontSizeOverride("font_size", 15);
        jumpTitle.AddThemeColorOverride("font_color", TextGold);
        jumpTextCol.AddChild(jumpTitle);

        _jumpSubtitleLabel = new Label
        {
            Text = _jumpSubtitleText,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        _jumpSubtitleLabel.AddThemeFontSizeOverride("font_size", 12);
        _jumpSubtitleLabel.AddThemeColorOverride("font_color", TextMuted);
        jumpTextCol.AddChild(_jumpSubtitleLabel);

        _levelSpin = new SpinBox
        {
            MinValue = 1,
            MaxValue = 999,
            Step = 1,
            Rounded = true,
            Value = _currentLevel,
            CustomMinimumSize = new Vector2(105, 38),
        };
        _levelSpin.GetLineEdit().TextSubmitted += _ => TriggerLevelJump();
        jumpRow.AddChild(_levelSpin);

        Button jumpButton = CreatePrimaryButton("JUMP");
        jumpButton.CustomMinimumSize = new Vector2(110, 38);
        jumpButton.Pressed += TriggerLevelJump;
        jumpRow.AddChild(jumpButton);
    }

    private void OnGodModeToggled(bool pressed)
    {
        if (_suppressUiEvents)
        {
            return;
        }

        _godModeEnabled = pressed;
        GodModeToggled?.Invoke(pressed);
    }

    private void TriggerLevelJump()
    {
        if (!OS.IsDebugBuild() || _levelSpin == null)
        {
            return;
        }

        _levelSpin.Apply();
        int targetLevel = Math.Max(1, (int)Math.Round(_levelSpin.Value));
        JumpToLevelRequested?.Invoke(targetLevel);
    }

    private static PanelContainer CreateStonePanel(Color fill, Color border, int borderWidth, int padX, int padY)
    {
        PanelContainer panel = new();
        panel.AddThemeStyleboxOverride("panel", CreateStyleBox(fill, border, borderWidth, padX, padY));
        return panel;
    }

    private static StyleBoxFlat CreateStyleBox(Color fill, Color border, int borderWidth, int padX, int padY)
    {
        return new StyleBoxFlat
        {
            BgColor = fill,
            BorderColor = border,
            BorderWidthLeft = borderWidth,
            BorderWidthTop = borderWidth,
            BorderWidthRight = borderWidth,
            BorderWidthBottom = borderWidth,
            CornerRadiusTopLeft = 6,
            CornerRadiusTopRight = 6,
            CornerRadiusBottomLeft = 6,
            CornerRadiusBottomRight = 6,
            ContentMarginLeft = padX,
            ContentMarginRight = padX,
            ContentMarginTop = padY,
            ContentMarginBottom = padY,
        };
    }

    private static Button CreatePrimaryButton(string text)
    {
        Color normalFill = new(0.24f, 0.18f, 0.09f, 0.98f);
        Color hoverFill = new(0.34f, 0.25f, 0.12f, 1.0f);

        Button btn = new()
        {
            Text = text,
            MouseDefaultCursorShape = CursorShape.PointingHand,
        };
        btn.AddThemeFontSizeOverride("font_size", 16);
        btn.AddThemeColorOverride("font_color", TextGold);
        btn.AddThemeColorOverride("font_hover_color", Colors.White);
        btn.AddThemeStyleboxOverride("normal", CreateStyleBox(normalFill, BorderGold, 2, 16, 8));
        btn.AddThemeStyleboxOverride("hover", CreateStyleBox(hoverFill, BorderGold, 2, 16, 8));
        btn.AddThemeStyleboxOverride("pressed", CreateStyleBox(PanelRecessed, BorderGold, 2, 16, 8));
        btn.AddThemeStyleboxOverride("focus", CreateStyleBox(hoverFill, BorderGold, 2, 16, 8));
        return btn;
    }
}
