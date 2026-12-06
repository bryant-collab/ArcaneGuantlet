using System;
using System.Collections.Generic;
using ArcaneGuantlet.Combat;
using ArcaneGuantlet.Core;
using ArcaneGuantlet.Entities;
using ArcaneGuantlet.Levels;
using Godot;

namespace ArcaneGuantlet.UI;

/// <summary>
/// Classic Gauntlet right-hand sidebar HUD, compact top dungeon/boss overlay,
/// and non-text flashing visual alert cues for Arcane Gauntlet.
/// </summary>
public partial class GameHud : CanvasLayer
{
    public const float DefaultSidebarWidthRatio = 0.165f;
    public const float MinSidebarWidthPixels = 224.0f;
    public const float MaxSidebarWidthPixels = 340.0f;
    public const int LowHealthThreshold = 200;
    public const int CriticalHealthThreshold = 100;

    private const float ShatteredFlaskAlertDuration = 2.25f;
    private const float BossArrivalAlertDuration = 3.50f;
    private const float ReferenceViewportWidth = 1920.0f;

    // Dark-fantasy stone & antique gold palette (no gore/blood styling).
    private static readonly Color StoneDarkBg = new(0.075f, 0.067f, 0.090f, 0.94f);
    private static readonly Color StoneCardBg = new(0.115f, 0.102f, 0.138f, 0.95f);
    private static readonly Color StoneCardLocalBg = new(0.145f, 0.128f, 0.172f, 0.97f);
    private static readonly Color StoneCardInactiveBg = new(0.082f, 0.075f, 0.098f, 0.72f);
    private static readonly Color StoneTrackBg = new(0.055f, 0.048f, 0.068f, 0.96f);
    private static readonly Color GoldTrim = new(0.68f, 0.53f, 0.24f, 0.95f);
    private static readonly Color GoldBright = new(0.95f, 0.80f, 0.38f, 1.0f);
    private static readonly Color GoldMuted = new(0.54f, 0.45f, 0.30f, 0.78f);
    private static readonly Color TextPrimary = new(0.94f, 0.91f, 0.84f, 1.0f);
    private static readonly Color TextMuted = new(0.60f, 0.56f, 0.52f, 0.88f);
    private static readonly Color HpHealthyColor = new(0.20f, 0.74f, 0.36f, 1.0f);
    private static readonly Color HpCautionColor = new(0.88f, 0.58f, 0.16f, 1.0f);
    private static readonly Color HpCriticalColor = new(0.88f, 0.22f, 0.18f, 1.0f);
    private static readonly Color BossBarFillColor = new(0.76f, 0.18f, 0.26f, 1.0f);
    private static readonly Color ReviveBarFillColor = new(0.32f, 0.78f, 0.96f, 1.0f);
    private static readonly Color AmuletBarFillColor = new(0.86f, 0.70f, 0.26f, 1.0f);

    private static readonly AmuletDescriptor[] AmuletDescriptors =
    [
        new(AmuletSlotKind.ShadowCloak, "res://assets/sprites/items/amulet_shadow_cloak.png", new Color(0.62f, 0.54f, 0.96f, 1.0f)),
        new(AmuletSlotKind.AegisWard, "res://assets/sprites/items/amulet_aegis_ward.png", new Color(0.42f, 0.78f, 1.00f, 1.0f)),
        new(AmuletSlotKind.StenchCharm, "res://assets/sprites/items/amulet_stench_charm.png", new Color(0.56f, 0.88f, 0.34f, 1.0f)),
        new(AmuletSlotKind.MirrorRune, "res://assets/sprites/items/amulet_mirror_rune.png", new Color(0.82f, 0.92f, 1.00f, 1.0f)),
        new(AmuletSlotKind.BlinkStone, "res://assets/sprites/items/amulet_blink_stone.png", new Color(0.92f, 0.56f, 0.98f, 1.0f)),
        new(AmuletSlotKind.InfernoSigil, "res://assets/sprites/items/amulet_inferno_sigil.png", new Color(1.00f, 0.54f, 0.20f, 1.0f)),
    ];

    private enum AmuletSlotKind
    {
        ShadowCloak = 0,
        AegisWard = 1,
        StenchCharm = 2,
        MirrorRune = 3,
        BlinkStone = 4,
        InfernoSigil = 5,
    }

    private readonly record struct AmuletDescriptor(
        AmuletSlotKind Kind,
        string IconPath,
        Color AccentColor);

    private sealed class AmuletBadgeWidgets
    {
        public required PanelContainer Container { get; init; }
        public required TextureRect Icon { get; init; }
        public required ProgressBar TimerBar { get; init; }
        public required Label TimerLabel { get; init; }
    }

    private sealed class HeroCardWidgets
    {
        public required PanelContainer CardPanel { get; init; }
        public required StyleBoxFlat CardStyle { get; init; }
        public required ColorRect AccentStripe { get; init; }
        public required VBoxContainer ActiveContent { get; init; }
        public required VBoxContainer EmptyContent { get; init; }
        public required Label EmptySlotLabel { get; init; }

        public required PanelContainer PortraitFrame { get; init; }
        public required StyleBoxFlat PortraitFrameStyle { get; init; }
        public required TextureRect PortraitTexture { get; init; }
        public required TextureRect LowHealthAlertIcon { get; init; }
        public required TextureRect CardFlaskAlertIcon { get; init; }

        public required Label PlayerNameLabel { get; init; }
        public required Label HeroClassLabel { get; init; }
        public required Label ScoreLabel { get; init; }

        public required ProgressBar HpBar { get; init; }
        public required StyleBoxFlat HpBarFillStyle { get; init; }
        public required Label HpValueLabel { get; init; }

        public required Label KeyCountLabel { get; init; }
        public required Label VialCountLabel { get; init; }
        public required TextureRect SoulAnkhIcon { get; init; }

        public required HBoxContainer StatusBadgeRow { get; init; }
        public required Label StatusBadgeLabel { get; init; }

        public required HBoxContainer AmuletRow { get; init; }
        public required AmuletBadgeWidgets[] AmuletBadges { get; init; }

        public required PanelContainer FallenBanner { get; init; }
        public required TextureRect SoulStoneIcon { get; init; }
        public required Label FallenStatusLabel { get; init; }
        public required ProgressBar ReviveProgressBar { get; init; }

        public HeroClass? LastPortraitClass { get; set; }
        public bool? LastActiveState { get; set; }
        public bool? LastLocalState { get; set; }
    }

    private readonly string[] _playerNames = new string[GameSimulation.MaxPlayers];
    private readonly HeroCardWidgets[] _heroCards = new HeroCardWidgets[GameSimulation.MaxPlayers];
    private readonly Texture2D?[] _portraitTextures = new Texture2D?[4];
    private readonly Texture2D?[] _amuletTextures = new Texture2D?[AmuletDescriptors.Length];

    private Texture2D? _boneKeyTexture;
    private Texture2D? _soulVialTexture;
    private Texture2D? _soulAnkhTexture;
    private Texture2D? _soulStoneTexture;
    private Texture2D? _alertLowFoodTexture;
    private Texture2D? _alertShatteredFlaskTexture;
    private Texture2D? _alertReaperSkullTexture;

