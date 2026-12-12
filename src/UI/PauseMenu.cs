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

    public DisplaySettingsStore DisplaySettingsStore { get; private set; } = new();
    public bool IsOptionsOpen => _optionsCard != null && _optionsCard.Visible;

    private PanelContainer? _pauseCard;
    private PanelContainer? _optionsCard;
    private DisplayOptionsPanel? _displayOptionsPanel;
    private Label? _titleLabel;
    private Label? _hintLabel;
    private Button? _resumeButton;
    private Button? _optionsButton;
    private Button? _mainMenuButton;
    private Button? _optionsBackButton;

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

    public void ShowPauseMenu(string? resumeBindingSummary = null, bool isGamePaused = true)
    {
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

    public void ShowOptions()
    {
        _displayOptionsPanel?.SyncFromStore();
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

        Label optionsTitle = new()
        {
            Text = "DISPLAY OPTIONS",
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        optionsTitle.AddThemeFontSizeOverride("font_size", 26);
        optionsTitle.AddThemeColorOverride("font_color", TextGold);
        optionsBox.AddChild(optionsTitle);

        HSeparator optionsSep = new();
        optionsBox.AddChild(optionsSep);

        _displayOptionsPanel = new DisplayOptionsPanel();
        _displayOptionsPanel.SetDisplaySettingsStore(DisplaySettingsStore);
        optionsBox.AddChild(_displayOptionsPanel);

        HSeparator optionsFooterSep = new();
        optionsBox.AddChild(optionsFooterSep);

        _optionsBackButton = CreateStyledButton("BACK TO PAUSE MENU");
        _optionsBackButton.Pressed += CloseOptions;
        optionsBox.AddChild(_optionsBackButton);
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
