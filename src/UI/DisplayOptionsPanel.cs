using System;
using System.Collections.Generic;
using ArcaneGuantlet.Core;
using Godot;

namespace ArcaneGuantlet.UI;

/// <summary>
/// Reusable dark-fantasy Display Options control allowing the player to choose
/// Windowed vs. Fullscreen mode and select a display resolution.
/// </summary>
public partial class DisplayOptionsPanel : VBoxContainer
{
    public event Action? Applied;

    private DisplaySettingsStore _store = new();
    private readonly List<ResolutionOption> _resolutionChoices = new();
    private DisplayWindowMode _pendingMode = DisplaySettingsStore.DefaultWindowMode;
    private ResolutionOption _pendingResolution = new(DisplaySettingsStore.DefaultWidth, DisplaySettingsStore.DefaultHeight);
    private bool _suppressUiEvents;

    private Button? _windowedButton;
    private Button? _fullscreenButton;
    private OptionButton? _resolutionDropdown;
    private Label? _modeNoteLabel;
    private Label? _statusLabel;
    private Button? _applyButton;
    private CheckButton? _lockCursorToggle;
    private CheckButton? _reticleToggle;
    private CheckButton? _chevronToggle;
    private CheckButton? _tetherToggle;
    private CheckButton? _nameplatesToggle;
    private Button? _resetButton;

    private static readonly Color PanelRecessed = new(0.075f, 0.070f, 0.098f, 0.96f);
    private static readonly Color BorderBronze = new(0.52f, 0.40f, 0.21f, 0.92f);
    private static readonly Color BorderGold = new(0.88f, 0.72f, 0.36f, 1.0f);
    private static readonly Color BorderCrimson = new(0.68f, 0.18f, 0.18f, 0.95f);
    private static readonly Color TextParchment = new(0.94f, 0.90f, 0.82f, 1.0f);
    private static readonly Color TextMuted = new(0.68f, 0.63f, 0.56f, 1.0f);
    private static readonly Color TextGold = new(0.92f, 0.77f, 0.42f, 1.0f);

    public override void _Ready()
    {
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        AddThemeConstantOverride("separation", 10);
        BuildUi();
        SyncFromStore();
    }

    public override void _ExitTree()
    {
        _store.Changed -= OnStoreChanged;
        _store.CursorLockChanged -= RefreshCursorLockToggle;
        _store.AimAssistChanged -= RefreshAimToggles;
        _store.MultiplayerNameplatesChanged -= RefreshNameplatesToggle;
    }

    public void SetDisplaySettingsStore(DisplaySettingsStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (ReferenceEquals(_store, store))
        {
            SyncFromStore();
            return;
        }

        _store.Changed -= OnStoreChanged;
        _store.CursorLockChanged -= RefreshCursorLockToggle;
        _store.AimAssistChanged -= RefreshAimToggles;
        _store.MultiplayerNameplatesChanged -= RefreshNameplatesToggle;
        _store = store;
        _store.Changed += OnStoreChanged;
        _store.CursorLockChanged += RefreshCursorLockToggle;
        _store.AimAssistChanged += RefreshAimToggles;
        _store.MultiplayerNameplatesChanged += RefreshNameplatesToggle;
        SyncFromStore();
    }

    /// <summary>
    /// Refreshes pending selections and available resolutions from the active store and current monitor.
    /// </summary>
    public void SyncFromStore()
    {
        _pendingMode = _store.WindowMode;
        _pendingResolution = _store.Resolution;
        PopulateResolutions();
        RefreshControls();
        RefreshCursorLockToggle();
        RefreshAimToggles();
        RefreshNameplatesToggle();
        SetStatus(FormatActiveSummary(), isHighlight: false);
    }

    private void RefreshCursorLockToggle()
    {
        _suppressUiEvents = true;
        _lockCursorToggle?.SetPressedNoSignal(_store.LockCursorInFullscreen);
        _suppressUiEvents = false;
    }

    private void OnLockCursorToggleChanged(bool pressed)
    {
        if (_suppressUiEvents)
        {
            return;
        }

        _store.SetLockCursorInFullscreen(pressed, applyImmediately: true);
    }

