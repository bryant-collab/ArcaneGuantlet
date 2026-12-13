using System;
using ArcaneGuantlet.Core;
using Godot;

namespace ArcaneGuantlet.UI;

/// <summary>
/// In-game pause/options overlay displaying Resume, Options (Display), and Main Menu actions.
/// </summary>
public partial class PauseMenu : Control
{
    public event Action? ResumeRequested;
    public event Action? MainMenuRequested;
    public event Action<int>? DebugJumpToLevelRequested;
    public event Action<bool>? DebugGodModeToggled;

    public DisplaySettingsStore DisplaySettingsStore { get; private set; } = new();
    public bool IsOptionsOpen => _optionsCard != null && _optionsCard.Visible;

    private PanelContainer? _pauseCard;
    private PanelContainer? _optionsCard;
    private DisplayOptionsPanel? _displayOptionsPanel;
    private DebugOptionsPanel? _debugOptionsPanel;
    private Label? _titleLabel;
    private Label? _hintLabel;
    private Label? _optionsTitleLabel;
    private HBoxContainer? _optionsTabRow;
    private Button? _displayTabButton;
    private Button? _debugTabButton;
    private Button? _resumeButton;
    private Button? _optionsButton;
    private Button? _mainMenuButton;
    private Button? _optionsBackButton;
    private int _currentLevel = 1;
    private bool _isSinglePlayerPause = true;

