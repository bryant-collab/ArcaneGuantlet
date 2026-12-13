using System;
using System.Collections.Generic;
using ArcaneGuantlet.Core;
using ArcaneGuantlet.Entities;
using Godot;

namespace ArcaneGuantlet.UI;

/// <summary>
/// Pre-game Lobby Screen supporting Solo setup, Online Host Lobby (with Join Code + Copy,
/// Friendly Fire toggle, and 4-slot party roster), and Online Client Join mode (Join Code / IP entry).
/// Allows each player to freely choose any hero, including duplicate heroes across slots.
/// </summary>
public partial class LobbyScreen : Control
{
    public event Action<MatchConfig>? StartMatchRequested;
    public event Action? BackRequested;

    /// <summary>Phase 7 ENet hook: emitted when a client clicks Connect with a Join Code or IP:Port.</summary>
    public event Action<string>? JoinByCodeRequested;

    /// <summary>Phase 7 ENet hook: emitted when the local player updates display name, hero, ready state, or clothing colors.</summary>
    public event Action<string, HeroClass, bool, HeroClothingColors>? LocalPlayerChanged;

    /// <summary>Phase 7 ENet hook: emitted when the host toggles Friendly Fire.</summary>
    public event Action<bool>? FriendlyFireChanged;

    /// <summary>Host-only hook: emitted when the host changes match difficulty.</summary>
    public event Action<GameDifficulty, float>? DifficultyChanged;

    /// <summary>Phase 7 ENet hook: emitted when the user switches between Host Lobby (true) and Join Game (false).</summary>
    public event Action<bool>? ModeChanged;

    /// <summary>Host-only hook: emitted when the host clicks "+ NPC" on an open party slot.</summary>
    public event Action<int>? AddNpcRequested;

    /// <summary>Host-only hook: emitted when the host clicks remove on an NPC party slot.</summary>
    public event Action<int>? RemoveNpcRequested;

    /// <summary>Host-only hook: emitted when the host cycles an NPC teammate's hero class.</summary>
    public event Action<int>? CycleNpcHeroRequested;

    private readonly MatchConfig _config = MatchConfig.CreateHostLobby(
        MatchConfig.DefaultPlayerName,
        HeroClass.Grokk);

    private Label? _titleLabel;
    private HBoxContainer? _modeSwitchRow;
    private Button? _hostModeBtn;
    private Button? _joinModeBtn;

    private LineEdit? _displayNameInput;
    private CheckButton? _friendlyFireToggle;
    private OptionButton? _difficultyDropdown;
    private bool _suppressDifficultySignal;
    private SpinBox? _customSpawnRateSpin;
    private CheckButton? _readyToggle;

    private Control? _hostNetworkPanel;
    private Label? _joinCodeHeaderLabel;
    private Label? _joinCodeValueLabel;
    private Button? _copyCodeButton;
    private Control? _backupAddressRow;
    private Label? _backupAddressValueLabel;
    private Button? _copyBackupButton;
    private string _backupAddress = string.Empty;
    private Label? _hostHintLabel;

    private Control? _clientJoinPanel;
    private LineEdit? _joinCodeInput;
    private Button? _connectButton;
    private Label? _connectionStatusLabel;

    private Button? _startQuestButton;
    private bool _hostServerReady;

    private readonly SlotRowWidgets[] _slotWidgets = new SlotRowWidgets[GameSimulation.MaxPlayers];
    private readonly Dictionary<HeroClass, HeroCardWidgets> _heroCards = new();
    private HeroAppearanceStore _heroAppearanceStore = new();
    private HeroClothingCustomizerPanel? _clothingCustomizer;

    private static readonly Color BgObsidian = new(0.055f, 0.050f, 0.075f, 1.0f);
    private static readonly Color PanelStone = new(0.105f, 0.098f, 0.135f, 0.96f);
    private static readonly Color PanelRecessed = new(0.075f, 0.070f, 0.098f, 0.96f);
    private static readonly Color BorderBronze = new(0.52f, 0.40f, 0.21f, 0.92f);
    private static readonly Color BorderGold = new(0.88f, 0.72f, 0.36f, 1.0f);
    private static readonly Color BorderMuted = new(0.28f, 0.26f, 0.32f, 0.75f);
    private static readonly Color TextParchment = new(0.94f, 0.90f, 0.82f, 1.0f);
    private static readonly Color TextMuted = new(0.66f, 0.62f, 0.56f, 1.0f);
    private static readonly Color TextGold = new(0.92f, 0.77f, 0.42f, 1.0f);
    private static readonly Color TextCrimson = new(0.92f, 0.36f, 0.32f, 1.0f);
    private static readonly Color TextReady = new(0.42f, 0.88f, 0.48f, 1.0f);
    private static readonly Color TextNpc = new(0.42f, 0.82f, 0.96f, 1.0f);

    private sealed class SlotRowWidgets
    {
        public required PanelContainer Panel { get; init; }
        public required ColorRect SlotColorBar { get; init; }
        public required TextureRect Portrait { get; init; }
        public required Label SlotTagLabel { get; init; }
        public required Label PlayerNameLabel { get; init; }
        public required Label HeroNameLabel { get; init; }
        public required Label ReadyBadgeLabel { get; init; }
        public Button? AddNpcButton { get; init; }
        public Button? CycleNpcHeroButton { get; init; }
        public Button? RemoveNpcButton { get; init; }
    }

    private sealed class HeroCardWidgets
    {
        public required PanelContainer Card { get; init; }
        public required Button SelectButton { get; init; }
        public required Label LockBadge { get; init; }
    }

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;

