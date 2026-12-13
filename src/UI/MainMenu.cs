using System;
using System.Collections.Generic;
using ArcaneGuantlet.Core;
using ArcaneGuantlet.Entities;
using Godot;

namespace ArcaneGuantlet.UI;

/// <summary>
/// Dark-fantasy retro title screen for Arcane Gauntlet.
/// Provides Solo Quest (with inline display-name &amp; hero quick-start), Online Co-op Lobby entry,
/// a local High Score Table view, and Quit.
/// </summary>
public partial class MainMenu : Control
{
    public event Action? StartSoloRequested;
    public event Action? OpenLobbyRequested;
    public event Action? QuitRequested;
    public event Action<MatchConfig>? StartMatchRequested;
    public event Action<MatchConfig, int>? DebugJumpToLevelRequested;
    public event Action<bool>? DebugGodModeToggled;

    /// <summary>
    /// When true (default), clicking Solo Quest opens the inline Solo Quick-Start panel on the title screen
    /// in addition to emitting <see cref="StartSoloRequested"/>. Set to false if an external coordinator
    /// routes Solo Quest to <see cref="LobbyScreen"/> instead.
    /// </summary>
    public bool UseInlineSoloSetup { get; set; } = true;

    public HighScoreStore HighScoreStore { get; private set; } = new();
    public KeybindStore KeybindStore { get; private set; } = new();
    public DisplaySettingsStore DisplaySettingsStore { get; private set; } = new();
    public GameplaySettingsStore GameplaySettingsStore { get; private set; } = new();
    public HeroAppearanceStore HeroAppearanceStore { get; private set; } = new();

    private enum OptionsTab : byte
    {
        Gameplay = 0,
        Display = 1,
        Keybinds = 2,
        Debug = 3,
    }

    private Control? _mainView;
    private Control? _soloView;
    private Control? _highScoresView;
    private Control? _optionsView;
    private Control? _gameplayOptionsTabContent;
    private Control? _displayOptionsTabContent;
    private Control? _keybindsTabContent;
    private Control? _debugOptionsTabContent;
    private DisplayOptionsPanel? _displayOptionsPanel;
    private DebugOptionsPanel? _debugOptionsPanel;
    private Button? _gameplayTabButton;
    private Button? _displayTabButton;
    private Button? _keybindsTabButton;
    private Button? _debugTabButton;
    private Button? _resetKeybindsButton;
    private readonly Dictionary<GameDifficulty, Button> _difficultyButtons = new();
    private Label? _difficultyDescriptionLabel;
    private HBoxContainer? _customSpawnRateRow;
    private SpinBox? _customSpawnRateSpin;
    private Label? _soloDifficultyLabel;
    private Label? _statusLabel;
    private Label? _footerLabel;
    private LineEdit? _soloNameInput;
    private VBoxContainer? _highScoreRowsContainer;
    private Button? _clearScoresButton;
    private bool _confirmClearArmed;

    private Label? _keybindHintLabel;
    private readonly Dictionary<BindableAction, KeybindRowControls> _keybindRows = new();
    private BindableAction? _listeningAction;
    private bool _listeningSecondary;
    private ulong _listenStartedFrame;

    private sealed class KeybindRowControls
    {
        public required Button PrimaryButton { get; init; }
        public required Button SecondaryButton { get; init; }
        public required Button ClearSecondaryButton { get; init; }
    }

    private HeroClass _selectedSoloHero = HeroClass.Grokk;
    private HeroClothingCustomizerPanel? _soloColorCustomizer;
    private readonly Dictionary<HeroClass, PanelContainer> _soloHeroCards = new();
    private readonly Dictionary<HeroClass, Button> _soloHeroButtons = new();

    private static readonly Color BgObsidian = new(0.055f, 0.050f, 0.075f, 1.0f);
    private static readonly Color PanelStone = new(0.105f, 0.098f, 0.135f, 0.96f);
    private static readonly Color PanelRecessed = new(0.075f, 0.070f, 0.098f, 0.96f);
    private static readonly Color BorderBronze = new(0.52f, 0.40f, 0.21f, 0.92f);
    private static readonly Color BorderGold = new(0.88f, 0.72f, 0.36f, 1.0f);
    private static readonly Color BorderCrimson = new(0.68f, 0.18f, 0.18f, 0.95f);
    private static readonly Color TextParchment = new(0.94f, 0.90f, 0.82f, 1.0f);
    private static readonly Color TextMuted = new(0.68f, 0.63f, 0.56f, 1.0f);
    private static readonly Color TextGold = new(0.92f, 0.77f, 0.42f, 1.0f);
    private static readonly Color TextCrimson = new(0.92f, 0.36f, 0.32f, 1.0f);

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;