    private Control? _rootControl;
    private Control? _playfieldOverlay;
    private PanelContainer? _sidebarPanel;
    private PanelContainer? _floorPlaque;
    private StyleBoxFlat? _floorPlaqueStyle;
    private Label? _floorLabel;
    private Label? _floorSubLabel;

    private PanelContainer? _bossBarPanel;
    private Label? _bossNameLabel;
    private ProgressBar? _bossHpBar;
    private Label? _bossHpValueLabel;

    private HBoxContainer? _alertOverlayRow;
    private PanelContainer? _reaperAlertBadge;
    private TextureRect? _reaperAlertIcon;
    private PanelContainer? _shatteredFlaskBadge;
    private TextureRect? _shatteredFlaskIcon;
    private PanelContainer? _pauseBannerPanel;
    private Label? _pauseBannerLabel;

    private bool _isBuilt;
    private float _cachedSidebarWidthPixels = 316.8f;
    private float _cachedSidebarWidthRatio = DefaultSidebarWidthRatio;
    private Vector2 _lastViewportSize = Vector2.Zero;

    private double _pulseClock;
    private float _shatteredFlaskTimer;
    private int _shatteredFlaskSlot = -1;
    private float _bossArrivalTimer;
    private bool _hadLivingBoss;
    private bool _hadLivingReaper;

    /// <summary>
    /// Fraction of viewport width currently occupied by the right-hand sidebar (0..1).
    /// </summary>
    public float SidebarWidthRatio => _cachedSidebarWidthRatio;

    /// <summary>
    /// Width of the right-hand sidebar in viewport pixels.
    /// </summary>
    public float SidebarWidthPixels => _cachedSidebarWidthPixels;

    public override void _Ready()
    {
        Layer = 10;
        EnsureBuilt();
        UpdateResponsiveLayout(force: true);
    }

    public override void _Process(double delta)
    {
        if (!_isBuilt)
        {
            return;
        }

        UpdateResponsiveLayout(force: false);
    }

    /// <summary>
    /// Resets transient alert timers and boss/reaper tracking between matches.
    /// </summary>
    public void ResetSessionState()
    {
        _pulseClock = 0.0;
        _shatteredFlaskTimer = 0.0f;
        _shatteredFlaskSlot = -1;
        _bossArrivalTimer = 0.0f;
        _hadLivingBoss = false;
        _hadLivingReaper = false;
        SetBetweenFloorsPaused(false);
    }

    /// <summary>
    /// Shows or hides the between-floors pause indicator banner in online co-op.
    /// </summary>
    public void SetBetweenFloorsPaused(bool paused)
    {
        if (_pauseBannerPanel != null)
        {
            _pauseBannerPanel.Visible = paused;
        }
    }

    /// <summary>
    /// Sets display names for player slots 0..3 from a list (e.g. lobby roster).
    /// Empty or whitespace names fall back to the hero's default name.
    /// </summary>
    public void SetPlayerNames(IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);

        int count = Math.Min(names.Count, GameSimulation.MaxPlayers);
        for (int i = 0; i < count; i++)
        {
            SetPlayerName(i, names[i]);
        }