    private void RefreshAimToggles()
    {
        _suppressUiEvents = true;
        _reticleToggle?.SetPressedNoSignal(_store.ShowCombatReticle);
        _chevronToggle?.SetPressedNoSignal(_store.ShowAimChevron);
        _tetherToggle?.SetPressedNoSignal(_store.ShowAimTether);
        _suppressUiEvents = false;
    }

    private void OnAimToggleChanged(bool _)
    {
        if (_suppressUiEvents)
        {
            return;
        }

        _store.SetAimAssist(
            _reticleToggle?.ButtonPressed ?? true,
            _chevronToggle?.ButtonPressed ?? true,
            _tetherToggle?.ButtonPressed ?? true);
    }

    private void RefreshNameplatesToggle()
    {
        _suppressUiEvents = true;
        _nameplatesToggle?.SetPressedNoSignal(_store.ShowMultiplayerNameplates);
        _suppressUiEvents = false;
    }

    private void OnNameplatesToggleChanged(bool pressed)
    {
        if (_suppressUiEvents)
        {
            return;
        }

        _store.SetShowMultiplayerNameplates(pressed);
    }

    private CheckButton AddToggleRow(string title, string subtitle, Action<bool> onToggled)
    {
        PanelContainer rowPanel = CreateStonePanel(PanelRecessed, new Color(0.28f, 0.23f, 0.16f, 0.55f), 1, 16, 9);
        AddChild(rowPanel);

        HBoxContainer row = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        row.AddThemeConstantOverride("separation", 14);
        rowPanel.AddChild(row);

        VBoxContainer textCol = new()
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center,
        };
        textCol.AddThemeConstantOverride("separation", 2);
        row.AddChild(textCol);

        Label titleLabel = new() { Text = title };
        titleLabel.AddThemeFontSizeOverride("font_size", 15);
        titleLabel.AddThemeColorOverride("font_color", TextParchment);
        textCol.AddChild(titleLabel);

        Label subtitleLabel = new()
        {
            Text = subtitle,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        subtitleLabel.AddThemeFontSizeOverride("font_size", 12);
        subtitleLabel.AddThemeColorOverride("font_color", TextMuted);
        textCol.AddChild(subtitleLabel);

        CheckButton toggle = new()
        {
            ButtonPressed = true,
            MouseDefaultCursorShape = CursorShape.PointingHand,
            FocusMode = FocusModeEnum.None,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        toggle.Toggled += pressed => onToggled(pressed);
        row.AddChild(toggle);
        return toggle;
    }

    private void BuildUi()
    {
        // Display Mode Row
        PanelContainer modeRowPanel = CreateStonePanel(PanelRecessed, new Color(0.28f, 0.23f, 0.16f, 0.55f), 1, 16, 9);
        AddChild(modeRowPanel);

        HBoxContainer modeRow = new()
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        modeRow.AddThemeConstantOverride("separation", 14);
        modeRowPanel.AddChild(modeRow);

        VBoxContainer modeTextCol = new()
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center,
        };
        modeTextCol.AddThemeConstantOverride("separation", 2);
        modeRow.AddChild(modeTextCol);

        Label modeTitle = new()
        {
            Text = "DISPLAY MODE",
        };
        modeTitle.AddThemeFontSizeOverride("font_size", 15);
        modeTitle.AddThemeColorOverride("font_color", TextParchment);
        modeTextCol.AddChild(modeTitle);

        Label modeSubtitle = new()
        {
            Text = "Switch between Windowed and Fullscreen presentation.",
        };
        modeSubtitle.AddThemeFontSizeOverride("font_size", 12);
        modeSubtitle.AddThemeColorOverride("font_color", TextMuted);
        modeTextCol.AddChild(modeSubtitle);

        HBoxContainer modeButtons = new();
        modeButtons.AddThemeConstantOverride("separation", 8);
        modeRow.AddChild(modeButtons);

        _windowedButton = CreateToggleButton("WINDOWED");
        _windowedButton.Pressed += () => OnModeSelected(DisplayWindowMode.Windowed);
        modeButtons.AddChild(_windowedButton);

        _fullscreenButton = CreateToggleButton("FULLSCREEN");
        _fullscreenButton.Pressed += () => OnModeSelected(DisplayWindowMode.Fullscreen);
        modeButtons.AddChild(_fullscreenButton);

        // Resolution Row
        PanelContainer resRowPanel = CreateStonePanel(PanelRecessed, new Color(0.28f, 0.23f, 0.16f, 0.55f), 1, 16, 9);
        AddChild(resRowPanel);

        HBoxContainer resRow = new()
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        resRow.AddThemeConstantOverride("separation", 14);
        resRowPanel.AddChild(resRow);

        VBoxContainer resTextCol = new()
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center,
        };
        resTextCol.AddThemeConstantOverride("separation", 2);
        resRow.AddChild(resTextCol);

