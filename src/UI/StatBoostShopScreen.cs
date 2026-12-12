using System;
using System.Collections.Generic;
using ArcaneGuantlet.Core;
using ArcaneGuantlet.Entities;
using Godot;

namespace ArcaneGuantlet.UI;

/// <summary>
/// Milestone overlay displaying permanent Generic or Hero-Specific Stat Boosts purchasable with run score.
/// Shown when reaching/skipping past floors 5, 10, 15 (and Endless equivalents) and upon Level 20 Boss Victory.
/// </summary>
public partial class StatBoostShopScreen : Control
{
    public event Action<StatBoostId>? PurchaseRequested;
    public event Action? ContinueOrReadyRequested;
    public event Action? HostForceContinueRequested;

    private Label? _bannerLabel;
    private Label? _subtitleLabel;
    private TextureRect? _heroPortrait;
    private Label? _heroNameLabel;
    private Label? _profileBadgeLabel;
    private Label? _scoreValueLabel;
    private Label? _feedbackLabel;
    private GridContainer? _cardsGrid;
    private Button? _primaryActionButton;
    private Button? _hostForceButton;

    private StatBoostMilestoneTier _tiers = StatBoostMilestoneTier.None;
    private int _floorNumber = 5;
    private HeroClass _heroClass = HeroClass.Grokk;
    private string _playerName = MatchConfig.DefaultPlayerName;
    private bool _isMultiplayer;
    private bool _isHost = true;
    private bool _isPostVictoryModal;
    private bool _hasPurchasedOnThisScreen;
    private StatBoostId? _purchasedBoostId;
    private bool _isLocalReady;
    private int _readyCount;
    private int _activeHumanCount = 1;
    private int _availableScore;
    private readonly StatBoostLoadout _loadout = new();
    private bool _uiBuilt;

    private static readonly Color BgOverlay = new(0.030f, 0.026f, 0.045f, 0.92f);
    private static readonly Color PanelStone = new(0.105f, 0.098f, 0.135f, 0.98f);
    private static readonly Color PanelRecessed = new(0.075f, 0.070f, 0.098f, 0.96f);
    private static readonly Color CardBg = new(0.130f, 0.120f, 0.168f, 0.96f);
    private static readonly Color BorderBronze = new(0.52f, 0.40f, 0.21f, 0.92f);
    private static readonly Color BorderGold = new(0.90f, 0.74f, 0.36f, 1.0f);
    private static readonly Color BorderEmerald = new(0.28f, 0.76f, 0.44f, 0.95f);
    private static readonly Color TextParchment = new(0.94f, 0.90f, 0.82f, 1.0f);
    private static readonly Color TextMuted = new(0.66f, 0.62f, 0.56f, 1.0f);
    private static readonly Color TextGold = new(0.94f, 0.78f, 0.42f, 1.0f);
    private static readonly Color TextEmerald = new(0.42f, 0.92f, 0.56f, 1.0f);
    private static readonly Color TextCrimson = new(0.94f, 0.36f, 0.32f, 1.0f);

    public bool IsLocalReady => _isLocalReady;
    public StatBoostMilestoneTier ActiveTiers => _tiers;
    public bool IsPostVictoryModal => _isPostVictoryModal;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;

