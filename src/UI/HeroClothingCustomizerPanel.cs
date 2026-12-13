using System;
using ArcaneGuantlet.Core;
using ArcaneGuantlet.Entities;
using Godot;

namespace ArcaneGuantlet.UI;

/// <summary>
/// Full-screen dark-fantasy hero clothing color customization overlay with:
/// - Large interactive 3D hero showcase (click &amp; drag to rotate, scroll wheel to zoom, Auto-Rotate checkbox)
/// - Hero-labeled Primary / Secondary zone selector tabs with live color chips
/// - Clickable 18-color fantasy swatch palette
/// - Real-time Hue, Saturation, and Brightness sliders + full ColorPickerButton
/// - Quick dual-color themes, Swap Primary/Secondary, Randomize, and Reset-to-Default
/// - Local named preset Save / Load / Delete (shared across Solo and Online Co-op)
/// </summary>
public partial class HeroClothingCustomizerPanel : Control
{
    public event Action<HeroClass, HeroClothingColors>? ColorsChanged;
    public event Action<HeroClass>? SelectHeroRequested;

    private static readonly Color BackdropDim = new(0.028f, 0.024f, 0.042f, 0.94f);
    private static readonly Color PanelStone = new(0.105f, 0.098f, 0.135f, 0.98f);
    private static readonly Color PanelRecessed = new(0.072f, 0.068f, 0.095f, 0.98f);
    private static readonly Color PanelTabIdle = new(0.115f, 0.108f, 0.150f, 0.96f);
    private static readonly Color PanelTabActive = new(0.195f, 0.165f, 0.125f, 0.98f);
    private static readonly Color BorderBronze = new(0.52f, 0.40f, 0.21f, 0.92f);
    private static readonly Color BorderGold = new(0.88f, 0.72f, 0.36f, 1.0f);
    private static readonly Color TextParchment = new(0.94f, 0.90f, 0.82f, 1.0f);
    private static readonly Color TextMuted = new(0.68f, 0.63f, 0.56f, 1.0f);
    private static readonly Color TextGold = new(0.92f, 0.77f, 0.42f, 1.0f);

    private const float DefaultCameraDistance = 3.85f;
    private const float MinCameraDistance = 2.15f;
    private const float MaxCameraDistance = 5.20f;

    /// <summary>
    /// Curated dark-fantasy clothing palette (rich medieval/arcane tones across the spectrum + neutrals).
    /// </summary>
    private static readonly (string Name, Color Color)[] PaletteSwatches =
    [
        ("Crimson", new Color(0.76f, 0.14f, 0.18f)),
        ("Scarlet", new Color(0.88f, 0.24f, 0.16f)),
        ("Ember", new Color(0.86f, 0.40f, 0.12f)),
        ("Amber Gold", new Color(0.90f, 0.70f, 0.20f)),
        ("Sunburst", new Color(0.92f, 0.82f, 0.34f)),
        ("Moss", new Color(0.36f, 0.52f, 0.20f)),
        ("Emerald", new Color(0.14f, 0.58f, 0.32f)),
        ("Forest Teal", new Color(0.12f, 0.46f, 0.46f)),
        ("Ice Cyan", new Color(0.24f, 0.74f, 0.86f)),
        ("Cobalt", new Color(0.18f, 0.46f, 0.86f)),
        ("Sapphire", new Color(0.16f, 0.28f, 0.72f)),
        ("Indigo", new Color(0.28f, 0.20f, 0.64f)),
        ("Amethyst", new Color(0.52f, 0.20f, 0.74f)),
        ("Plum", new Color(0.54f, 0.16f, 0.42f)),
        ("Rose", new Color(0.82f, 0.32f, 0.48f)),
        ("Mahogany", new Color(0.42f, 0.22f, 0.14f)),
        ("Ivory", new Color(0.88f, 0.84f, 0.76f)),
        ("Obsidian", new Color(0.15f, 0.14f, 0.18f)),
    ];

    private HeroAppearanceStore? _store;
    private HeroClass _currentHero = HeroClass.Grokk;
    private HeroClothingColors _currentColors = HeroClothingColors.Default;
    private bool _editingSecondary;
    private bool _suppressSignals;
    private bool _built;

    // Track HSV separately so dragging Saturation or Brightness to 0 doesn't lose the current Hue
    private float _activeH;
    private float _activeS = 0.6f;
    private float _activeV = 0.6f;

    private Label? _headerLabel;
    private Label? _subHeaderLabel;
    private Button? _primaryTabBtn;
    private Button? _secondaryTabBtn;
    private ColorRect? _primaryTabChip;
    private ColorRect? _secondaryTabChip;
    private Label? _primaryTabLabel;
    private Label? _secondaryTabLabel;
    private ColorPickerButton? _exactColorPicker;
    private Button? _swapButton;
    private Button? _randomButton;
    private Button? _resetButton;
    private OptionButton? _savedPresetsDropdown;
    private Button? _deleteSavedButton;
    private LineEdit? _saveNameInput;
    private Button? _savePresetButton;
    private Button? _selectAndDoneButton;
    private bool _suppressSavedDropdown;

    private HSlider? _hueSlider;
    private HSlider? _satSlider;
    private HSlider? _brightSlider;
    private Label? _hueValueLabel;
    private Label? _satValueLabel;
    private Label? _brightValueLabel;

    private SubViewportContainer? _viewportContainer;
    private SubViewport? _previewViewport;
    private Node3D? _previewTurntable;
    private Hero3DActor? _previewActor;
    private Camera3D? _previewCamera;
    private HeroClass? _loadedPreviewHero;
    private float _previewYaw = 0.22f;
    private float _cameraDistance = DefaultCameraDistance;
    private bool _autoRotate = true;
    private bool _draggingPreview;
    private float _lastDragX;
    private CheckBox? _autoRotateCheck;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
        ZIndex = 50;
        Visible = false;