        Label resTitle = new()
        {
            Text = "RESOLUTION",
        };
        resTitle.AddThemeFontSizeOverride("font_size", 15);
        resTitle.AddThemeColorOverride("font_color", TextParchment);
        resTextCol.AddChild(resTitle);

        _modeNoteLabel = new Label
        {
            Text = "Window size in pixels.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        _modeNoteLabel.AddThemeFontSizeOverride("font_size", 12);
        _modeNoteLabel.AddThemeColorOverride("font_color", TextMuted);
        resTextCol.AddChild(_modeNoteLabel);

        _resolutionDropdown = new OptionButton
        {
            CustomMinimumSize = new Vector2(240, 38),
            MouseDefaultCursorShape = CursorShape.PointingHand,
        };
        StyleOptionButton(_resolutionDropdown);
        _resolutionDropdown.ItemSelected += OnResolutionItemSelected;
        resRow.AddChild(_resolutionDropdown);

        // Fullscreen cursor lock toggle (applied immediately)
        _lockCursorToggle = AddToggleRow(
            "LOCK CURSOR IN FULLSCREEN",
            "Confines the mouse cursor to the game window while in Fullscreen mode.",
            OnLockCursorToggleChanged);

        // Aim clarity toggles (applied immediately, local-only visuals)
        _reticleToggle = AddToggleRow("COMBAT RETICLE", "High-contrast custom crosshair replaces the system cursor during gameplay.", OnAimToggleChanged);
        _chevronToggle = AddToggleRow("AIM CHEVRON", "Directional marker on your hero's ground ring that points where you aim.", OnAimToggleChanged);
        _tetherToggle = AddToggleRow("AIM TETHER", "Faint dotted line from your hero to the cursor.", OnAimToggleChanged);
        _nameplatesToggle = AddToggleRow(
            "MULTIPLAYER NAMEPLATES",
            "Shows slot-colored P1–P4 player names above heroes during multiplayer matches.",
            OnNameplatesToggleChanged);

        // Status line
        _statusLabel = new Label
        {
            Text = string.Empty,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        _statusLabel.AddThemeFontSizeOverride("font_size", 13);
        _statusLabel.AddThemeColorOverride("font_color", TextMuted);
        AddChild(_statusLabel);

        // Action row (Reset Defaults + Apply)
        HBoxContainer actionsRow = new()
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        actionsRow.AddThemeConstantOverride("separation", 12);
        AddChild(actionsRow);

        _resetButton = CreateStyledButton("RESET DISPLAY", isDanger: true);
        _resetButton.CustomMinimumSize = new Vector2(175, 40);
        _resetButton.Pressed += OnResetPressed;
        actionsRow.AddChild(_resetButton);

        Control spacer = new()
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        actionsRow.AddChild(spacer);

        _applyButton = CreateStyledButton("APPLY CHANGES", isPrimary: true);
        _applyButton.CustomMinimumSize = new Vector2(190, 40);
        _applyButton.Pressed += OnApplyPressed;
        actionsRow.AddChild(_applyButton);
    }

    private void PopulateResolutions()
    {
        if (_resolutionDropdown == null)
        {
            return;
        }

        _suppressUiEvents = true;
        _resolutionDropdown.Clear();
        _resolutionChoices.Clear();

        IReadOnlyList<ResolutionOption> available = _store.GetAvailableResolutions(out ResolutionOption? nativeRes);
        int selectedIndex = 0;

        for (int i = 0; i < available.Count; i++)
        {
            ResolutionOption option = available[i];
            _resolutionChoices.Add(option);
            bool isNative = nativeRes.HasValue && nativeRes.Value == option;
            _resolutionDropdown.AddItem(option.FormatLabel(isNative), i);

            if (option == _pendingResolution)
            {
                selectedIndex = i;
            }
        }

        if (_resolutionChoices.Count > 0)
        {
            _resolutionDropdown.Select(selectedIndex);
            _pendingResolution = _resolutionChoices[selectedIndex];
        }

        _suppressUiEvents = false;
    }

    private void OnModeSelected(DisplayWindowMode mode)
    {
        if (_pendingMode == mode)
        {
            return;
        }

        _pendingMode = mode;
        RefreshControls();
        UpdatePendingStatus();
    }

    private void OnResolutionItemSelected(long index)
    {
        if (_suppressUiEvents || index < 0 || index >= _resolutionChoices.Count)
        {
            return;
        }

        _pendingResolution = _resolutionChoices[(int)index];
        RefreshControls();
        UpdatePendingStatus();
    }

    private void OnApplyPressed()
    {
        _store.SetDisplaySettings(_pendingMode, _pendingResolution, applyImmediately: true);
        RefreshControls();
        SetStatus($"Applied: {FormatActiveSummary()}", isHighlight: true);
        Applied?.Invoke();
    }

    private void OnResetPressed()
    {
        _store.ResetToDefaults(applyImmediately: true);
        _pendingMode = _store.WindowMode;
        _pendingResolution = _store.Resolution;
        PopulateResolutions();
        RefreshControls();
        RefreshCursorLockToggle();
        SetStatus($"Display restored to defaults ({FormatActiveSummary()}).", isHighlight: true);
        Applied?.Invoke();
    }

    private void OnStoreChanged()
    {
        SyncFromStore();
    }

    private bool HasPendingChanges()
    {
        return _pendingMode != _store.WindowMode || _pendingResolution != _store.Resolution;
    }

    private void UpdatePendingStatus()
    {
        if (HasPendingChanges())
        {
            SetStatus("Pending changes — click Apply Changes to update display.", isHighlight: true);
        }
        else
        {
            SetStatus(FormatActiveSummary(), isHighlight: false);
        }
    }

    private void RefreshControls()
    {
        if (_windowedButton != null)
        {
            ApplyToggleButtonStyle(_windowedButton, isSelected: _pendingMode == DisplayWindowMode.Windowed);
        }

        if (_fullscreenButton != null)
        {
            ApplyToggleButtonStyle(_fullscreenButton, isSelected: _pendingMode == DisplayWindowMode.Fullscreen);
        }

        if (_modeNoteLabel != null)
        {
            _modeNoteLabel.Text = _pendingMode == DisplayWindowMode.Fullscreen
                ? "Fullscreen fills your monitor; selected resolution is saved for Windowed mode."
                : "Window size in pixels (centered on screen).";
        }

        if (_applyButton != null)
        {
            _applyButton.Disabled = !HasPendingChanges();
        }
    }

    private string FormatActiveSummary()
    {
        string modeText = _store.WindowMode == DisplayWindowMode.Fullscreen ? "Fullscreen" : "Windowed";
        return $"Current: {_store.Resolution.FormatLabel()} ({modeText})";
    }

    private void SetStatus(string message, bool isHighlight)
    {
        if (_statusLabel == null)
        {
            return;
        }

        _statusLabel.Text = message;
        _statusLabel.AddThemeColorOverride("font_color", isHighlight ? TextGold : TextMuted);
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

    private static Button CreateToggleButton(string text)
    {
        Button btn = new()
        {
            Text = text,
            CustomMinimumSize = new Vector2(124, 38),
            MouseDefaultCursorShape = CursorShape.PointingHand,
            FocusMode = FocusModeEnum.None,
        };
        btn.AddThemeFontSizeOverride("font_size", 14);
        btn.AddThemeColorOverride("font_hover_color", Colors.White);
        return btn;
    }

    private static void ApplyToggleButtonStyle(Button btn, bool isSelected)
    {
        Color normalFill = isSelected
            ? new Color(0.28f, 0.21f, 0.10f, 1.0f)
            : new Color(0.12f, 0.11f, 0.16f, 0.96f);
        Color hoverFill = isSelected
            ? new Color(0.35f, 0.26f, 0.12f, 1.0f)
            : new Color(0.19f, 0.17f, 0.24f, 1.0f);
        Color border = isSelected ? BorderGold : BorderBronze;
        Color textColor = isSelected ? TextGold : TextMuted;

        btn.AddThemeColorOverride("font_color", textColor);
        btn.AddThemeStyleboxOverride("normal", CreateStyleBox(normalFill, border, isSelected ? 2 : 1, 12, 6));
        btn.AddThemeStyleboxOverride("hover", CreateStyleBox(hoverFill, BorderGold, 2, 12, 6));
        btn.AddThemeStyleboxOverride("pressed", CreateStyleBox(PanelRecessed, BorderGold, 2, 12, 6));
        btn.AddThemeStyleboxOverride("focus", CreateStyleBox(hoverFill, BorderGold, 2, 12, 6));
    }

    private static void StyleOptionButton(OptionButton dropdown)
    {
        Color normalFill = new(0.12f, 0.11f, 0.16f, 0.96f);
        Color hoverFill = new(0.19f, 0.17f, 0.24f, 1.0f);

        dropdown.AddThemeFontSizeOverride("font_size", 14);
        dropdown.AddThemeColorOverride("font_color", TextParchment);
        dropdown.AddThemeColorOverride("font_hover_color", Colors.White);
        dropdown.AddThemeStyleboxOverride("normal", CreateStyleBox(normalFill, BorderBronze, 2, 12, 6));
        dropdown.AddThemeStyleboxOverride("hover", CreateStyleBox(hoverFill, BorderGold, 2, 12, 6));
        dropdown.AddThemeStyleboxOverride("pressed", CreateStyleBox(PanelRecessed, BorderGold, 2, 12, 6));
        dropdown.AddThemeStyleboxOverride("focus", CreateStyleBox(hoverFill, BorderGold, 2, 12, 6));

        PopupMenu popup = dropdown.GetPopup();
        popup.AddThemeFontSizeOverride("font_size", 14);
        popup.AddThemeColorOverride("font_color", TextParchment);
        popup.AddThemeColorOverride("font_hover_color", TextGold);
        popup.AddThemeStyleboxOverride("panel", CreateStyleBox(PanelRecessed, BorderGold, 2, 6, 6));
    }

    private static Button CreateStyledButton(string text, bool isPrimary = false, bool isDanger = false)
    {
        Color normalFill = isPrimary
            ? new Color(0.24f, 0.18f, 0.09f, 0.98f)
            : isDanger
                ? new Color(0.24f, 0.08f, 0.09f, 0.95f)
                : new Color(0.14f, 0.13f, 0.18f, 0.96f);

        Color hoverFill = isPrimary
            ? new Color(0.34f, 0.25f, 0.12f, 1.0f)
            : isDanger
                ? new Color(0.36f, 0.12f, 0.12f, 1.0f)
                : new Color(0.20f, 0.18f, 0.25f, 1.0f);

        Color border = isPrimary ? BorderGold : isDanger ? BorderCrimson : BorderBronze;

        Button btn = new()
        {
            Text = text,
            CustomMinimumSize = new Vector2(0, 40),
            MouseDefaultCursorShape = CursorShape.PointingHand,
        };
        btn.AddThemeFontSizeOverride("font_size", 15);
        btn.AddThemeColorOverride("font_color", isPrimary ? TextGold : TextParchment);
        btn.AddThemeColorOverride("font_hover_color", Colors.White);
        btn.AddThemeColorOverride("font_disabled_color", new Color(0.45f, 0.42f, 0.38f, 0.55f));
        btn.AddThemeStyleboxOverride("normal", CreateStyleBox(normalFill, border, 2, 14, 6));
        btn.AddThemeStyleboxOverride("hover", CreateStyleBox(hoverFill, BorderGold, 2, 14, 6));
        btn.AddThemeStyleboxOverride("pressed", CreateStyleBox(PanelRecessed, BorderGold, 2, 14, 6));
        btn.AddThemeStyleboxOverride("focus", CreateStyleBox(hoverFill, BorderGold, 2, 14, 6));
        btn.AddThemeStyleboxOverride("disabled", CreateStyleBox(new Color(0.09f, 0.085f, 0.12f, 0.65f), new Color(0.28f, 0.24f, 0.18f, 0.35f), 1, 14, 6));
        return btn;
    }
}