        for (int i = count; i < GameSimulation.MaxPlayers; i++)
        {
            _playerNames[i] = string.Empty;
        }
    }

    /// <summary>
    /// Sets the display name for a single player slot (0..3).
    /// </summary>
    public void SetPlayerName(int slot, string name)
    {
        if (slot < 0 || slot >= GameSimulation.MaxPlayers)
        {
            return;
        }

        _playerNames[slot] = string.IsNullOrWhiteSpace(name) ? string.Empty : name.Trim();
    }

    /// <summary>
    /// Consumes a discrete simulation event to trigger non-text alert icon pulses
    /// (e.g. shattered flask on food shot, reaper/boss arrival cue).
    /// </summary>
    public void NotifySimEvent(in SimEvent simEvent)
    {
        switch (simEvent.Kind)
        {
            case SimEventKind.PickupDestroyed:
            {
                FloorPickupKind kind = (FloorPickupKind)simEvent.TargetSlot;
                if (kind == FloorPickupKind.RoastHaunch
                    || kind == FloorPickupKind.MeadFlask
                    || kind == FloorPickupKind.TaintedMead)
                {
                    _shatteredFlaskTimer = ShatteredFlaskAlertDuration;
                    _shatteredFlaskSlot = simEvent.SourceSlot >= 0 && simEvent.SourceSlot < GameSimulation.MaxPlayers
                        ? simEvent.SourceSlot
                        : -1;
                }

                break;
            }

            case SimEventKind.FloorLoaded:
                _hadLivingBoss = false;
                _hadLivingReaper = false;
                break;

            case SimEventKind.BossDefeated:
                _bossArrivalTimer = 0.0f;
                _hadLivingBoss = false;
                break;
        }
    }

    /// <summary>
    /// Synchronizes all HUD widgets, hero cards, floor/timer plaque, boss HP bar,
    /// and flashing non-text alert cues from the deterministic simulation state.
    /// </summary>
    public void SyncFromSimulation(GameSimulation simulation, int localPlayerSlot, double delta)
    {
        ArgumentNullException.ThrowIfNull(simulation);
        EnsureBuilt();
        UpdateResponsiveLayout(force: false);

        float dt = delta > 0.0 && double.IsFinite(delta) ? (float)Math.Min(delta, 0.25) : 0.0f;
        _pulseClock += dt;

        if (_shatteredFlaskTimer > 0.0f)
        {
            _shatteredFlaskTimer = MathF.Max(0.0f, _shatteredFlaskTimer - dt);
            if (_shatteredFlaskTimer <= 0.0f)
            {
                _shatteredFlaskSlot = -1;
            }
        }

        if (_bossArrivalTimer > 0.0f)
        {
            _bossArrivalTimer = MathF.Max(0.0f, _bossArrivalTimer - dt);
        }

        ScanBossAndReaperState(
            simulation,
            out bool hasLivingBoss,
            out int bossHealth,
            out int bossMaxHealth,
            out bool hasLivingReaper);

        if (hasLivingBoss && !_hadLivingBoss)
        {
            _bossArrivalTimer = BossArrivalAlertDuration;
        }

        if (hasLivingReaper && !_hadLivingReaper)
        {
            _bossArrivalTimer = MathF.Max(_bossArrivalTimer, BossArrivalAlertDuration * 0.65f);
        }

        _hadLivingBoss = hasLivingBoss;
        _hadLivingReaper = hasLivingReaper;

        UpdateFloorPlaque(simulation, hasLivingBoss);
        UpdateBossBar(hasLivingBoss, bossHealth, bossMaxHealth);
        UpdateGlobalAlertCues(hasLivingReaper);

        IReadOnlyList<SimHeroState> heroes = simulation.Heroes;
        IReadOnlyList<SimSoulStone> soulStones = simulation.SoulStones;

        for (int slot = 0; slot < GameSimulation.MaxPlayers; slot++)
        {
            SimHeroState hero = heroes[slot];
            SimSoulStone soulStone = soulStones[slot];
            bool isLocal = slot == localPlayerSlot;
            bool isHexed = simulation.HexedHeroSlot == slot;
            UpdateHeroCard(slot, hero, soulStone, isLocal, isHexed);
        }
    }

    private void EnsureBuilt()
    {
        if (_isBuilt)
        {
            return;
        }

        LoadTextures();
        BuildSceneHierarchy();
        _isBuilt = true;
    }

    private void LoadTextures()
    {
        _portraitTextures[(int)HeroClass.Grokk] = LoadTextureSafe(HeroData.Grokk.PortraitSpritePath);
        _portraitTextures[(int)HeroClass.Vesper] = LoadTextureSafe(HeroData.Vesper.PortraitSpritePath);
        _portraitTextures[(int)HeroClass.Malachar] = LoadTextureSafe(HeroData.Malachar.PortraitSpritePath);
        _portraitTextures[(int)HeroClass.Nyx] = LoadTextureSafe(HeroData.Nyx.PortraitSpritePath);

        for (int i = 0; i < AmuletDescriptors.Length; i++)
        {
            _amuletTextures[i] = LoadTextureSafe(AmuletDescriptors[i].IconPath);
        }

        _boneKeyTexture = LoadTextureSafe("res://assets/sprites/items/bone_key.png");
        _soulVialTexture = LoadTextureSafe("res://assets/sprites/items/soul_vial.png");
        _soulAnkhTexture = LoadTextureSafe("res://assets/sprites/items/soul_ankh.png");
        _soulStoneTexture = LoadTextureSafe("res://assets/sprites/items/soul_stone.png");

        _alertLowFoodTexture = LoadTextureSafe("res://assets/sprites/ui/alert_low_food.png");
        _alertShatteredFlaskTexture = LoadTextureSafe("res://assets/sprites/ui/alert_shattered_flask.png");
        _alertReaperSkullTexture = LoadTextureSafe("res://assets/sprites/ui/alert_reaper_skull.png");
    }

    private static Texture2D? LoadTextureSafe(string resourcePath)
    {
        if (!ResourceLoader.Exists(resourcePath))
        {
            return null;
        }

        return GD.Load<Texture2D>(resourcePath);
    }

    private void BuildSceneHierarchy()
    {
        _rootControl = new Control
        {
            Name = "HudRoot",
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _rootControl.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(_rootControl);

        // Left ~83% playfield overlay (floor indicator, boss HP bar, global alert icons).
        _playfieldOverlay = new Control
        {
            Name = "PlayfieldOverlay",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            AnchorLeft = 0.0f,
            AnchorTop = 0.0f,
            AnchorRight = 1.0f - DefaultSidebarWidthRatio,
            AnchorBottom = 1.0f,
        };
        _rootControl.AddChild(_playfieldOverlay);

        BuildPlayfieldOverlay(_playfieldOverlay);

        // Right-hand Classic Gauntlet sidebar.
        _sidebarPanel = new PanelContainer
        {
            Name = "RightSidebar",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            AnchorLeft = 1.0f - DefaultSidebarWidthRatio,
            AnchorTop = 0.0f,
            AnchorRight = 1.0f,
            AnchorBottom = 1.0f,
        };

        StyleBoxFlat sidebarStyle = CreatePanelStyle(
            StoneDarkBg,
            GoldTrim,
            borderWidthLeft: 3,
            borderWidthTop: 0,
            borderWidthRight: 0,
            borderWidthBottom: 0,
            cornerRadius: 0,
            contentMarginH: 8,
            contentMarginV: 8);
        _sidebarPanel.AddThemeStyleboxOverride("panel", sidebarStyle);
        _rootControl.AddChild(_sidebarPanel);

        VBoxContainer sidebarStack = new()
        {
            Name = "HeroCardStack",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
        };
        sidebarStack.AddThemeConstantOverride("separation", 8);
        _sidebarPanel.AddChild(sidebarStack);

        for (int slot = 0; slot < GameSimulation.MaxPlayers; slot++)
        {
            _heroCards[slot] = BuildHeroCard(slot);
            sidebarStack.AddChild(_heroCards[slot].CardPanel);
        }
    }

    private void BuildPlayfieldOverlay(Control parent)
    {
        // Top-left compact floor / treasure timer plaque + non-text alert badges.
        HBoxContainer topLeftStrip = new()
        {
            Name = "TopLeftStrip",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            AnchorLeft = 0.0f,
            AnchorTop = 0.0f,
            AnchorRight = 0.0f,
            AnchorBottom = 0.0f,
            OffsetLeft = 14.0f,
            OffsetTop = 12.0f,
            OffsetRight = 540.0f,
            OffsetBottom = 78.0f,
        };
        topLeftStrip.AddThemeConstantOverride("separation", 10);
        parent.AddChild(topLeftStrip);

        _floorPlaque = new PanelContainer
        {
            Name = "FloorPlaque",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsVertical = Control.SizeFlags.ShrinkBegin,
        };
        _floorPlaqueStyle = CreatePanelStyle(
            StoneDarkBg,
            GoldTrim,
            borderWidthLeft: 2,
            borderWidthTop: 2,
            borderWidthRight: 2,
            borderWidthBottom: 2,
            cornerRadius: 5,
            contentMarginH: 12,
            contentMarginV: 6);
        _floorPlaque.AddThemeStyleboxOverride("panel", _floorPlaqueStyle);
        topLeftStrip.AddChild(_floorPlaque);

        VBoxContainer floorVBox = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        floorVBox.AddThemeConstantOverride("separation", 1);
        _floorPlaque.AddChild(floorVBox);

        _floorLabel = CreateStyledLabel("FLOOR 1", 17, GoldBright, HorizontalAlignment.Left);
        floorVBox.AddChild(_floorLabel);

        _floorSubLabel = CreateStyledLabel(string.Empty, 11, TextMuted, HorizontalAlignment.Left);
        _floorSubLabel.Visible = false;
        floorVBox.AddChild(_floorSubLabel);

        // Non-text global alert icon strip (Reaper/Boss skull + Shattered Flask).
        _alertOverlayRow = new HBoxContainer
        {
            Name = "GlobalAlertIcons",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsVertical = Control.SizeFlags.ShrinkBegin,
        };
        _alertOverlayRow.AddThemeConstantOverride("separation", 8);
        topLeftStrip.AddChild(_alertOverlayRow);

        (_reaperAlertBadge, _reaperAlertIcon) = CreateAlertBadge(
            "ReaperAlertBadge",
            _alertReaperSkullTexture,
            new Color(0.86f, 0.24f, 0.26f, 0.96f),
            44);
        _reaperAlertBadge.Visible = false;
        _alertOverlayRow.AddChild(_reaperAlertBadge);

        (_shatteredFlaskBadge, _shatteredFlaskIcon) = CreateAlertBadge(
            "ShatteredFlaskAlertBadge",
            _alertShatteredFlaskTexture,
            new Color(0.96f, 0.68f, 0.20f, 0.96f),
            44);
        _shatteredFlaskBadge.Visible = false;
        _alertOverlayRow.AddChild(_shatteredFlaskBadge);

        // Top-center Boss HP bar (compact, non-blocking).
        _bossBarPanel = new PanelContainer
        {
            Name = "BossHpPanel",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
            AnchorLeft = 0.5f,
            AnchorTop = 0.0f,
            AnchorRight = 0.5f,
            AnchorBottom = 0.0f,
            OffsetLeft = -210.0f,
            OffsetTop = 12.0f,
            OffsetRight = 210.0f,
            OffsetBottom = 64.0f,
        };
        StyleBoxFlat bossPanelStyle = CreatePanelStyle(
            new Color(0.10f, 0.06f, 0.08f, 0.94f),
            GoldTrim,
            borderWidthLeft: 2,
            borderWidthTop: 2,
            borderWidthRight: 2,
            borderWidthBottom: 2,
            cornerRadius: 5,
            contentMarginH: 12,
            contentMarginV: 6);
        _bossBarPanel.AddThemeStyleboxOverride("panel", bossPanelStyle);
        parent.AddChild(_bossBarPanel);

        // Top-center between-floors pause banner (online co-op only).
        _pauseBannerPanel = new PanelContainer
        {
            Name = "PauseBetweenFloorsBanner",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
            AnchorLeft = 0.5f,
            AnchorTop = 0.0f,
            AnchorRight = 0.5f,
            AnchorBottom = 0.0f,
            OffsetLeft = -180.0f,
            OffsetTop = 74.0f,
            OffsetRight = 180.0f,
            OffsetBottom = 112.0f,
        };
        _pauseBannerPanel.AddThemeStyleboxOverride("panel", CreatePanelStyle(
            StoneDarkBg,
            GoldBright,
            borderWidthLeft: 2,
            borderWidthTop: 2,
            borderWidthRight: 2,
            borderWidthBottom: 2,
            cornerRadius: 5,
            contentMarginH: 14,
            contentMarginV: 6));
        _pauseBannerLabel = CreateStyledLabel("PAUSED BETWEEN FLOORS", 15, GoldBright, HorizontalAlignment.Center);
        _pauseBannerPanel.AddChild(_pauseBannerLabel);
        parent.AddChild(_pauseBannerPanel);

        VBoxContainer bossVBox = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        bossVBox.AddThemeConstantOverride("separation", 4);
        _bossBarPanel.AddChild(bossVBox);

        HBoxContainer bossHeader = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        bossVBox.AddChild(bossHeader);

        _bossNameLabel = CreateStyledLabel("BONE DRAGON", 13, GoldBright, HorizontalAlignment.Left);
        _bossNameLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        bossHeader.AddChild(_bossNameLabel);

        _bossHpValueLabel = CreateStyledLabel("700 / 700", 12, TextPrimary, HorizontalAlignment.Right);
        bossHeader.AddChild(_bossHpValueLabel);

        _bossHpBar = new ProgressBar
        {
            Name = "BossHpBar",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            ShowPercentage = false,
            CustomMinimumSize = new Vector2(0.0f, 14.0f),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MinValue = 0.0,
            MaxValue = 700.0,
            Value = 700.0,
        };
        _bossHpBar.AddThemeStyleboxOverride("background", CreateFlatBox(StoneTrackBg, 3, GoldMuted, 1));
        _bossHpBar.AddThemeStyleboxOverride("fill", CreateFlatBox(BossBarFillColor, 3));
        bossVBox.AddChild(_bossHpBar);
    }

    private HeroCardWidgets BuildHeroCard(int slot)
    {
        Color slotColor = GetSolidSlotColor(slot);

        PanelContainer cardPanel = new()
        {
            Name = $"HeroCard_{slot}",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
        };

        StyleBoxFlat cardStyle = CreatePanelStyle(
            StoneCardInactiveBg,
            new Color(0.28f, 0.25f, 0.32f, 0.85f),
            borderWidthLeft: 2,
            borderWidthTop: 2,
            borderWidthRight: 2,
            borderWidthBottom: 2,
            cornerRadius: 6,
            contentMarginH: 6,
            contentMarginV: 6);
        cardPanel.AddThemeStyleboxOverride("panel", cardStyle);

        HBoxContainer outerRow = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
        };
        outerRow.AddThemeConstantOverride("separation", 6);
        cardPanel.AddChild(outerRow);

        ColorRect accentStripe = new()
        {
            Name = "AccentStripe",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            CustomMinimumSize = new Vector2(4.0f, 0.0f),
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            Color = slotColor with { A = 0.30f },
        };
        outerRow.AddChild(accentStripe);

        Control contentHost = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
        };
        outerRow.AddChild(contentHost);

        // Inactive / Empty slot view
        VBoxContainer emptyContent = new()
        {
            Name = "EmptyContent",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Alignment = BoxContainer.AlignmentMode.Center,
        };
        emptyContent.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        emptyContent.AddThemeConstantOverride("separation", 4);
        contentHost.AddChild(emptyContent);

        Label emptySlotTag = CreateStyledLabel($"P{slot + 1}", 12, slotColor with { A = 0.55f }, HorizontalAlignment.Center);
        emptyContent.AddChild(emptySlotTag);

        Label emptySlotLabel = CreateStyledLabel("EMPTY SLOT", 13, TextMuted with { A = 0.55f }, HorizontalAlignment.Center);
        emptyContent.AddChild(emptySlotLabel);

        // Active hero view
        VBoxContainer activeContent = new()
        {
            Name = "ActiveContent",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
        };
        activeContent.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        activeContent.AddThemeConstantOverride("separation", 5);
        contentHost.AddChild(activeContent);

        // Top row: Portrait + Name / Class / Score
        HBoxContainer headerRow = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        headerRow.AddThemeConstantOverride("separation", 7);
        activeContent.AddChild(headerRow);

        PanelContainer portraitFrame = new()
        {
            Name = "PortraitFrame",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            CustomMinimumSize = new Vector2(50.0f, 50.0f),
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        StyleBoxFlat portraitFrameStyle = CreatePanelStyle(
            StoneTrackBg,
            slotColor,
            borderWidthLeft: 2,
            borderWidthTop: 2,
            borderWidthRight: 2,
            borderWidthBottom: 2,
            cornerRadius: 4,
            contentMarginH: 2,
            contentMarginV: 2);
        portraitFrame.AddThemeStyleboxOverride("panel", portraitFrameStyle);
        headerRow.AddChild(portraitFrame);

        Control portraitOverlayHost = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
        };
        portraitFrame.AddChild(portraitOverlayHost);

        TextureRect portraitTexture = new()
        {
            Name = "Portrait",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
        };
        portraitTexture.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        portraitOverlayHost.AddChild(portraitTexture);

        // Low-health flashing roast haunch alert icon overlaid on the portrait corner
        TextureRect lowHealthAlertIcon = new()
        {
            Name = "LowHealthAlert",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Texture = _alertLowFoodTexture,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            Visible = false,
            AnchorLeft = 0.42f,
            AnchorTop = 0.42f,
            AnchorRight = 1.0f,
            AnchorBottom = 1.0f,
        };
        portraitOverlayHost.AddChild(lowHealthAlertIcon);

        // Brief shattered flask overlay on shooter's portrait when they shoot food
        TextureRect cardFlaskAlertIcon = new()
        {
            Name = "CardFlaskAlert",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Texture = _alertShatteredFlaskTexture,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            Visible = false,
            AnchorLeft = 0.0f,
            AnchorTop = 0.0f,
            AnchorRight = 0.62f,
            AnchorBottom = 0.62f,
        };
        portraitOverlayHost.AddChild(cardFlaskAlertIcon);

        VBoxContainer identityColumn = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        identityColumn.AddThemeConstantOverride("separation", 1);
        headerRow.AddChild(identityColumn);

        Label playerNameLabel = CreateStyledLabel($"P{slot + 1}", 14, TextPrimary, HorizontalAlignment.Left);
        playerNameLabel.ClipText = true;
        playerNameLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        identityColumn.AddChild(playerNameLabel);

        Label heroClassLabel = CreateStyledLabel("Grokk", 11, slotColor, HorizontalAlignment.Left);
        heroClassLabel.ClipText = true;
        identityColumn.AddChild(heroClassLabel);

        Label scoreLabel = CreateStyledLabel("0", 13, GoldBright, HorizontalAlignment.Left);
        identityColumn.AddChild(scoreLabel);

        // HP bar row with overlaid numeric HP
        Control hpBarHost = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            CustomMinimumSize = new Vector2(0.0f, 18.0f),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        activeContent.AddChild(hpBarHost);

        ProgressBar hpBar = new()
        {
            Name = "HpBar",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            ShowPercentage = false,
            MinValue = 0.0,
            MaxValue = HeroData.DefaultMaxHealth,
            Value = HeroData.DefaultMaxHealth,
        };
        hpBar.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        hpBar.AddThemeStyleboxOverride("background", CreateFlatBox(StoneTrackBg, 3, GoldMuted, 1));
        StyleBoxFlat hpFillStyle = CreateFlatBox(HpHealthyColor, 3);
        hpBar.AddThemeStyleboxOverride("fill", hpFillStyle);
        hpBarHost.AddChild(hpBar);

        Label hpValueLabel = CreateStyledLabel("500", 12, TextPrimary, HorizontalAlignment.Center);
        hpValueLabel.VerticalAlignment = VerticalAlignment.Center;
        hpValueLabel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        hpBarHost.AddChild(hpValueLabel);

        // Inventory row: Bone Keys, Soul Vials, Soul Ankh
        HBoxContainer inventoryRow = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        inventoryRow.AddThemeConstantOverride("separation", 10);
        activeContent.AddChild(inventoryRow);

        Label keyCountLabel = AddInventoryCounter(inventoryRow, _boneKeyTexture, "0");
        Label vialCountLabel = AddInventoryCounter(inventoryRow, _soulVialTexture, "1");

        Control spacer = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        inventoryRow.AddChild(spacer);

        TextureRect soulAnkhIcon = new()
        {
            Name = "SoulAnkhIcon",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Texture = _soulAnkhTexture,
            CustomMinimumSize = new Vector2(20.0f, 20.0f),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            Visible = false,
            Modulate = GoldBright,
        };
        inventoryRow.AddChild(soulAnkhIcon);

        // Active class/hex status strip (Bloodrage, Shadowstep, Stone Form, Hexed)
        HBoxContainer statusBadgeRow = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        activeContent.AddChild(statusBadgeRow);

        Label statusBadgeLabel = CreateStyledLabel(string.Empty, 10, GoldBright, HorizontalAlignment.Left);
        statusBadgeLabel.ClipText = true;
        statusBadgeLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        statusBadgeRow.AddChild(statusBadgeLabel);

        // Timed Amulet badges row
        HBoxContainer amuletRow = new()
        {
            Name = "AmuletRow",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        amuletRow.AddThemeConstantOverride("separation", 4);
        activeContent.AddChild(amuletRow);

        AmuletBadgeWidgets[] amuletBadges = new AmuletBadgeWidgets[AmuletDescriptors.Length];
        for (int i = 0; i < AmuletDescriptors.Length; i++)
        {
            amuletBadges[i] = BuildAmuletBadge(i);
            amuletRow.AddChild(amuletBadges[i].Container);
        }

        // Dead / Soul Stone / Revive progress banner
        PanelContainer fallenBanner = new()
        {
            Name = "FallenBanner",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        fallenBanner.AddThemeStyleboxOverride(
            "panel",
            CreatePanelStyle(
                new Color(0.14f, 0.08f, 0.12f, 0.94f),
                new Color(0.54f, 0.36f, 0.62f, 0.90f),
                1,
                1,
                1,
                1,
                4,
                6,
                3));
        activeContent.AddChild(fallenBanner);

        VBoxContainer fallenVBox = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        fallenVBox.AddThemeConstantOverride("separation", 3);
        fallenBanner.AddChild(fallenVBox);

        HBoxContainer fallenTopRow = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        fallenTopRow.AddThemeConstantOverride("separation", 5);
        fallenVBox.AddChild(fallenTopRow);

        TextureRect soulStoneIcon = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Texture = _soulStoneTexture,
            CustomMinimumSize = new Vector2(16.0f, 16.0f),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            Visible = false,
        };
        fallenTopRow.AddChild(soulStoneIcon);

        Label fallenStatusLabel = CreateStyledLabel("FALLEN", 11, new Color(0.86f, 0.78f, 0.96f, 1.0f), HorizontalAlignment.Left);
        fallenStatusLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        fallenTopRow.AddChild(fallenStatusLabel);

        ProgressBar reviveProgressBar = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            ShowPercentage = false,
            CustomMinimumSize = new Vector2(0.0f, 6.0f),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MinValue = 0.0,
            MaxValue = 1.0,
            Value = 0.0,
            Visible = false,
        };
        reviveProgressBar.AddThemeStyleboxOverride("background", CreateFlatBox(StoneTrackBg, 2));
        reviveProgressBar.AddThemeStyleboxOverride("fill", CreateFlatBox(ReviveBarFillColor, 2));
        fallenVBox.AddChild(reviveProgressBar);

        return new HeroCardWidgets
        {
            CardPanel = cardPanel,
            CardStyle = cardStyle,
            AccentStripe = accentStripe,
            ActiveContent = activeContent,
            EmptyContent = emptyContent,
            EmptySlotLabel = emptySlotLabel,
            PortraitFrame = portraitFrame,
            PortraitFrameStyle = portraitFrameStyle,
            PortraitTexture = portraitTexture,
            LowHealthAlertIcon = lowHealthAlertIcon,
            CardFlaskAlertIcon = cardFlaskAlertIcon,
            PlayerNameLabel = playerNameLabel,
            HeroClassLabel = heroClassLabel,
            ScoreLabel = scoreLabel,
            HpBar = hpBar,
            HpBarFillStyle = hpFillStyle,
            HpValueLabel = hpValueLabel,
            KeyCountLabel = keyCountLabel,
            VialCountLabel = vialCountLabel,
            SoulAnkhIcon = soulAnkhIcon,
            StatusBadgeRow = statusBadgeRow,
            StatusBadgeLabel = statusBadgeLabel,
            AmuletRow = amuletRow,
            AmuletBadges = amuletBadges,
            FallenBanner = fallenBanner,
            SoulStoneIcon = soulStoneIcon,
            FallenStatusLabel = fallenStatusLabel,
            ReviveProgressBar = reviveProgressBar,
        };
    }

    private AmuletBadgeWidgets BuildAmuletBadge(int descriptorIndex)
    {
        AmuletDescriptor desc = AmuletDescriptors[descriptorIndex];

        PanelContainer container = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
            CustomMinimumSize = new Vector2(30.0f, 34.0f),
        };
        container.AddThemeStyleboxOverride(
            "panel",
            CreatePanelStyle(
                StoneTrackBg,
                desc.AccentColor with { A = 0.85f },
                1,
                1,
                1,
                1,
                3,
                2,
                2));

        VBoxContainer vbox = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Alignment = BoxContainer.AlignmentMode.Center,
        };
        vbox.AddThemeConstantOverride("separation", 1);
        container.AddChild(vbox);

        TextureRect icon = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Texture = _amuletTextures[descriptorIndex],
            CustomMinimumSize = new Vector2(18.0f, 18.0f),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
        };
        vbox.AddChild(icon);

        ProgressBar timerBar = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            ShowPercentage = false,
            CustomMinimumSize = new Vector2(24.0f, 4.0f),
            MinValue = 0.0,
            MaxValue = SimHeroState.DefaultAmuletDuration,
            Value = SimHeroState.DefaultAmuletDuration,
        };
        timerBar.AddThemeStyleboxOverride("background", CreateFlatBox(new Color(0.04f, 0.04f, 0.06f, 1.0f), 1));
        timerBar.AddThemeStyleboxOverride("fill", CreateFlatBox(AmuletBarFillColor, 1));
        vbox.AddChild(timerBar);

        Label timerLabel = CreateStyledLabel("15s", 9, TextPrimary, HorizontalAlignment.Center);
        vbox.AddChild(timerLabel);

        return new AmuletBadgeWidgets
        {
            Container = container,
            Icon = icon,
            TimerBar = timerBar,
            TimerLabel = timerLabel,
        };
    }

    private static Label AddInventoryCounter(HBoxContainer parent, Texture2D? texture, string initialText)
    {
        HBoxContainer pair = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        pair.AddThemeConstantOverride("separation", 4);
        parent.AddChild(pair);

        TextureRect icon = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Texture = texture,
            CustomMinimumSize = new Vector2(18.0f, 18.0f),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        pair.AddChild(icon);

        Label countLabel = CreateStyledLabel(initialText, 13, TextPrimary, HorizontalAlignment.Left);
        countLabel.VerticalAlignment = VerticalAlignment.Center;
        pair.AddChild(countLabel);

        return countLabel;
    }

    private static (PanelContainer Badge, TextureRect Icon) CreateAlertBadge(
        string name,
        Texture2D? texture,
        Color borderColor,
        int sizePx)
    {
        PanelContainer badge = new()
        {
            Name = name,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            CustomMinimumSize = new Vector2(sizePx, sizePx),
        };
        badge.AddThemeStyleboxOverride(
            "panel",
            CreatePanelStyle(
                new Color(0.12f, 0.07f, 0.09f, 0.94f),
                borderColor,
                2,
                2,
                2,
                2,
                6,
                4,
                4));

        TextureRect icon = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Texture = texture,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
        };
        badge.AddChild(icon);

        return (badge, icon);
    }

    private void UpdateResponsiveLayout(bool force)
    {
        if (_sidebarPanel == null || _playfieldOverlay == null)
        {
            return;
        }

        Viewport? viewport = GetViewport();
        Vector2 viewportSize = viewport != null ? viewport.GetVisibleRect().Size : new Vector2(1280.0f, 720.0f);
        if (viewportSize.X <= 1.0f || viewportSize.Y <= 1.0f)
        {
            return;
        }

        if (!force && viewportSize.IsEqualApprox(_lastViewportSize))
        {
            return;
        }

        _lastViewportSize = viewportSize;

        float desiredPixels = Mathf.Clamp(
            viewportSize.X * DefaultSidebarWidthRatio,
            MinSidebarWidthPixels,
            MaxSidebarWidthPixels);
        float ratio = Mathf.Clamp(desiredPixels / viewportSize.X, 0.12f, 0.25f);

        _cachedSidebarWidthPixels = desiredPixels;
        _cachedSidebarWidthRatio = ratio;

        _sidebarPanel.AnchorLeft = 1.0f - ratio;
        _sidebarPanel.AnchorRight = 1.0f;
        _sidebarPanel.OffsetLeft = 0.0f;
        _sidebarPanel.OffsetRight = 0.0f;

        _playfieldOverlay.AnchorLeft = 0.0f;
        _playfieldOverlay.AnchorRight = 1.0f - ratio;
        _playfieldOverlay.OffsetLeft = 0.0f;
        _playfieldOverlay.OffsetRight = 0.0f;

        // Scale portrait & boss bar proportionally for 720p..1080p+ 16:9 screens.
        float scale = Mathf.Clamp(viewportSize.X / ReferenceViewportWidth, 0.68f, 1.25f);
        float portraitSize = Mathf.Round(Mathf.Clamp(60.0f * scale, 42.0f, 68.0f));
        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            if (_heroCards[i] != null)
            {
                _heroCards[i].PortraitFrame.CustomMinimumSize = new Vector2(portraitSize, portraitSize);
            }
        }

        if (_bossBarPanel != null)
        {
            float halfBossWidth = Mathf.Round(Mathf.Clamp(240.0f * scale, 165.0f, 280.0f));
            _bossBarPanel.OffsetLeft = -halfBossWidth;
            _bossBarPanel.OffsetRight = halfBossWidth;
        }
    }

    private static void ScanBossAndReaperState(
        GameSimulation simulation,
        out bool hasLivingBoss,
        out int bossHealth,
        out int bossMaxHealth,
        out bool hasLivingReaper)
    {
        hasLivingBoss = false;
        bossHealth = 0;
        bossMaxHealth = 0;
        hasLivingReaper = false;

        IReadOnlyList<SimEnemyState> enemies = simulation.Enemies.Enemies;
        for (int i = 0; i < enemies.Count; i++)
        {
            SimEnemyState enemy = enemies[i];
            if (!enemy.IsAlive)
            {
                continue;
            }

            if (enemy.Kind == EnemyKind.BoneDragon)
            {
                hasLivingBoss = true;
                bossHealth += Math.Max(0, enemy.Health);
                bossMaxHealth += Math.Max(1, enemy.MaxHealth);
            }
            else if (enemy.Kind == EnemyKind.Reaper)
            {
                hasLivingReaper = true;
            }
        }
    }

    private void UpdateFloorPlaque(GameSimulation simulation, bool hasLivingBoss)
    {
        if (_floorLabel == null || _floorSubLabel == null || _floorPlaqueStyle == null)
        {
            return;
        }

        bool isBossFloor = hasLivingBoss || (simulation.CurrentMap?.IsBossFloor ?? false);

        if (simulation.IsInTreasureRoom)
        {
            float remaining = MathF.Max(0.0f, simulation.TreasureRoomTimer);
            _floorLabel.Text = $"TREASURE ROOM — {remaining:0.0}s";
            bool urgent = remaining <= 5.0f;
            float pulse = urgent ? ComputePulse(9.0f) : 1.0f;
            _floorLabel.AddThemeColorOverride(
                "font_color",
                urgent ? GoldBright.Lerp(HpCriticalColor, 0.55f * (1.0f - pulse)) : GoldBright);
            _floorPlaqueStyle.BorderColor = urgent
                ? GoldBright.Lerp(HpCriticalColor, 0.65f * (1.0f - pulse))
                : GoldBright;
        }
        else if (simulation.IsEndlessLoop)
        {
            _floorLabel.Text = isBossFloor
                ? $"ENDLESS FLOOR {simulation.CurrentFloor} — BOSS"
                : $"ENDLESS FLOOR {simulation.CurrentFloor}";
            _floorLabel.AddThemeColorOverride("font_color", isBossFloor ? new Color(1.0f, 0.62f, 0.36f, 1.0f) : GoldBright);
            _floorPlaqueStyle.BorderColor = isBossFloor ? new Color(0.86f, 0.34f, 0.28f, 0.95f) : GoldTrim;
        }
        else if (isBossFloor)
        {
            _floorLabel.Text = $"FLOOR {simulation.CurrentFloor} — BOSS";
            _floorLabel.AddThemeColorOverride("font_color", new Color(1.0f, 0.62f, 0.36f, 1.0f));
            _floorPlaqueStyle.BorderColor = new Color(0.86f, 0.34f, 0.28f, 0.95f);
        }
        else
        {
            _floorLabel.Text = $"FLOOR {simulation.CurrentFloor}";
            _floorLabel.AddThemeColorOverride("font_color", GoldBright);
            _floorPlaqueStyle.BorderColor = GoldTrim;
        }

        if (simulation.IsAwaitingSoloContinue)
        {
            _floorSubLabel.Text = $"CONTINUE AVAILABLE ({simulation.NextSoloContinueCost:N0} PTS)";
            _floorSubLabel.Visible = true;
        }
        else if (simulation.IsCampaignVictoryPromptActive)
        {
            _floorSubLabel.Text = "CAMPAIGN CLEARED";
            _floorSubLabel.Visible = true;
        }
        else if (simulation.IsRunOver)
        {
            _floorSubLabel.Text = "RUN OVER";
            _floorSubLabel.Visible = true;
        }
        else
        {
            _floorSubLabel.Visible = false;
        }
    }

    private void UpdateBossBar(bool hasLivingBoss, int bossHealth, int bossMaxHealth)
    {
        if (_bossBarPanel == null || _bossNameLabel == null || _bossHpBar == null || _bossHpValueLabel == null)
        {
            return;
        }

        _bossBarPanel.Visible = hasLivingBoss;
        if (!hasLivingBoss)
        {
            return;
        }

        int safeMax = Math.Max(1, bossMaxHealth);
        int clampedHp = Math.Clamp(bossHealth, 0, safeMax);

        _bossNameLabel.Text = EnemyData.BoneDragon.DisplayName.ToUpperInvariant();
        _bossHpBar.MaxValue = safeMax;
        _bossHpBar.Value = clampedHp;
        _bossHpValueLabel.Text = $"{clampedHp} / {safeMax}";
    }

    private void UpdateGlobalAlertCues(bool hasLivingReaper)
    {
        if (_reaperAlertBadge != null && _reaperAlertIcon != null)
        {
            bool showReaperCue = hasLivingReaper || _bossArrivalTimer > 0.0f;
            _reaperAlertBadge.Visible = showReaperCue;
            if (showReaperCue)
            {
                float pulse = ComputePulse(hasLivingReaper ? 7.5f : 5.5f);
                float alpha = Mathf.Lerp(0.45f, 1.0f, pulse);
                _reaperAlertBadge.Modulate = new Color(1.0f, 1.0f, 1.0f, alpha);
                _reaperAlertIcon.Modulate = new Color(1.0f, 0.90f + 0.10f * pulse, 0.90f + 0.10f * pulse, 1.0f);
            }
        }

        if (_shatteredFlaskBadge != null && _shatteredFlaskIcon != null)
        {
            bool showFlaskCue = _shatteredFlaskTimer > 0.0f;
            _shatteredFlaskBadge.Visible = showFlaskCue;
            if (showFlaskCue)
            {
                float fadeOut = Mathf.Clamp(_shatteredFlaskTimer / 0.45f, 0.0f, 1.0f);
                float flash = ComputePulse(12.0f);
                float alpha = fadeOut * Mathf.Lerp(0.45f, 1.0f, flash);
                _shatteredFlaskBadge.Modulate = new Color(1.0f, 1.0f, 1.0f, alpha);
            }
        }
    }

    private void UpdateHeroCard(
        int slot,
        SimHeroState hero,
        SimSoulStone soulStone,
        bool isLocal,
        bool isHexed)
    {
        HeroCardWidgets card = _heroCards[slot];
        Color slotColor = GetSolidSlotColor(slot);

        if (card.LastActiveState != hero.IsActive || card.LastLocalState != isLocal)
        {
            card.LastActiveState = hero.IsActive;
            card.LastLocalState = isLocal;

            card.ActiveContent.Visible = hero.IsActive;
            card.EmptyContent.Visible = !hero.IsActive;

            if (!hero.IsActive)
            {
                card.CardStyle.BgColor = StoneCardInactiveBg;
                card.CardStyle.BorderColor = new Color(0.26f, 0.24f, 0.30f, 0.72f);
                card.AccentStripe.Color = slotColor with { A = 0.22f };
            }
            else
            {
                card.CardStyle.BgColor = isLocal ? StoneCardLocalBg : StoneCardBg;
                card.CardStyle.BorderColor = isLocal ? GoldBright : slotColor with { A = 0.80f };
                card.AccentStripe.Color = slotColor;
                card.PortraitFrameStyle.BorderColor = slotColor;
            }
        }

        if (!hero.IsActive)
        {
            return;
        }

        HeroProfile profile = HeroData.GetProfile(hero.HeroClass);

        if (card.LastPortraitClass != hero.HeroClass)
        {
            card.LastPortraitClass = hero.HeroClass;
            int classIdx = (int)hero.HeroClass;
            card.PortraitTexture.Texture = classIdx >= 0 && classIdx < _portraitTextures.Length
                ? _portraitTextures[classIdx]
                : null;
        }

        string displayName = string.IsNullOrEmpty(_playerNames[slot])
            ? profile.DisplayName
            : _playerNames[slot];
        card.PlayerNameLabel.Text = isLocal ? $"{displayName} ★" : displayName;
        card.HeroClassLabel.Text = profile.Title;
        card.ScoreLabel.Text = $"{hero.Score:N0}";

        // Health bar & numeric HP
        int maxHp = Math.Max(1, hero.MaxHealth);
        int currentHp = Math.Clamp(hero.Health, 0, Math.Max(maxHp, hero.Health));
        card.HpBar.MaxValue = Math.Max(maxHp, currentHp);
        card.HpBar.Value = currentHp;
        card.HpValueLabel.Text = $"{currentHp}";

        if (!hero.IsAlive)
        {
            card.HpBarFillStyle.BgColor = new Color(0.32f, 0.28f, 0.36f, 1.0f);
            card.PortraitTexture.Modulate = new Color(0.42f, 0.40f, 0.46f, 0.82f);
        }
        else if (currentHp <= CriticalHealthThreshold)
        {
            float critPulse = ComputePulse(9.0f);
            card.HpBarFillStyle.BgColor = HpCriticalColor.Lerp(new Color(1.0f, 0.46f, 0.24f, 1.0f), 0.35f * critPulse);
            card.PortraitTexture.Modulate = Colors.White;
        }
        else if (currentHp <= LowHealthThreshold)
        {
            card.HpBarFillStyle.BgColor = HpCautionColor;
            card.PortraitTexture.Modulate = Colors.White;
        }
        else
        {
            card.HpBarFillStyle.BgColor = HpHealthyColor;
            card.PortraitTexture.Modulate = Colors.White;
        }

        // Non-text Low Health flashing icon inside affected hero card
        bool isLowHealth = hero.IsAlive && currentHp <= LowHealthThreshold;
        card.LowHealthAlertIcon.Visible = isLowHealth;
        if (isLowHealth)
        {
            float speed = currentHp <= CriticalHealthThreshold ? 10.5f : 6.0f;
            float pulse = ComputePulse(speed);
            card.LowHealthAlertIcon.Modulate = new Color(1.0f, 1.0f, 1.0f, Mathf.Lerp(0.20f, 1.0f, pulse));
        }

        // Non-text Shattered Flask flash on shooter's card
        bool showCardFlask = _shatteredFlaskTimer > 0.0f && _shatteredFlaskSlot == slot;
        card.CardFlaskAlertIcon.Visible = showCardFlask;
        if (showCardFlask)
        {
            float fadeOut = Mathf.Clamp(_shatteredFlaskTimer / 0.45f, 0.0f, 1.0f);
            float flash = ComputePulse(12.0f);
            card.CardFlaskAlertIcon.Modulate = new Color(1.0f, 1.0f, 1.0f, fadeOut * Mathf.Lerp(0.35f, 1.0f, flash));
        }

        // Carried Keys, Soul Vials, Soul Ankh
        card.KeyCountLabel.Text = $"{hero.Keys}";
        card.VialCountLabel.Text = $"{hero.Potions}";
        card.SoulAnkhIcon.Visible = hero.HasSoulAnkh;

        // Compact class buff / hex status line
        string statusText = BuildHeroStatusText(hero, isHexed);
        card.StatusBadgeRow.Visible = statusText.Length > 0;
        if (statusText.Length > 0)
        {
            card.StatusBadgeLabel.Text = statusText;
            card.StatusBadgeLabel.AddThemeColorOverride(
                "font_color",
                isHexed ? new Color(0.92f, 0.42f, 0.96f, 1.0f) : GoldBright);
        }

        // Active timed amulet icons with remaining duration bars & text
        bool anyAmuletActive = false;
        for (int i = 0; i < AmuletDescriptors.Length; i++)
        {
            float remaining = GetAmuletTimer(hero, AmuletDescriptors[i].Kind);
            AmuletBadgeWidgets badge = card.AmuletBadges[i];
            bool active = hero.IsAlive && remaining > 0.0f;
            badge.Container.Visible = active;
            if (active)
            {
                anyAmuletActive = true;
                badge.TimerBar.MaxValue = MathF.Max(SimHeroState.DefaultAmuletDuration, remaining);
                badge.TimerBar.Value = remaining;
                badge.TimerLabel.Text = $"{MathF.Ceiling(remaining):0}s";
            }
        }

        card.AmuletRow.Visible = anyAmuletActive;

        // Dead / Soul Stone / Revive progress state
        bool isFallen = !hero.IsAlive;
        card.FallenBanner.Visible = isFallen;
        if (isFallen)
        {
            bool hasSoulStone = soulStone.IsActive;
            card.SoulStoneIcon.Visible = hasSoulStone;
            card.ReviveProgressBar.Visible = hasSoulStone;

            if (hasSoulStone)
            {
                float progress = soulStone.ReviveProgress;
                card.ReviveProgressBar.Value = progress;
                card.FallenStatusLabel.Text = soulStone.ReviveTicks > 0
                    ? $"REVIVING {(int)MathF.Round(progress * 100.0f)}%"
                    : "SOUL STONE";
            }
            else
            {
                card.FallenStatusLabel.Text = "FALLEN";
            }
        }
    }

    private static string BuildHeroStatusText(SimHeroState hero, bool isHexed)
    {
        if (!hero.IsAlive)
        {
            return string.Empty;
        }

        if (isHexed)
        {
            return "HEXED";
        }

        if (hero.IsBloodrageActive)
        {
            return $"BLOODRAGE {hero.BloodrageTimer:0.0}s";
        }

        if (hero.IsShadowstepActive)
        {
            return $"SHADOWSTEP {hero.ShadowstepTimer:0.0}s";
        }

        if (hero.IsStoneForm)
        {
            return "STONE FORM";
        }

        return string.Empty;
    }

    private static float GetAmuletTimer(SimHeroState hero, AmuletSlotKind kind)
    {
        return kind switch
        {
            AmuletSlotKind.ShadowCloak => hero.ShadowCloakTimer,
            AmuletSlotKind.AegisWard => hero.AegisWardTimer,
            AmuletSlotKind.StenchCharm => hero.StenchCharmTimer,
            AmuletSlotKind.MirrorRune => hero.MirrorRuneTimer,
            AmuletSlotKind.BlinkStone => hero.BlinkStoneTimer,
            AmuletSlotKind.InfernoSigil => hero.InfernoSigilTimer,
            _ => 0.0f,
        };
    }

    private float ComputePulse(float angularSpeed)
    {
        return 0.5f + 0.5f * MathF.Sin((float)(_pulseClock * angularSpeed));
    }

    private static Color GetSolidSlotColor(int slot)
    {
        Color ring = HeroData.GetSlotRingColor(slot);
        return new Color(ring.R, ring.G, ring.B, 1.0f);
    }

    private static Label CreateStyledLabel(string text, int fontSize, Color color, HorizontalAlignment alignment)
    {
        Label label = new()
        {
            Text = text,
            HorizontalAlignment = alignment,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        label.AddThemeFontSizeOverride("font_size", fontSize);
        label.AddThemeColorOverride("font_color", color);
        label.AddThemeColorOverride("font_outline_color", new Color(0.03f, 0.02f, 0.04f, 0.95f));
        label.AddThemeConstantOverride("outline_size", 2);
        return label;
    }

    private static StyleBoxFlat CreatePanelStyle(
        Color bgColor,
        Color borderColor,
        int borderWidthLeft,
        int borderWidthTop,
        int borderWidthRight,
        int borderWidthBottom,
        int cornerRadius,
        int contentMarginH,
        int contentMarginV)
    {
        return new StyleBoxFlat
        {
            BgColor = bgColor,
            BorderColor = borderColor,
            BorderWidthLeft = borderWidthLeft,
            BorderWidthTop = borderWidthTop,
            BorderWidthRight = borderWidthRight,
            BorderWidthBottom = borderWidthBottom,
            CornerRadiusTopLeft = cornerRadius,
            CornerRadiusTopRight = cornerRadius,
            CornerRadiusBottomLeft = cornerRadius,
            CornerRadiusBottomRight = cornerRadius,
            ContentMarginLeft = contentMarginH,
            ContentMarginRight = contentMarginH,
            ContentMarginTop = contentMarginV,
            ContentMarginBottom = contentMarginV,
        };
    }

    private static StyleBoxFlat CreateFlatBox(
        Color bgColor,
        int cornerRadius,
        Color? borderColor = null,
        int borderWidth = 0)
    {
        return new StyleBoxFlat
        {
            BgColor = bgColor,
            BorderColor = borderColor ?? Colors.Transparent,
            BorderWidthLeft = borderWidth,
            BorderWidthTop = borderWidth,
            BorderWidthRight = borderWidth,
            BorderWidthBottom = borderWidth,
            CornerRadiusTopLeft = cornerRadius,
            CornerRadiusTopRight = cornerRadius,
            CornerRadiusBottomLeft = cornerRadius,
            CornerRadiusBottomRight = cornerRadius,
        };
    }
}