        BuildUi();
        _uiBuilt = true;
        Visible = false;
    }

    public void OpenShop(
        StatBoostMilestoneTier tiers,
        int floorNumber,
        HeroClass heroClass,
        string playerName,
        int availableScore,
        StatBoostLoadout loadout,
        bool isMultiplayer,
        bool isHost,
        bool isPostVictoryModal = false,
        int readyCount = 0,
        int activeHumanCount = 1,
        bool isLocalReady = false,
        bool hasPurchasedOnThisScreen = false,
        StatBoostId? purchasedBoostId = null)
    {
        _tiers = tiers;
        _floorNumber = Math.Max(1, floorNumber);
        _heroClass = heroClass;
        _playerName = MatchConfig.SanitizeDisplayName(playerName);
        _availableScore = Math.Max(0, availableScore);
        _loadout.CopyFrom(loadout);
        _isMultiplayer = isMultiplayer;
        _isHost = isHost;
        _isPostVictoryModal = isPostVictoryModal;
        _readyCount = Math.Max(0, readyCount);
        _activeHumanCount = Math.Max(1, activeHumanCount);
        _isLocalReady = isLocalReady;
        _hasPurchasedOnThisScreen = hasPurchasedOnThisScreen;
        _purchasedBoostId = purchasedBoostId;

        Visible = true;
        if (_uiBuilt)
        {
            SetFeedback(
                _hasPurchasedOnThisScreen ? "Purchase complete (1 per milestone) — click Continue when ready." : string.Empty,
                isError: false);
            RefreshUi();
        }
    }

    public void UpdateShopState(
        int availableScore,
        StatBoostLoadout loadout,
        int readyCount = 0,
        int activeHumanCount = 1,
        bool isLocalReady = false,
        bool? hasPurchasedOnThisScreen = null,
        StatBoostId? purchasedBoostId = null)
    {
        _availableScore = Math.Max(0, availableScore);
        _loadout.CopyFrom(loadout);
        _readyCount = Math.Max(0, readyCount);
        _activeHumanCount = Math.Max(1, activeHumanCount);
        _isLocalReady = isLocalReady;
        if (hasPurchasedOnThisScreen.HasValue)
        {
            _hasPurchasedOnThisScreen = hasPurchasedOnThisScreen.Value;
        }
        if (purchasedBoostId.HasValue)
        {
            _purchasedBoostId = purchasedBoostId;
        }

        if (_uiBuilt && Visible)
        {
            RefreshUi();
        }
    }

    public void SetFeedback(string message, bool isError)
    {
        if (_feedbackLabel == null)
        {
            return;
        }

        _feedbackLabel.Text = message ?? string.Empty;
        _feedbackLabel.AddThemeColorOverride("font_color", isError ? TextCrimson : TextEmerald);
    }

    public void CloseShop()
    {
        Visible = false;
        _tiers = StatBoostMilestoneTier.None;
        _isLocalReady = false;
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

        PanelContainer modalCard = CreatePanel(PanelStone, BorderGold, 3, 24, 20);
        modalCard.CustomMinimumSize = new Vector2(960, 620);
        center.AddChild(modalCard);

        VBoxContainer rootCol = new();
        rootCol.AddThemeConstantOverride("separation", 12);
        modalCard.AddChild(rootCol);

        // Header
        VBoxContainer headerBox = new() { Alignment = BoxContainer.AlignmentMode.Center };
        headerBox.AddThemeConstantOverride("separation", 4);
        rootCol.AddChild(headerBox);

        _bannerLabel = new Label
        {
            Text = "MILESTONE STAT BOOSTS",
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        _bannerLabel.AddThemeFontSizeOverride("font_size", 28);
        _bannerLabel.AddThemeColorOverride("font_color", TextGold);
        headerBox.AddChild(_bannerLabel);

        _subtitleLabel = new Label
        {
            Text = "Spend your run score on permanent stat boosts. Saved immediately to your account.",
            HorizontalAlignment = HorizontalAlignment.Center,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        _subtitleLabel.AddThemeFontSizeOverride("font_size", 14);
        _subtitleLabel.AddThemeColorOverride("font_color", TextMuted);
        headerBox.AddChild(_subtitleLabel);

        // Hero + Score bar
        PanelContainer summaryBar = CreatePanel(PanelRecessed, BorderBronze, 2, 14, 10);
        rootCol.AddChild(summaryBar);

        HBoxContainer summaryRow = new();
        summaryRow.AddThemeConstantOverride("separation", 14);
        summaryBar.AddChild(summaryRow);

        _heroPortrait = new TextureRect
        {
            CustomMinimumSize = new Vector2(54, 54),
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        };
        summaryRow.AddChild(_heroPortrait);

        VBoxContainer heroMeta = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        heroMeta.AddThemeConstantOverride("separation", 2);
        summaryRow.AddChild(heroMeta);

        _heroNameLabel = new Label { Text = "Hero" };
        _heroNameLabel.AddThemeFontSizeOverride("font_size", 18);
        _heroNameLabel.AddThemeColorOverride("font_color", TextParchment);
        heroMeta.AddChild(_heroNameLabel);

        _profileBadgeLabel = new Label { Text = "SOLO PROFILE — Persists across Solo runs" };
        _profileBadgeLabel.AddThemeFontSizeOverride("font_size", 13);
        _profileBadgeLabel.AddThemeColorOverride("font_color", TextMuted);
        heroMeta.AddChild(_profileBadgeLabel);

        VBoxContainer scoreBox = new() { Alignment = BoxContainer.AlignmentMode.Center };
        scoreBox.AddThemeConstantOverride("separation", 2);
        summaryRow.AddChild(scoreBox);

        Label scoreTitle = new()
        {
            Text = "AVAILABLE SCORE",
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        scoreTitle.AddThemeFontSizeOverride("font_size", 12);
        scoreTitle.AddThemeColorOverride("font_color", TextMuted);
        scoreBox.AddChild(scoreTitle);

        _scoreValueLabel = new Label
        {
            Text = "0",
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        _scoreValueLabel.AddThemeFontSizeOverride("font_size", 26);
        _scoreValueLabel.AddThemeColorOverride("font_color", TextGold);
        scoreBox.AddChild(_scoreValueLabel);

        // Scrollable boost cards grid
        ScrollContainer scroll = new()
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        rootCol.AddChild(scroll);

        _cardsGrid = new GridContainer
        {
            Columns = 2,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        _cardsGrid.AddThemeConstantOverride("h_separation", 12);
        _cardsGrid.AddThemeConstantOverride("v_separation", 12);
        scroll.AddChild(_cardsGrid);

        // Feedback label
        _feedbackLabel = new Label
        {
            Text = string.Empty,
            HorizontalAlignment = HorizontalAlignment.Center,
            CustomMinimumSize = new Vector2(0, 22),
        };
        _feedbackLabel.AddThemeFontSizeOverride("font_size", 14);
        _feedbackLabel.AddThemeColorOverride("font_color", TextEmerald);
        rootCol.AddChild(_feedbackLabel);

        // Footer buttons
        HBoxContainer footerRow = new() { Alignment = BoxContainer.AlignmentMode.Center };
        footerRow.AddThemeConstantOverride("separation", 14);
        rootCol.AddChild(footerRow);

        _primaryActionButton = CreateStyledButton("CONTINUE TO DUNGEON", BorderGold, 280, 44);
        _primaryActionButton.Pressed += () => ContinueOrReadyRequested?.Invoke();
        footerRow.AddChild(_primaryActionButton);

        _hostForceButton = CreateStyledButton("START FLOOR NOW (HOST)", BorderBronze, 230, 44);
        _hostForceButton.Visible = false;
        _hostForceButton.Pressed += () => HostForceContinueRequested?.Invoke();
        footerRow.AddChild(_hostForceButton);
    }

    private void RefreshUi()
    {
        HeroProfile profile = HeroData.GetProfile(_heroClass);

        if (_bannerLabel != null)
        {
            _bannerLabel.Text = StatBoostCatalog.GetTierTitle(_tiers, _floorNumber);
        }

        if (_subtitleLabel != null)
        {
            int purchaseCost = StatBoostCatalog.GetPurchaseCost(_isMultiplayer);
            _subtitleLabel.Text = _tiers == StatBoostMilestoneTier.Level20
                ? $"Victory reward! Choose 1 permanent {profile.DisplayName}-specific stat boost ({purchaseCost:N0} score)."
                : $"Choose 1 permanent stat boost ({purchaseCost:N0} score). Purchases apply immediately and save to your account.";
        }

        if (_heroPortrait != null && ResourceLoader.Exists(profile.PortraitSpritePath))
        {
            _heroPortrait.Texture = ResourceLoader.Load<Texture2D>(profile.PortraitSpritePath);
        }

        if (_heroNameLabel != null)
        {
            _heroNameLabel.Text = $"{_playerName} — {profile.DisplayName} ({profile.Title})";
        }

        if (_profileBadgeLabel != null)
        {
            _profileBadgeLabel.Text = _isMultiplayer
                ? "MULTIPLAYER PROFILE — Independent from Solo, portable across all hosts"
                : "SOLO PROFILE — Independent from Multiplayer, persists across Solo runs";
        }

        if (_scoreValueLabel != null)
        {
            _scoreValueLabel.Text = $"{_availableScore:N0} PTS";
        }

        RebuildCards();
        UpdateFooterButtons();
    }

    private void RebuildCards()
    {
        if (_cardsGrid == null)
        {
            return;
        }

        foreach (Node child in _cardsGrid.GetChildren())
        {
            child.QueueFree();
        }

        List<StatBoostDefinition> boosts = StatBoostCatalog.GetBoostsForTiers(_tiers, _heroClass);
        for (int i = 0; i < boosts.Count; i++)
        {
            _cardsGrid.AddChild(CreateBoostCard(boosts[i]));
        }
    }

    private Control CreateBoostCard(StatBoostDefinition def)
    {
        int currentRank = _loadout.GetRank(def.Id);
        bool isMaxed = currentRank >= def.MaxRank;
        int nextCost = def.GetCostForNextRank(currentRank, _isMultiplayer);
        bool wasPurchasedHere = _hasPurchasedOnThisScreen && _purchasedBoostId == def.Id;
        bool canAfford = !isMaxed && !_hasPurchasedOnThisScreen && _availableScore >= nextCost;

        Color borderColor = (isMaxed || wasPurchasedHere) ? BorderEmerald : (canAfford ? BorderGold : BorderBronze);
        PanelContainer card = CreatePanel(CardBg, borderColor, 2, 14, 12);
        card.SizeFlagsHorizontal = SizeFlags.ExpandFill;

        VBoxContainer col = new();
        col.AddThemeConstantOverride("separation", 6);
        card.AddChild(col);

        HBoxContainer topRow = new();
        col.AddChild(topRow);

        Label nameLabel = new()
        {
            Text = def.Name,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        nameLabel.AddThemeFontSizeOverride("font_size", 17);
        nameLabel.AddThemeColorOverride("font_color", def.IsHeroSpecific ? TextGold : TextParchment);
        topRow.AddChild(nameLabel);

        Label rankLabel = new()
        {
            Text = $"Rank {currentRank} / {def.MaxRank}",
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        rankLabel.AddThemeFontSizeOverride("font_size", 14);
        rankLabel.AddThemeColorOverride("font_color", isMaxed ? TextEmerald : TextGold);
        topRow.AddChild(rankLabel);

        Label descLabel = new()
        {
            Text = def.Description,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        descLabel.AddThemeFontSizeOverride("font_size", 13);
        descLabel.AddThemeColorOverride("font_color", TextMuted);
        col.AddChild(descLabel);

        HBoxContainer bottomRow = new();
        bottomRow.AddThemeConstantOverride("separation", 8);
        col.AddChild(bottomRow);

        string bonusText = isMaxed
            ? $"Current: {def.FormatTotalBonus(currentRank)} (MAX)"
            : $"Current: {def.FormatTotalBonus(currentRank)}  →  Next: {def.FormatTotalBonus(currentRank + 1)} ({def.FormatPerRankStep()})";

        Label bonusLabel = new()
        {
            Text = bonusText,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            VerticalAlignment = VerticalAlignment.Center,
        };
        bonusLabel.AddThemeFontSizeOverride("font_size", 13);
        bonusLabel.AddThemeColorOverride("font_color", isMaxed ? TextEmerald : TextParchment);
        bottomRow.AddChild(bonusLabel);

        string buttonText = isMaxed
            ? "MAXED"
            : wasPurchasedHere
                ? "PURCHASED"
                : _hasPurchasedOnThisScreen
                    ? "1 PER SCREEN"
                    : $"BUY — {nextCost:N0}";
        Button buyButton = CreateStyledButton(buttonText, canAfford ? BorderGold : BorderBronze, 150, 34);
        buyButton.Disabled = !canAfford;
        StatBoostId capturedId = def.Id;
        buyButton.Pressed += () => PurchaseRequested?.Invoke(capturedId);
        bottomRow.AddChild(buyButton);

        return card;
    }

    private void UpdateFooterButtons()
    {
        if (_primaryActionButton == null || _hostForceButton == null)
        {
            return;
        }

        if (_isPostVictoryModal)
        {
            _primaryActionButton.Text = "DONE — VIEW VICTORY SUMMARY";
            _hostForceButton.Visible = false;
            return;
        }

        if (_isMultiplayer && _activeHumanCount > 1)
        {
            _primaryActionButton.Text = _isLocalReady
                ? $"READY ({_readyCount}/{_activeHumanCount}) — CLICK TO UNREADY"
                : $"READY FOR FLOOR {_floorNumber} ({_readyCount}/{_activeHumanCount})";
            _hostForceButton.Visible = _isHost;
        }
        else
        {
            _primaryActionButton.Text = $"CONTINUE TO FLOOR {_floorNumber}";
            _hostForceButton.Visible = false;
        }
    }

    private static PanelContainer CreatePanel(Color bg, Color border, int borderWidth, int padX, int padY)
    {
        StyleBoxFlat style = new()
        {
            BgColor = bg,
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

        PanelContainer panel = new();
        panel.AddThemeStyleboxOverride("panel", style);
        return panel;
    }

    private static Button CreateStyledButton(string text, Color borderColor, float minWidth, float minHeight)
    {
        Button button = new()
        {
            Text = text,
            CustomMinimumSize = new Vector2(minWidth, minHeight),
            FocusMode = FocusModeEnum.None,
        };
        button.AddThemeFontSizeOverride("font_size", 14);
        button.AddThemeColorOverride("font_color", TextParchment);
        button.AddThemeColorOverride("font_hover_color", TextGold);
        button.AddThemeColorOverride("font_disabled_color", TextMuted);

        StyleBoxFlat normal = new()
        {
            BgColor = new Color(0.16f, 0.14f, 0.20f, 0.98f),
            BorderColor = borderColor,
            BorderWidthLeft = 2,
            BorderWidthTop = 2,
            BorderWidthRight = 2,
            BorderWidthBottom = 2,
            CornerRadiusTopLeft = 5,
            CornerRadiusTopRight = 5,
            CornerRadiusBottomLeft = 5,
            CornerRadiusBottomRight = 5,
            ContentMarginLeft = 10,
            ContentMarginRight = 10,
            ContentMarginTop = 6,
            ContentMarginBottom = 6,
        };

        StyleBoxFlat hover = (StyleBoxFlat)normal.Duplicate();
        hover.BgColor = new Color(0.24f, 0.20f, 0.28f, 1.0f);
        hover.BorderColor = BorderGold;

        StyleBoxFlat disabled = (StyleBoxFlat)normal.Duplicate();
        disabled.BgColor = new Color(0.10f, 0.095f, 0.125f, 0.72f);
        disabled.BorderColor = new Color(0.32f, 0.28f, 0.24f, 0.65f);

        button.AddThemeStyleboxOverride("normal", normal);
        button.AddThemeStyleboxOverride("hover", hover);
        button.AddThemeStyleboxOverride("pressed", hover);
        button.AddThemeStyleboxOverride("disabled", disabled);
        return button;
    }
}