    private static readonly Color BgOverlay = new(0.035f, 0.030f, 0.050f, 0.78f);
    private static readonly Color PanelStone = new(0.105f, 0.098f, 0.135f, 0.98f);
    private static readonly Color PanelRecessed = new(0.075f, 0.070f, 0.098f, 0.96f);
    private static readonly Color BorderBronze = new(0.52f, 0.40f, 0.21f, 0.92f);
    private static readonly Color BorderGold = new(0.90f, 0.74f, 0.36f, 1.0f);
    private static readonly Color TextParchment = new(0.94f, 0.90f, 0.82f, 1.0f);
    private static readonly Color TextMuted = new(0.66f, 0.62f, 0.56f, 1.0f);
    private static readonly Color TextGold = new(0.94f, 0.78f, 0.42f, 1.0f);

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
        BuildUi();
    }

    public void SetDisplaySettingsStore(DisplaySettingsStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        DisplaySettingsStore = store;
        _displayOptionsPanel?.SetDisplaySettingsStore(store);
    }

    public void ShowPauseMenu(string? resumeBindingSummary = null, bool isGamePaused = true, int currentLevel = 1)
    {
        _isSinglePlayerPause = isGamePaused;
        _currentLevel = Math.Max(1, currentLevel);
        if (_titleLabel != null)
        {
            _titleLabel.Text = isGamePaused ? "PAUSED" : "MENU";
        }

        if (_hintLabel != null)
        {
            bool hasBinding = !string.IsNullOrWhiteSpace(resumeBindingSummary)
                && !string.Equals(resumeBindingSummary, "Unbound", StringComparison.OrdinalIgnoreCase);

            if (isGamePaused)
            {
                _hintLabel.Text = hasBinding
                    ? $"Press {resumeBindingSummary} to resume"
                    : "Game paused";
            }
            else
            {
                _hintLabel.Text = hasBinding
                    ? $"Game still running — press {resumeBindingSummary} to close"
                    : "Game still running in multiplayer";
            }
        }

        if (_optionsBackButton != null)
        {
            _optionsBackButton.Text = isGamePaused ? "BACK TO PAUSE MENU" : "BACK TO MENU";
        }

        if (_pauseCard != null) _pauseCard.Visible = true;
        if (_optionsCard != null) _optionsCard.Visible = false;
        Visible = true;
        _resumeButton?.GrabFocus();
    }

    public void SetDebugGodMode(bool enabled)
    {
        _debugOptionsPanel?.SetGodMode(enabled);
    }

    public void ShowOptions()
    {
        _displayOptionsPanel?.SyncFromStore();
        _debugOptionsPanel?.SetCurrentLevel(_currentLevel);
        bool showDebugTab = OS.IsDebugBuild() && _isSinglePlayerPause;
        if (_optionsTabRow != null)
        {
            _optionsTabRow.Visible = showDebugTab;
        }
        SelectOptionsTab(isDebug: false);
        if (_pauseCard != null) _pauseCard.Visible = false;
        if (_optionsCard != null) _optionsCard.Visible = true;
    }

    public void CloseOptions()
    {
        if (_optionsCard != null) _optionsCard.Visible = false;
        if (_pauseCard != null) _pauseCard.Visible = true;
        _resumeButton?.GrabFocus();
    }

    private void BuildUi()
    {
        ColorRect backdrop = new()
        {
            Color = BgOverlay,
            MouseFilter = MouseFilterEnum.Stop,
        };
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(backdrop);

        CenterContainer center = new();
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(center);

        _pauseCard = CreateStonePanel(PanelStone, BorderGold, 3, 36, 28);
        _pauseCard.CustomMinimumSize = new Vector2(400, 0);
        center.AddChild(_pauseCard);

        VBoxContainer vbox = new();
        vbox.AddThemeConstantOverride("separation", 14);
        _pauseCard.AddChild(vbox);

        _titleLabel = new Label
        {
            Text = "PAUSED",
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        _titleLabel.AddThemeFontSizeOverride("font_size", 38);
        _titleLabel.AddThemeColorOverride("font_color", TextGold);
        _titleLabel.AddThemeColorOverride("font_outline_color", new Color(0.08f, 0.05f, 0.03f, 1.0f));
        _titleLabel.AddThemeConstantOverride("outline_size", 5);
        vbox.AddChild(_titleLabel);

        _hintLabel = new Label
        {
            Text = "Press Esc to resume",
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        _hintLabel.AddThemeFontSizeOverride("font_size", 14);
        _hintLabel.AddThemeColorOverride("font_color", TextMuted);
        vbox.AddChild(_hintLabel);

        HSeparator sep = new();
        vbox.AddChild(sep);

        _resumeButton = CreateStyledButton("RESUME", isPrimary: true);
        _resumeButton.Pressed += () => ResumeRequested?.Invoke();
        vbox.AddChild(_resumeButton);

        _optionsButton = CreateStyledButton("OPTIONS");
        _optionsButton.Pressed += ShowOptions;
        vbox.AddChild(_optionsButton);

        _mainMenuButton = CreateStyledButton("MAIN MENU");
        _mainMenuButton.Pressed += () => MainMenuRequested?.Invoke();
        vbox.AddChild(_mainMenuButton);

        // Display Options sub-card
        _optionsCard = CreateStonePanel(PanelStone, BorderGold, 3, 28, 22);
        _optionsCard.CustomMinimumSize = new Vector2(720, 0);
        _optionsCard.Visible = false;
        center.AddChild(_optionsCard);

        VBoxContainer optionsBox = new();
        optionsBox.AddThemeConstantOverride("separation", 12);
        _optionsCard.AddChild(optionsBox);

        _optionsTitleLabel = new Label
        {
            Text = "DISPLAY OPTIONS",
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        _optionsTitleLabel.AddThemeFontSizeOverride("font_size", 26);
        _optionsTitleLabel.AddThemeColorOverride("font_color", TextGold);
        optionsBox.AddChild(_optionsTitleLabel);

        _optionsTabRow = new HBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.Center,
            Visible = OS.IsDebugBuild(),
        };
        _optionsTabRow.AddThemeConstantOverride("separation", 10);
        optionsBox.AddChild(_optionsTabRow);

        _displayTabButton = CreateTabButton("DISPLAY");
        _displayTabButton.Pressed += () => SelectOptionsTab(isDebug: false);
        _optionsTabRow.AddChild(_displayTabButton);

        _debugTabButton = CreateTabButton("DEBUG");
        _debugTabButton.Pressed += () => SelectOptionsTab(isDebug: true);
        _optionsTabRow.AddChild(_debugTabButton);

        HSeparator optionsSep = new();
        optionsBox.AddChild(optionsSep);

        _displayOptionsPanel = new DisplayOptionsPanel();
        _displayOptionsPanel.SetDisplaySettingsStore(DisplaySettingsStore);
        optionsBox.AddChild(_displayOptionsPanel);

        if (OS.IsDebugBuild())
        {
            _debugOptionsPanel = new DebugOptionsPanel
            {
                Visible = false,
            };
            _debugOptionsPanel.SetJumpSubtitle("Immediately warp to any floor number in this run.");
            _debugOptionsPanel.GodModeToggled += enabled =>
            {
                if (OS.IsDebugBuild() && _isSinglePlayerPause)
                {
                    DebugGodModeToggled?.Invoke(enabled);
                }
            };
            _debugOptionsPanel.JumpToLevelRequested += level =>
            {
                if (OS.IsDebugBuild() && _isSinglePlayerPause)
                {
                    DebugJumpToLevelRequested?.Invoke(level);
                }
            };
            optionsBox.AddChild(_debugOptionsPanel);
        }

        HSeparator optionsFooterSep = new();
        optionsBox.AddChild(optionsFooterSep);

        _optionsBackButton = CreateStyledButton("BACK TO PAUSE MENU");
        _optionsBackButton.Pressed += CloseOptions;
        optionsBox.AddChild(_optionsBackButton);
    }

    private void SelectOptionsTab(bool isDebug)
    {
        bool showDebug = isDebug && OS.IsDebugBuild() && _isSinglePlayerPause;
        if (_displayOptionsPanel != null) _displayOptionsPanel.Visible = !showDebug;
        if (_debugOptionsPanel != null) _debugOptionsPanel.Visible = showDebug;
        if (_optionsTitleLabel != null)
        {
            _optionsTitleLabel.Text = showDebug ? "DEBUG MENU" : "DISPLAY OPTIONS";
        }

        if (_displayTabButton != null)
        {
            ApplyTabButtonStyle(_displayTabButton, isActive: !showDebug);
        }

        if (_debugTabButton != null)
        {
            ApplyTabButtonStyle(_debugTabButton, isActive: showDebug);
        }
    }

    private static Button CreateTabButton(string text)
    {
        Button btn = new()
        {
            Text = text,
            CustomMinimumSize = new Vector2(150, 36),
            MouseDefaultCursorShape = CursorShape.PointingHand,
        };
        btn.AddThemeFontSizeOverride("font_size", 14);
        ApplyTabButtonStyle(btn, isActive: false);
        return btn;
    }

    private static void ApplyTabButtonStyle(Button btn, bool isActive)
    {
        Color fill = isActive ? new Color(0.24f, 0.18f, 0.09f, 0.98f) : new Color(0.13f, 0.12f, 0.17f, 0.96f);
        Color hover = isActive ? new Color(0.32f, 0.24f, 0.12f, 1.0f) : new Color(0.19f, 0.17f, 0.24f, 1.0f);
        Color border = isActive ? BorderGold : BorderBronze;
        btn.AddThemeColorOverride("font_color", isActive ? TextGold : TextParchment);
        btn.AddThemeColorOverride("font_hover_color", Colors.White);
        btn.AddThemeStyleboxOverride("normal", CreateStyleBox(fill, border, 2, 14, 6));
        btn.AddThemeStyleboxOverride("hover", CreateStyleBox(hover, BorderGold, 2, 14, 6));
        btn.AddThemeStyleboxOverride("pressed", CreateStyleBox(PanelRecessed, BorderGold, 2, 14, 6));
        btn.AddThemeStyleboxOverride("focus", CreateStyleBox(hover, BorderGold, 2, 14, 6));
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

    private static Button CreateStyledButton(string text, bool isPrimary = false)
    {
        Color normalFill = isPrimary
            ? new Color(0.24f, 0.18f, 0.09f, 0.98f)
            : new Color(0.14f, 0.13f, 0.18f, 0.96f);

        Color hoverFill = isPrimary
            ? new Color(0.34f, 0.25f, 0.12f, 1.0f)
            : new Color(0.20f, 0.18f, 0.25f, 1.0f);

        Color border = isPrimary ? BorderGold : BorderBronze;

        Button btn = new()
        {
            Text = text,
            CustomMinimumSize = new Vector2(0, 48),
            MouseDefaultCursorShape = CursorShape.PointingHand,
        };
        btn.AddThemeFontSizeOverride("font_size", 17);
        btn.AddThemeColorOverride("font_color", isPrimary ? TextGold : TextParchment);
        btn.AddThemeColorOverride("font_hover_color", Colors.White);
        btn.AddThemeStyleboxOverride("normal", CreateStyleBox(normalFill, border, 2, 16, 8));
        btn.AddThemeStyleboxOverride("hover", CreateStyleBox(hoverFill, BorderGold, 2, 16, 8));
        btn.AddThemeStyleboxOverride("pressed", CreateStyleBox(PanelRecessed, BorderGold, 2, 16, 8));
        btn.AddThemeStyleboxOverride("focus", CreateStyleBox(hoverFill, BorderGold, 2, 16, 8));
        return btn;
    }
}