        BuildUi();
    }

    public override void _Input(InputEvent @event)
    {
        if (!Visible)
        {
            return;
        }

        if (@event is InputEventKey keyEvent && keyEvent.Pressed && !keyEvent.Echo && keyEvent.Keycode == Key.Escape)
        {
            Close();
            GetViewport()?.SetInputAsHandled();
        }
    }

    public override void _Process(double delta)
    {
        if (!Visible || !IsVisibleInTree() || _previewTurntable == null)
        {
            return;
        }

        if (_autoRotate && !_draggingPreview)
        {
            _previewYaw = (_previewYaw + (float)delta * 0.42f) % Mathf.Tau;
        }

        _previewTurntable.Rotation = new Vector3(0.0f, _previewYaw, 0.0f);
        _previewActor?.UpdateAnimationState(
            isMoving: false,
            isAttacking: false,
            isStoneForm: false,
            attackPoseTimer: 0.0f,
            hoverHeightUnits: HeroData.GetProfile(_currentHero).HoverHeightUnits * 0.40f,
            delta: (float)delta,
            isBloodrage: false);
    }

    public void SetAppearanceStore(HeroAppearanceStore store)
    {
        if (_store != null)
        {
            _store.Changed -= OnStoreChanged;
            _store.PresetsChanged -= OnStorePresetsChanged;
        }

        _store = store;
        _store.Changed += OnStoreChanged;
        _store.PresetsChanged += OnStorePresetsChanged;
        _currentColors = _store.GetColors(_currentHero);
        RefreshForCurrentHero(reloadModel: false);
        RefreshSavedPresetsDropdown();
    }

    public override void _ExitTree()
    {
        if (_store != null)
        {
            _store.Changed -= OnStoreChanged;
            _store.PresetsChanged -= OnStorePresetsChanged;
        }
    }

    /// <summary>
    /// Opens the full-screen customizer modal for <paramref name="heroClass"/>.
    /// Can be invoked before or after the player has selected that hero.
    /// </summary>
    public void OpenForHero(HeroClass heroClass, bool isAlreadySelected)
    {
        if (!_built)
        {
            BuildUi();
        }

        bool heroChanged = _currentHero != heroClass;
        _currentHero = heroClass;
        _currentColors = _store?.GetColors(heroClass) ?? HeroClothingColors.Default;
        _editingSecondary = false;
        _cameraDistance = DefaultCameraDistance;
        UpdateCameraTransform();

        if (_selectAndDoneButton != null)
        {
            HeroProfile profile = HeroData.GetProfile(heroClass);
            _selectAndDoneButton.Visible = !isAlreadySelected;
            _selectAndDoneButton.Text = $"SELECT {profile.DisplayName.ToUpperInvariant()} & DONE";
        }

        Visible = true;
        RefreshForCurrentHero(reloadModel: heroChanged || _loadedPreviewHero != heroClass);
        RefreshSavedPresetsDropdown();
    }

    public void Close()
    {
        _draggingPreview = false;
        Visible = false;
    }

    private void OnStoreChanged(HeroClass changedHero)
    {
        if (changedHero != _currentHero)
        {
            return;
        }

        HeroClothingColors latest = _store?.GetColors(_currentHero) ?? HeroClothingColors.Default;
        if (latest != _currentColors)
        {
            _currentColors = latest;
            RefreshForCurrentHero(reloadModel: false);
        }
    }

    private void OnStorePresetsChanged()
    {
        RefreshSavedPresetsDropdown();
    }

    private void BuildUi()
    {
        if (_built)
        {
            return;
        }

        _built = true;

        // Full-screen translucent obsidian backdrop
        ColorRect backdrop = new()
        {
            Color = BackdropDim,
            MouseFilter = MouseFilterEnum.Stop,
        };
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(backdrop);

        // Full-screen padded container
        MarginContainer outerMargin = new();
        outerMargin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        outerMargin.AddThemeConstantOverride("margin_left", 28);
        outerMargin.AddThemeConstantOverride("margin_right", 28);
        outerMargin.AddThemeConstantOverride("margin_top", 22);
        outerMargin.AddThemeConstantOverride("margin_bottom", 22);
        AddChild(outerMargin);

        PanelContainer studioCard = CreatePanel(PanelStone, BorderGold, 2, 20, 16);
        studioCard.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        studioCard.SizeFlagsVertical = SizeFlags.ExpandFill;
        outerMargin.AddChild(studioCard);

        VBoxContainer rootCol = new()
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        rootCol.AddThemeConstantOverride("separation", 14);
        studioCard.AddChild(rootCol);

        // Top Header Bar
        HBoxContainer topBar = new();
        topBar.AddThemeConstantOverride("separation", 12);
        rootCol.AddChild(topBar);

        VBoxContainer titleCol = new()
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        titleCol.AddThemeConstantOverride("separation", 2);
        topBar.AddChild(titleCol);

        _headerLabel = new Label
        {
            Text = "CUSTOMIZE HERO CLOTHING",
        };
        _headerLabel.AddThemeFontSizeOverride("font_size", 24);
        _headerLabel.AddThemeColorOverride("font_color", TextGold);
        titleCol.AddChild(_headerLabel);

        _subHeaderLabel = new Label
        {
            Text = "Choose Primary & Secondary clothing colors — saved locally for Solo & Co-op",
        };
        _subHeaderLabel.AddThemeFontSizeOverride("font_size", 13);
        _subHeaderLabel.AddThemeColorOverride("font_color", TextMuted);
        titleCol.AddChild(_subHeaderLabel);

        Button closeTopBtn = CreateStyledButton("CLOSE (ESC)");
        closeTopBtn.CustomMinimumSize = new Vector2(128, 38);
        closeTopBtn.Pressed += Close;
        topBar.AddChild(closeTopBtn);

        // Main Body: Large 3D Preview (left) + Full Color Studio Controls (right)
        HBoxContainer bodyRow = new()
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        bodyRow.AddThemeConstantOverride("separation", 20);
        rootCol.AddChild(bodyRow);

        // LEFT: Large 3D Showcase Column
        VBoxContainer previewCol = new()
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = 1.05f,
        };
        previewCol.AddThemeConstantOverride("separation", 8);
        bodyRow.AddChild(previewCol);

        Control previewFrame = BuildPreviewBox();
        previewCol.AddChild(previewFrame);

        HBoxContainer previewControlsRow = new();
        previewControlsRow.AddThemeConstantOverride("separation", 12);
        previewCol.AddChild(previewControlsRow);

        _autoRotateCheck = new CheckBox
        {
            Text = "Auto-Rotate",
            ButtonPressed = _autoRotate,
            TooltipText = "Toggle automatic 3D preview rotation (drag horizontally anytime to rotate manually)",
        };
        _autoRotateCheck.AddThemeFontSizeOverride("font_size", 13);
        _autoRotateCheck.AddThemeColorOverride("font_color", TextParchment);
        _autoRotateCheck.AddThemeColorOverride("font_hover_color", TextGold);
        _autoRotateCheck.AddThemeColorOverride("font_pressed_color", TextGold);
        _autoRotateCheck.Toggled += pressed => _autoRotate = pressed;
        previewControlsRow.AddChild(_autoRotateCheck);

        Label dragHint = new()
        {
            Text = "Drag to rotate  •  Scroll wheel to zoom",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        dragHint.AddThemeFontSizeOverride("font_size", 12);
        dragHint.AddThemeColorOverride("font_color", TextMuted);
        previewControlsRow.AddChild(dragHint);

        Button resetViewBtn = CreateMiniButton("RESET VIEW");
        resetViewBtn.CustomMinimumSize = new Vector2(96, 28);
        resetViewBtn.Pressed += () =>
        {
            _previewYaw = 0.22f;
            _cameraDistance = DefaultCameraDistance;
            UpdateCameraTransform();
        };
        previewControlsRow.AddChild(resetViewBtn);

        // RIGHT: Color Controls Column
        PanelContainer controlsPanel = CreatePanel(PanelRecessed, BorderBronze, 2, 16, 14);
        controlsPanel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        controlsPanel.SizeFlagsVertical = SizeFlags.ExpandFill;
        controlsPanel.SizeFlagsStretchRatio = 1.15f;
        bodyRow.AddChild(controlsPanel);

        VBoxContainer editorCol = new()
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        editorCol.AddThemeConstantOverride("separation", 12);
        controlsPanel.AddChild(editorCol);

        // 1. Zone Selector Tabs + Exact Picker
        Label zoneHeader = MakeSectionLabel("CLOTHING ZONE");
        editorCol.AddChild(zoneHeader);

        HBoxContainer zoneRow = new();
        zoneRow.AddThemeConstantOverride("separation", 10);
        editorCol.AddChild(zoneRow);

        zoneRow.AddChild(BuildZoneTabButton(isSecondary: false));
        zoneRow.AddChild(BuildZoneTabButton(isSecondary: true));

        _exactColorPicker = new ColorPickerButton
        {
            EditAlpha = false,
            CustomMinimumSize = new Vector2(64, 38),
            TooltipText = "Open full color wheel & hex picker for active zone",
        };
        _exactColorPicker.ColorChanged += OnExactPickerColorChanged;
        zoneRow.AddChild(_exactColorPicker);

        // 2. Color Palette Swatch Grid (2 rows of 9 large swatches)
        HBoxContainer palHeaderRow = new();
        palHeaderRow.AddThemeConstantOverride("separation", 8);
        editorCol.AddChild(palHeaderRow);

        Label palLbl = MakeSectionLabel("COLOR PALETTE");
        palLbl.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        palHeaderRow.AddChild(palLbl);

        _swapButton = CreateMiniButton("SWAP");
        _swapButton.CustomMinimumSize = new Vector2(68, 28);
        _swapButton.TooltipText = "Swap Primary and Secondary colors";
        _swapButton.Pressed += OnSwapPressed;
        palHeaderRow.AddChild(_swapButton);

        _randomButton = CreateMiniButton("RANDOM");
        _randomButton.CustomMinimumSize = new Vector2(82, 28);
        _randomButton.TooltipText = "Generate a random Primary & Secondary color combination";
        _randomButton.Pressed += OnRandomizePressed;
        palHeaderRow.AddChild(_randomButton);

        _resetButton = CreateMiniButton("RESET DEFAULT");
        _resetButton.CustomMinimumSize = new Vector2(118, 28);
        _resetButton.TooltipText = "Restore original hero clothing artwork";
        _resetButton.Pressed += OnResetPressed;
        palHeaderRow.AddChild(_resetButton);

        editorCol.AddChild(BuildPaletteGrid(columns: 9, swatchSize: new Vector2(46, 30)));

        // 3. Hue / Saturation / Brightness Sliders
        editorCol.AddChild(MakeSectionLabel("FINE-TUNE COLOR"));
        editorCol.AddChild(BuildHsvSliders());

        // 4. Curated Dual-Color Themes
        editorCol.AddChild(MakeSectionLabel("QUICK THEMES"));
        HFlowContainer themesFlow = new()
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        themesFlow.AddThemeConstantOverride("h_separation", 8);
        themesFlow.AddThemeConstantOverride("v_separation", 6);
        editorCol.AddChild(themesFlow);
        PopulatePresetButtons(themesFlow);

        // 5. User-Saved Named Presets (Local to Player's Machine, Shared Solo & Co-op)
        editorCol.AddChild(MakeSectionLabel("SAVED PRESETS (SHARED ACROSS SOLO & CO-OP)"));
        editorCol.AddChild(BuildSavedPresetsRow());

        // Spacer so bottom actions sit cleanly at the bottom
        Control spacer = new() { SizeFlagsVertical = SizeFlags.ExpandFill };
        editorCol.AddChild(spacer);

        // Bottom Action Row
        HBoxContainer bottomActions = new()
        {
            Alignment = BoxContainer.AlignmentMode.End,
        };
        bottomActions.AddThemeConstantOverride("separation", 12);
        rootCol.AddChild(bottomActions);

        _selectAndDoneButton = CreateStyledButton("SELECT HERO & DONE", isPrimary: true);
        _selectAndDoneButton.CustomMinimumSize = new Vector2(230, 44);
        _selectAndDoneButton.Pressed += () =>
        {
            HeroClass heroToSelect = _currentHero;
            Close();
            SelectHeroRequested?.Invoke(heroToSelect);
        };
        bottomActions.AddChild(_selectAndDoneButton);

        Button doneBtn = CreateStyledButton("DONE", isPrimary: true);
        doneBtn.CustomMinimumSize = new Vector2(160, 44);
        doneBtn.Pressed += Close;
        bottomActions.AddChild(doneBtn);
    }

    private Control BuildSavedPresetsRow()
    {
        VBoxContainer wrap = new();
        wrap.AddThemeConstantOverride("separation", 8);

        // Row A: Load saved preset + Delete
        HBoxContainer loadRow = new();
        loadRow.AddThemeConstantOverride("separation", 8);
        wrap.AddChild(loadRow);

        _savedPresetsDropdown = new OptionButton
        {
            CustomMinimumSize = new Vector2(220, 32),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ClipText = true,
            TooltipText = "Load a saved color preset",
        };
        _savedPresetsDropdown.AddThemeFontSizeOverride("font_size", 13);
        _savedPresetsDropdown.ItemSelected += OnSavedPresetSelected;
        loadRow.AddChild(_savedPresetsDropdown);

        _deleteSavedButton = CreateMiniButton("DELETE");
        _deleteSavedButton.CustomMinimumSize = new Vector2(82, 32);
        _deleteSavedButton.TooltipText = "Delete the currently selected saved preset";
        _deleteSavedButton.Disabled = true;
        _deleteSavedButton.Pressed += OnDeleteSavedPresetPressed;
        loadRow.AddChild(_deleteSavedButton);

        // Row B: Name input + Save
        HBoxContainer saveRow = new();
        saveRow.AddThemeConstantOverride("separation", 8);
        wrap.AddChild(saveRow);

        _saveNameInput = new LineEdit
        {
            PlaceholderText = "Enter a name to save current colors...",
            MaxLength = HeroAppearanceStore.MaxPresetNameLength,
            CustomMinimumSize = new Vector2(220, 32),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        _saveNameInput.AddThemeFontSizeOverride("font_size", 13);
        _saveNameInput.AddThemeColorOverride("font_color", TextParchment);
        _saveNameInput.AddThemeColorOverride("font_placeholder_color", TextMuted);
        _saveNameInput.AddThemeStyleboxOverride("normal", new StyleBoxFlat
        {
            BgColor = new Color(0.055f, 0.050f, 0.075f, 0.96f),
            BorderColor = BorderBronze,
            BorderWidthLeft = 1,
            BorderWidthRight = 1,
            BorderWidthTop = 1,
            BorderWidthBottom = 1,
            CornerRadiusTopLeft = 3,
            CornerRadiusTopRight = 3,
            CornerRadiusBottomLeft = 3,
            CornerRadiusBottomRight = 3,
            ContentMarginLeft = 8,
            ContentMarginRight = 8,
            ContentMarginTop = 4,
            ContentMarginBottom = 4,
        });
        _saveNameInput.TextSubmitted += _ => OnSavePresetPressed();
        saveRow.AddChild(_saveNameInput);

        _savePresetButton = CreateMiniButton("SAVE PRESET");
        _savePresetButton.CustomMinimumSize = new Vector2(114, 32);
        _savePresetButton.TooltipText = "Save current Primary & Secondary colors locally (available in Solo & Co-op)";
        _savePresetButton.Pressed += OnSavePresetPressed;
        saveRow.AddChild(_savePresetButton);

        RefreshSavedPresetsDropdown();
        return wrap;
    }

    private void RefreshSavedPresetsDropdown(string? selectName = null)
    {
        if (_savedPresetsDropdown == null)
        {
            return;
        }

        string? previouslySelected = selectName;
        if (previouslySelected == null && _savedPresetsDropdown.Selected > 0)
        {
            previouslySelected = _savedPresetsDropdown.GetItemText(_savedPresetsDropdown.Selected);
        }

        _suppressSavedDropdown = true;
        _savedPresetsDropdown.Clear();

        int count = _store?.SavedPresets.Count ?? 0;
        _savedPresetsDropdown.AddItem(count > 0 ? $"Load Saved Preset ({count})..." : "No saved presets yet", 0);

        int selectIdx = 0;
        if (_store != null)
        {
            for (int i = 0; i < _store.SavedPresets.Count; i++)
            {
                SavedClothingPreset preset = _store.SavedPresets[i];
                _savedPresetsDropdown.AddItem(preset.Name, i + 1);
                if (!string.IsNullOrEmpty(previouslySelected)
                    && string.Equals(preset.Name, previouslySelected, StringComparison.OrdinalIgnoreCase))
                {
                    selectIdx = i + 1;
                }
            }
        }

        _savedPresetsDropdown.Select(selectIdx);
        if (_deleteSavedButton != null)
        {
            _deleteSavedButton.Disabled = selectIdx <= 0;
        }

        _suppressSavedDropdown = false;
    }

    private void OnSavedPresetSelected(long idx)
    {
        if (_suppressSavedDropdown || _store == null)
        {
            return;
        }

        int presetIdx = (int)idx - 1;
        if (_deleteSavedButton != null)
        {
            _deleteSavedButton.Disabled = presetIdx < 0 || presetIdx >= _store.SavedPresets.Count;
        }

        if (presetIdx < 0 || presetIdx >= _store.SavedPresets.Count)
        {
            return;
        }

        SavedClothingPreset preset = _store.SavedPresets[presetIdx];
        if (_saveNameInput != null)
        {
            _saveNameInput.Text = preset.Name;
        }

        ApplyAndEmitColors(preset.Colors);
    }

    private void OnSavePresetPressed()
    {
        if (_store == null || _saveNameInput == null)
        {
            return;
        }

        string cleanName = HeroAppearanceStore.SanitizePresetName(_saveNameInput.Text);
        if (string.IsNullOrEmpty(cleanName))
        {
            return;
        }

        HeroProfile profile = HeroData.GetProfile(_currentHero);
        HeroClothingColors toSave = HeroClothingColors.Custom(
            _currentColors.GetEffectivePrimary(profile),
            _currentColors.GetEffectiveSecondary(profile));

        if (_store.SavePreset(cleanName, toSave))
        {
            _saveNameInput.Text = cleanName;
            RefreshSavedPresetsDropdown(selectName: cleanName);
        }
    }

    private void OnDeleteSavedPresetPressed()
    {
        if (_store == null || _savedPresetsDropdown == null || _savedPresetsDropdown.Selected <= 0)
        {
            return;
        }

        string name = _savedPresetsDropdown.GetItemText(_savedPresetsDropdown.Selected);
        if (_store.DeletePreset(name))
        {
            if (_saveNameInput != null
                && string.Equals(HeroAppearanceStore.SanitizePresetName(_saveNameInput.Text), name, StringComparison.OrdinalIgnoreCase))
            {
                _saveNameInput.Text = string.Empty;
            }

            RefreshSavedPresetsDropdown(selectName: string.Empty);
        }
    }

    private Button BuildZoneTabButton(bool isSecondary)
    {
        Button btn = new()
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 38),
            TooltipText = isSecondary ? "Edit Secondary clothing color" : "Edit Primary clothing color",
        };

        HBoxContainer inner = new()
        {
            MouseFilter = MouseFilterEnum.Ignore,
            Alignment = BoxContainer.AlignmentMode.Center,
        };
        inner.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        inner.AddThemeConstantOverride("separation", 8);
        btn.AddChild(inner);

        ColorRect chip = new()
        {
            CustomMinimumSize = new Vector2(18, 18),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        inner.AddChild(chip);

        Label lbl = new()
        {
            Text = isSecondary ? "SECONDARY" : "PRIMARY",
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
            ClipText = true,
        };
        lbl.AddThemeFontSizeOverride("font_size", 14);
        lbl.AddThemeColorOverride("font_color", TextParchment);
        inner.AddChild(lbl);

        btn.Pressed += () =>
        {
            if (_editingSecondary != isSecondary)
            {
                _editingSecondary = isSecondary;
                SyncActiveZoneControlsFromCurrentColors();
                UpdateZoneTabVisuals();
            }
        };

        if (isSecondary)
        {
            _secondaryTabBtn = btn;
            _secondaryTabChip = chip;
            _secondaryTabLabel = lbl;
        }
        else
        {
            _primaryTabBtn = btn;
            _primaryTabChip = chip;
            _primaryTabLabel = lbl;
        }

        return btn;
    }

    private GridContainer BuildPaletteGrid(int columns, Vector2 swatchSize)
    {
        GridContainer grid = new()
        {
            Columns = columns,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        grid.AddThemeConstantOverride("h_separation", 6);
        grid.AddThemeConstantOverride("v_separation", 6);

        foreach ((string name, Color color) in PaletteSwatches)
        {
            Color capturedColor = color;
            Button swatch = new()
            {
                CustomMinimumSize = swatchSize,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                TooltipText = name,
            };

            StyleBoxFlat normal = new()
            {
                BgColor = color,
                BorderColor = new Color(0.06f, 0.05f, 0.08f, 0.90f),
                BorderWidthLeft = 1,
                BorderWidthRight = 1,
                BorderWidthTop = 1,
                BorderWidthBottom = 1,
                CornerRadiusTopLeft = 3,
                CornerRadiusTopRight = 3,
                CornerRadiusBottomLeft = 3,
                CornerRadiusBottomRight = 3,
            };
            StyleBoxFlat hover = (StyleBoxFlat)normal.Duplicate();
            hover.BorderColor = BorderGold;
            hover.BorderWidthLeft = 2;
            hover.BorderWidthRight = 2;
            hover.BorderWidthTop = 2;
            hover.BorderWidthBottom = 2;

            swatch.AddThemeStyleboxOverride("normal", normal);
            swatch.AddThemeStyleboxOverride("hover", hover);
            swatch.AddThemeStyleboxOverride("pressed", hover);
            swatch.AddThemeStyleboxOverride("focus", hover);

            swatch.Pressed += () => ApplyActiveZoneColor(capturedColor);
            grid.AddChild(swatch);
        }

        return grid;
    }

    private VBoxContainer BuildHsvSliders()
    {
        VBoxContainer col = new();
        col.AddThemeConstantOverride("separation", 8);

        (_hueSlider, _hueValueLabel) = CreateSliderRow(
            col,
            label: "HUE",
            min: 0.0,
            max: 360.0,
            step: 1.0,
            onChanged: val =>
            {
                _activeH = (float)(val / 360.0);
                ApplyActiveHsvToZone();
            });

        (_satSlider, _satValueLabel) = CreateSliderRow(
            col,
            label: "SATURATION",
            min: 0.0,
            max: 100.0,
            step: 1.0,
            onChanged: val =>
            {
                _activeS = (float)(val / 100.0);
                ApplyActiveHsvToZone();
            });

        (_brightSlider, _brightValueLabel) = CreateSliderRow(
            col,
            label: "BRIGHTNESS",
            min: 8.0,
            max: 100.0,
            step: 1.0,
            onChanged: val =>
            {
                _activeV = (float)(val / 100.0);
                ApplyActiveHsvToZone();
            });

        return col;
    }

    private (HSlider Slider, Label ValueLabel) CreateSliderRow(
        VBoxContainer parent,
        string label,
        double min,
        double max,
        double step,
        Action<double> onChanged)
    {
        HBoxContainer row = new();
        row.AddThemeConstantOverride("separation", 10);
        parent.AddChild(row);

        Label nameLbl = new()
        {
            Text = label,
            CustomMinimumSize = new Vector2(96, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        nameLbl.AddThemeFontSizeOverride("font_size", 12);
        nameLbl.AddThemeColorOverride("font_color", TextParchment);
        row.AddChild(nameLbl);

        HSlider slider = new()
        {
            MinValue = min,
            MaxValue = max,
            Step = step,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            CustomMinimumSize = new Vector2(180, 22),
        };
        slider.ValueChanged += v =>
        {
            if (!_suppressSignals)
            {
                onChanged(v);
            }
        };
        row.AddChild(slider);

        Label valLbl = new()
        {
            Text = "0",
            CustomMinimumSize = new Vector2(44, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        valLbl.AddThemeFontSizeOverride("font_size", 12);
        valLbl.AddThemeColorOverride("font_color", TextGold);
        row.AddChild(valLbl);

        return (slider, valLbl);
    }

    private void PopulatePresetButtons(HFlowContainer container)
    {
        foreach (HeroClothingPreset preset in HeroAppearanceStore.CuratedPresets)
        {
            HeroClothingPreset captured = preset;
            Button btn = new()
            {
                CustomMinimumSize = new Vector2(104, 28),
                TooltipText = $"{preset.Name} dual-color theme",
            };

            StyleBoxFlat normal = new()
            {
                BgColor = new Color(0.12f, 0.11f, 0.16f, 0.96f),
                BorderColor = BorderBronze,
                BorderWidthLeft = 1,
                BorderWidthRight = 1,
                BorderWidthTop = 1,
                BorderWidthBottom = 1,
                CornerRadiusTopLeft = 3,
                CornerRadiusTopRight = 3,
                CornerRadiusBottomLeft = 3,
                CornerRadiusBottomRight = 3,
                ContentMarginLeft = 6,
                ContentMarginRight = 6,
                ContentMarginTop = 3,
                ContentMarginBottom = 3,
            };
            StyleBoxFlat hover = (StyleBoxFlat)normal.Duplicate();
            hover.BorderColor = BorderGold;
            hover.BgColor = new Color(0.18f, 0.16f, 0.22f, 0.98f);

            btn.AddThemeStyleboxOverride("normal", normal);
            btn.AddThemeStyleboxOverride("hover", hover);
            btn.AddThemeStyleboxOverride("pressed", hover);
            btn.AddThemeStyleboxOverride("focus", hover);

            HBoxContainer inner = new()
            {
                MouseFilter = MouseFilterEnum.Ignore,
                Alignment = BoxContainer.AlignmentMode.Center,
            };
            inner.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            inner.AddThemeConstantOverride("separation", 5);
            btn.AddChild(inner);

            inner.AddChild(new ColorRect
            {
                Color = preset.Primary,
                CustomMinimumSize = new Vector2(12, 12),
                SizeFlagsVertical = SizeFlags.ShrinkCenter,
                MouseFilter = MouseFilterEnum.Ignore,
            });

            inner.AddChild(new ColorRect
            {
                Color = preset.Secondary,
                CustomMinimumSize = new Vector2(12, 12),
                SizeFlagsVertical = SizeFlags.ShrinkCenter,
                MouseFilter = MouseFilterEnum.Ignore,
            });

            Label nameLbl = new()
            {
                Text = preset.Name,
                VerticalAlignment = VerticalAlignment.Center,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            nameLbl.AddThemeFontSizeOverride("font_size", 11);
            nameLbl.AddThemeColorOverride("font_color", TextParchment);
            inner.AddChild(nameLbl);

            btn.Pressed += () =>
            {
                ApplyAndEmitColors(HeroClothingColors.Custom(captured.Primary, captured.Secondary));
            };
            container.AddChild(btn);
        }
    }

    private Control BuildPreviewBox()
    {
        PanelContainer frame = new()
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(360, 420),
        };
        frame.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.045f, 0.042f, 0.065f, 1.0f),
            BorderColor = BorderBronze,
            BorderWidthLeft = 2,
            BorderWidthRight = 2,
            BorderWidthTop = 2,
            BorderWidthBottom = 2,
            CornerRadiusTopLeft = 4,
            CornerRadiusTopRight = 4,
            CornerRadiusBottomLeft = 4,
            CornerRadiusBottomRight = 4,
        });

        _viewportContainer = new SubViewportContainer
        {
            Stretch = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Stop,
            TooltipText = "Drag horizontally to rotate  •  Scroll wheel to zoom",
        };
        _viewportContainer.GuiInput += OnPreviewGuiInput;
        frame.AddChild(_viewportContainer);

        _previewViewport = new SubViewport
        {
            OwnWorld3D = true,
            TransparentBg = false,
            Msaa3D = Viewport.Msaa.Msaa4X,
            RenderTargetUpdateMode = SubViewport.UpdateMode.WhenVisible,
            Size = new Vector2I(540, 560),
        };
        _viewportContainer.AddChild(_previewViewport);

        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color(0.055f, 0.050f, 0.082f, 1.0f),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color(0.72f, 0.68f, 0.76f),
            AmbientLightEnergy = 0.90f,
        };
        _previewViewport.AddChild(new WorldEnvironment { Environment = env });

        _previewViewport.AddChild(new DirectionalLight3D
        {
            LightColor = new Color(1.00f, 0.93f, 0.82f),
            LightEnergy = 1.75f,
            RotationDegrees = new Vector3(-30.0f, 28.0f, 0.0f),
        });

        _previewViewport.AddChild(new DirectionalLight3D
        {
            LightColor = new Color(0.48f, 0.70f, 1.00f),
            LightEnergy = 0.85f,
            RotationDegrees = new Vector3(-16.0f, -145.0f, 0.0f),
        });

        _previewCamera = new Camera3D
        {
            Fov = 34.0f,
            Current = true,
        };
        _previewViewport.AddChild(_previewCamera);
        UpdateCameraTransform();

        _previewTurntable = new Node3D { Name = "Turntable" };
        _previewViewport.AddChild(_previewTurntable);

        _previewActor = new Hero3DActor { Name = "PreviewHero" };
        _previewTurntable.AddChild(_previewActor);

        return frame;
    }

    private void UpdateCameraTransform()
    {
        if (_previewCamera == null)
        {
            return;
        }

        _previewCamera.Position = new Vector3(0.0f, 1.24f, _cameraDistance);
        _previewCamera.LookAt(new Vector3(0.0f, 1.06f, 0.0f), Vector3.Up);
    }

    private void OnPreviewGuiInput(InputEvent @event)
    {
        if (@event is InputEventMouseButton mb)
        {
            if (mb.ButtonIndex == MouseButton.Left)
            {
                _draggingPreview = mb.Pressed;
                _lastDragX = mb.Position.X;
                AcceptEvent();
            }
            else if (mb.Pressed && mb.ButtonIndex == MouseButton.WheelUp)
            {
                _cameraDistance = Math.Clamp(_cameraDistance - 0.25f, MinCameraDistance, MaxCameraDistance);
                UpdateCameraTransform();
                AcceptEvent();
            }
            else if (mb.Pressed && mb.ButtonIndex == MouseButton.WheelDown)
            {
                _cameraDistance = Math.Clamp(_cameraDistance + 0.25f, MinCameraDistance, MaxCameraDistance);
                UpdateCameraTransform();
                AcceptEvent();
            }
        }
        else if (@event is InputEventMouseMotion mm && _draggingPreview)
        {
            float dx = mm.Position.X - _lastDragX;
            _lastDragX = mm.Position.X;
            _previewYaw = (_previewYaw + dx * 0.015f) % Mathf.Tau;
            AcceptEvent();
        }
    }

    private void OnExactPickerColorChanged(Color color)
    {
        if (_suppressSignals)
        {
            return;
        }

        ApplyActiveZoneColor(color);
    }

    private void ApplyActiveZoneColor(Color color)
    {
        color.ToHsv(out float h, out float s, out float v);
        if (s > 0.01f)
        {
            _activeH = h;
        }

        _activeS = s;
        _activeV = Math.Clamp(v, 0.08f, 1.0f);

        HeroClothingColors updated = _editingSecondary
            ? _currentColors.WithSecondary(color)
            : _currentColors.WithPrimary(color);
        ApplyAndEmitColors(updated, preserveActiveHsv: true);
    }

    private void ApplyActiveHsvToZone()
    {
        Color color = Color.FromHsv(_activeH, _activeS, _activeV);
        HeroClothingColors updated = _editingSecondary
            ? _currentColors.WithSecondary(color)
            : _currentColors.WithPrimary(color);
        ApplyAndEmitColors(updated, preserveActiveHsv: true);
    }

    private void OnSwapPressed()
    {
        HeroProfile profile = HeroData.GetProfile(_currentHero);
        Color p = _currentColors.GetEffectivePrimary(profile);
        Color s = _currentColors.GetEffectiveSecondary(profile);
        ApplyAndEmitColors(HeroClothingColors.Custom(s, p));
    }

    private void OnRandomizePressed()
    {
        int i1 = Random.Shared.Next(PaletteSwatches.Length);
        int i2 = (i1 + 2 + Random.Shared.Next(PaletteSwatches.Length - 3)) % PaletteSwatches.Length;
        ApplyAndEmitColors(HeroClothingColors.Custom(PaletteSwatches[i1].Color, PaletteSwatches[i2].Color));
    }

    private void OnResetPressed()
    {
        ApplyAndEmitColors(HeroClothingColors.Default);
    }

    private void ApplyAndEmitColors(HeroClothingColors colors, bool preserveActiveHsv = false)
    {
        _currentColors = colors;
        _store?.SetColors(_currentHero, colors, save: true);
        SyncWidgetsAndPreview(reloadModel: false, preserveActiveHsv: preserveActiveHsv);
        ColorsChanged?.Invoke(_currentHero, colors);
    }

    private void RefreshForCurrentHero(bool reloadModel)
    {
        if (!_built)
        {
            return;
        }

        SyncWidgetsAndPreview(reloadModel, preserveActiveHsv: false);
    }

    private void SyncWidgetsAndPreview(bool reloadModel, bool preserveActiveHsv)
    {
        HeroProfile profile = HeroData.GetProfile(_currentHero);

        if (_headerLabel != null)
        {
            _headerLabel.Text = $"CUSTOMIZE {profile.DisplayName.ToUpperInvariant()} — {profile.Title.ToUpperInvariant()}";
        }

        if (_primaryTabLabel != null)
        {
            _primaryTabLabel.Text = $"PRIMARY ({profile.PrimaryClothingLabel.ToUpperInvariant()})";
        }

        if (_secondaryTabLabel != null)
        {
            _secondaryTabLabel.Text = $"SECONDARY ({profile.SecondaryClothingLabel.ToUpperInvariant()})";
        }

        Color effPrimary = _currentColors.GetEffectivePrimary(profile);
        Color effSecondary = _currentColors.GetEffectiveSecondary(profile);
        if (_primaryTabChip != null)
        {
            _primaryTabChip.Color = effPrimary;
        }

        if (_secondaryTabChip != null)
        {
            _secondaryTabChip.Color = effSecondary;
        }

        UpdateZoneTabVisuals();
        if (!preserveActiveHsv)
        {
            SyncActiveZoneControlsFromCurrentColors();
        }
        else
        {
            SyncSlidersAndPickerFromActiveHsv();
        }

        if (_resetButton != null)
        {
            _resetButton.Disabled = !_currentColors.HasAnyOverride;
        }

        if (_previewActor != null)
        {
            if (reloadModel || _loadedPreviewHero != _currentHero)
            {
                _loadedPreviewHero = _currentHero;
                _previewActor.Initialize(
                    modelPath: profile.ModelPath,
                    heightUnits: profile.VisualHeightUnits,
                    shadowRadius: profile.ShadowRadius * 0.85f,
                    playerRingColor: null,
                    isAlwaysFlying: profile.IsAlwaysFlying,
                    stoneFormModelPath: null,
                    weapons: profile.Weapons,
                    preferredIdleAnims: profile.PreferredIdleAnims,
                    preferredMoveAnims: profile.PreferredMoveAnims,
                    preferredAttackAnims: profile.PreferredAttackAnims,
                    clothingMaskPath: profile.ClothingMaskPath,
                    primaryClothingBaseLuma: profile.PrimaryClothingBaseLuma,
                    secondaryClothingBaseLuma: profile.SecondaryClothingBaseLuma,
                    clothingColors: _currentColors);
            }
            else
            {
                _previewActor.SetClothingColors(_currentColors);
            }
        }
    }

    private void SyncActiveZoneControlsFromCurrentColors()
    {
        HeroProfile profile = HeroData.GetProfile(_currentHero);
        Color activeColor = _editingSecondary
            ? _currentColors.GetEffectiveSecondary(profile)
            : _currentColors.GetEffectivePrimary(profile);

        activeColor.ToHsv(out float h, out float s, out float v);
        if (s > 0.01f)
        {
            _activeH = h;
        }

        _activeS = s;
        _activeV = Math.Clamp(v, 0.08f, 1.0f);
        SyncSlidersAndPickerFromActiveHsv();
    }

    private void SyncSlidersAndPickerFromActiveHsv()
    {
        _suppressSignals = true;

        int hueDeg = (int)MathF.Round(_activeH * 360.0f) % 360;
        int satPct = (int)MathF.Round(_activeS * 100.0f);
        int brtPct = (int)MathF.Round(_activeV * 100.0f);

        if (_hueSlider != null) _hueSlider.Value = hueDeg;
        if (_satSlider != null) _satSlider.Value = satPct;
        if (_brightSlider != null) _brightSlider.Value = brtPct;

        if (_hueValueLabel != null) _hueValueLabel.Text = $"{hueDeg}°";
        if (_satValueLabel != null) _satValueLabel.Text = $"{satPct}%";
        if (_brightValueLabel != null) _brightValueLabel.Text = $"{brtPct}%";

        if (_exactColorPicker != null)
        {
            _exactColorPicker.Color = Color.FromHsv(_activeH, _activeS, _activeV);
        }

        _suppressSignals = false;
    }

    private void UpdateZoneTabVisuals()
    {
        ApplyZoneTabStyle(_primaryTabBtn, _primaryTabLabel, isActive: !_editingSecondary);
        ApplyZoneTabStyle(_secondaryTabBtn, _secondaryTabLabel, isActive: _editingSecondary);
    }

    private static void ApplyZoneTabStyle(Button? btn, Label? lbl, bool isActive)
    {
        if (btn == null)
        {
            return;
        }

        StyleBoxFlat box = new()
        {
            BgColor = isActive ? PanelTabActive : PanelTabIdle,
            BorderColor = isActive ? BorderGold : BorderBronze,
            BorderWidthLeft = isActive ? 2 : 1,
            BorderWidthRight = isActive ? 2 : 1,
            BorderWidthTop = isActive ? 2 : 1,
            BorderWidthBottom = isActive ? 2 : 1,
            CornerRadiusTopLeft = 4,
            CornerRadiusTopRight = 4,
            CornerRadiusBottomLeft = 4,
            CornerRadiusBottomRight = 4,
            ContentMarginLeft = 8,
            ContentMarginRight = 8,
            ContentMarginTop = 4,
            ContentMarginBottom = 4,
        };
        StyleBoxFlat hover = (StyleBoxFlat)box.Duplicate();
        hover.BorderColor = BorderGold;

        btn.AddThemeStyleboxOverride("normal", box);
        btn.AddThemeStyleboxOverride("hover", hover);
        btn.AddThemeStyleboxOverride("pressed", box);
        btn.AddThemeStyleboxOverride("focus", hover);

        lbl?.AddThemeColorOverride("font_color", isActive ? TextGold : TextParchment);
    }

    private static Label MakeSectionLabel(string text)
    {
        Label lbl = new() { Text = text };
        lbl.AddThemeFontSizeOverride("font_size", 11);
        lbl.AddThemeColorOverride("font_color", TextGold);
        return lbl;
    }

    private static PanelContainer CreatePanel(Color bg, Color border, int borderW, int padH, int padV)
    {
        PanelContainer panel = new();
        panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = bg,
            BorderColor = border,
            BorderWidthLeft = borderW,
            BorderWidthRight = borderW,
            BorderWidthTop = borderW,
            BorderWidthBottom = borderW,
            CornerRadiusTopLeft = 5,
            CornerRadiusTopRight = 5,
            CornerRadiusBottomLeft = 5,
            CornerRadiusBottomRight = 5,
            ContentMarginLeft = padH,
            ContentMarginRight = padH,
            ContentMarginTop = padV,
            ContentMarginBottom = padV,
        });
        return panel;
    }

    private static Button CreateStyledButton(string text, bool isPrimary = false)
    {
        Button btn = new() { Text = text };
        btn.AddThemeFontSizeOverride("font_size", 14);
        btn.AddThemeColorOverride("font_color", isPrimary ? TextGold : TextParchment);
        btn.AddThemeColorOverride("font_hover_color", Colors.White);

        StyleBoxFlat normal = new()
        {
            BgColor = isPrimary ? new Color(0.24f, 0.16f, 0.11f, 0.98f) : new Color(0.14f, 0.13f, 0.18f, 0.96f),
            BorderColor = isPrimary ? BorderGold : BorderBronze,
            BorderWidthLeft = 2,
            BorderWidthRight = 2,
            BorderWidthTop = 2,
            BorderWidthBottom = 2,
            CornerRadiusTopLeft = 4,
            CornerRadiusTopRight = 4,
            CornerRadiusBottomLeft = 4,
            CornerRadiusBottomRight = 4,
            ContentMarginLeft = 14,
            ContentMarginRight = 14,
            ContentMarginTop = 6,
            ContentMarginBottom = 6,
        };
        StyleBoxFlat hover = (StyleBoxFlat)normal.Duplicate();
        hover.BorderColor = BorderGold;
        hover.BgColor = isPrimary ? new Color(0.32f, 0.22f, 0.14f, 1.0f) : new Color(0.20f, 0.18f, 0.25f, 0.98f);

        btn.AddThemeStyleboxOverride("normal", normal);
        btn.AddThemeStyleboxOverride("hover", hover);
        btn.AddThemeStyleboxOverride("pressed", hover);
        btn.AddThemeStyleboxOverride("focus", hover);
        return btn;
    }

    private static Button CreateMiniButton(string text)
    {
        Button btn = new() { Text = text };
        btn.AddThemeFontSizeOverride("font_size", 11);
        btn.AddThemeColorOverride("font_color", TextParchment);
        btn.AddThemeColorOverride("font_hover_color", TextGold);

        StyleBoxFlat normal = new()
        {
            BgColor = new Color(0.14f, 0.13f, 0.18f, 0.96f),
            BorderColor = BorderBronze,
            BorderWidthLeft = 1,
            BorderWidthRight = 1,
            BorderWidthTop = 1,
            BorderWidthBottom = 1,
            CornerRadiusTopLeft = 3,
            CornerRadiusTopRight = 3,
            CornerRadiusBottomLeft = 3,
            CornerRadiusBottomRight = 3,
            ContentMarginLeft = 8,
            ContentMarginRight = 8,
            ContentMarginTop = 3,
            ContentMarginBottom = 3,
        };
        StyleBoxFlat hover = (StyleBoxFlat)normal.Duplicate();
        hover.BorderColor = BorderGold;

        btn.AddThemeStyleboxOverride("normal", normal);
        btn.AddThemeStyleboxOverride("hover", hover);
        btn.AddThemeStyleboxOverride("pressed", hover);
        btn.AddThemeStyleboxOverride("focus", hover);
        return btn;
    }
}