        HighScoreStore.Load();
        KeybindStore.Load();
        DisplaySettingsStore.Load();
        GameplaySettingsStore.Load();
        HeroAppearanceStore.Load();
        KeybindStore.Changed += OnKeybindsChanged;
        GameplaySettingsStore.Changed += OnGameplaySettingsChanged;
        BuildUi();
        ShowMainPanel();
    }

    public override void _ExitTree()
    {
        KeybindStore.Changed -= OnKeybindsChanged;
        GameplaySettingsStore.Changed -= OnGameplaySettingsChanged;
    }

    public override void _Input(InputEvent @event)
    {
        if (_optionsView == null || !_optionsView.Visible)
        {
            return;
        }

        if (!_listeningAction.HasValue)
        {
            if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape })
            {
                ShowMainPanel();
                GetViewport().SetInputAsHandled();
            }

            return;
        }

        if (@event is InputEventKey keyEvent && keyEvent.Pressed && !keyEvent.Echo)
        {
            GetViewport().SetInputAsHandled();
            if (keyEvent.Keycode == Key.Escape && _listeningAction != BindableAction.Pause)
            {
                CancelRebindCapture("Rebinding cancelled.");
                return;
            }

            InputBinding binding = InputBinding.FromKey(keyEvent.Keycode);
            if (!binding.IsEmpty)
            {
                CompleteRebindCapture(binding);
            }

            return;
        }

        if (@event is InputEventMouseButton mouseEvent && mouseEvent.Pressed)
        {
            if (Engine.GetProcessFrames() == _listenStartedFrame)
            {
                return;
            }

            InputBinding binding = InputBinding.FromMouseButton(mouseEvent.ButtonIndex);
            if (!binding.IsEmpty)
            {
                GetViewport().SetInputAsHandled();
                CompleteRebindCapture(binding);
            }
        }
    }

    public void SetKeybindStore(KeybindStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (ReferenceEquals(KeybindStore, store))
        {
            RefreshKeybindUi();
            return;
        }

        KeybindStore.Changed -= OnKeybindsChanged;
        KeybindStore = store;
        KeybindStore.Changed += OnKeybindsChanged;
        RefreshKeybindUi();
    }

    public void SetDisplaySettingsStore(DisplaySettingsStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        DisplaySettingsStore = store;
        _displayOptionsPanel?.SetDisplaySettingsStore(store);
    }

    public void SetGameplaySettingsStore(GameplaySettingsStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (ReferenceEquals(GameplaySettingsStore, store))
        {
            RefreshDifficultyUi();
            return;
        }

        GameplaySettingsStore.Changed -= OnGameplaySettingsChanged;
        GameplaySettingsStore = store;
        GameplaySettingsStore.Changed += OnGameplaySettingsChanged;
        RefreshDifficultyUi();
    }

    public void SetHeroAppearanceStore(HeroAppearanceStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        HeroAppearanceStore = store;
        _soloColorCustomizer?.SetAppearanceStore(store);
    }

    public void RefreshHighScores(HighScoreStore? store = null)
    {
        if (store != null)
        {
            HighScoreStore = store;
        }
        else
        {
            HighScoreStore.Load();
        }

        PopulateHighScoreRows();
    }

    public void ShowMainPanel()
    {
        CancelRebindCapture();
        _confirmClearArmed = false;
        UpdateClearButtonLabel();
        if (_mainView != null) _mainView.Visible = true;
        if (_soloView != null) _soloView.Visible = false;
        if (_highScoresView != null) _highScoresView.Visible = false;
        if (_optionsView != null) _optionsView.Visible = false;
    }

    public void ShowSoloSetupPanel()
    {
        CancelRebindCapture();
        if (_mainView != null) _mainView.Visible = false;
        if (_soloView != null) _soloView.Visible = true;
        if (_highScoresView != null) _highScoresView.Visible = false;
        if (_optionsView != null) _optionsView.Visible = false;
        UpdateSoloHeroCardHighlights();
        RefreshDifficultyUi();
        _soloNameInput?.GrabFocus();
    }

    public void ShowHighScoresPanel()
    {
        CancelRebindCapture();
        _confirmClearArmed = false;
        UpdateClearButtonLabel();
        HighScoreStore.Load();
        PopulateHighScoreRows();

        if (_mainView != null) _mainView.Visible = false;
        if (_soloView != null) _soloView.Visible = false;
        if (_highScoresView != null) _highScoresView.Visible = true;
        if (_optionsView != null) _optionsView.Visible = false;
    }

    public void ShowOptionsPanel(bool openKeybindsTab = false)
    {
        CancelRebindCapture();
        _displayOptionsPanel?.SyncFromStore();
        RefreshDifficultyUi();
        RefreshKeybindUi();
        SetKeybindHint("Click any binding slot to rebind (Keyboard or Mouse). Press ESC to cancel.", isHighlight: false);
        SelectOptionsTab(openKeybindsTab ? OptionsTab.Keybinds : OptionsTab.Gameplay);

        if (_mainView != null) _mainView.Visible = false;
        if (_soloView != null) _soloView.Visible = false;
        if (_highScoresView != null) _highScoresView.Visible = false;
        if (_optionsView != null) _optionsView.Visible = true;
    }

    public void ShowKeybindsPanel()
    {
        ShowOptionsPanel(openKeybindsTab: true);
    }

    public void ShowStatusMessage(string message, bool isError = false)
    {
        if (_statusLabel == null)
        {
            return;
        }

        _statusLabel.Text = message ?? string.Empty;
        _statusLabel.Visible = !string.IsNullOrWhiteSpace(message);
        _statusLabel.AddThemeColorOverride("font_color", isError ? TextCrimson : TextGold);
    }

    public void ShowNotice(string message, bool isError = false)
    {
        ShowStatusMessage(message, isError);
    }

    public void ClearNotice()
    {
        ShowStatusMessage(string.Empty, isError: false);
    }

    private void BuildUi()
    {
        ColorRect backdrop = new()
        {
            Color = BgObsidian,
            MouseFilter = MouseFilterEnum.Stop,
        };
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(backdrop);

        // Outer ornamental stone frame
        MarginContainer outerMargin = new();
        outerMargin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        outerMargin.AddThemeConstantOverride("margin_left", 28);
        outerMargin.AddThemeConstantOverride("margin_right", 28);
        outerMargin.AddThemeConstantOverride("margin_top", 20);
        outerMargin.AddThemeConstantOverride("margin_bottom", 18);
        AddChild(outerMargin);

        VBoxContainer rootColumn = new();
        rootColumn.AddThemeConstantOverride("separation", 14);
        outerMargin.AddChild(rootColumn);

        // Title Banner
        VBoxContainer headerBox = new()
        {
            Alignment = BoxContainer.AlignmentMode.Center,
        };
        headerBox.AddThemeConstantOverride("separation", 4);
        rootColumn.AddChild(headerBox);

        Label titleLabel = new()
        {
            Text = "ARCANE GAUNTLET",
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        titleLabel.AddThemeFontSizeOverride("font_size", 52);
        titleLabel.AddThemeColorOverride("font_color", TextGold);
        titleLabel.AddThemeColorOverride("font_outline_color", new Color(0.10f, 0.06f, 0.03f, 1.0f));
        titleLabel.AddThemeConstantOverride("outline_size", 6);
        headerBox.AddChild(titleLabel);

        Label subtitleLabel = new()
        {
            Text = "20 FLOORS OF STONE, STEEL & SORCERY  •  1–4 PLAYER CO-OP",
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        subtitleLabel.AddThemeFontSizeOverride("font_size", 15);
        subtitleLabel.AddThemeColorOverride("font_color", TextMuted);
        headerBox.AddChild(subtitleLabel);

        _statusLabel = new Label
        {
            Text = string.Empty,
            HorizontalAlignment = HorizontalAlignment.Center,
            Visible = false,
        };
        _statusLabel.AddThemeFontSizeOverride("font_size", 15);
        _statusLabel.AddThemeColorOverride("font_color", TextGold);
        headerBox.AddChild(_statusLabel);

        // Center content stage
        CenterContainer centerStage = new()
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        rootColumn.AddChild(centerStage);

        _mainView = BuildMainView();
        centerStage.AddChild(_mainView);

        _soloView = BuildSoloSetupView();
        _soloView.Visible = false;
        centerStage.AddChild(_soloView);

        _highScoresView = BuildHighScoresView();
        _highScoresView.Visible = false;
        centerStage.AddChild(_highScoresView);

        _optionsView = BuildOptionsView();
        _optionsView.Visible = false;
        centerStage.AddChild(_optionsView);

        // Controls footer + version badge
        PanelContainer footerPanel = CreateStonePanel(PanelRecessed, BorderBronze, 1, 12, 6);
        rootColumn.AddChild(footerPanel);

        HBoxContainer footerRow = new()
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        footerRow.AddThemeConstantOverride("separation", 12);
        footerPanel.AddChild(footerRow);

        _footerLabel = new Label
        {
            Text = KeybindStore.FormatControlsFooter(),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
        };
        _footerLabel.AddThemeFontSizeOverride("font_size", 13);
        _footerLabel.AddThemeColorOverride("font_color", TextMuted);
        footerRow.AddChild(_footerLabel);

        string versionText = GetGameVersionText();
        if (!string.IsNullOrEmpty(versionText))
        {
            VSeparator versionSep = new();
            footerRow.AddChild(versionSep);

            Label versionLabel = new()
            {
                Text = versionText,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
            };
            versionLabel.AddThemeFontSizeOverride("font_size", 13);
            versionLabel.AddThemeColorOverride("font_color", TextParchment);
            footerRow.AddChild(versionLabel);
        }

        // Full-screen hero clothing color customization overlay
        _soloColorCustomizer = new HeroClothingCustomizerPanel();
        _soloColorCustomizer.SetAppearanceStore(HeroAppearanceStore);
        _soloColorCustomizer.SelectHeroRequested += hero =>
        {
            _selectedSoloHero = hero;
            UpdateSoloHeroCardHighlights();
        };
        AddChild(_soloColorCustomizer);
    }

    private static string GetGameVersionText()
    {
        string version = ProjectSettings.GetSetting("application/config/version", string.Empty).AsString().Trim();
        if (string.IsNullOrEmpty(version))
        {
            return string.Empty;
        }

        return version.StartsWith("v", StringComparison.OrdinalIgnoreCase)
            ? version
            : $"v{version}";
    }

    private Control BuildMainView()
    {
        PanelContainer card = CreateStonePanel(PanelStone, BorderGold, 2, 34, 28);
        card.CustomMinimumSize = new Vector2(440, 0);

        VBoxContainer vbox = new();
        vbox.AddThemeConstantOverride("separation", 14);
        card.AddChild(vbox);

        Label heading = new()
        {
            Text = "DESCEND INTO THE DUNGEON",
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        heading.AddThemeFontSizeOverride("font_size", 18);
        heading.AddThemeColorOverride("font_color", TextParchment);
        vbox.AddChild(heading);

        HSeparator sep = new();
        vbox.AddChild(sep);

        Button soloBtn = CreateStyledButton("SOLO QUEST", isPrimary: true);
        soloBtn.Pressed += OnSoloQuestPressed;
        vbox.AddChild(soloBtn);

        Button lobbyBtn = CreateStyledButton("ONLINE CO-OP LOBBY");
        lobbyBtn.Pressed += () => OpenLobbyRequested?.Invoke();
        vbox.AddChild(lobbyBtn);

        Button highScoresBtn = CreateStyledButton("HIGH SCORES");
        highScoresBtn.Pressed += ShowHighScoresPanel;
        vbox.AddChild(highScoresBtn);

        Button optionsBtn = CreateStyledButton("OPTIONS");
        optionsBtn.Pressed += () => ShowOptionsPanel(openKeybindsTab: false);
        vbox.AddChild(optionsBtn);

        Button quitBtn = CreateStyledButton("QUIT", isDanger: true);
        quitBtn.Pressed += () => QuitRequested?.Invoke();
        vbox.AddChild(quitBtn);

        return card;
    }

    private Control BuildSoloSetupView()
    {
        PanelContainer card = CreateStonePanel(PanelStone, BorderGold, 2, 24, 20);
        card.CustomMinimumSize = new Vector2(1060, 0);

        VBoxContainer vbox = new();
        vbox.AddThemeConstantOverride("separation", 14);
        card.AddChild(vbox);

        // Top row: heading + Display Name input
        HBoxContainer topRow = new();
        topRow.AddThemeConstantOverride("separation", 16);
        vbox.AddChild(topRow);

        Label heading = new()
        {
            Text = "SOLO QUEST — CHOOSE YOUR HERO",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            VerticalAlignment = VerticalAlignment.Center,
        };
        heading.AddThemeFontSizeOverride("font_size", 22);
        heading.AddThemeColorOverride("font_color", TextGold);
        topRow.AddChild(heading);

        Label nameLabel = new()
        {
            Text = "DISPLAY NAME:",
            VerticalAlignment = VerticalAlignment.Center,
        };
        nameLabel.AddThemeFontSizeOverride("font_size", 14);
        nameLabel.AddThemeColorOverride("font_color", TextParchment);
        topRow.AddChild(nameLabel);

        _soloNameInput = new LineEdit
        {
            PlaceholderText = MatchConfig.DefaultPlayerName,
            MaxLength = MatchConfig.MaxDisplayNameLength,
            CustomMinimumSize = new Vector2(220, 36),
        };
        ApplyLineEditStyle(_soloNameInput);
        topRow.AddChild(_soloNameInput);

        // 4 Hero cards
        HBoxContainer heroRow = new();
        heroRow.AddThemeConstantOverride("separation", 12);
        vbox.AddChild(heroRow);

        foreach (HeroProfile profile in HeroData.Profiles)
        {
            PanelContainer heroCard = BuildSoloHeroCard(profile);
            heroRow.AddChild(heroCard);
        }

        // Bottom actions
        HBoxContainer actionsRow = new();
        actionsRow.AddThemeConstantOverride("separation", 14);
        vbox.AddChild(actionsRow);

        _soloDifficultyLabel = new Label
        {
            Text = string.Empty,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _soloDifficultyLabel.AddThemeFontSizeOverride("font_size", 14);
        _soloDifficultyLabel.AddThemeColorOverride("font_color", TextGold);
        actionsRow.AddChild(_soloDifficultyLabel);

        Button backBtn = CreateStyledButton("BACK");
        backBtn.CustomMinimumSize = new Vector2(150, 44);
        backBtn.Pressed += ShowMainPanel;
        actionsRow.AddChild(backBtn);

        Button startBtn = CreateStyledButton("ENTER DUNGEON", isPrimary: true);
        startBtn.CustomMinimumSize = new Vector2(240, 44);
        startBtn.Pressed += OnStartSoloMatchPressed;
        actionsRow.AddChild(startBtn);

        UpdateSoloHeroCardHighlights();
        return card;
    }

    private PanelContainer BuildSoloHeroCard(HeroProfile profile)
    {
        PanelContainer card = CreateStonePanel(PanelRecessed, BorderBronze, 2, 12, 12);
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        card.CustomMinimumSize = new Vector2(240, 320);

        VBoxContainer vbox = new();
        vbox.AddThemeConstantOverride("separation", 8);
        card.AddChild(vbox);

        // Portrait + Name
        HBoxContainer top = new();
        top.AddThemeConstantOverride("separation", 10);
        vbox.AddChild(top);

        TextureRect portrait = new()
        {
            CustomMinimumSize = new Vector2(64, 64),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            Texture = LoadTextureSafe(profile.PortraitSpritePath),
        };
        top.AddChild(portrait);

        VBoxContainer nameCol = new()
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center,
        };
        top.AddChild(nameCol);

        Label nameLbl = new()
        {
            Text = profile.DisplayName.ToUpperInvariant(),
        };
        nameLbl.AddThemeFontSizeOverride("font_size", 18);
        nameLbl.AddThemeColorOverride("font_color", profile.PlayerColor with { A = 1.0f });
        nameCol.AddChild(nameLbl);

        Label titleLbl = new()
        {
            Text = profile.Title,
        };
        titleLbl.AddThemeFontSizeOverride("font_size", 13);
        titleLbl.AddThemeColorOverride("font_color", TextMuted);
        nameCol.AddChild(titleLbl);

        // Stats summary
        Label statsLbl = new()
        {
            Text =
                $"Armor: {FormatPips(profile.ArmorStat)}   Melee: {FormatPips(profile.MeleeStat)}\n" +
                $"Power: {FormatPips(profile.ShotPowerStat)}   Magic: {FormatPips(profile.MagicStat)}\n" +
                $"Shot:  {FormatPips(profile.ShotSpeedStat)}   Speed: {FormatPips(profile.MoveSpeedStat)}",
        };
        statsLbl.AddThemeFontSizeOverride("font_size", 12);
        statsLbl.AddThemeColorOverride("font_color", TextParchment);
        vbox.AddChild(statsLbl);

        // Potion & Passive
        (string potionText, string passiveText) = GetHeroAbilitySummary(profile.HeroClass);

        Label abilityLbl = new()
        {
            Text = $"Potion: {potionText}\nPassive: {passiveText}",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        abilityLbl.AddThemeFontSizeOverride("font_size", 12);
        abilityLbl.AddThemeColorOverride("font_color", TextMuted);
        vbox.AddChild(abilityLbl);

        HBoxContainer cardBtnRow = new();
        cardBtnRow.AddThemeConstantOverride("separation", 6);
        vbox.AddChild(cardBtnRow);

        Button selectBtn = CreateStyledButton($"SELECT {profile.DisplayName.ToUpperInvariant()}");
        selectBtn.CustomMinimumSize = new Vector2(0, 36);
        selectBtn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        HeroClass capturedClass = profile.HeroClass;
        selectBtn.Pressed += () =>
        {
            _selectedSoloHero = capturedClass;
            UpdateSoloHeroCardHighlights();
        };
        cardBtnRow.AddChild(selectBtn);

        Button customizeBtn = CreateStyledButton("CUSTOMIZE");
        customizeBtn.CustomMinimumSize = new Vector2(92, 36);
        customizeBtn.AddThemeFontSizeOverride("font_size", 12);
        customizeBtn.TooltipText = $"Customize {profile.DisplayName}'s clothing colors";
        customizeBtn.Pressed += () =>
        {
            _soloColorCustomizer?.OpenForHero(capturedClass, isAlreadySelected: _selectedSoloHero == capturedClass);
        };
        cardBtnRow.AddChild(customizeBtn);

        _soloHeroCards[profile.HeroClass] = card;
        _soloHeroButtons[profile.HeroClass] = selectBtn;
        return card;
    }

    private Control BuildHighScoresView()
    {
        PanelContainer card = CreateStonePanel(PanelStone, BorderGold, 2, 24, 20);
        card.CustomMinimumSize = new Vector2(860, 440);

        VBoxContainer vbox = new();
        vbox.AddThemeConstantOverride("separation", 12);
        card.AddChild(vbox);

        Label heading = new()
        {
            Text = "HALL OF HEROES — LOCAL HIGH SCORES",
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        heading.AddThemeFontSizeOverride("font_size", 24);
        heading.AddThemeColorOverride("font_color", TextGold);
        vbox.AddChild(heading);

        // Column headers
        HBoxContainer headerRow = CreateScoreRowLayout(
            "#", "HERO NAME", "CLASS", "FLOOR", "SCORE", "OUTCOME",
            TextGold, isHeader: true);
        vbox.AddChild(headerRow);

        HSeparator sep = new();
        vbox.AddChild(sep);

        ScrollContainer scroll = new()
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 270),
        };
        vbox.AddChild(scroll);

        _highScoreRowsContainer = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        _highScoreRowsContainer.AddThemeConstantOverride("separation", 6);
        scroll.AddChild(_highScoreRowsContainer);

        PopulateHighScoreRows();

        HBoxContainer footerRow = new();
        vbox.AddChild(footerRow);

        _clearScoresButton = CreateStyledButton("CLEAR SCORES", isDanger: true);
        _clearScoresButton.CustomMinimumSize = new Vector2(180, 40);
        _clearScoresButton.Pressed += OnClearScoresPressed;
        footerRow.AddChild(_clearScoresButton);

        Control footerSpacer = new()
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        footerRow.AddChild(footerSpacer);

        Button backBtn = CreateStyledButton("BACK TO TITLE", isPrimary: true);
        backBtn.CustomMinimumSize = new Vector2(190, 40);
        backBtn.Pressed += ShowMainPanel;
        footerRow.AddChild(backBtn);

        return card;
    }

    private Control BuildOptionsView()
    {
        PanelContainer card = CreateStonePanel(PanelStone, BorderGold, 2, 24, 18);
        card.CustomMinimumSize = new Vector2(860, 480);

        VBoxContainer vbox = new();
        vbox.AddThemeConstantOverride("separation", 10);
        card.AddChild(vbox);

        Label heading = new()
        {
            Text = "OPTIONS",
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        heading.AddThemeFontSizeOverride("font_size", 24);
        heading.AddThemeColorOverride("font_color", TextGold);
        vbox.AddChild(heading);

        // Tab switcher row
        HBoxContainer tabRow = new()
        {
            Alignment = BoxContainer.AlignmentMode.Center,
        };
        tabRow.AddThemeConstantOverride("separation", 10);
        vbox.AddChild(tabRow);

        _gameplayTabButton = CreateOptionsTabButton("GAMEPLAY");
        _gameplayTabButton.Pressed += () => SelectOptionsTab(OptionsTab.Gameplay);
        tabRow.AddChild(_gameplayTabButton);

        _displayTabButton = CreateOptionsTabButton("DISPLAY");
        _displayTabButton.Pressed += () => SelectOptionsTab(OptionsTab.Display);
        tabRow.AddChild(_displayTabButton);

        _keybindsTabButton = CreateOptionsTabButton("CONTROLS & KEYBINDS");
        _keybindsTabButton.Pressed += () => SelectOptionsTab(OptionsTab.Keybinds);
        tabRow.AddChild(_keybindsTabButton);

        if (OS.IsDebugBuild())
        {
            _debugTabButton = CreateOptionsTabButton("DEBUG");
            _debugTabButton.Pressed += () => SelectOptionsTab(OptionsTab.Debug);
            tabRow.AddChild(_debugTabButton);
        }

        HSeparator topSep = new();
        vbox.AddChild(topSep);

        // Tab 0: Gameplay Options (Difficulty)
        VBoxContainer gameplayContainer = new()
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        gameplayContainer.AddThemeConstantOverride("separation", 14);
        vbox.AddChild(gameplayContainer);

        PanelContainer diffRowPanel = CreateStonePanel(PanelRecessed, new Color(0.28f, 0.23f, 0.16f, 0.55f), 1, 16, 14);
        gameplayContainer.AddChild(diffRowPanel);

        VBoxContainer diffVBox = new();
        diffVBox.AddThemeConstantOverride("separation", 12);
        diffRowPanel.AddChild(diffVBox);

        VBoxContainer diffHeader = new();
        diffHeader.AddThemeConstantOverride("separation", 2);
        diffVBox.AddChild(diffHeader);

        Label diffTitle = new()
        {
            Text = "DIFFICULTY",
        };
        diffTitle.AddThemeFontSizeOverride("font_size", 16);
        diffTitle.AddThemeColorOverride("font_color", TextParchment);
        diffHeader.AddChild(diffTitle);

        Label diffSubtitle = new()
        {
            Text = "Choose dungeon pacing and revival rules for Solo Quest and hosted Co-op runs.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        diffSubtitle.AddThemeFontSizeOverride("font_size", 12);
        diffSubtitle.AddThemeColorOverride("font_color", TextMuted);
        diffHeader.AddChild(diffSubtitle);

        HBoxContainer diffButtonsRow = new()
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        diffButtonsRow.AddThemeConstantOverride("separation", 10);
        diffVBox.AddChild(diffButtonsRow);

        _difficultyButtons.Clear();
        GameDifficulty[] difficulties =
        [
            GameDifficulty.Easy,
            GameDifficulty.Normal,
            GameDifficulty.Hard,
            GameDifficulty.Hardcore,
            GameDifficulty.Custom,
        ];
        for (int i = 0; i < difficulties.Length; i++)
        {
            GameDifficulty diff = difficulties[i];
            Button diffBtn = CreateOptionsTabButton(GameplaySettingsStore.GetDisplayName(diff).ToUpperInvariant());
            diffBtn.CustomMinimumSize = new Vector2(0, 42);
            diffBtn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            diffBtn.Pressed += () => GameplaySettingsStore.SetDifficulty(diff);
            diffButtonsRow.AddChild(diffBtn);
            _difficultyButtons[diff] = diffBtn;
        }

        _difficultyDescriptionLabel = new Label
        {
            Text = string.Empty,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        _difficultyDescriptionLabel.AddThemeFontSizeOverride("font_size", 14);
        _difficultyDescriptionLabel.AddThemeColorOverride("font_color", TextGold);
        diffVBox.AddChild(_difficultyDescriptionLabel);

        _customSpawnRateRow = new HBoxContainer { Visible = false };
        _customSpawnRateRow.AddThemeConstantOverride("separation", 10);
        diffVBox.AddChild(_customSpawnRateRow);

        Label customRateLabel = new() { Text = "SPAWN RATE (0.1 - 100, 1 = Normal)", VerticalAlignment = VerticalAlignment.Center };
        customRateLabel.AddThemeFontSizeOverride("font_size", 14);
        customRateLabel.AddThemeColorOverride("font_color", TextParchment);
        _customSpawnRateRow.AddChild(customRateLabel);

        _customSpawnRateSpin = new SpinBox
        {
            MinValue = GameplaySettingsStore.MinCustomSpawnRate,
            MaxValue = GameplaySettingsStore.MaxCustomSpawnRate,
            Step = 0.1,
            Value = GameplaySettingsStore.CustomSpawnRate,
            Suffix = "x",
            CustomMinimumSize = new Vector2(130, 34),
        };
        _customSpawnRateSpin.ValueChanged += value => GameplaySettingsStore.SetCustomSpawnRate((float)value);
        _customSpawnRateRow.AddChild(_customSpawnRateSpin);

        PanelContainer mpNotePanel = CreateStonePanel(PanelRecessed, new Color(0.28f, 0.23f, 0.16f, 0.45f), 1, 16, 10);
        gameplayContainer.AddChild(mpNotePanel);

        Label mpNoteLabel = new()
        {
            Text = "Multiplayer uses the same difficulty spawn-rate scaling and Hardcore no-revive rules, while keeping mob health identical to single player.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        mpNoteLabel.AddThemeFontSizeOverride("font_size", 12);
        mpNoteLabel.AddThemeColorOverride("font_color", TextMuted);
        mpNotePanel.AddChild(mpNoteLabel);

        _gameplayOptionsTabContent = gameplayContainer;

        // Tab 1: Display Options
        VBoxContainer displayContainer = new()
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Visible = false,
        };
        displayContainer.AddThemeConstantOverride("separation", 10);
        vbox.AddChild(displayContainer);

        _displayOptionsPanel = new DisplayOptionsPanel();
        _displayOptionsPanel.SetDisplaySettingsStore(DisplaySettingsStore);
        displayContainer.AddChild(_displayOptionsPanel);
        _displayOptionsTabContent = displayContainer;

        // Tab 2: Controls & Keybinds
        VBoxContainer keybindsContainer = new()
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Visible = false,
        };
        keybindsContainer.AddThemeConstantOverride("separation", 8);
        vbox.AddChild(keybindsContainer);

        _keybindHintLabel = new Label
        {
            Text = "Click any binding slot to rebind (Keyboard or Mouse). Press ESC to cancel.",
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        _keybindHintLabel.AddThemeFontSizeOverride("font_size", 14);
        _keybindHintLabel.AddThemeColorOverride("font_color", TextMuted);
        keybindsContainer.AddChild(_keybindHintLabel);

        // Column headers
        HBoxContainer headerRow = new()
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        headerRow.AddThemeConstantOverride("separation", 10);
        headerRow.AddChild(MakeCell("ACTION", 220, TextGold, 13, HorizontalAlignment.Left, expand: true));
        headerRow.AddChild(MakeCell("PRIMARY", 150, TextGold, 13, HorizontalAlignment.Center));
        headerRow.AddChild(MakeCell("SECONDARY", 150, TextGold, 13, HorizontalAlignment.Center));
        headerRow.AddChild(MakeCell(string.Empty, 36, TextGold, 13, HorizontalAlignment.Center));
        headerRow.AddChild(MakeCell("GAMEPAD", 150, TextGold, 13, HorizontalAlignment.Right));
        keybindsContainer.AddChild(headerRow);

        HSeparator sep = new();
        keybindsContainer.AddChild(sep);

        ScrollContainer scroll = new()
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 240),
        };
        keybindsContainer.AddChild(scroll);

        VBoxContainer rowsContainer = new()
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        rowsContainer.AddThemeConstantOverride("separation", 6);
        scroll.AddChild(rowsContainer);

        _keybindRows.Clear();
        IReadOnlyList<BindableActionMetadata> actions = KeybindStore.Actions;
        for (int i = 0; i < actions.Count; i++)
        {
            BindableActionMetadata meta = actions[i];
            BindableAction capturedAction = meta.Action;

            HBoxContainer row = new()
            {
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
            };
            row.AddThemeConstantOverride("separation", 10);

            Label actionLbl = MakeCell(meta.DisplayName, 220, TextParchment, 15, HorizontalAlignment.Left, expand: true);
            actionLbl.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(actionLbl);

            Button primaryBtn = CreateKeybindSlotButton();
            primaryBtn.Pressed += () => BeginRebindCapture(capturedAction, isSecondary: false);
            row.AddChild(primaryBtn);

            Button secondaryBtn = CreateKeybindSlotButton();
            secondaryBtn.Pressed += () => BeginRebindCapture(capturedAction, isSecondary: true);
            row.AddChild(secondaryBtn);

            Button clearBtn = CreateKeybindClearButton();
            clearBtn.Pressed += () => OnClearSecondaryBindingPressed(capturedAction);
            row.AddChild(clearBtn);

            Label padLbl = MakeCell(meta.GamepadHint, 150, TextMuted, 13, HorizontalAlignment.Right);
            padLbl.VerticalAlignment = VerticalAlignment.Center;
            row.AddChild(padLbl);

            PanelContainer rowPanel = CreateStonePanel(
                i % 2 == 0 ? PanelRecessed : new Color(0.09f, 0.085f, 0.12f, 0.85f),
                new Color(0.28f, 0.23f, 0.16f, 0.45f),
                1, 10, 5);
            rowPanel.AddChild(row);
            rowsContainer.AddChild(rowPanel);

            _keybindRows[meta.Action] = new KeybindRowControls
            {
                PrimaryButton = primaryBtn,
                SecondaryButton = secondaryBtn,
                ClearSecondaryButton = clearBtn,
            };
        }

        _keybindsTabContent = keybindsContainer;

        if (OS.IsDebugBuild())
        {
            VBoxContainer debugContainer = new()
            {
                SizeFlagsVertical = SizeFlags.ExpandFill,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                Visible = false,
            };
            debugContainer.AddThemeConstantOverride("separation", 10);
            vbox.AddChild(debugContainer);

            _debugOptionsPanel = new DebugOptionsPanel();
            _debugOptionsPanel.SetJumpSubtitle("Start a solo run directly on any floor number.");
            _debugOptionsPanel.GodModeToggled += enabled => DebugGodModeToggled?.Invoke(enabled);
            _debugOptionsPanel.JumpToLevelRequested += TriggerDebugLevelJump;
            debugContainer.AddChild(_debugOptionsPanel);
            _debugOptionsTabContent = debugContainer;
        }

        HSeparator footerSep = new();
        vbox.AddChild(footerSep);

        HBoxContainer footerRow = new();
        vbox.AddChild(footerRow);

        _resetKeybindsButton = CreateStyledButton("RESET DEFAULTS", isDanger: true);
        _resetKeybindsButton.CustomMinimumSize = new Vector2(190, 40);
        _resetKeybindsButton.Pressed += OnResetKeybindsPressed;
        footerRow.AddChild(_resetKeybindsButton);

        Control footerSpacer = new()
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        footerRow.AddChild(footerSpacer);

        Button backBtn = CreateStyledButton("BACK TO TITLE", isPrimary: true);
        backBtn.CustomMinimumSize = new Vector2(190, 40);
        backBtn.Pressed += ShowMainPanel;
        footerRow.AddChild(backBtn);

        RefreshDifficultyUi();
        RefreshKeybindUi();
        SelectOptionsTab(OptionsTab.Gameplay);
        return card;
    }

    private void SelectOptionsTab(OptionsTab tab)
    {
        CancelRebindCapture();

        bool isGameplay = tab == OptionsTab.Gameplay;
        bool isDisplay = tab == OptionsTab.Display;
        bool isKeybinds = tab == OptionsTab.Keybinds;
        bool isDebug = tab == OptionsTab.Debug && OS.IsDebugBuild();

        if (_gameplayOptionsTabContent != null) _gameplayOptionsTabContent.Visible = isGameplay;
        if (_displayOptionsTabContent != null) _displayOptionsTabContent.Visible = isDisplay;
        if (_keybindsTabContent != null) _keybindsTabContent.Visible = isKeybinds;
        if (_debugOptionsTabContent != null) _debugOptionsTabContent.Visible = isDebug;
        if (_resetKeybindsButton != null) _resetKeybindsButton.Visible = isKeybinds;

        if (_gameplayTabButton != null)
        {
            ApplyOptionsTabButtonStyle(_gameplayTabButton, isActive: isGameplay);
        }

        if (_displayTabButton != null)
        {
            ApplyOptionsTabButtonStyle(_displayTabButton, isActive: isDisplay);
        }

        if (_keybindsTabButton != null)
        {
            ApplyOptionsTabButtonStyle(_keybindsTabButton, isActive: isKeybinds);
        }

        if (_debugTabButton != null)
        {
            ApplyOptionsTabButtonStyle(_debugTabButton, isActive: isDebug);
        }

        if (isGameplay)
        {
            RefreshDifficultyUi();
        }
        else if (isDisplay)
        {
            _displayOptionsPanel?.SyncFromStore();
        }
    }

    private void OnGameplaySettingsChanged()
    {
        RefreshDifficultyUi();
    }

    private void RefreshDifficultyUi()
    {
        GameDifficulty active = GameplaySettingsStore.Difficulty;

        foreach ((GameDifficulty diff, Button btn) in _difficultyButtons)
        {
            bool isSelected = diff == active;
            if (isSelected && diff == GameDifficulty.Hardcore)
            {
                btn.AddThemeColorOverride("font_color", TextCrimson);
                btn.AddThemeStyleboxOverride("normal", CreateStyleBox(new Color(0.28f, 0.08f, 0.09f, 1.0f), BorderCrimson, 2, 14, 6));
                btn.AddThemeStyleboxOverride("hover", CreateStyleBox(new Color(0.36f, 0.11f, 0.12f, 1.0f), BorderGold, 2, 14, 6));
                btn.AddThemeStyleboxOverride("pressed", CreateStyleBox(PanelRecessed, BorderCrimson, 2, 14, 6));
                btn.AddThemeStyleboxOverride("focus", CreateStyleBox(new Color(0.36f, 0.11f, 0.12f, 1.0f), BorderGold, 2, 14, 6));
            }
            else
            {
                ApplyOptionsTabButtonStyle(btn, isActive: isSelected);
            }
        }

        if (_difficultyDescriptionLabel != null)
        {
            _difficultyDescriptionLabel.Text = GameplaySettingsStore.GetDescription(active, GameplaySettingsStore.CustomSpawnRate);
            _difficultyDescriptionLabel.AddThemeColorOverride(
                "font_color",
                active == GameDifficulty.Hardcore ? TextCrimson : TextGold);
        }

        if (_customSpawnRateRow != null)
        {
            _customSpawnRateRow.Visible = active == GameDifficulty.Custom;
        }

        if (_customSpawnRateSpin != null)
        {
            _customSpawnRateSpin.SetValueNoSignal(GameplaySettingsStore.CustomSpawnRate);
        }

        if (_soloDifficultyLabel != null)
        {
            string name = GameplaySettingsStore.GetDisplayName(active).ToUpperInvariant();
            if (active == GameDifficulty.Custom)
            {
                name += $" ({GameplaySettingsStore.CustomSpawnRate:0.#}x)";
            }

            _soloDifficultyLabel.Text = active == GameDifficulty.Hardcore
                ? $"DIFFICULTY: {name} (NO REVIVES)"
                : $"DIFFICULTY: {name}";
            _soloDifficultyLabel.AddThemeColorOverride(
                "font_color",
                active == GameDifficulty.Hardcore ? TextCrimson : TextGold);
        }
    }

    private static Button CreateOptionsTabButton(string text)
    {
        Button btn = new()
        {
            Text = text,
            CustomMinimumSize = new Vector2(220, 38),
            MouseDefaultCursorShape = CursorShape.PointingHand,
            FocusMode = FocusModeEnum.None,
        };
        btn.AddThemeFontSizeOverride("font_size", 14);
        btn.AddThemeColorOverride("font_hover_color", Colors.White);
        return btn;
    }

    private static void ApplyOptionsTabButtonStyle(Button btn, bool isActive)
    {
        Color normalFill = isActive
            ? new Color(0.28f, 0.21f, 0.10f, 1.0f)
            : new Color(0.12f, 0.11f, 0.16f, 0.96f);
        Color hoverFill = isActive
            ? new Color(0.35f, 0.26f, 0.12f, 1.0f)
            : new Color(0.19f, 0.17f, 0.24f, 1.0f);
        Color border = isActive ? BorderGold : BorderBronze;
        Color textColor = isActive ? TextGold : TextMuted;

        btn.AddThemeColorOverride("font_color", textColor);
        btn.AddThemeStyleboxOverride("normal", CreateStyleBox(normalFill, border, isActive ? 2 : 1, 14, 6));
        btn.AddThemeStyleboxOverride("hover", CreateStyleBox(hoverFill, BorderGold, 2, 14, 6));
        btn.AddThemeStyleboxOverride("pressed", CreateStyleBox(PanelRecessed, BorderGold, 2, 14, 6));
        btn.AddThemeStyleboxOverride("focus", CreateStyleBox(hoverFill, BorderGold, 2, 14, 6));
    }

    private void BeginRebindCapture(BindableAction action, bool isSecondary)
    {
        _listeningAction = action;
        _listeningSecondary = isSecondary;
        _listenStartedFrame = Engine.GetProcessFrames();

        if (_keybindRows.TryGetValue(action, out KeybindRowControls? controls))
        {
            Button activeBtn = isSecondary ? controls.SecondaryButton : controls.PrimaryButton;
            activeBtn.ReleaseFocus();
        }

        BindableActionMetadata meta = KeybindStore.GetMetadata(action);
        string slotName = isSecondary ? "Secondary" : "Primary";
        string prompt = action == BindableAction.Pause
            ? $"Listening for '{meta.DisplayName}' ({slotName})... Press any key or mouse button (including ESC)."
            : $"Listening for '{meta.DisplayName}' ({slotName})... Press a key or mouse button, or ESC to cancel.";
        SetKeybindHint(prompt, isHighlight: true);
        RefreshKeybindUi();
    }

    private void CompleteRebindCapture(InputBinding binding)
    {
        if (!_listeningAction.HasValue)
        {
            return;
        }

        BindableAction action = _listeningAction.Value;
        bool isSecondary = _listeningSecondary;
        _listeningAction = null;

        BindableAction? conflict = KeybindStore.SetBinding(action, isSecondary, binding);
        BindableActionMetadata meta = KeybindStore.GetMetadata(action);

        if (conflict.HasValue)
        {
            BindableActionMetadata conflictMeta = KeybindStore.GetMetadata(conflict.Value);
            SetKeybindHint(
                $"Bound '{meta.DisplayName}' to {binding.GetDisplayName()} (unbound from '{conflictMeta.DisplayName}').",
                isHighlight: true);
        }
        else
        {
            SetKeybindHint($"Bound '{meta.DisplayName}' to {binding.GetDisplayName()}.", isHighlight: false);
        }

        RefreshKeybindUi();
    }

    private void CancelRebindCapture(string? message = null)
    {
        bool wasListening = _listeningAction.HasValue;
        _listeningAction = null;

        if (wasListening)
        {
            RefreshKeybindUi();
            if (!string.IsNullOrEmpty(message))
            {
                SetKeybindHint(message, isHighlight: false);
            }
        }
    }

    private void OnClearSecondaryBindingPressed(BindableAction action)
    {
        CancelRebindCapture();
        KeybindStore.ClearBinding(action, isSecondary: true);
        BindableActionMetadata meta = KeybindStore.GetMetadata(action);
        SetKeybindHint($"Cleared secondary binding for '{meta.DisplayName}'.", isHighlight: false);
    }

    private void OnResetKeybindsPressed()
    {
        CancelRebindCapture();
        KeybindStore.ResetToDefaults();
        SetKeybindHint("All keybinds restored to defaults.", isHighlight: true);
    }

    private void OnKeybindsChanged()
    {
        RefreshKeybindUi();
    }

    private void RefreshKeybindUi()
    {
        if (_footerLabel != null)
        {
            _footerLabel.Text = KeybindStore.FormatControlsFooter();
        }

        foreach ((BindableAction action, KeybindRowControls controls) in _keybindRows)
        {
            ActionBindingPair pair = KeybindStore.GetBindings(action);
            bool listeningPrimary = _listeningAction == action && !_listeningSecondary;
            bool listeningSecondary = _listeningAction == action && _listeningSecondary;

            ApplyKeybindSlotButtonState(
                controls.PrimaryButton,
                listeningPrimary ? "PRESS KEY..." : pair.Primary.GetDisplayName(),
                isListening: listeningPrimary,
                isEmpty: !listeningPrimary && pair.Primary.IsEmpty);

            ApplyKeybindSlotButtonState(
                controls.SecondaryButton,
                listeningSecondary ? "PRESS KEY..." : pair.Secondary.GetDisplayName(),
                isListening: listeningSecondary,
                isEmpty: !listeningSecondary && pair.Secondary.IsEmpty);

            controls.ClearSecondaryButton.Disabled = pair.Secondary.IsEmpty;
        }
    }

    private void SetKeybindHint(string message, bool isHighlight)
    {
        if (_keybindHintLabel == null)
        {
            return;
        }

        _keybindHintLabel.Text = message;
        _keybindHintLabel.AddThemeColorOverride("font_color", isHighlight ? TextGold : TextMuted);
    }

    private static Button CreateKeybindSlotButton()
    {
        Button btn = new()
        {
            CustomMinimumSize = new Vector2(150, 34),
            MouseDefaultCursorShape = CursorShape.PointingHand,
            FocusMode = FocusModeEnum.None,
        };
        btn.AddThemeFontSizeOverride("font_size", 14);
        btn.AddThemeColorOverride("font_hover_color", Colors.White);
        return btn;
    }

    private static void ApplyKeybindSlotButtonState(Button btn, string text, bool isListening, bool isEmpty)
    {
        btn.Text = text;
        Color normalFill = isListening
            ? new Color(0.32f, 0.23f, 0.09f, 1.0f)
            : new Color(0.12f, 0.11f, 0.16f, 0.96f);
        Color hoverFill = isListening
            ? new Color(0.38f, 0.27f, 0.11f, 1.0f)
            : new Color(0.19f, 0.17f, 0.24f, 1.0f);
        Color border = isListening ? BorderGold : BorderBronze;
        Color textColor = isListening ? TextGold : (isEmpty ? TextMuted : TextParchment);

        btn.AddThemeColorOverride("font_color", textColor);
        btn.AddThemeStyleboxOverride("normal", CreateStyleBox(normalFill, border, isListening ? 2 : 1, 10, 4));
        btn.AddThemeStyleboxOverride("hover", CreateStyleBox(hoverFill, BorderGold, 2, 10, 4));
        btn.AddThemeStyleboxOverride("pressed", CreateStyleBox(PanelRecessed, BorderGold, 2, 10, 4));
        btn.AddThemeStyleboxOverride("focus", CreateStyleBox(hoverFill, BorderGold, 2, 10, 4));
    }

    private static Button CreateKeybindClearButton()
    {
        Button btn = new()
        {
            Text = "×",
            TooltipText = "Clear secondary binding",
            CustomMinimumSize = new Vector2(36, 34),
            MouseDefaultCursorShape = CursorShape.PointingHand,
            FocusMode = FocusModeEnum.None,
        };
        btn.AddThemeFontSizeOverride("font_size", 16);
        btn.AddThemeColorOverride("font_color", TextMuted);
        btn.AddThemeColorOverride("font_hover_color", TextCrimson);
        btn.AddThemeColorOverride("font_disabled_color", new Color(0.35f, 0.32f, 0.30f, 0.45f));
        btn.AddThemeStyleboxOverride("normal", CreateStyleBox(new Color(0.11f, 0.09f, 0.12f, 0.9f), new Color(0.32f, 0.24f, 0.18f, 0.6f), 1, 4, 2));
        btn.AddThemeStyleboxOverride("hover", CreateStyleBox(new Color(0.26f, 0.10f, 0.10f, 0.95f), BorderCrimson, 1, 4, 2));
        btn.AddThemeStyleboxOverride("pressed", CreateStyleBox(PanelRecessed, BorderCrimson, 1, 4, 2));
        btn.AddThemeStyleboxOverride("disabled", CreateStyleBox(new Color(0.08f, 0.075f, 0.10f, 0.5f), new Color(0.22f, 0.19f, 0.16f, 0.3f), 1, 4, 2));
        return btn;
    }

    private void PopulateHighScoreRows()
    {
        if (_highScoreRowsContainer == null)
        {
            return;
        }

        foreach (Node child in _highScoreRowsContainer.GetChildren())
        {
            child.QueueFree();
        }

        IReadOnlyList<HighScoreEntry> entries = HighScoreStore.Entries;
        if (entries.Count == 0)
        {
            Label emptyLbl = new()
            {
                Text = "No heroes have etched their name in stone yet.\nEnter the Gauntlet to claim the first high score!",
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                CustomMinimumSize = new Vector2(0, 140),
            };
            emptyLbl.AddThemeFontSizeOverride("font_size", 16);
            emptyLbl.AddThemeColorOverride("font_color", TextMuted);
            _highScoreRowsContainer.AddChild(emptyLbl);
            return;
        }

        for (int i = 0; i < entries.Count; i++)
        {
            HighScoreEntry entry = entries[i];
            Color rowColor = i == 0 ? TextGold : TextParchment;
            string outcome = entry.Victory ? "VICTORY" : "FALLEN";
            HBoxContainer row = CreateScoreRowLayout(
                $"#{i + 1}",
                entry.PlayerName,
                entry.HeroClass,
                $"Floor {entry.FloorReached}",
                entry.Score.ToString("N0"),
                outcome,
                rowColor,
                isHeader: false);

            PanelContainer rowPanel = CreateStonePanel(
                i % 2 == 0 ? PanelRecessed : new Color(0.09f, 0.085f, 0.12f, 0.85f),
                i == 0 ? BorderGold : new Color(0.28f, 0.23f, 0.16f, 0.45f),
                1, 10, 6);
            rowPanel.AddChild(row);
            _highScoreRowsContainer.AddChild(rowPanel);
        }
    }

    private void OnSoloQuestPressed()
    {
        StartSoloRequested?.Invoke();
        if (UseInlineSoloSetup)
        {
            ShowSoloSetupPanel();
        }
    }

    private void OnStartSoloMatchPressed()
    {
        string displayName = MatchConfig.SanitizeDisplayName(_soloNameInput?.Text);
        MatchConfig config = MatchConfig.CreateSolo(
            displayName,
            _selectedSoloHero,
            difficulty: GameplaySettingsStore.Difficulty,
            customSpawnRate: GameplaySettingsStore.CustomSpawnRate,
            clothingColors: HeroAppearanceStore.GetColors(_selectedSoloHero));
        StartMatchRequested?.Invoke(config);
    }

    public void SetDebugGodMode(bool enabled)
    {
        _debugOptionsPanel?.SetGodMode(enabled);
    }

    private void TriggerDebugLevelJump(int targetLevel)
    {
        if (!OS.IsDebugBuild())
        {
            return;
        }

        int clampedLevel = Math.Max(1, targetLevel);
        string displayName = MatchConfig.SanitizeDisplayName(_soloNameInput?.Text);
        MatchConfig config = MatchConfig.CreateSolo(
            displayName,
            _selectedSoloHero,
            difficulty: GameplaySettingsStore.Difficulty,
            customSpawnRate: GameplaySettingsStore.CustomSpawnRate,
            clothingColors: HeroAppearanceStore.GetColors(_selectedSoloHero));
        DebugJumpToLevelRequested?.Invoke(config, clampedLevel);
    }

    private void OnClearScoresPressed()
    {
        if (!_confirmClearArmed)
        {
            _confirmClearArmed = true;
            UpdateClearButtonLabel();
            return;
        }

        _confirmClearArmed = false;
        HighScoreStore.Clear();
        PopulateHighScoreRows();
        UpdateClearButtonLabel();
    }

    private void UpdateClearButtonLabel()
    {
        if (_clearScoresButton != null)
        {
            _clearScoresButton.Text = _confirmClearArmed ? "CONFIRM CLEAR?" : "CLEAR SCORES";
        }
    }

    private void UpdateSoloHeroCardHighlights()
    {
        foreach (HeroProfile profile in HeroData.Profiles)
        {
            bool selected = profile.HeroClass == _selectedSoloHero;
            if (_soloHeroCards.TryGetValue(profile.HeroClass, out PanelContainer? card))
            {
                Color border = selected ? (profile.PlayerColor with { A = 1.0f }) : BorderBronze;
                Color fill = selected ? new Color(0.15f, 0.135f, 0.19f, 0.98f) : PanelRecessed;
                card.AddThemeStyleboxOverride("panel", CreateStyleBox(fill, border, selected ? 3 : 1, 12, 12));
            }

            if (_soloHeroButtons.TryGetValue(profile.HeroClass, out Button? btn))
            {
                btn.Text = selected ? $"SELECTED ({profile.DisplayName.ToUpperInvariant()})" : $"SELECT {profile.DisplayName.ToUpperInvariant()}";
            }
        }
    }

    private static HBoxContainer CreateScoreRowLayout(
        string rank,
        string name,
        string hero,
        string floor,
        string score,
        string outcome,
        Color textColor,
        bool isHeader)
    {
        HBoxContainer row = new()
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        row.AddThemeConstantOverride("separation", 10);

        int fontSize = isHeader ? 13 : 15;
        row.AddChild(MakeCell(rank, 54, textColor, fontSize, HorizontalAlignment.Left));
        row.AddChild(MakeCell(name, 220, textColor, fontSize, HorizontalAlignment.Left, expand: true));
        row.AddChild(MakeCell(hero, 120, textColor, fontSize, HorizontalAlignment.Left));
        row.AddChild(MakeCell(floor, 100, textColor, fontSize, HorizontalAlignment.Right));
        row.AddChild(MakeCell(score, 130, isHeader ? textColor : TextGold, fontSize, HorizontalAlignment.Right));
        row.AddChild(MakeCell(outcome, 100, outcome == "VICTORY" ? TextGold : TextMuted, fontSize, HorizontalAlignment.Right));
        return row;
    }

    private static Label MakeCell(string text, float minWidth, Color color, int fontSize, HorizontalAlignment align, bool expand = false)
    {
        Label lbl = new()
        {
            Text = text,
            CustomMinimumSize = new Vector2(minWidth, 0),
            HorizontalAlignment = align,
            SizeFlagsHorizontal = expand ? SizeFlags.ExpandFill : SizeFlags.ShrinkBegin,
            ClipText = true,
        };
        lbl.AddThemeFontSizeOverride("font_size", fontSize);
        lbl.AddThemeColorOverride("font_color", color);
        return lbl;
    }

    private static (string Potion, string Passive) GetHeroAbilitySummary(HeroClass heroClass)
    {
        return heroClass switch
        {
            HeroClass.Grokk => ("Bloodrage (+50% dmg & speed 6s)", "Troll Hide (+25% food heal)"),
            HeroClass.Vesper => ("Petrify (freeze foes 3s)", "Stone Form (-50% dmg, +30% regen idle)"),
            HeroClass.Malachar => ("Summon Pit (6s Imp Turret)", "Imp Fetch (auto-grab nearby loot)"),
            HeroClass.Nyx => ("Shadowstep (invisible 3s)", "Venom Blades (+10 poison after 1s)"),
            HeroClass.Mythic => ("Sanctuary Bloom (+75 HP & 6s drain pause)", "Fae Aura & Hover (flies, slows nearby drain, 1.5s revives, aid bolts)"),
            _ => ("Soul Blast", "None"),
        };
    }

    private static string FormatPips(int stat)
    {
        int clamped = Math.Clamp(stat, 0, 5);
        return new string('■', clamped) + new string('□', 5 - clamped);
    }

    private static Texture2D? LoadTextureSafe(string resourcePath)
    {
        if (string.IsNullOrWhiteSpace(resourcePath))
        {
            return null;
        }

        if (ResourceLoader.Exists(resourcePath))
        {
            Texture2D? loaded = ResourceLoader.Load<Texture2D>(resourcePath);
            if (loaded != null)
            {
                return loaded;
            }
        }

        string globalPath = ProjectSettings.GlobalizePath(resourcePath);
        if (System.IO.File.Exists(globalPath))
        {
            var image = new Image();
            if (image.Load(globalPath) == Error.Ok)
            {
                image.GenerateMipmaps();
                return ImageTexture.CreateFromImage(image);
            }
        }

        return null;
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

    private static void ApplyLineEditStyle(LineEdit input)
    {
        input.AddThemeFontSizeOverride("font_size", 15);
        input.AddThemeColorOverride("font_color", TextParchment);
        input.AddThemeColorOverride("font_placeholder_color", TextMuted);
        input.AddThemeStyleboxOverride("normal", CreateStyleBox(PanelRecessed, BorderBronze, 2, 10, 6));
        input.AddThemeStyleboxOverride("focus", CreateStyleBox(PanelRecessed, BorderGold, 2, 10, 6));
    }
}