        _heroAppearanceStore.Load();
        _config.LocalPlayer.ClothingColors = _heroAppearanceStore.GetColors(_config.LocalPlayer.HeroClass);
        BuildUi();
        RefreshAllUi();
    }

    public void SetHeroAppearanceStore(HeroAppearanceStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _heroAppearanceStore = store;
        _config.LocalPlayer.ClothingColors = _heroAppearanceStore.GetColors(_config.LocalPlayer.HeroClass);
        _clothingCustomizer?.SetAppearanceStore(store);
    }

    /// <summary>
    /// Configures the lobby for Solo or Online Co-op (Host or Client Join).
    /// </summary>
    public void ConfigureForMode(bool isOnlineCoop, bool isHost = true, string? joinCode = null)
    {
        _config.IsOnlineCoop = isOnlineCoop;
        _config.IsHost = isHost;
        _config.LocalSlot = 0;

        if (isOnlineCoop && isHost)
        {
            _hostServerReady = false;
            _config.JoinCode = string.IsNullOrWhiteSpace(joinCode)
                ? "OPENING..."
                : joinCode.Trim().ToUpperInvariant();
        }
        else if (!isOnlineCoop)
        {
            _hostServerReady = false;
            _config.JoinCode = string.Empty;
            _config.FriendlyFireEnabled = false;
        }
        else
        {
            _hostServerReady = false;
            SetConnectionStatus("Enter a host join code or direct IP to join.", isError: false);
        }

        // Reset remote slots when switching modes locally
        for (int i = 1; i < GameSimulation.MaxPlayers; i++)
        {
            _config.Slots[i].Occupied = false;
            _config.Slots[i].DisplayName = string.Empty;
            _config.Slots[i].Ready = false;
            _config.Slots[i].IsNpc = false;
        }

        _config.Slots[0].Occupied = true;
        _config.Slots[0].DisplayName = MatchConfig.SanitizeDisplayName(_displayNameInput?.Text ?? _config.Slots[0].DisplayName);
        _config.Slots[0].Ready = isHost || !isOnlineCoop;
        _config.Slots[0].IsNpc = false;

        if (_copyCodeButton != null)
        {
            _copyCodeButton.Text = "COPY";
        }

        _backupAddress = string.Empty;
        if (_backupAddressRow != null)
        {
            _backupAddressRow.Visible = false;
        }
        if (_copyBackupButton != null)
        {
            _copyBackupButton.Text = "COPY";
        }

        if (_joinCodeHeaderLabel != null)
        {
            _joinCodeHeaderLabel.Text = "LOBBY JOIN CODE";
        }

        if (_joinCodeValueLabel != null)
        {
            _joinCodeValueLabel.AddThemeColorOverride("font_color", TextGold);
        }

        if (_hostHintLabel != null)
        {
            _hostHintLabel.Text = $"Opening UDP Port {MatchConfig.DefaultPort} • Checking UPnP...";
            _hostHintLabel.AddThemeColorOverride("font_color", TextMuted);
        }

        RefreshAllUi();
    }

    public void SetJoinCode(string joinCode, string? networkHint = null)
    {
        _config.JoinCode = string.IsNullOrWhiteSpace(joinCode)
            ? MatchConfig.GeneratePlaceholderJoinCode()
            : joinCode.Trim().ToUpperInvariant();

        if (_joinCodeValueLabel != null)
        {
            _joinCodeValueLabel.Text = _config.JoinCode;
        }

        if (_hostHintLabel != null && !string.IsNullOrWhiteSpace(networkHint))
        {
            _hostHintLabel.Text = networkHint;
        }
    }

    public void SetLocalSlot(int slotIndex)
    {
        _config.LocalSlot = Math.Clamp(slotIndex, 0, GameSimulation.MaxPlayers - 1);
        RefreshAllUi();
    }

    public void SetFriendlyFireState(bool enabled)
    {
        _config.FriendlyFireEnabled = enabled;
        if (_friendlyFireToggle != null)
        {
            _friendlyFireToggle.SetPressedNoSignal(enabled);
        }
    }

    public void SetDifficulty(GameDifficulty difficulty, float customSpawnRate = GameplaySettingsStore.DefaultCustomSpawnRate)
    {
        _config.Difficulty = difficulty;
        _config.CustomSpawnRate = GameplaySettingsStore.SanitizeCustomSpawnRate(customSpawnRate);
        SyncDifficultyDropdown();
    }

    public void SetHostServerReady(bool isReady)
    {
        _hostServerReady = isReady;
        RefreshAllUi();
    }

    public void ResetToDisconnectedClientState()
    {
        HeroClass currentHero = _config.LocalPlayer.HeroClass;
        string currentName = MatchConfig.SanitizeDisplayName(_displayNameInput?.Text ?? _config.LocalPlayer.DisplayName);

        _config.LocalSlot = 0;
        _config.FriendlyFireEnabled = false;

        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            _config.Slots[i].Occupied = false;
            _config.Slots[i].DisplayName = string.Empty;
            _config.Slots[i].Ready = false;
            _config.Slots[i].IsNpc = false;
        }

        _config.Slots[0].Occupied = true;
        _config.Slots[0].DisplayName = currentName;
        _config.Slots[0].HeroClass = currentHero;
        _config.Slots[0].Ready = false;

        RefreshAllUi();
    }

    public void SetHostFallbackInfo(string joinCodeOrDirectIp, string hintText, bool upnpSucceeded, string? backupAddress = null)
    {
        string value = string.IsNullOrWhiteSpace(joinCodeOrDirectIp)
            ? $"127.0.0.1:{MatchConfig.DefaultPort}"
            : joinCodeOrDirectIp.Trim();

        _config.JoinCode = value;

        if (_joinCodeHeaderLabel != null)
        {
            _joinCodeHeaderLabel.Text = upnpSucceeded
                ? "LOBBY JOIN CODE"
                : "DIRECT IP (UPnP FALLBACK)";
        }

        if (_joinCodeValueLabel != null)
        {
            _joinCodeValueLabel.Text = value;
            _joinCodeValueLabel.AddThemeColorOverride("font_color", upnpSucceeded ? TextGold : TextParchment);
        }

        if (_hostHintLabel != null)
        {
            _hostHintLabel.Text = hintText ?? string.Empty;
            _hostHintLabel.AddThemeColorOverride("font_color", upnpSucceeded ? TextMuted : TextGold);
        }

        if (_copyCodeButton != null)
        {
            _copyCodeButton.Text = "COPY";
            _copyCodeButton.Disabled = IsPlaceholderOrErrorJoinCode(_config.JoinCode);
        }

        _backupAddress = upnpSucceeded && !string.IsNullOrWhiteSpace(backupAddress)
            ? backupAddress.Trim()
            : string.Empty;

        bool hasBackup = !string.IsNullOrEmpty(_backupAddress);
        if (_backupAddressValueLabel != null)
        {
            _backupAddressValueLabel.Text = hasBackup ? $"Backup: {_backupAddress}" : string.Empty;
        }
        if (_copyBackupButton != null)
        {
            _copyBackupButton.Text = "COPY";
            _copyBackupButton.Disabled = !hasBackup;
        }
        if (_backupAddressRow != null)
        {
            _backupAddressRow.Visible = hasBackup;
        }
    }

    /// <summary>
    /// Applies a full authoritative lobby state snapshot from <see cref="Net.LobbyNetSession"/>.
    /// </summary>
    public void ApplyNetworkState(MatchConfig synced)
    {
        ArgumentNullException.ThrowIfNull(synced);

        _config.LocalSlot = Math.Clamp(synced.LocalSlot, 0, GameSimulation.MaxPlayers - 1);
        _config.FriendlyFireEnabled = synced.FriendlyFireEnabled;
        _config.Difficulty = synced.Difficulty;
        _config.CustomSpawnRate = synced.CustomSpawnRate;

        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            PlayerSlotConfig src = synced.Slots[i];
            PlayerSlotConfig dst = _config.Slots[i];
            dst.Occupied = src.Occupied;
            dst.DisplayName = src.Occupied ? MatchConfig.SanitizeDisplayName(src.DisplayName) : string.Empty;
            dst.HeroClass = src.HeroClass;
            dst.Ready = src.Occupied && src.Ready;
            dst.IsNpc = src.Occupied && src.IsNpc;
            dst.ClothingColors = src.Occupied ? src.ClothingColors : HeroClothingColors.Default;
        }

        RefreshAllUi();
    }

    public void SetConnectionStatus(string statusText, bool isError = false)
    {
        if (_connectionStatusLabel == null)
        {
            return;
        }

        _connectionStatusLabel.Text = statusText ?? string.Empty;
        _connectionStatusLabel.AddThemeColorOverride("font_color", isError ? TextCrimson : TextGold);
    }

    /// <summary>
    /// Updates a lobby slot (used by host/client network sync in Phase 7) and refreshes UI.
    /// </summary>
    public void ApplySlotState(int slotIndex, bool occupied, string displayName, HeroClass heroClass, bool ready)
    {
        if (slotIndex < 0 || slotIndex >= GameSimulation.MaxPlayers)
        {
            return;
        }

        PlayerSlotConfig slot = _config.Slots[slotIndex];
        slot.Occupied = occupied;
        slot.DisplayName = occupied ? MatchConfig.SanitizeDisplayName(displayName) : string.Empty;
        slot.HeroClass = heroClass;
        slot.Ready = occupied && ready;

        RefreshAllUi();
    }

    /// <summary>
    /// Selects <paramref name="heroClass"/> for <paramref name="slotIndex"/>. Duplicate heroes across slots are allowed.
    /// </summary>
    public bool TrySelectHero(int slotIndex, HeroClass heroClass)
    {
        if (slotIndex < 0 || slotIndex >= GameSimulation.MaxPlayers)
        {
            return false;
        }

        _config.Slots[slotIndex].HeroClass = heroClass;
        if (slotIndex == _config.LocalSlot)
        {
            _config.Slots[slotIndex].ClothingColors = _heroAppearanceStore.GetColors(heroClass);
        }

        RefreshAllUi();

        if (slotIndex == _config.LocalSlot)
        {
            EmitLocalPlayerChanged();
        }

        return true;
    }

    public MatchConfig BuildMatchConfig()
    {
        MatchConfig snapshot = _config.Clone();
        snapshot.LocalPlayer.DisplayName = MatchConfig.SanitizeDisplayName(_displayNameInput?.Text ?? snapshot.LocalPlayer.DisplayName);
        snapshot.LocalPlayer.Occupied = true;
        snapshot.LocalPlayer.ClothingColors = _heroAppearanceStore.GetColors(snapshot.LocalPlayer.HeroClass);
        snapshot.Seed = MatchConfig.GenerateRandomSeed();
        return snapshot;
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

        MarginContainer outerMargin = new();
        outerMargin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        outerMargin.AddThemeConstantOverride("margin_left", 24);
        outerMargin.AddThemeConstantOverride("margin_right", 24);
        outerMargin.AddThemeConstantOverride("margin_top", 16);
        outerMargin.AddThemeConstantOverride("margin_bottom", 16);
        AddChild(outerMargin);

        VBoxContainer rootCol = new();
        rootCol.AddThemeConstantOverride("separation", 12);
        outerMargin.AddChild(rootCol);

        // Top Bar: Title + Host/Join Mode Switch + Back
        HBoxContainer topBar = new();
        topBar.AddThemeConstantOverride("separation", 12);
        rootCol.AddChild(topBar);

        _titleLabel = new Label
        {
            Text = "ONLINE CO-OP LOBBY",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _titleLabel.AddThemeFontSizeOverride("font_size", 30);
        _titleLabel.AddThemeColorOverride("font_color", TextGold);
        topBar.AddChild(_titleLabel);

        _modeSwitchRow = new HBoxContainer();
        _modeSwitchRow.AddThemeConstantOverride("separation", 8);
        topBar.AddChild(_modeSwitchRow);

        _hostModeBtn = CreateStyledButton("HOST LOBBY", isPrimary: true);
        _hostModeBtn.CustomMinimumSize = new Vector2(145, 38);
        _hostModeBtn.Pressed += () =>
        {
            ConfigureForMode(isOnlineCoop: true, isHost: true);
            ModeChanged?.Invoke(true);
        };
        _modeSwitchRow.AddChild(_hostModeBtn);

        _joinModeBtn = CreateStyledButton("JOIN GAME");
        _joinModeBtn.CustomMinimumSize = new Vector2(145, 38);
        _joinModeBtn.Pressed += () =>
        {
            ConfigureForMode(isOnlineCoop: true, isHost: false);
            ModeChanged?.Invoke(false);
        };
        _modeSwitchRow.AddChild(_joinModeBtn);

        Button backBtn = CreateStyledButton("BACK");
        backBtn.CustomMinimumSize = new Vector2(110, 38);
        backBtn.Pressed += () => BackRequested?.Invoke();
        topBar.AddChild(backBtn);

        // Main Body: Left column (Party + Settings/Network) | Right column (4 Hero Cards)
        HBoxContainer bodyRow = new()
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        bodyRow.AddThemeConstantOverride("separation", 14);
        rootCol.AddChild(bodyRow);

        // Left Column (360px)
        VBoxContainer leftCol = new()
        {
            CustomMinimumSize = new Vector2(360, 0),
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        leftCol.AddThemeConstantOverride("separation", 10);
        bodyRow.AddChild(leftCol);

        leftCol.AddChild(BuildPlayerIdentityPanel());
        leftCol.AddChild(BuildPartyRosterPanel());
        leftCol.AddChild(BuildNetworkOptionsPanel());

        // Right Column: 2x2 Hero Grid
        PanelContainer heroSection = CreateStonePanel(PanelStone, BorderBronze, 2, 14, 12);
        heroSection.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        heroSection.SizeFlagsVertical = SizeFlags.ExpandFill;
        bodyRow.AddChild(heroSection);

        VBoxContainer heroSectionCol = new();
        heroSectionCol.AddThemeConstantOverride("separation", 10);
        heroSection.AddChild(heroSectionCol);

        HBoxContainer heroHeader = new();
        heroSectionCol.AddChild(heroHeader);

        Label heroHeaderLbl = new()
        {
            Text = "SELECT YOUR HERO",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        heroHeaderLbl.AddThemeFontSizeOverride("font_size", 15);
        heroHeaderLbl.AddThemeColorOverride("font_color", TextGold);
        heroHeader.AddChild(heroHeaderLbl);

        GridContainer heroGrid = new()
        {
            Columns = 2,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        heroGrid.AddThemeConstantOverride("h_separation", 12);
        heroGrid.AddThemeConstantOverride("v_separation", 12);
        heroSectionCol.AddChild(heroGrid);

        foreach (HeroProfile profile in HeroData.Profiles)
        {
            heroGrid.AddChild(BuildHeroCard(profile));
        }

        // Bottom Bar: Ready + Start Quest
        HBoxContainer bottomBar = new()
        {
            Alignment = BoxContainer.AlignmentMode.End,
        };
        bottomBar.AddThemeConstantOverride("separation", 14);
        rootCol.AddChild(bottomBar);

        _readyToggle = new CheckButton
        {
            Text = "READY",
            ButtonPressed = true,
        };
        _readyToggle.AddThemeFontSizeOverride("font_size", 16);
        _readyToggle.AddThemeColorOverride("font_color", TextParchment);
        _readyToggle.Toggled += OnReadyToggled;
        bottomBar.AddChild(_readyToggle);

        _startQuestButton = CreateStyledButton("START QUEST", isPrimary: true);
        _startQuestButton.CustomMinimumSize = new Vector2(240, 46);
        _startQuestButton.Pressed += OnStartQuestPressed;
        bottomBar.AddChild(_startQuestButton);

        // Full-screen hero clothing color customization overlay
        _clothingCustomizer = new HeroClothingCustomizerPanel();
        _clothingCustomizer.SetAppearanceStore(_heroAppearanceStore);
        _clothingCustomizer.ColorsChanged += OnLocalClothingColorsChanged;
        _clothingCustomizer.SelectHeroRequested += hero => TrySelectHero(_config.LocalSlot, hero);
        AddChild(_clothingCustomizer);
    }

    private Control BuildPlayerIdentityPanel()
    {
        PanelContainer panel = CreateStonePanel(PanelStone, BorderBronze, 2, 12, 10);
        VBoxContainer vbox = new();
        vbox.AddThemeConstantOverride("separation", 6);
        panel.AddChild(vbox);

        Label lbl = new()
        {
            Text = "YOUR DISPLAY NAME",
        };
        lbl.AddThemeFontSizeOverride("font_size", 13);
        lbl.AddThemeColorOverride("font_color", TextGold);
        vbox.AddChild(lbl);

        _displayNameInput = new LineEdit
        {
            Text = _config.LocalPlayer.DisplayName,
            PlaceholderText = MatchConfig.DefaultPlayerName,
            MaxLength = MatchConfig.MaxDisplayNameLength,
            CustomMinimumSize = new Vector2(0, 36),
        };
        ApplyLineEditStyle(_displayNameInput);
        _displayNameInput.TextChanged += OnDisplayNameChanged;
        vbox.AddChild(_displayNameInput);

        return panel;
    }

    private Control BuildPartyRosterPanel()
    {
        PanelContainer panel = CreateStonePanel(PanelStone, BorderBronze, 2, 12, 10);
        panel.SizeFlagsVertical = SizeFlags.ExpandFill;

        VBoxContainer vbox = new();
        vbox.AddThemeConstantOverride("separation", 6);
        panel.AddChild(vbox);

        Label lbl = new()
        {
            Text = "PARTY SLOTS (1–4 PLAYERS)",
        };
        lbl.AddThemeFontSizeOverride("font_size", 13);
        lbl.AddThemeColorOverride("font_color", TextGold);
        vbox.AddChild(lbl);

        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            _slotWidgets[i] = BuildSlotRow(i);
            vbox.AddChild(_slotWidgets[i].Panel);
        }

        return panel;
    }

    private SlotRowWidgets BuildSlotRow(int slotIndex)
    {
        PanelContainer rowPanel = CreateStonePanel(PanelRecessed, BorderMuted, 1, 8, 6);
        HBoxContainer hbox = new();
        hbox.AddThemeConstantOverride("separation", 8);
        rowPanel.AddChild(hbox);

        ColorRect colorBar = new()
        {
            CustomMinimumSize = new Vector2(6, 36),
            Color = HeroData.GetSlotRingColor(slotIndex) with { A = 1.0f },
        };
        hbox.AddChild(colorBar);

        TextureRect portrait = new()
        {
            CustomMinimumSize = new Vector2(36, 36),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
        };
        hbox.AddChild(portrait);

        VBoxContainer textCol = new()
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center,
        };
        hbox.AddChild(textCol);

        HBoxContainer topLine = new();
        topLine.AddThemeConstantOverride("separation", 6);
        textCol.AddChild(topLine);

        Label slotTag = new()
        {
            Text = $"P{slotIndex + 1}",
        };
        slotTag.AddThemeFontSizeOverride("font_size", 12);
        slotTag.AddThemeColorOverride("font_color", TextGold);
        topLine.AddChild(slotTag);

        Label playerName = new()
        {
            Text = "Open Slot",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ClipText = true,
        };
        playerName.AddThemeFontSizeOverride("font_size", 14);
        playerName.AddThemeColorOverride("font_color", TextParchment);
        topLine.AddChild(playerName);

        Label heroName = new()
        {
            Text = "—",
        };
        heroName.AddThemeFontSizeOverride("font_size", 12);
        heroName.AddThemeColorOverride("font_color", TextMuted);
        textCol.AddChild(heroName);

        Label readyBadge = new()
        {
            Text = "",
            VerticalAlignment = VerticalAlignment.Center,
        };
        readyBadge.AddThemeFontSizeOverride("font_size", 12);
        hbox.AddChild(readyBadge);

        Button? addNpcButton = null;
        Button? cycleNpcHeroButton = null;
        Button? removeNpcButton = null;

        if (slotIndex > 0)
        {
            int capturedSlot = slotIndex;

            addNpcButton = CreateCompactSlotButton("+ NPC", TextNpc);
            addNpcButton.TooltipText = "Add an AI-controlled NPC teammate to this slot";
            addNpcButton.Visible = false;
            addNpcButton.Pressed += () => AddNpcRequested?.Invoke(capturedSlot);
            hbox.AddChild(addNpcButton);

            cycleNpcHeroButton = CreateCompactSlotButton("HERO", TextGold);
            cycleNpcHeroButton.TooltipText = "Switch this NPC teammate's hero";
            cycleNpcHeroButton.Visible = false;
            cycleNpcHeroButton.Pressed += () => CycleNpcHeroRequested?.Invoke(capturedSlot);
            hbox.AddChild(cycleNpcHeroButton);

            removeNpcButton = CreateCompactSlotButton("✕", TextCrimson);
            removeNpcButton.TooltipText = "Remove this NPC teammate";
            removeNpcButton.Visible = false;
            removeNpcButton.Pressed += () => RemoveNpcRequested?.Invoke(capturedSlot);
            hbox.AddChild(removeNpcButton);
        }

        return new SlotRowWidgets
        {
            Panel = rowPanel,
            SlotColorBar = colorBar,
            Portrait = portrait,
            SlotTagLabel = slotTag,
            PlayerNameLabel = playerName,
            HeroNameLabel = heroName,
            ReadyBadgeLabel = readyBadge,
            AddNpcButton = addNpcButton,
            CycleNpcHeroButton = cycleNpcHeroButton,
            RemoveNpcButton = removeNpcButton,
        };
    }

    private Control BuildNetworkOptionsPanel()
    {
        PanelContainer panel = CreateStonePanel(PanelStone, BorderBronze, 2, 12, 10);
        VBoxContainer vbox = new();
        vbox.AddThemeConstantOverride("separation", 8);
        panel.AddChild(vbox);

        // Host section (Join Code + Copy + Friendly Fire)
        VBoxContainer hostBox = new();
        hostBox.AddThemeConstantOverride("separation", 6);
        vbox.AddChild(hostBox);
        _hostNetworkPanel = hostBox;

        _joinCodeHeaderLabel = new Label
        {
            Text = "LOBBY JOIN CODE",
        };
        _joinCodeHeaderLabel.AddThemeFontSizeOverride("font_size", 13);
        _joinCodeHeaderLabel.AddThemeColorOverride("font_color", TextGold);
        hostBox.AddChild(_joinCodeHeaderLabel);

        HBoxContainer codeRow = new();
        codeRow.AddThemeConstantOverride("separation", 8);
        hostBox.AddChild(codeRow);

        PanelContainer codeBox = CreateStonePanel(PanelRecessed, BorderGold, 1, 10, 6);
        codeBox.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        codeRow.AddChild(codeBox);

        _joinCodeValueLabel = new Label
        {
            Text = _config.JoinCode,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        _joinCodeValueLabel.AddThemeFontSizeOverride("font_size", 18);
        _joinCodeValueLabel.AddThemeColorOverride("font_color", TextGold);
        codeBox.AddChild(_joinCodeValueLabel);

        _copyCodeButton = CreateStyledButton("COPY");
        _copyCodeButton.CustomMinimumSize = new Vector2(88, 36);
        _copyCodeButton.Pressed += OnCopyJoinCodePressed;
        codeRow.AddChild(_copyCodeButton);

        HBoxContainer backupRow = new();
        backupRow.AddThemeConstantOverride("separation", 8);
        backupRow.Visible = false;
        hostBox.AddChild(backupRow);
        _backupAddressRow = backupRow;

        PanelContainer backupBox = CreateStonePanel(PanelRecessed, BorderBronze, 1, 10, 4);
        backupBox.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        backupRow.AddChild(backupBox);

        _backupAddressValueLabel = new Label
        {
            Text = string.Empty,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        _backupAddressValueLabel.AddThemeFontSizeOverride("font_size", 13);
        _backupAddressValueLabel.AddThemeColorOverride("font_color", TextParchment);
        backupBox.AddChild(_backupAddressValueLabel);

        _copyBackupButton = CreateStyledButton("COPY");
        _copyBackupButton.CustomMinimumSize = new Vector2(88, 30);
        _copyBackupButton.Pressed += OnCopyBackupAddressPressed;
        backupRow.AddChild(_copyBackupButton);

        _hostHintLabel = new Label
        {
            Text = $"UDP Port {MatchConfig.DefaultPort} • UPnP / Direct IP ready",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        _hostHintLabel.AddThemeFontSizeOverride("font_size", 11);
        _hostHintLabel.AddThemeColorOverride("font_color", TextMuted);
        hostBox.AddChild(_hostHintLabel);

        // Client Join section
        VBoxContainer joinBox = new();
        joinBox.AddThemeConstantOverride("separation", 6);
        vbox.AddChild(joinBox);
        _clientJoinPanel = joinBox;

        Label joinHeader = new()
        {
            Text = "ENTER JOIN CODE OR HOST IP",
        };
        joinHeader.AddThemeFontSizeOverride("font_size", 13);
        joinHeader.AddThemeColorOverride("font_color", TextGold);
        joinBox.AddChild(joinHeader);

        HBoxContainer joinRow = new();
        joinRow.AddThemeConstantOverride("separation", 8);
        joinBox.AddChild(joinRow);

        _joinCodeInput = new LineEdit
        {
            PlaceholderText = "GRKK-7Q2M-XV or 127.0.0.1",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 36),
        };
        ApplyLineEditStyle(_joinCodeInput);
        joinRow.AddChild(_joinCodeInput);

        _connectButton = CreateStyledButton("CONNECT", isPrimary: true);
        _connectButton.CustomMinimumSize = new Vector2(104, 36);
        _connectButton.Pressed += OnConnectPressed;
        joinRow.AddChild(_connectButton);

        _connectionStatusLabel = new Label
        {
            Text = "Enter a host join code or direct IP to join.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        _connectionStatusLabel.AddThemeFontSizeOverride("font_size", 12);
        _connectionStatusLabel.AddThemeColorOverride("font_color", TextMuted);
        joinBox.AddChild(_connectionStatusLabel);

        // Friendly Fire & Difficulty options (host-controlled)
        HSeparator sep = new();
        vbox.AddChild(sep);

        HBoxContainer difficultyRow = new();
        difficultyRow.AddThemeConstantOverride("separation", 8);
        vbox.AddChild(difficultyRow);

        Label difficultyLabel = new()
        {
            Text = "DIFFICULTY",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            VerticalAlignment = VerticalAlignment.Center,
        };
        difficultyLabel.AddThemeFontSizeOverride("font_size", 13);
        difficultyLabel.AddThemeColorOverride("font_color", TextGold);
        difficultyRow.AddChild(difficultyLabel);

        _difficultyDropdown = new OptionButton
        {
            CustomMinimumSize = new Vector2(150, 32),
            MouseDefaultCursorShape = CursorShape.PointingHand,
        };
        _difficultyDropdown.AddItem("Easy", (int)GameDifficulty.Easy);
        _difficultyDropdown.AddItem("Normal", (int)GameDifficulty.Normal);
        _difficultyDropdown.AddItem("Hard", (int)GameDifficulty.Hard);
        _difficultyDropdown.AddItem("Hardcore", (int)GameDifficulty.Hardcore);
        _difficultyDropdown.AddItem("Custom", (int)GameDifficulty.Custom);
        _difficultyDropdown.AddThemeFontSizeOverride("font_size", 13);
        _difficultyDropdown.AddThemeColorOverride("font_color", TextParchment);
        _difficultyDropdown.AddThemeColorOverride("font_hover_color", Colors.White);
        _difficultyDropdown.AddThemeStyleboxOverride("normal", CreateStyleBox(PanelRecessed, BorderBronze, 1, 10, 4));
        _difficultyDropdown.AddThemeStyleboxOverride("hover", CreateStyleBox(new Color(0.18f, 0.16f, 0.23f, 1.0f), BorderGold, 1, 10, 4));
        _difficultyDropdown.AddThemeStyleboxOverride("pressed", CreateStyleBox(PanelRecessed, BorderGold, 1, 10, 4));
        _difficultyDropdown.AddThemeStyleboxOverride("disabled", CreateStyleBox(new Color(0.07f, 0.065f, 0.09f, 0.75f), BorderMuted, 1, 10, 4));
        PopupMenu diffPopup = _difficultyDropdown.GetPopup();
        diffPopup.AddThemeFontSizeOverride("font_size", 13);
        diffPopup.AddThemeColorOverride("font_color", TextParchment);
        diffPopup.AddThemeColorOverride("font_hover_color", TextGold);
        diffPopup.AddThemeStyleboxOverride("panel", CreateStyleBox(PanelRecessed, BorderGold, 2, 6, 6));
        _difficultyDropdown.ItemSelected += OnDifficultyItemSelected;
        difficultyRow.AddChild(_difficultyDropdown);

        _customSpawnRateSpin = new SpinBox
        {
            MinValue = GameplaySettingsStore.MinCustomSpawnRate,
            MaxValue = GameplaySettingsStore.MaxCustomSpawnRate,
            Step = 0.1,
            Value = GameplaySettingsStore.DefaultCustomSpawnRate,
            Suffix = "x",
            CustomMinimumSize = new Vector2(100, 32),
            TooltipText = "Custom spawn rate multiplier (0.1 - 100)",
            Visible = false,
        };
        _customSpawnRateSpin.ValueChanged += OnCustomSpawnRateChanged;
        difficultyRow.AddChild(_customSpawnRateSpin);

        _friendlyFireToggle = new CheckButton
        {
            Text = "Friendly Fire (Direct shots & melee)",
            ButtonPressed = _config.FriendlyFireEnabled,
            TooltipText = "Off by default. When On, direct player shots and melee damage teammates (potions and passives still affect enemies only).",
        };
        _friendlyFireToggle.AddThemeFontSizeOverride("font_size", 13);
        _friendlyFireToggle.AddThemeColorOverride("font_color", TextParchment);
        _friendlyFireToggle.Toggled += OnFriendlyFireToggled;
        vbox.AddChild(_friendlyFireToggle);

        return panel;
    }

    private Control BuildHeroCard(HeroProfile profile)
    {
        (string potionName, string potionDesc, string passiveName, string passiveDesc) = GetHeroAbilities(profile.HeroClass);

        PanelContainer card = CreateStonePanel(PanelRecessed, BorderBronze, 2, 12, 10);
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        card.SizeFlagsVertical = SizeFlags.ExpandFill;
        card.TooltipText =
            $"{profile.DisplayName} — {profile.Title}\n" +
            $"Potion ({potionName}): {potionDesc}\n" +
            $"Passive ({passiveName}): {passiveDesc}";

        VBoxContainer vbox = new();
        vbox.AddThemeConstantOverride("separation", 6);
        card.AddChild(vbox);

        // Header: Portrait + Name/Title + Lock badge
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
        nameLbl.AddThemeFontSizeOverride("font_size", 19);
        nameLbl.AddThemeColorOverride("font_color", profile.PlayerColor with { A = 1.0f });
        nameCol.AddChild(nameLbl);

        Label titleLbl = new()
        {
            Text = profile.Title,
        };
        titleLbl.AddThemeFontSizeOverride("font_size", 13);
        titleLbl.AddThemeColorOverride("font_color", TextMuted);
        nameCol.AddChild(titleLbl);

        Label lockBadge = new()
        {
            Text = string.Empty,
            VerticalAlignment = VerticalAlignment.Top,
        };
        lockBadge.AddThemeFontSizeOverride("font_size", 12);
        lockBadge.AddThemeColorOverride("font_color", TextGold);
        top.AddChild(lockBadge);

        // 2-column stat bars from HeroData
        GridContainer statsGrid = new()
        {
            Columns = 2,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        statsGrid.AddThemeConstantOverride("h_separation", 12);
        statsGrid.AddThemeConstantOverride("v_separation", 2);
        vbox.AddChild(statsGrid);

        statsGrid.AddChild(MakeStatLabel("Armor", profile.ArmorStat));
        statsGrid.AddChild(MakeStatLabel("Melee", profile.MeleeStat));
        statsGrid.AddChild(MakeStatLabel("Power", profile.ShotPowerStat));
        statsGrid.AddChild(MakeStatLabel("Magic", profile.MagicStat));
        statsGrid.AddChild(MakeStatLabel("Shot Spd", profile.ShotSpeedStat));
        statsGrid.AddChild(MakeStatLabel("Move Spd", profile.MoveSpeedStat));

        // Potion & Passive lines
        Label abilityLbl = new()
        {
            Text = $"Potion — {potionName}: {potionDesc}\nPassive — {passiveName}: {passiveDesc}",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        abilityLbl.AddThemeFontSizeOverride("font_size", 12);
        abilityLbl.AddThemeColorOverride("font_color", TextMuted);
        vbox.AddChild(abilityLbl);

        HBoxContainer cardBtnRow = new();
        cardBtnRow.AddThemeConstantOverride("separation", 8);
        vbox.AddChild(cardBtnRow);

        Button selectBtn = CreateStyledButton($"PICK {profile.DisplayName.ToUpperInvariant()}");
        selectBtn.CustomMinimumSize = new Vector2(0, 36);
        selectBtn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        HeroClass capturedClass = profile.HeroClass;
        selectBtn.Pressed += () => TrySelectHero(_config.LocalSlot, capturedClass);
        cardBtnRow.AddChild(selectBtn);

        Button customizeBtn = CreateStyledButton("CUSTOMIZE");
        customizeBtn.CustomMinimumSize = new Vector2(108, 36);
        customizeBtn.AddThemeFontSizeOverride("font_size", 13);
        customizeBtn.TooltipText = $"Customize {profile.DisplayName}'s clothing colors";
        customizeBtn.Pressed += () =>
        {
            _clothingCustomizer?.OpenForHero(capturedClass, isAlreadySelected: _config.LocalPlayer.HeroClass == capturedClass);
        };
        cardBtnRow.AddChild(customizeBtn);

        _heroCards[profile.HeroClass] = new HeroCardWidgets
        {
            Card = card,
            SelectButton = selectBtn,
            LockBadge = lockBadge,
        };

        return card;
    }

    private void RefreshAllUi()
    {
        if (_titleLabel != null)
        {
            _titleLabel.Text = !_config.IsOnlineCoop
                ? "SOLO QUEST SETUP"
                : _config.IsHost
                    ? "ONLINE CO-OP LOBBY (HOST)"
                    : "ONLINE CO-OP LOBBY (JOIN)";
        }

        if (_modeSwitchRow != null)
        {
            _modeSwitchRow.Visible = _config.IsOnlineCoop;
        }

        if (_hostNetworkPanel != null)
        {
            _hostNetworkPanel.Visible = _config.IsOnlineCoop && _config.IsHost;
        }

        if (_clientJoinPanel != null)
        {
            _clientJoinPanel.Visible = _config.IsOnlineCoop && !_config.IsHost;
        }

        if (_joinCodeValueLabel != null)
        {
            _joinCodeValueLabel.Text = _config.JoinCode;
        }

        if (_copyCodeButton != null)
        {
            _copyCodeButton.Disabled = IsPlaceholderOrErrorJoinCode(_config.JoinCode);
        }

        if (_friendlyFireToggle != null)
        {
            _friendlyFireToggle.SetPressedNoSignal(_config.FriendlyFireEnabled);
            _friendlyFireToggle.Disabled = !_config.IsHost || !_config.IsOnlineCoop;
            _friendlyFireToggle.Visible = _config.IsOnlineCoop;
        }

        if (_difficultyDropdown != null)
        {
            SyncDifficultyDropdown();
            _difficultyDropdown.Disabled = _config.IsOnlineCoop && !_config.IsHost;
        }

        if (_readyToggle != null)
        {
            _readyToggle.Visible = _config.IsOnlineCoop;
            _readyToggle.SetPressedNoSignal(_config.LocalPlayer.Ready);
        }

        if (_startQuestButton != null)
        {
            _startQuestButton.Visible = _config.IsHost || !_config.IsOnlineCoop;
            _startQuestButton.Text = _config.IsOnlineCoop ? "START QUEST" : "ENTER DUNGEON";
            _startQuestButton.Disabled = _config.IsOnlineCoop && (!_hostServerReady || !AreAllOccupiedSlotsReady());
        }

        RefreshPartyRoster();
        RefreshHeroCards();
    }

    private void RefreshPartyRoster()
    {
        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            SlotRowWidgets? w = _slotWidgets[i];
            if (w == null)
            {
                continue;
            }

            PlayerSlotConfig slot = _config.Slots[i];
            bool isLocal = i == _config.LocalSlot;
            bool canHostManageNpc = i > 0 && _config.IsOnlineCoop && _config.IsHost && _hostServerReady;

            if (slot.Occupied)
            {
                HeroProfile profile = HeroData.GetProfile(slot.HeroClass);
                w.SlotColorBar.Color = HeroData.GetSlotRingColor(i) with { A = 1.0f };
                w.Portrait.Texture = LoadTextureSafe(profile.PortraitSpritePath);
                w.PlayerNameLabel.Text = isLocal ? $"{slot.DisplayName} (You)" : slot.DisplayName;
                w.PlayerNameLabel.AddThemeColorOverride("font_color", slot.IsNpc ? TextNpc : TextParchment);
                w.HeroNameLabel.Text = $"{profile.DisplayName} — {profile.Title}";
                w.ReadyBadgeLabel.Text = slot.IsNpc
                    ? "BOT"
                    : slot.Ready ? "READY" : "PICKING";
                w.ReadyBadgeLabel.AddThemeColorOverride("font_color", slot.IsNpc ? TextNpc : (slot.Ready ? TextReady : TextMuted));
                w.Panel.AddThemeStyleboxOverride("panel", CreateStyleBox(
                    PanelRecessed,
                    isLocal ? BorderGold : BorderBronze,
                    isLocal ? 2 : 1,
                    8, 6));

                if (w.AddNpcButton != null)
                {
                    w.AddNpcButton.Visible = false;
                }

                if (w.CycleNpcHeroButton != null)
                {
                    w.CycleNpcHeroButton.Visible = canHostManageNpc && slot.IsNpc;
                    w.CycleNpcHeroButton.Disabled = false;
                }

                if (w.RemoveNpcButton != null)
                {
                    w.RemoveNpcButton.Visible = canHostManageNpc && slot.IsNpc;
                }
            }
            else
            {
                w.SlotColorBar.Color = new Color(0.25f, 0.24f, 0.30f, 0.65f);
                w.Portrait.Texture = null;
                w.PlayerNameLabel.Text = _config.IsOnlineCoop ? "Open Co-op Slot" : "Inactive (Solo)";
                w.PlayerNameLabel.AddThemeColorOverride("font_color", TextMuted);
                w.HeroNameLabel.Text = canHostManageNpc ? "Waiting for player or NPC..." : "Waiting for hero...";
                w.ReadyBadgeLabel.Text = "";
                w.Panel.AddThemeStyleboxOverride("panel", CreateStyleBox(
                    new Color(0.06f, 0.058f, 0.08f, 0.7f),
                    BorderMuted,
                    1,
                    8, 6));

                if (w.AddNpcButton != null)
                {
                    w.AddNpcButton.Visible = canHostManageNpc;
                }

                if (w.CycleNpcHeroButton != null)
                {
                    w.CycleNpcHeroButton.Visible = false;
                }

                if (w.RemoveNpcButton != null)
                {
                    w.RemoveNpcButton.Visible = false;
                }
            }
        }
    }

    private void RefreshHeroCards()
    {
        foreach (HeroProfile profile in HeroData.Profiles)
        {
            if (!_heroCards.TryGetValue(profile.HeroClass, out HeroCardWidgets? w))
            {
                continue;
            }

            bool isLocalSelection = _config.LocalPlayer.HeroClass == profile.HeroClass;
            string otherPickers = FormatOtherSlotsWithHero(profile.HeroClass);

            if (isLocalSelection)
            {
                w.Card.AddThemeStyleboxOverride("panel", CreateStyleBox(
                    new Color(0.15f, 0.135f, 0.19f, 0.98f),
                    profile.PlayerColor with { A = 1.0f },
                    3, 12, 10));
                w.LockBadge.Text = string.IsNullOrEmpty(otherPickers)
                    ? "YOUR HERO"
                    : $"YOUR HERO • {otherPickers}";
                w.LockBadge.AddThemeColorOverride("font_color", TextGold);
                w.SelectButton.Disabled = false;
                w.SelectButton.Text = $"SELECTED ({profile.DisplayName.ToUpperInvariant()})";
            }
            else
            {
                w.Card.AddThemeStyleboxOverride("panel", CreateStyleBox(
                    PanelRecessed,
                    BorderBronze,
                    1, 12, 10));
                w.LockBadge.Text = string.IsNullOrEmpty(otherPickers)
                    ? "AVAILABLE"
                    : $"PICKED: {otherPickers}";
                w.LockBadge.AddThemeColorOverride("font_color", string.IsNullOrEmpty(otherPickers) ? TextMuted : TextParchment);
                w.SelectButton.Disabled = false;
                w.SelectButton.Text = $"PICK {profile.DisplayName.ToUpperInvariant()}";
            }
        }
    }

    private string FormatOtherSlotsWithHero(HeroClass heroClass)
    {
        List<string>? tags = null;
        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            if (i == _config.LocalSlot)
            {
                continue;
            }

            PlayerSlotConfig slot = _config.Slots[i];
            if (slot.Occupied && slot.HeroClass == heroClass)
            {
                tags ??= new List<string>(GameSimulation.MaxPlayers);
                tags.Add($"P{i + 1}");
            }
        }

        return tags == null ? string.Empty : string.Join(", ", tags);
    }

    private void OnDisplayNameChanged(string newText)
    {
        _config.LocalPlayer.DisplayName = MatchConfig.SanitizeDisplayName(newText);
        RefreshPartyRoster();
        EmitLocalPlayerChanged();
    }

    private void OnFriendlyFireToggled(bool enabled)
    {
        _config.FriendlyFireEnabled = enabled;
        FriendlyFireChanged?.Invoke(enabled);
    }

    private void OnDifficultyItemSelected(long index)
    {
        if (_suppressDifficultySignal || _difficultyDropdown == null)
        {
            return;
        }

        int id = _difficultyDropdown.GetItemId((int)index);
        GameDifficulty selected = GameplaySettingsStore.SanitizeDifficulty((byte)Math.Clamp(id, 0, byte.MaxValue));
        _config.Difficulty = selected;
        _difficultyDropdown.TooltipText = GameplaySettingsStore.GetDescription(selected, _config.CustomSpawnRate);
        UpdateCustomSpawnRateVisibility();
        DifficultyChanged?.Invoke(selected, _config.CustomSpawnRate);
    }

    private void OnCustomSpawnRateChanged(double value)
    {
        if (_suppressDifficultySignal)
        {
            return;
        }

        _config.CustomSpawnRate = GameplaySettingsStore.SanitizeCustomSpawnRate((float)value);
        if (_difficultyDropdown != null)
        {
            _difficultyDropdown.TooltipText = GameplaySettingsStore.GetDescription(_config.Difficulty, _config.CustomSpawnRate);
        }

        DifficultyChanged?.Invoke(_config.Difficulty, _config.CustomSpawnRate);
    }

    private void UpdateCustomSpawnRateVisibility()
    {
        if (_customSpawnRateSpin != null)
        {
            _customSpawnRateSpin.Visible = _config.Difficulty == GameDifficulty.Custom;
        }
    }

    private void SyncDifficultyDropdown()
    {
        if (_difficultyDropdown == null)
        {
            return;
        }

        _suppressDifficultySignal = true;
        int idx = _difficultyDropdown.GetItemIndex((int)_config.Difficulty);
        if (idx >= 0)
        {
            _difficultyDropdown.Select(idx);
        }

        _difficultyDropdown.TooltipText = GameplaySettingsStore.GetDescription(_config.Difficulty, _config.CustomSpawnRate);
        if (_customSpawnRateSpin != null)
        {
            _customSpawnRateSpin.SetValueNoSignal(_config.CustomSpawnRate);
            _customSpawnRateSpin.Editable = !(_config.IsOnlineCoop && !_config.IsHost);
        }

        UpdateCustomSpawnRateVisibility();
        _suppressDifficultySignal = false;
    }

    private void OnReadyToggled(bool ready)
    {
        _config.LocalPlayer.Ready = ready;
        RefreshPartyRoster();
        EmitLocalPlayerChanged();
    }

    private void OnCopyJoinCodePressed()
    {
        if (!IsPlaceholderOrErrorJoinCode(_config.JoinCode))
        {
            DisplayServer.ClipboardSet(_config.JoinCode);
            if (_copyCodeButton != null)
            {
                _copyCodeButton.Text = "COPIED!";
            }
            if (_copyBackupButton != null)
            {
                _copyBackupButton.Text = "COPY";
            }
        }
    }

    private void OnCopyBackupAddressPressed()
    {
        if (!string.IsNullOrWhiteSpace(_backupAddress))
        {
            DisplayServer.ClipboardSet(_backupAddress);
            if (_copyBackupButton != null)
            {
                _copyBackupButton.Text = "COPIED!";
            }
            if (_copyCodeButton != null)
            {
                _copyCodeButton.Text = "COPY";
            }
        }
    }

    private bool AreAllOccupiedSlotsReady()
    {
        bool anyOccupied = false;
        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            if (_config.Slots[i].Occupied)
            {
                anyOccupied = true;
                if (!_config.Slots[i].Ready)
                {
                    return false;
                }
            }
        }

        return anyOccupied;
    }

    private static bool IsPlaceholderOrErrorJoinCode(string? value)
    {
        return string.IsNullOrWhiteSpace(value)
            || value.Equals("OPENING...", StringComparison.OrdinalIgnoreCase)
            || value.Equals("SERVER ERROR", StringComparison.OrdinalIgnoreCase);
    }

    private void OnConnectPressed()
    {
        string codeOrIp = (_joinCodeInput?.Text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(codeOrIp))
        {
            SetConnectionStatus("Please enter a Join Code or Host IP address.", isError: true);
            return;
        }

        _config.JoinCode = codeOrIp;
        SetConnectionStatus($"Connecting to '{codeOrIp}'...", isError: false);
        JoinByCodeRequested?.Invoke(codeOrIp);
    }

    private void OnStartQuestPressed()
    {
        MatchConfig match = BuildMatchConfig();
        StartMatchRequested?.Invoke(match);
    }

    private void OnLocalClothingColorsChanged(HeroClass heroClass, HeroClothingColors colors)
    {
        if (_config.LocalPlayer.HeroClass != heroClass)
        {
            return;
        }

        _config.LocalPlayer.ClothingColors = colors;
        EmitLocalPlayerChanged();
    }

    private void EmitLocalPlayerChanged()
    {
        PlayerSlotConfig local = _config.LocalPlayer;
        LocalPlayerChanged?.Invoke(local.DisplayName, local.HeroClass, local.Ready, local.ClothingColors);
    }

    private static Label MakeStatLabel(string name, int value)
    {
        int clamped = Math.Clamp(value, 0, 5);
        string pips = new string('■', clamped) + new string('□', 5 - clamped);
        Label lbl = new()
        {
            Text = $"{name,-8} {pips}",
        };
        lbl.AddThemeFontSizeOverride("font_size", 12);
        lbl.AddThemeColorOverride("font_color", value >= 5 ? TextGold : TextParchment);
        return lbl;
    }

    private static (string PotionName, string PotionDesc, string PassiveName, string PassiveDesc) GetHeroAbilities(HeroClass heroClass)
    {
        return heroClass switch
        {
            HeroClass.Grokk => ("Bloodrage", "+50% melee, shot dmg & move speed for 6s", "Troll Hide", "Food heals +25% more HP"),
            HeroClass.Vesper => ("Petrify", "Freezes surviving enemies for 3s", "Stone Form", "-50% dmg still 0.5s; +30% mana/stamina regen when not attacking"),
            HeroClass.Malachar => ("Summon Pit", "Strongest blast + 6s Imp Turret", "Imp Fetch", "Imp auto-grabs nearby loot"),
            HeroClass.Nyx => ("Shadowstep", "Invisible 3s (aggro shifts to allies)", "Venom Blades", "+10 delayed poison dmg after 1s"),
            HeroClass.Mythic => ("Sanctuary Bloom", "Heals all allies +75 HP & pauses drain 6s", "Fae Aura & Hover", "Flies over hazards, 1.5s revives, faint aura slows nearby drain (-25%); bolts aid allies"),
            _ => ("Soul Blast", "Screen-wide damage", "None", ""),
        };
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

    private static Button CreateCompactSlotButton(string text, Color textColor)
    {
        Button btn = new()
        {
            Text = text,
            CustomMinimumSize = new Vector2(0, 28),
            MouseDefaultCursorShape = CursorShape.PointingHand,
        };
        btn.AddThemeFontSizeOverride("font_size", 11);
        btn.AddThemeColorOverride("font_color", textColor);
        btn.AddThemeColorOverride("font_hover_color", Colors.White);
        btn.AddThemeColorOverride("font_disabled_color", TextMuted);
        btn.AddThemeStyleboxOverride("normal", CreateStyleBox(new Color(0.14f, 0.13f, 0.19f, 0.96f), BorderBronze, 1, 7, 3));
        btn.AddThemeStyleboxOverride("hover", CreateStyleBox(new Color(0.22f, 0.20f, 0.28f, 1.0f), BorderGold, 1, 7, 3));
        btn.AddThemeStyleboxOverride("pressed", CreateStyleBox(PanelRecessed, BorderGold, 1, 7, 3));
        btn.AddThemeStyleboxOverride("disabled", CreateStyleBox(new Color(0.08f, 0.075f, 0.10f, 0.65f), BorderMuted, 1, 7, 3));
        return btn;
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
            MouseDefaultCursorShape = CursorShape.PointingHand,
        };
        btn.AddThemeFontSizeOverride("font_size", 15);
        btn.AddThemeColorOverride("font_color", isPrimary ? TextGold : TextParchment);
        btn.AddThemeColorOverride("font_hover_color", Colors.White);
        btn.AddThemeColorOverride("font_disabled_color", TextMuted);
        btn.AddThemeStyleboxOverride("normal", CreateStyleBox(normalFill, border, 2, 14, 6));
        btn.AddThemeStyleboxOverride("hover", CreateStyleBox(hoverFill, BorderGold, 2, 14, 6));
        btn.AddThemeStyleboxOverride("pressed", CreateStyleBox(PanelRecessed, BorderGold, 2, 14, 6));
        btn.AddThemeStyleboxOverride("disabled", CreateStyleBox(new Color(0.08f, 0.075f, 0.10f, 0.7f), BorderMuted, 1, 14, 6));
        return btn;
    }

    private static void ApplyLineEditStyle(LineEdit input)
    {
        input.AddThemeFontSizeOverride("font_size", 14);
        input.AddThemeColorOverride("font_color", TextParchment);
        input.AddThemeColorOverride("font_placeholder_color", TextMuted);
        input.AddThemeStyleboxOverride("normal", CreateStyleBox(PanelRecessed, BorderBronze, 2, 10, 6));
        input.AddThemeStyleboxOverride("focus", CreateStyleBox(PanelRecessed, BorderGold, 2, 10, 6));
    }
}
