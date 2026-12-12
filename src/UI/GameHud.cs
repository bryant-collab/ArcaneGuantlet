using System;
using System.Collections.Generic;
using ArcaneGuantlet.Combat;
using ArcaneGuantlet.Core;
using ArcaneGuantlet.Entities;
using ArcaneGuantlet.Levels;
using Godot;

namespace ArcaneGuantlet.UI;

/// <summary>
/// Diablo-style bottom HUD with animated crystal orbs (Health, Magic, Stamina),
/// Keys &amp; Potions to the left of Health, Permanent Items to the right of the orbs,
/// compact top dungeon/boss overlay, and optional top-right co-op teammate frames.
/// </summary>
public partial class GameHud : CanvasLayer
{
    public const int LowHealthThreshold = 200;
    public const int CriticalHealthThreshold = 100;
    public const float DefaultMagicMax = 100.0f;
    public const float DefaultStaminaMax = 100.0f;

    private const float ShatteredFlaskAlertDuration = 2.25f;
    private const float BossArrivalAlertDuration = 3.50f;
    private const float ReferenceViewportWidth = 1920.0f;

    // Dark-fantasy stone & antique gold palette (no gore/blood styling).
    private static readonly Color StoneDarkBg = new(0.075f, 0.067f, 0.090f, 0.94f);
    private static readonly Color StoneInsetBg = new(0.055f, 0.048f, 0.068f, 0.96f);
    private static readonly Color StoneCardBg = new(0.115f, 0.102f, 0.138f, 0.92f);
    private static readonly Color GoldTrim = new(0.68f, 0.53f, 0.24f, 0.95f);
    private static readonly Color GoldBright = new(0.95f, 0.80f, 0.38f, 1.0f);
    private static readonly Color GoldMuted = new(0.54f, 0.45f, 0.30f, 0.78f);
    private static readonly Color SocketEmptyBorder = new(0.28f, 0.24f, 0.32f, 0.65f);
    private static readonly Color TextPrimary = new(0.94f, 0.91f, 0.84f, 1.0f);
    private static readonly Color TextMuted = new(0.62f, 0.58f, 0.54f, 0.88f);

    private static readonly Color HpHealthyColor = new(0.20f, 0.74f, 0.36f, 1.0f);
    private static readonly Color HpCautionColor = new(0.92f, 0.62f, 0.18f, 1.0f);
    private static readonly Color HpCriticalColor = new(0.96f, 0.24f, 0.18f, 1.0f);
    private static readonly Color BossBarFillColor = new(0.76f, 0.18f, 0.26f, 1.0f);
    private static readonly Color ReviveBarFillColor = new(0.32f, 0.78f, 0.96f, 1.0f);
    private static readonly Color AmuletBarFillColor = new(0.86f, 0.70f, 0.26f, 1.0f);

    // Crystal orb color palettes
    private static readonly Color HealthOrbLiquid = new(0.84f, 0.12f, 0.16f, 1.0f);
    private static readonly Color HealthOrbDeep = new(0.28f, 0.02f, 0.05f, 1.0f);
    private static readonly Color HealthOrbHighlight = new(1.00f, 0.54f, 0.46f, 1.0f);

    private static readonly Color MagicOrbLiquid = new(0.16f, 0.42f, 0.92f, 1.0f);
    private static readonly Color MagicOrbDeep = new(0.04f, 0.10f, 0.34f, 1.0f);
    private static readonly Color MagicOrbHighlight = new(0.56f, 0.84f, 1.00f, 1.0f);

    private static readonly Color StaminaOrbLiquid = new(0.16f, 0.72f, 0.34f, 1.0f);
    private static readonly Color StaminaOrbDeep = new(0.04f, 0.22f, 0.10f, 1.0f);
    private static readonly Color StaminaOrbHighlight = new(0.58f, 0.98f, 0.64f, 1.0f);

    private static readonly AmuletDescriptor[] AmuletDescriptors =
    [
        new(
            AmuletSlotKind.ShadowCloak,
            "res://assets/sprites/items/amulet_shadow_cloak.png",
            "Shadow Cloak",
            "TIMED RELIC",
            "Turns you invisible to enemies so they lose aggro and cannot target you.",
            new Color(0.62f, 0.54f, 0.96f, 1.0f)),
        new(
            AmuletSlotKind.AegisWard,
            "res://assets/sprites/items/amulet_aegis_ward.png",
            "Aegis Ward",
            "TIMED RELIC",
            "Blocks all incoming enemy and hazard damage (natural health drain still applies).",
            new Color(0.42f, 0.78f, 1.00f, 1.0f)),
        new(
            AmuletSlotKind.StenchCharm,
            "res://assets/sprites/items/amulet_stench_charm.png",
            "Stench Charm",
            "TIMED RELIC",
            "Repels nearby enemies, forcing them to flee or target other heroes.",
            new Color(0.56f, 0.88f, 0.34f, 1.0f)),
        new(
            AmuletSlotKind.MirrorRune,
            "res://assets/sprites/items/amulet_mirror_rune.png",
            "Mirror Rune",
            "TIMED RELIC",
            "Causes your ranged projectiles to ricochet off dungeon walls.",
            new Color(0.82f, 0.92f, 1.00f, 1.0f)),
        new(
            AmuletSlotKind.BlinkStone,
            "res://assets/sprites/items/amulet_blink_stone.png",
            "Blink Stone",
            "TIMED RELIC",
            "Lets you phase straight through interior dungeon walls and obstacles.",
            new Color(0.92f, 0.56f, 0.98f, 1.0f)),
        new(
            AmuletSlotKind.InfernoSigil,
            "res://assets/sprites/items/amulet_inferno_sigil.png",
            "Inferno Sigil",
            "TIMED RELIC",
            "Empowers your ranged projectiles to pierce through enemies.",
            new Color(1.00f, 0.54f, 0.20f, 1.0f)),
    ];

    private static readonly PermanentItemDescriptor[] PermanentItemDescriptors =
    [
        new(
            PermanentItemKind.IronbarkDraught,
            "res://assets/sprites/items/upgrade_ironbark_draught.png",
            "Ironbark Draught",
            "PERMANENT UPGRADE",
            "Reduces incoming damage by 10% per stack (multiplicative, down to a 25% floor). Lost on death.",
            new Color(0.64f, 0.74f, 0.52f, 1.0f)),
        new(
            PermanentItemKind.ArcaneDraught,
            "res://assets/sprites/items/upgrade_arcane_draught.png",
            "Arcane Draught",
            "PERMANENT UPGRADE",
            "Increases Soul Vial magic damage by +20% per stack. Lost on death.",
            new Color(0.44f, 0.72f, 1.00f, 1.0f)),
        new(
            PermanentItemKind.OgresDraught,
            "res://assets/sprites/items/upgrade_ogres_draught.png",
            "Ogre's Draught",
            "PERMANENT UPGRADE",
            "Increases ranged shot damage by +20% per stack. Lost on death.",
            new Color(0.94f, 0.56f, 0.26f, 1.0f)),
        new(
            PermanentItemKind.QuicksilverDraught,
            "res://assets/sprites/items/upgrade_quicksilver_draught.png",
            "Quicksilver Draught",
            "PERMANENT UPGRADE",
            "Increases projectile speed (+15%) and fire rate (+12%) per stack. Lost on death.",
            new Color(0.76f, 0.88f, 0.98f, 1.0f)),
        new(
            PermanentItemKind.BerserkersDraught,
            "res://assets/sprites/items/upgrade_berserkers_draught.png",
            "Berserker's Draught",
            "PERMANENT UPGRADE",
            "Increases melee attack damage by +20% per stack. Lost on death.",
            new Color(0.94f, 0.34f, 0.32f, 1.0f)),
        new(
            PermanentItemKind.MulesSatchel,
            "res://assets/sprites/items/upgrade_mules_satchel.png",
            "Mule's Satchel",
            "PERMANENT UPGRADE",
            "Increases Key & Soul Vial carry capacity by +5 per stack. Lost on death.",
            new Color(0.88f, 0.72f, 0.38f, 1.0f)),
        new(
            PermanentItemKind.SoulAnkh,
            "res://assets/sprites/items/soul_ankh.png",
            "Soul Ankh",
            "REVIVAL RELIC",
            "Automatically revives you for free on death, or instantly revives a fallen teammate at their Soul Stone. Max 1 carried; consumed on use.",
            GoldBright),
    ];

    private static readonly CarriedItemDescriptor[] CarriedItemDescriptors =
    [
        new(
            CarriedItemKind.BoneKey,
            "Bone Key",
            "CARRIED ITEM",
            "Unlocks dungeon doors and treasure chests on contact. Shares carry capacity with Soul Vials.",
            GoldBright),
        new(
            CarriedItemKind.SoulVial,
            "Soul Vial",
            "CONSUMABLE",
            "Unleashes a screen-wide magic blast and triggers your hero's class effect. Can also be dropped for teammates or shot on the floor.",
            new Color(0.44f, 0.78f, 1.00f, 1.0f)),
    ];

    private enum CarriedItemKind
    {
        BoneKey = 0,
        SoulVial = 1,
    }

    private readonly record struct CarriedItemDescriptor(
        CarriedItemKind Kind,
        string DisplayName,
        string Category,
        string Description,
        Color AccentColor);

    private sealed class CarriedItemSlotWidgets
    {
        public required PanelContainer RowPanel { get; init; }
        public required StyleBoxFlat RowStyle { get; init; }
        public required Label CountLabel { get; init; }
        public required Color AccentColor { get; init; }
        public required CarriedItemKind Kind { get; init; }
    }

    private enum AmuletSlotKind
    {
        ShadowCloak = 0,
        AegisWard = 1,
        StenchCharm = 2,
        MirrorRune = 3,
        BlinkStone = 4,
        InfernoSigil = 5,
    }

    private enum PermanentItemKind
    {
        IronbarkDraught = 0,
        ArcaneDraught = 1,
        OgresDraught = 2,
        QuicksilverDraught = 3,
        BerserkersDraught = 4,
        MulesSatchel = 5,
        SoulAnkh = 6,
    }

    private readonly record struct AmuletDescriptor(
        AmuletSlotKind Kind,
        string IconPath,
        string DisplayName,
        string Category,
        string Description,
        Color AccentColor);

    private readonly record struct PermanentItemDescriptor(
        PermanentItemKind Kind,
        string IconPath,
        string DisplayName,
        string Category,
        string Description,
        Color AccentColor);

    private sealed class AmuletBadgeWidgets
    {
        public required PanelContainer Container { get; init; }
        public required TextureRect Icon { get; init; }
        public required ProgressBar TimerBar { get; init; }
        public required Label TimerLabel { get; init; }
    }

    private sealed class PermanentItemSlotWidgets
    {
        public required PanelContainer SlotPanel { get; init; }
        public required StyleBoxFlat SlotStyle { get; init; }
        public required TextureRect Icon { get; init; }
        public required Label CountBadge { get; init; }
        public required Color AccentColor { get; init; }
        public required PermanentItemKind Kind { get; init; }
    }

    private sealed class TeammateCardWidgets
    {
        public required PanelContainer CardPanel { get; init; }
        public required StyleBoxFlat CardStyle { get; init; }
        public required PanelContainer PortraitFrame { get; init; }
        public required StyleBoxFlat PortraitFrameStyle { get; init; }
        public required TextureRect PortraitTexture { get; init; }
        public required TextureRect LowHealthAlertIcon { get; init; }
        public required Label NameLabel { get; init; }
        public required ProgressBar HpBar { get; init; }
        public required StyleBoxFlat HpBarFillStyle { get; init; }
        public required Label HpValueLabel { get; init; }
        public required Label KeyCountLabel { get; init; }
        public required Label VialCountLabel { get; init; }
        public required TextureRect SoulStoneIcon { get; init; }
        public required ProgressBar ReviveProgressBar { get; init; }
        public HeroClass? LastPortraitClass { get; set; }
    }

    private readonly string[] _playerNames = new string[GameSimulation.MaxPlayers];
    private readonly TeammateCardWidgets[] _teammateCards = new TeammateCardWidgets[GameSimulation.MaxPlayers];
    private readonly Texture2D?[] _portraitTextures = new Texture2D?[HeroData.Profiles.Count];
    private readonly Texture2D?[] _amuletTextures = new Texture2D?[AmuletDescriptors.Length];
    private readonly Texture2D?[] _permanentItemTextures = new Texture2D?[PermanentItemDescriptors.Length];
    private readonly AmuletBadgeWidgets[] _localAmuletBadges = new AmuletBadgeWidgets[AmuletDescriptors.Length];
    private readonly PermanentItemSlotWidgets[] _permanentItemSlots = new PermanentItemSlotWidgets[PermanentItemDescriptors.Length];

    private Texture2D? _boneKeyTexture;
    private Texture2D? _soulVialTexture;
    private Texture2D? _soulStoneTexture;
    private Texture2D? _alertLowFoodTexture;
    private Texture2D? _alertShatteredFlaskTexture;
    private Texture2D? _alertReaperSkullTexture;

    private Control? _rootControl;
    private Control? _playfieldOverlay;

    // Top-left floor & global alerts
    private PanelContainer? _floorPlaque;
    private StyleBoxFlat? _floorPlaqueStyle;
    private Label? _floorLabel;
    private Label? _floorSubLabel;
    private HBoxContainer? _alertOverlayRow;
    private PanelContainer? _reaperAlertBadge;
    private TextureRect? _reaperAlertIcon;
    private PanelContainer? _shatteredFlaskBadge;
    private TextureRect? _shatteredFlaskIcon;

    // Top-center boss & pause
    private PanelContainer? _bossBarPanel;
    private Label? _bossNameLabel;
    private ProgressBar? _bossHpBar;
    private Label? _bossHpValueLabel;
    private PanelContainer? _pauseBannerPanel;
    private Label? _pauseBannerLabel;

    // Center-screen Solo Respawn / Continue prompt
    private CenterContainer? _soloRespawnContainer;
    private PanelContainer? _soloRespawnPanel;
    private StyleBoxFlat? _soloRespawnPanelStyle;
    private Label? _soloRespawnTitleLabel;
    private Label? _soloRespawnPromptLabel;
    private Label? _soloRespawnSubLabel;
    private KeybindStore? _keybinds;

    // Top-right co-op teammate stack (hidden in solo play)
    private VBoxContainer? _teammateStack;

    // Bottom Diablo-style HUD dock
    private VBoxContainer? _bottomAnchorStack;
    private HBoxContainer? _floatingStatusRow;
    private PanelContainer? _localStatusBadge;
    private Label? _localStatusLabel;
    private HBoxContainer? _localAmuletRow;
    private PanelContainer? _localFallenBanner;
    private TextureRect? _localSoulStoneIcon;
    private Label? _localFallenStatusLabel;
    private ProgressBar? _localReviveProgressBar;

    private PanelContainer? _bottomDockPanel;
    private StyleBoxFlat? _bottomDockStyle;

    // Local Hero Identity (far left of bottom dock)
    private PanelContainer? _localPortraitFrame;
    private StyleBoxFlat? _localPortraitFrameStyle;
    private TextureRect? _localPortraitTexture;
    private TextureRect? _localLowHealthIcon;
    private TextureRect? _localFlaskAlertIcon;
    private static readonly StringName ThemeFontColor = new("font_color");

    private Label? _localNameLabel;
    private Label? _localClassLabel;
    private Label? _localScoreLabel;
    private HeroClass? _lastLocalPortraitClass;
    private string? _lastLocalClassTitle;
    private Color _lastLocalClassColor = new(float.NaN, float.NaN, float.NaN, float.NaN);
    private int _lastLocalScore = int.MinValue;
    private int _lastLocalKeys = int.MinValue;
    private int _lastLocalPotions = int.MinValue;
    private int _lastLocalCarriedCount = int.MinValue;
    private int _lastLocalCarryCap = int.MinValue;
    private bool _lastLocalHasInvSpace;
    private bool _lastLocalCarryCapInit;
    private int _lastFloorPlaqueNumber = int.MinValue;
    private bool _lastFloorPlaqueBoss;
    private bool _lastFloorPlaqueEndless;
    private bool _lastFloorPlaqueTreasure;

    // Keys & Potions panel (immediately to the left of Health orb)
    private readonly CarriedItemSlotWidgets[] _carriedItemSlots = new CarriedItemSlotWidgets[CarriedItemDescriptors.Length];
    private Label? _localKeyCountLabel;
    private Label? _localVialCountLabel;
    private Label? _localCarryCapLabel;

    // Three Crystal Orbs (Health red, Magic blue, Stamina green)
    private CrystalOrbControl? _healthOrb;
    private CrystalOrbControl? _magicOrb;
    private CrystalOrbControl? _staminaOrb;
    private HBoxContainer? _orbsRow;

    // Permanent Items tray (immediately to the right of the orbs)
    private HBoxContainer? _permanentItemsRow;

    // Hover tooltip for carried items, permanent upgrades, Soul Ankh relic, and timed amulets
    private PanelContainer? _itemTooltipPanel;
    private StyleBoxFlat? _itemTooltipStyle;
    private TextureRect? _itemTooltipIcon;
    private Label? _itemTooltipTitleLabel;
    private Label? _itemTooltipCategoryLabel;
    private Label? _itemTooltipDescriptionLabel;
    private Label? _itemTooltipStatusLabel;
    private Label? _itemTooltipHintLabel;
    private int _hoveredCarriedItemIndex = -1;
    private int _hoveredPermanentSlotIndex = -1;
    private int _hoveredAmuletIndex = -1;
    private readonly int[] _cachedCarriedItemCounts = new int[CarriedItemDescriptors.Length];
    private int _cachedCarryCapacity = SimHeroState.BaseCarryCapacity;
    private readonly int[] _cachedPermanentItemCounts = new int[PermanentItemDescriptors.Length];
    private readonly float[] _cachedAmuletTimers = new float[AmuletDescriptors.Length];

    private bool _isBuilt;
    private Vector2 _lastViewportSize = Vector2.Zero;
    private float _cachedBottomBarHeightPixels = 108.0f;

    private double _pulseClock;
    private float _shatteredFlaskTimer;
    private int _shatteredFlaskSlot = -1;
    private float _bossArrivalTimer;
    private bool _hadLivingBoss;
    private bool _hadLivingReaper;

    // UI-ready Magic & Stamina meter state (simulation wiring comes in next round).
    private float _magicCurrent = DefaultMagicMax;
    private float _magicMax = DefaultMagicMax;
    private float _staminaCurrent = DefaultStaminaMax;
    private float _staminaMax = DefaultStaminaMax;
    private bool _hasExplicitMagicValue;
    private bool _hasExplicitStaminaValue;

    /// <summary>
    /// Retained for compatibility; the right-hand sidebar has been replaced by the bottom HUD.
    /// </summary>
    public float SidebarWidthRatio => 0.0f;

    /// <summary>
    /// Retained for compatibility; the right-hand sidebar has been replaced by the bottom HUD.
    /// </summary>
    public float SidebarWidthPixels => 0.0f;

    /// <summary>
    /// Height of the bottom Diablo-style HUD dock in viewport pixels.
    /// </summary>
    public float BottomBarHeightPixels => _cachedBottomBarHeightPixels;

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
        UpdateHoverTooltipTracking();
    }

    /// <summary>
    /// Resets transient alert timers, boss/reaper tracking, and meter overrides between matches.
    /// </summary>
    public void ResetSessionState()
    {
        _pulseClock = 0.0;
        _shatteredFlaskTimer = 0.0f;
        _shatteredFlaskSlot = -1;
        _bossArrivalTimer = 0.0f;
        _hadLivingBoss = false;
        _hadLivingReaper = false;
        _magicCurrent = DefaultMagicMax;
        _magicMax = DefaultMagicMax;
        _staminaCurrent = DefaultStaminaMax;
        _staminaMax = DefaultStaminaMax;
        _hasExplicitMagicValue = false;
        _hasExplicitStaminaValue = false;
        Array.Clear(_cachedCarriedItemCounts);
        _cachedCarryCapacity = SimHeroState.BaseCarryCapacity;
        Array.Clear(_cachedPermanentItemCounts);
        Array.Clear(_cachedAmuletTimers);
        ClearHoveredTooltip();
        SetBetweenFloorsPaused(false);
    }

    /// <summary>
    /// Updates the blue Magic crystal orb readout (ready for ranged-power resource integration).
    /// </summary>
    public void SetMagicMeter(float current, float max)
    {
        _magicMax = MathF.Max(1.0f, max);
        _magicCurrent = Mathf.Clamp(current, 0.0f, _magicMax);
        _hasExplicitMagicValue = true;
    }

    /// <summary>
    /// Updates the green Stamina crystal orb readout (ready for melee-stamina resource integration).
    /// </summary>
    public void SetStaminaMeter(float current, float max)
    {
        _staminaMax = MathF.Max(1.0f, max);
        _staminaCurrent = Mathf.Clamp(current, 0.0f, _staminaMax);
        _hasExplicitStaminaValue = true;
    }

    /// <summary>
    /// Returns the specific toolbar item currently hovered by the mouse, or <see cref="DropTargetKind.Auto"/>
    /// when not hovering over a droppable toolbar slot.
    /// </summary>
    public DropTargetKind GetHoveredDropTarget()
    {
        if (_hoveredCarriedItemIndex >= 0 && _hoveredCarriedItemIndex < CarriedItemDescriptors.Length)
        {
            return CarriedItemDescriptors[_hoveredCarriedItemIndex].Kind switch
            {
                CarriedItemKind.BoneKey => DropTargetKind.BoneKey,
                CarriedItemKind.SoulVial => DropTargetKind.SoulVial,
                _ => DropTargetKind.Auto,
            };
        }

        if (_hoveredPermanentSlotIndex >= 0 && _hoveredPermanentSlotIndex < PermanentItemDescriptors.Length)
        {
            return PermanentItemDescriptors[_hoveredPermanentSlotIndex].Kind switch
            {
                PermanentItemKind.IronbarkDraught => DropTargetKind.IronbarkDraught,
                PermanentItemKind.ArcaneDraught => DropTargetKind.ArcaneDraught,
                PermanentItemKind.OgresDraught => DropTargetKind.OgresDraught,
                PermanentItemKind.QuicksilverDraught => DropTargetKind.QuicksilverDraught,
                PermanentItemKind.BerserkersDraught => DropTargetKind.BerserkersDraught,
                PermanentItemKind.MulesSatchel => DropTargetKind.MulesSatchel,
                PermanentItemKind.SoulAnkh => DropTargetKind.SoulAnkh,
                _ => DropTargetKind.Auto,
            };
        }

        return DropTargetKind.Auto;
    }

    /// <summary>
    /// Attaches the active <see cref="KeybindStore"/> so HUD prompts display the user's current keybinds.
    /// </summary>
    public void SetKeybindStore(KeybindStore keybinds)
    {
        _keybinds = keybinds;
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
    /// Synchronizes all HUD widgets, bottom crystal orbs, keys/potions, permanent items,
    /// floor/timer plaque, boss HP bar, alerts, and co-op teammate cards from simulation state.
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
        UpdateSoloRespawnPrompt(simulation);

        int safeLocalSlot = Math.Clamp(localPlayerSlot, 0, GameSimulation.MaxPlayers - 1);
        IReadOnlyList<SimHeroState> heroes = simulation.Heroes;
        IReadOnlyList<SimSoulStone> soulStones = simulation.SoulStones;

        SimHeroState localHero = heroes[safeLocalSlot];
        SimSoulStone localSoulStone = soulStones[safeLocalSlot];
        bool localIsHexed = simulation.HexedHeroSlot == safeLocalSlot;
        string? npcPartyLeaderName = null;
        if (simulation.HasActiveNpcPartyLeader)
        {
            int leaderSlot = simulation.NpcPartyLeaderSlot;
            npcPartyLeaderName = string.IsNullOrEmpty(_playerNames[leaderSlot])
                ? HeroData.GetProfile(heroes[leaderSlot].HeroClass).DisplayName
                : _playerNames[leaderSlot];
        }

        UpdateLocalBottomHud(
            safeLocalSlot,
            localHero,
            localSoulStone,
            localIsHexed,
            simulation.IsAwaitingSoloContinue,
            simulation.IsHardcore,
            simulation.ExitedHeroCount,
            simulation.LivingHeroCount,
            npcPartyLeaderName,
            snapOrbs: dt <= 0.0f);

        bool anyTeammateVisible = false;
        for (int slot = 0; slot < GameSimulation.MaxPlayers; slot++)
        {
            TeammateCardWidgets card = _teammateCards[slot];
            SimHeroState hero = heroes[slot];
            bool showTeammate = slot != safeLocalSlot && hero.IsActive;
            card.CardPanel.Visible = showTeammate;
            if (showTeammate)
            {
                anyTeammateVisible = true;
                UpdateTeammateCard(slot, hero, soulStones[slot]);
            }
        }

        if (_teammateStack != null)
        {
            _teammateStack.Visible = anyTeammateVisible;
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
        _portraitTextures[(int)HeroClass.Mythic] = LoadTextureSafe(HeroData.Mythic.PortraitSpritePath);

        for (int i = 0; i < AmuletDescriptors.Length; i++)
        {
            _amuletTextures[i] = LoadTextureSafe(AmuletDescriptors[i].IconPath);
        }

        for (int i = 0; i < PermanentItemDescriptors.Length; i++)
        {
            _permanentItemTextures[i] = LoadTextureSafe(PermanentItemDescriptors[i].IconPath);
        }

        _boneKeyTexture = LoadTextureSafe("res://assets/sprites/items/bone_key.png");
        _soulVialTexture = LoadTextureSafe("res://assets/sprites/items/soul_vial.png");
        _soulStoneTexture = LoadTextureSafe("res://assets/sprites/items/soul_stone.png");

        _alertLowFoodTexture = LoadTextureSafe("res://assets/sprites/ui/alert_low_food.png");
        _alertShatteredFlaskTexture = LoadTextureSafe("res://assets/sprites/ui/alert_shattered_flask.png");
        _alertReaperSkullTexture = LoadTextureSafe("res://assets/sprites/ui/alert_reaper_skull.png");
    }

    private static Texture2D? LoadTextureSafe(string resourcePath)
    {
        if (ResourceLoader.Exists(resourcePath))
        {
            Texture2D? loaded = GD.Load<Texture2D>(resourcePath);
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

    private void BuildSceneHierarchy()
    {
        _rootControl = new Control
        {
            Name = "HudRoot",
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _rootControl.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(_rootControl);

        // Full-width playfield overlay (top floor plaque, boss HP bar, global alerts, co-op teammate cards).
        _playfieldOverlay = new Control
        {
            Name = "PlayfieldOverlay",
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _playfieldOverlay.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _rootControl.AddChild(_playfieldOverlay);

        BuildTopOverlay(_playfieldOverlay);
        BuildSoloRespawnOverlay(_playfieldOverlay);
        BuildTeammateOverlay(_playfieldOverlay);
        BuildBottomDiabloHud(_rootControl);
        BuildItemTooltip(_rootControl);
    }

    private void BuildTopOverlay(Control parent)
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

        int defaultBossHp = EnemyData.BoneDragon.BaseHealth;
        _bossHpValueLabel = CreateStyledLabel($"{defaultBossHp} / {defaultBossHp}", 12, TextPrimary, HorizontalAlignment.Right);
        bossHeader.AddChild(_bossHpValueLabel);

        _bossHpBar = new ProgressBar
        {
            Name = "BossHpBar",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            ShowPercentage = false,
            CustomMinimumSize = new Vector2(0.0f, 14.0f),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MinValue = 0.0,
            MaxValue = defaultBossHp,
            Value = defaultBossHp,
        };
        _bossHpBar.AddThemeStyleboxOverride("background", CreateFlatBox(StoneInsetBg, 3, GoldMuted, 1));
        _bossHpBar.AddThemeStyleboxOverride("fill", CreateFlatBox(BossBarFillColor, 3));
        bossVBox.AddChild(_bossHpBar);
    }

    private void BuildSoloRespawnOverlay(Control parent)
    {
        _soloRespawnContainer = new CenterContainer
        {
            Name = "SoloRespawnOverlay",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
            AnchorLeft = 0.0f,
            AnchorTop = 0.0f,
            AnchorRight = 1.0f,
            AnchorBottom = 1.0f,
            OffsetLeft = 0.0f,
            OffsetTop = 0.0f,
            OffsetRight = 0.0f,
            OffsetBottom = -120.0f,
        };
        parent.AddChild(_soloRespawnContainer);

        _soloRespawnPanel = new PanelContainer
        {
            Name = "SoloRespawnPanel",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            CustomMinimumSize = new Vector2(400.0f, 0.0f),
        };
        _soloRespawnPanelStyle = CreatePanelStyle(
            new Color(0.065f, 0.055f, 0.082f, 0.94f),
            GoldBright,
            borderWidthLeft: 2,
            borderWidthTop: 2,
            borderWidthRight: 2,
            borderWidthBottom: 2,
            cornerRadius: 7,
            contentMarginH: 26,
            contentMarginV: 18);
        _soloRespawnPanel.AddThemeStyleboxOverride("panel", _soloRespawnPanelStyle);
        _soloRespawnContainer.AddChild(_soloRespawnPanel);

        VBoxContainer vbox = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        vbox.AddThemeConstantOverride("separation", 8);
        _soloRespawnPanel.AddChild(vbox);

        _soloRespawnTitleLabel = CreateStyledLabel("YOU HAVE FALLEN", 15, HpCriticalColor, HorizontalAlignment.Center);
        vbox.AddChild(_soloRespawnTitleLabel);

        _soloRespawnPromptLabel = CreateStyledLabel("Press Space to respawn", 22, GoldBright, HorizontalAlignment.Center);
        vbox.AddChild(_soloRespawnPromptLabel);

        _soloRespawnSubLabel = CreateStyledLabel(string.Empty, 13, TextMuted, HorizontalAlignment.Center);
        vbox.AddChild(_soloRespawnSubLabel);
    }

    private void BuildTeammateOverlay(Control parent)
    {
        _teammateStack = new VBoxContainer
        {
            Name = "CoopTeammateStack",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
            AnchorLeft = 1.0f,
            AnchorTop = 0.0f,
            AnchorRight = 1.0f,
            AnchorBottom = 0.0f,
            OffsetLeft = -228.0f,
            OffsetTop = 12.0f,
            OffsetRight = -14.0f,
            OffsetBottom = 260.0f,
        };
        _teammateStack.AddThemeConstantOverride("separation", 6);
        parent.AddChild(_teammateStack);

        for (int slot = 0; slot < GameSimulation.MaxPlayers; slot++)
        {
            _teammateCards[slot] = BuildTeammateCard(slot);
            _teammateCards[slot].CardPanel.Visible = false;
            _teammateStack.AddChild(_teammateCards[slot].CardPanel);
        }
    }

    private TeammateCardWidgets BuildTeammateCard(int slot)
    {
        Color slotColor = GetSolidSlotColor(slot);

        PanelContainer cardPanel = new()
        {
            Name = $"TeammateCard_{slot}",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            CustomMinimumSize = new Vector2(210.0f, 54.0f),
        };
        StyleBoxFlat cardStyle = CreatePanelStyle(
            StoneCardBg,
            slotColor with { A = 0.78f },
            borderWidthLeft: 2,
            borderWidthTop: 2,
            borderWidthRight: 2,
            borderWidthBottom: 2,
            cornerRadius: 6,
            contentMarginH: 6,
            contentMarginV: 5);
        cardPanel.AddThemeStyleboxOverride("panel", cardStyle);

        HBoxContainer row = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        row.AddThemeConstantOverride("separation", 6);
        cardPanel.AddChild(row);

        PanelContainer portraitFrame = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            CustomMinimumSize = new Vector2(40.0f, 40.0f),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        StyleBoxFlat portraitFrameStyle = CreatePanelStyle(
            StoneInsetBg,
            slotColor,
            2,
            2,
            2,
            2,
            4,
            2,
            2);
        portraitFrame.AddThemeStyleboxOverride("panel", portraitFrameStyle);
        row.AddChild(portraitFrame);

        Control portraitHost = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
        };
        portraitFrame.AddChild(portraitHost);

        TextureRect portraitTexture = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
        };
        portraitTexture.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        portraitHost.AddChild(portraitTexture);

        TextureRect lowHealthIcon = new()
        {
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
        portraitHost.AddChild(lowHealthIcon);

        VBoxContainer infoCol = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        infoCol.AddThemeConstantOverride("separation", 3);
        row.AddChild(infoCol);

        HBoxContainer nameAndCounters = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        nameAndCounters.AddThemeConstantOverride("separation", 6);
        infoCol.AddChild(nameAndCounters);

        Label nameLabel = CreateStyledLabel($"P{slot + 1}", 12, TextPrimary, HorizontalAlignment.Left);
        nameLabel.ClipText = true;
        nameLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        nameLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        nameAndCounters.AddChild(nameLabel);

        Label keyCountLabel = AddCompactCounter(nameAndCounters, _boneKeyTexture, "0", 13);
        Label vialCountLabel = AddCompactCounter(nameAndCounters, _soulVialTexture, "1", 13);

        TextureRect soulStoneIcon = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Texture = _soulStoneTexture,
            CustomMinimumSize = new Vector2(14.0f, 14.0f),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            Visible = false,
        };
        nameAndCounters.AddChild(soulStoneIcon);

        Control hpHost = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            CustomMinimumSize = new Vector2(0.0f, 14.0f),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        infoCol.AddChild(hpHost);

        ProgressBar hpBar = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            ShowPercentage = false,
            MinValue = 0.0,
            MaxValue = HeroData.DefaultMaxHealth,
            Value = HeroData.DefaultMaxHealth,
        };
        hpBar.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        hpBar.AddThemeStyleboxOverride("background", CreateFlatBox(StoneInsetBg, 2, GoldMuted, 1));
        StyleBoxFlat hpFill = CreateFlatBox(HpHealthyColor, 2);
        hpBar.AddThemeStyleboxOverride("fill", hpFill);
        hpHost.AddChild(hpBar);

        Label hpValueLabel = CreateStyledLabel("500", 10, TextPrimary, HorizontalAlignment.Center);
        hpValueLabel.VerticalAlignment = VerticalAlignment.Center;
        hpValueLabel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        hpHost.AddChild(hpValueLabel);

        ProgressBar reviveBar = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            ShowPercentage = false,
            CustomMinimumSize = new Vector2(0.0f, 5.0f),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MinValue = 0.0,
            MaxValue = 1.0,
            Value = 0.0,
            Visible = false,
        };
        reviveBar.AddThemeStyleboxOverride("background", CreateFlatBox(StoneInsetBg, 2));
        reviveBar.AddThemeStyleboxOverride("fill", CreateFlatBox(ReviveBarFillColor, 2));
        infoCol.AddChild(reviveBar);

        return new TeammateCardWidgets
        {
            CardPanel = cardPanel,
            CardStyle = cardStyle,
            PortraitFrame = portraitFrame,
            PortraitFrameStyle = portraitFrameStyle,
            PortraitTexture = portraitTexture,
            LowHealthAlertIcon = lowHealthIcon,
            NameLabel = nameLabel,
            HpBar = hpBar,
            HpBarFillStyle = hpFill,
            HpValueLabel = hpValueLabel,
            KeyCountLabel = keyCountLabel,
            VialCountLabel = vialCountLabel,
            SoulStoneIcon = soulStoneIcon,
            ReviveProgressBar = reviveBar,
        };
    }

    private void BuildBottomDiabloHud(Control parent)
    {
        // Bottom-anchored stack: keeps the Diablo dock pinned neatly to the bottom center,
        // with optional floating status/amulets/fallen banner right above it.
        _bottomAnchorStack = new VBoxContainer
        {
            Name = "BottomHudStack",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Alignment = BoxContainer.AlignmentMode.End,
            AnchorLeft = 0.0f,
            AnchorTop = 1.0f,
            AnchorRight = 1.0f,
            AnchorBottom = 1.0f,
            GrowVertical = Control.GrowDirection.Begin,
            OffsetLeft = 0.0f,
            OffsetRight = 0.0f,
            OffsetTop = -220.0f,
            OffsetBottom = -10.0f,
        };
        _bottomAnchorStack.AddThemeConstantOverride("separation", 6);
        parent.AddChild(_bottomAnchorStack);

        // Floating row above the bottom bar: active class/hex status, timed amulets, fallen/revive banner.
        _floatingStatusRow = new HBoxContainer
        {
            Name = "FloatingStatusRow",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Alignment = BoxContainer.AlignmentMode.Center,
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
            Visible = false,
        };
        _floatingStatusRow.AddThemeConstantOverride("separation", 8);
        _bottomAnchorStack.AddChild(_floatingStatusRow);

        _localStatusBadge = new PanelContainer
        {
            Name = "LocalStatusBadge",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        _localStatusBadge.AddThemeStyleboxOverride(
            "panel",
            CreatePanelStyle(StoneDarkBg, GoldBright, 2, 2, 2, 2, 4, 10, 4));
        _localStatusLabel = CreateStyledLabel(string.Empty, 12, GoldBright, HorizontalAlignment.Center);
        _localStatusBadge.AddChild(_localStatusLabel);
        _floatingStatusRow.AddChild(_localStatusBadge);

        _localAmuletRow = new HBoxContainer
        {
            Name = "LocalAmuletRow",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        _localAmuletRow.AddThemeConstantOverride("separation", 5);
        _floatingStatusRow.AddChild(_localAmuletRow);

        for (int i = 0; i < AmuletDescriptors.Length; i++)
        {
            _localAmuletBadges[i] = BuildAmuletBadge(i);
            _localAmuletRow.AddChild(_localAmuletBadges[i].Container);
        }

        _localFallenBanner = new PanelContainer
        {
            Name = "LocalFallenBanner",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
            CustomMinimumSize = new Vector2(180.0f, 0.0f),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        _localFallenBanner.AddThemeStyleboxOverride(
            "panel",
            CreatePanelStyle(
                new Color(0.14f, 0.08f, 0.12f, 0.95f),
                new Color(0.62f, 0.42f, 0.72f, 0.94f),
                2,
                2,
                2,
                2,
                5,
                10,
                4));
        _floatingStatusRow.AddChild(_localFallenBanner);

        VBoxContainer fallenVBox = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        fallenVBox.AddThemeConstantOverride("separation", 3);
        _localFallenBanner.AddChild(fallenVBox);

        HBoxContainer fallenHeader = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Alignment = BoxContainer.AlignmentMode.Center,
        };
        fallenHeader.AddThemeConstantOverride("separation", 6);
        fallenVBox.AddChild(fallenHeader);

        _localSoulStoneIcon = new TextureRect
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Texture = _soulStoneTexture,
            CustomMinimumSize = new Vector2(18.0f, 18.0f),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            Visible = false,
        };
        fallenHeader.AddChild(_localSoulStoneIcon);

        _localFallenStatusLabel = CreateStyledLabel("FALLEN", 12, new Color(0.88f, 0.80f, 0.98f, 1.0f), HorizontalAlignment.Center);
        fallenHeader.AddChild(_localFallenStatusLabel);

        _localReviveProgressBar = new ProgressBar
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            ShowPercentage = false,
            CustomMinimumSize = new Vector2(140.0f, 6.0f),
            MinValue = 0.0,
            MaxValue = 1.0,
            Value = 0.0,
            Visible = false,
        };
        _localReviveProgressBar.AddThemeStyleboxOverride("background", CreateFlatBox(StoneInsetBg, 2));
        _localReviveProgressBar.AddThemeStyleboxOverride("fill", CreateFlatBox(ReviveBarFillColor, 2));
        fallenVBox.AddChild(_localReviveProgressBar);

        // Main bottom ornate stone & antique gold HUD dock
        _bottomDockPanel = new PanelContainer
        {
            Name = "DiabloBottomDock",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
            SizeFlagsVertical = Control.SizeFlags.ShrinkEnd,
        };
        _bottomDockStyle = CreatePanelStyle(
            StoneDarkBg,
            GoldTrim,
            borderWidthLeft: 2,
            borderWidthTop: 3,
            borderWidthRight: 2,
            borderWidthBottom: 2,
            cornerRadius: 10,
            contentMarginH: 14,
            contentMarginV: 8);
        _bottomDockPanel.AddThemeStyleboxOverride("panel", _bottomDockStyle);
        _bottomAnchorStack.AddChild(_bottomDockPanel);

        HBoxContainer dockRow = new()
        {
            Name = "DockRow",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Alignment = BoxContainer.AlignmentMode.Center,
        };
        dockRow.AddThemeConstantOverride("separation", 12);
        _bottomDockPanel.AddChild(dockRow);

        // 1. Far-left: Local Hero Portrait + Name + Class + Score
        dockRow.AddChild(BuildLocalIdentitySection());

        dockRow.AddChild(CreateVerticalDivider());

        // 2. Immediately to the left of the Health crystal orb: Keys & Potions
        dockRow.AddChild(BuildKeysAndPotionsSection());

        // 3. Center: Three Diablo-style Crystal Orbs — Health (red), Magic (blue), Stamina (green)
        _orbsRow = new HBoxContainer
        {
            Name = "CrystalOrbsRow",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Alignment = BoxContainer.AlignmentMode.Center,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        _orbsRow.AddThemeConstantOverride("separation", 10);
        dockRow.AddChild(_orbsRow);

        _healthOrb = new CrystalOrbControl { Name = "HealthOrb" };
        _healthOrb.ConfigureTheme("HP", HealthOrbLiquid, HealthOrbDeep, HealthOrbHighlight, GoldTrim, timeOffset: 0.0f);
        _orbsRow.AddChild(_healthOrb);

        _magicOrb = new CrystalOrbControl { Name = "MagicOrb" };
        _magicOrb.ConfigureTheme("MP", MagicOrbLiquid, MagicOrbDeep, MagicOrbHighlight, GoldTrim, timeOffset: 2.1f);
        _orbsRow.AddChild(_magicOrb);

        _staminaOrb = new CrystalOrbControl { Name = "StaminaOrb" };
        _staminaOrb.ConfigureTheme("SP", StaminaOrbLiquid, StaminaOrbDeep, StaminaOrbHighlight, GoldTrim, timeOffset: 4.3f);
        _orbsRow.AddChild(_staminaOrb);

        dockRow.AddChild(CreateVerticalDivider());

        // 4. Right of the crystal orbs: Permanent Items tray
        dockRow.AddChild(BuildPermanentItemsSection());
    }

    private Control BuildLocalIdentitySection()
    {
        HBoxContainer identityRow = new()
        {
            Name = "LocalHeroIdentity",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        identityRow.AddThemeConstantOverride("separation", 8);

        _localPortraitFrame = new PanelContainer
        {
            Name = "LocalPortraitFrame",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            CustomMinimumSize = new Vector2(56.0f, 56.0f),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        _localPortraitFrameStyle = CreatePanelStyle(
            StoneInsetBg,
            GoldBright,
            2,
            2,
            2,
            2,
            6,
            2,
            2);
        _localPortraitFrame.AddThemeStyleboxOverride("panel", _localPortraitFrameStyle);
        identityRow.AddChild(_localPortraitFrame);

        Control portraitOverlayHost = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
        };
        _localPortraitFrame.AddChild(portraitOverlayHost);

        _localPortraitTexture = new TextureRect
        {
            Name = "Portrait",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
        };
        _localPortraitTexture.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        portraitOverlayHost.AddChild(_localPortraitTexture);

        _localLowHealthIcon = new TextureRect
        {
            Name = "LocalLowHealthAlert",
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
        portraitOverlayHost.AddChild(_localLowHealthIcon);

        _localFlaskAlertIcon = new TextureRect
        {
            Name = "LocalFlaskAlert",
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
        portraitOverlayHost.AddChild(_localFlaskAlertIcon);

        VBoxContainer textCol = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            CustomMinimumSize = new Vector2(94.0f, 0.0f),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        textCol.AddThemeConstantOverride("separation", 1);
        identityRow.AddChild(textCol);

        _localNameLabel = CreateStyledLabel("Grokk", 14, TextPrimary, HorizontalAlignment.Left);
        _localNameLabel.ClipText = true;
        _localNameLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        textCol.AddChild(_localNameLabel);

        _localClassLabel = CreateStyledLabel("Berserker", 11, TextMuted, HorizontalAlignment.Left);
        _localClassLabel.ClipText = true;
        textCol.AddChild(_localClassLabel);

        _localScoreLabel = CreateStyledLabel("0", 14, GoldBright, HorizontalAlignment.Left);
        textCol.AddChild(_localScoreLabel);

        return identityRow;
    }

    private Control BuildKeysAndPotionsSection()
    {
        PanelContainer panel = new()
        {
            Name = "KeysAndPotionsPanel",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        panel.AddThemeStyleboxOverride(
            "panel",
            CreatePanelStyle(StoneInsetBg, GoldMuted, 1, 1, 1, 1, 6, 10, 6));

        VBoxContainer stack = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Alignment = BoxContainer.AlignmentMode.Center,
        };
        stack.AddThemeConstantOverride("separation", 5);
        panel.AddChild(stack);

        _carriedItemSlots[0] = BuildCarriedItemRow(0, _boneKeyTexture, "0", 24);
        stack.AddChild(_carriedItemSlots[0].RowPanel);
        _localKeyCountLabel = _carriedItemSlots[0].CountLabel;

        _carriedItemSlots[1] = BuildCarriedItemRow(1, _soulVialTexture, "1", 24);
        stack.AddChild(_carriedItemSlots[1].RowPanel);
        _localVialCountLabel = _carriedItemSlots[1].CountLabel;

        _localCarryCapLabel = CreateStyledLabel("1 / 10", 10, TextMuted, HorizontalAlignment.Center);
        stack.AddChild(_localCarryCapLabel);

        return panel;
    }

    private Control BuildPermanentItemsSection()
    {
        VBoxContainer wrapper = new()
        {
            Name = "PermanentItemsSection",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Alignment = BoxContainer.AlignmentMode.Center,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        wrapper.AddThemeConstantOverride("separation", 4);

        Label header = CreateStyledLabel("RELICS & UPGRADES", 10, GoldMuted, HorizontalAlignment.Left);
        wrapper.AddChild(header);

        PanelContainer trayPanel = new()
        {
            Name = "PermanentItemsTray",
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        trayPanel.AddThemeStyleboxOverride(
            "panel",
            CreatePanelStyle(StoneInsetBg, GoldMuted, 1, 1, 1, 1, 6, 8, 6));
        wrapper.AddChild(trayPanel);

        _permanentItemsRow = new HBoxContainer
        {
            Name = "PermanentItemsRow",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Alignment = BoxContainer.AlignmentMode.Center,
        };
        _permanentItemsRow.AddThemeConstantOverride("separation", 6);
        trayPanel.AddChild(_permanentItemsRow);

        for (int i = 0; i < PermanentItemDescriptors.Length; i++)
        {
            _permanentItemSlots[i] = BuildPermanentItemSlot(i);
            _permanentItemsRow.AddChild(_permanentItemSlots[i].SlotPanel);
        }

        return wrapper;
    }

    private PermanentItemSlotWidgets BuildPermanentItemSlot(int descriptorIndex)
    {
        PermanentItemDescriptor desc = PermanentItemDescriptors[descriptorIndex];

        PanelContainer slotPanel = new()
        {
            Name = $"PermanentSlot_{desc.Kind}",
            MouseFilter = Control.MouseFilterEnum.Pass,
            CustomMinimumSize = new Vector2(42.0f, 42.0f),
        };
        int slotIdx = descriptorIndex;
        slotPanel.MouseEntered += () => OnPermanentSlotMouseEntered(slotIdx);
        slotPanel.MouseExited += () => OnPermanentSlotMouseExited(slotIdx);
        StyleBoxFlat slotStyle = CreatePanelStyle(
            new Color(0.065f, 0.058f, 0.082f, 0.96f),
            SocketEmptyBorder,
            borderWidthLeft: 2,
            borderWidthTop: 2,
            borderWidthRight: 2,
            borderWidthBottom: 2,
            cornerRadius: 5,
            contentMarginH: 3,
            contentMarginV: 3);
        slotPanel.AddThemeStyleboxOverride("panel", slotStyle);

        Control slotHost = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
        };
        slotPanel.AddChild(slotHost);

        TextureRect icon = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Texture = _permanentItemTextures[descriptorIndex],
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            Modulate = new Color(0.45f, 0.43f, 0.50f, 0.28f),
        };
        icon.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        slotHost.AddChild(icon);

        Label countBadge = CreateStyledLabel(string.Empty, 11, GoldBright, HorizontalAlignment.Right);
        countBadge.VerticalAlignment = VerticalAlignment.Bottom;
        countBadge.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        countBadge.Visible = false;
        slotHost.AddChild(countBadge);

        return new PermanentItemSlotWidgets
        {
            SlotPanel = slotPanel,
            SlotStyle = slotStyle,
            Icon = icon,
            CountBadge = countBadge,
            AccentColor = desc.AccentColor,
            Kind = desc.Kind,
        };
    }

    private AmuletBadgeWidgets BuildAmuletBadge(int descriptorIndex)
    {
        AmuletDescriptor desc = AmuletDescriptors[descriptorIndex];

        PanelContainer container = new()
        {
            MouseFilter = Control.MouseFilterEnum.Pass,
            Visible = false,
            CustomMinimumSize = new Vector2(36.0f, 40.0f),
        };
        int amuletIdx = descriptorIndex;
        container.MouseEntered += () => OnAmuletBadgeMouseEntered(amuletIdx);
        container.MouseExited += () => OnAmuletBadgeMouseExited(amuletIdx);
        container.AddThemeStyleboxOverride(
            "panel",
            CreatePanelStyle(
                StoneDarkBg,
                desc.AccentColor with { A = 0.88f },
                1,
                1,
                1,
                1,
                4,
                3,
                3));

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
            CustomMinimumSize = new Vector2(20.0f, 20.0f),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
        };
        vbox.AddChild(icon);

        ProgressBar timerBar = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            ShowPercentage = false,
            CustomMinimumSize = new Vector2(28.0f, 4.0f),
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

    private void BuildItemTooltip(Control parent)
    {
        _itemTooltipPanel = new PanelContainer
        {
            Name = "ItemTooltipPanel",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
            ZIndex = 100,
            CustomMinimumSize = new Vector2(248.0f, 0.0f),
        };
        _itemTooltipStyle = CreatePanelStyle(
            new Color(0.060f, 0.052f, 0.076f, 0.97f),
            GoldTrim,
            borderWidthLeft: 2,
            borderWidthTop: 2,
            borderWidthRight: 2,
            borderWidthBottom: 2,
            cornerRadius: 6,
            contentMarginH: 12,
            contentMarginV: 9);
        _itemTooltipPanel.AddThemeStyleboxOverride("panel", _itemTooltipStyle);
        parent.AddChild(_itemTooltipPanel);

        VBoxContainer vbox = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        vbox.AddThemeConstantOverride("separation", 5);
        _itemTooltipPanel.AddChild(vbox);

        HBoxContainer headerRow = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Alignment = BoxContainer.AlignmentMode.Begin,
        };
        headerRow.AddThemeConstantOverride("separation", 8);
        vbox.AddChild(headerRow);

        _itemTooltipIcon = new TextureRect
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            CustomMinimumSize = new Vector2(26.0f, 26.0f),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        headerRow.AddChild(_itemTooltipIcon);

        VBoxContainer titleCol = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        titleCol.AddThemeConstantOverride("separation", 1);
        headerRow.AddChild(titleCol);

        _itemTooltipTitleLabel = CreateStyledLabel(string.Empty, 14, GoldBright, HorizontalAlignment.Left);
        titleCol.AddChild(_itemTooltipTitleLabel);

        _itemTooltipCategoryLabel = CreateStyledLabel(string.Empty, 10, GoldMuted, HorizontalAlignment.Left);
        titleCol.AddChild(_itemTooltipCategoryLabel);

        ColorRect divider = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            CustomMinimumSize = new Vector2(0.0f, 1.0f),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            Color = GoldMuted with { A = 0.45f },
        };
        vbox.AddChild(divider);

        _itemTooltipDescriptionLabel = CreateStyledLabel(string.Empty, 12, TextPrimary, HorizontalAlignment.Left);
        _itemTooltipDescriptionLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _itemTooltipDescriptionLabel.CustomMinimumSize = new Vector2(228.0f, 0.0f);
        vbox.AddChild(_itemTooltipDescriptionLabel);

        _itemTooltipStatusLabel = CreateStyledLabel(string.Empty, 11, GoldBright, HorizontalAlignment.Left);
        _itemTooltipStatusLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _itemTooltipStatusLabel.CustomMinimumSize = new Vector2(228.0f, 0.0f);
        vbox.AddChild(_itemTooltipStatusLabel);

        _itemTooltipHintLabel = CreateStyledLabel(string.Empty, 11, TextPrimary, HorizontalAlignment.Left);
        _itemTooltipHintLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _itemTooltipHintLabel.CustomMinimumSize = new Vector2(228.0f, 0.0f);
        _itemTooltipHintLabel.Visible = false;
        vbox.AddChild(_itemTooltipHintLabel);
    }

    private void OnCarriedItemMouseEntered(int itemIndex)
    {
        if (itemIndex < 0 || itemIndex >= CarriedItemDescriptors.Length)
        {
            return;
        }

        _hoveredPermanentSlotIndex = -1;
        _hoveredAmuletIndex = -1;
        _hoveredCarriedItemIndex = itemIndex;
        RefreshItemTooltip();
    }

    private void OnCarriedItemMouseExited(int itemIndex)
    {
        if (_hoveredCarriedItemIndex == itemIndex)
        {
            _hoveredCarriedItemIndex = -1;
            RefreshItemTooltip();
        }
    }

    private void OnPermanentSlotMouseEntered(int slotIndex)
    {
        if (slotIndex < 0 || slotIndex >= PermanentItemDescriptors.Length)
        {
            return;
        }

        _hoveredCarriedItemIndex = -1;
        _hoveredAmuletIndex = -1;
        _hoveredPermanentSlotIndex = slotIndex;
        RefreshItemTooltip();
    }

    private void OnPermanentSlotMouseExited(int slotIndex)
    {
        if (_hoveredPermanentSlotIndex == slotIndex)
        {
            _hoveredPermanentSlotIndex = -1;
            RefreshItemTooltip();
        }
    }

    private void OnAmuletBadgeMouseEntered(int amuletIndex)
    {
        if (amuletIndex < 0 || amuletIndex >= AmuletDescriptors.Length)
        {
            return;
        }

        _hoveredCarriedItemIndex = -1;
        _hoveredPermanentSlotIndex = -1;
        _hoveredAmuletIndex = amuletIndex;
        RefreshItemTooltip();
    }

    private void OnAmuletBadgeMouseExited(int amuletIndex)
    {
        if (_hoveredAmuletIndex == amuletIndex)
        {
            _hoveredAmuletIndex = -1;
            RefreshItemTooltip();
        }
    }

    private void ClearHoveredTooltip()
    {
        _hoveredCarriedItemIndex = -1;
        _hoveredPermanentSlotIndex = -1;
        _hoveredAmuletIndex = -1;
        if (_itemTooltipPanel != null)
        {
            _itemTooltipPanel.Visible = false;
        }
    }

    private void UpdateHoverTooltipTracking()
    {
        if (_itemTooltipPanel == null || !_itemTooltipPanel.Visible)
        {
            return;
        }

        Control? anchor = GetHoveredTooltipAnchor();
        if (anchor == null || !anchor.IsVisibleInTree())
        {
            ClearHoveredTooltip();
            return;
        }

        Viewport? viewport = GetViewport();
        if (viewport != null)
        {
            Vector2 mousePos = viewport.GetMousePosition();
            if (!anchor.GetGlobalRect().Grow(2.0f).HasPoint(mousePos))
            {
                ClearHoveredTooltip();
                return;
            }
        }

        PositionItemTooltip(anchor);
    }

    private Control? GetHoveredTooltipAnchor()
    {
        if (_hoveredCarriedItemIndex >= 0 && _hoveredCarriedItemIndex < _carriedItemSlots.Length)
        {
            return _carriedItemSlots[_hoveredCarriedItemIndex]?.RowPanel;
        }

        if (_hoveredPermanentSlotIndex >= 0 && _hoveredPermanentSlotIndex < _permanentItemSlots.Length)
        {
            return _permanentItemSlots[_hoveredPermanentSlotIndex]?.SlotPanel;
        }

        if (_hoveredAmuletIndex >= 0 && _hoveredAmuletIndex < _localAmuletBadges.Length)
        {
            return _localAmuletBadges[_hoveredAmuletIndex]?.Container;
        }

        return null;
    }

    private void RefreshItemTooltip()
    {
        if (_itemTooltipPanel == null
            || _itemTooltipStyle == null
            || _itemTooltipIcon == null
            || _itemTooltipTitleLabel == null
            || _itemTooltipCategoryLabel == null
            || _itemTooltipDescriptionLabel == null
            || _itemTooltipStatusLabel == null
            || _itemTooltipHintLabel == null)
        {
            return;
        }

        if (_hoveredCarriedItemIndex >= 0 && _hoveredCarriedItemIndex < CarriedItemDescriptors.Length)
        {
            CarriedItemDescriptor desc = CarriedItemDescriptors[_hoveredCarriedItemIndex];
            PanelContainer? anchor = _carriedItemSlots[_hoveredCarriedItemIndex]?.RowPanel;
            if (anchor == null || !anchor.IsVisibleInTree())
            {
                _itemTooltipPanel.Visible = false;
                return;
            }

            int count = _cachedCarriedItemCounts[_hoveredCarriedItemIndex];
            int carriedTotal = _cachedCarriedItemCounts[0] + _cachedCarriedItemCounts[1];
            bool owned = count > 0;
            string dropKey = GetActionKeyDisplay(BindableAction.Drop, "G");

            _itemTooltipIcon.Texture = desc.Kind == CarriedItemKind.BoneKey ? _boneKeyTexture : _soulVialTexture;
            _itemTooltipIcon.Modulate = owned ? Colors.White : new Color(0.75f, 0.72f, 0.80f, 0.75f);
            _itemTooltipTitleLabel.Text = desc.DisplayName;
            _itemTooltipTitleLabel.AddThemeColorOverride("font_color", owned ? desc.AccentColor : GoldBright);
            _itemTooltipCategoryLabel.Text = desc.Category;
            _itemTooltipDescriptionLabel.Text = desc.Description;
            _itemTooltipStatusLabel.Text = owned
                ? $"Carried: x{count} ({carriedTotal}/{_cachedCarryCapacity} slots)"
                : "None carried";
            _itemTooltipStatusLabel.AddThemeColorOverride("font_color", owned ? GoldBright : TextMuted);

            if (desc.Kind == CarriedItemKind.SoulVial)
            {
                string useKey = GetActionKeyDisplay(BindableAction.Potion, "Q");
                _itemTooltipHintLabel.Text = $"Use [{useKey}]  •  Drop [{dropKey}]";
            }
            else
            {
                _itemTooltipHintLabel.Text = $"Drop [{dropKey}]";
            }

            _itemTooltipHintLabel.AddThemeColorOverride("font_color", owned ? TextPrimary : TextMuted);
            _itemTooltipHintLabel.Visible = true;
            _itemTooltipStyle.BorderColor = owned ? desc.AccentColor with { A = 0.94f } : GoldTrim;

            _itemTooltipPanel.Visible = true;
            _itemTooltipPanel.ResetSize();
            PositionItemTooltip(anchor);
            return;
        }

        if (_hoveredPermanentSlotIndex >= 0 && _hoveredPermanentSlotIndex < PermanentItemDescriptors.Length)
        {
            PermanentItemDescriptor desc = PermanentItemDescriptors[_hoveredPermanentSlotIndex];
            PanelContainer? anchor = _permanentItemSlots[_hoveredPermanentSlotIndex]?.SlotPanel;
            if (anchor == null || !anchor.IsVisibleInTree())
            {
                _itemTooltipPanel.Visible = false;
                return;
            }

            int count = _cachedPermanentItemCounts[_hoveredPermanentSlotIndex];
            bool owned = count > 0;

            _itemTooltipIcon.Texture = _permanentItemTextures[_hoveredPermanentSlotIndex];
            _itemTooltipIcon.Modulate = owned ? Colors.White : new Color(0.75f, 0.72f, 0.80f, 0.75f);
            _itemTooltipTitleLabel.Text = desc.DisplayName;
            _itemTooltipTitleLabel.AddThemeColorOverride("font_color", owned ? desc.AccentColor : GoldBright);
            _itemTooltipCategoryLabel.Text = desc.Category;
            _itemTooltipDescriptionLabel.Text = desc.Description;
            _itemTooltipStatusLabel.Text = BuildPermanentItemStatusText(desc.Kind, count);
            _itemTooltipStatusLabel.AddThemeColorOverride("font_color", owned ? GoldBright : TextMuted);
            string dropKey = GetActionKeyDisplay(BindableAction.Drop, "G");
            _itemTooltipHintLabel.Text = $"Drop [{dropKey}]";
            _itemTooltipHintLabel.AddThemeColorOverride("font_color", owned ? TextPrimary : TextMuted);
            _itemTooltipHintLabel.Visible = true;
            _itemTooltipStyle.BorderColor = owned ? desc.AccentColor with { A = 0.94f } : GoldTrim;

            _itemTooltipPanel.Visible = true;
            _itemTooltipPanel.ResetSize();
            PositionItemTooltip(anchor);
            return;
        }

        if (_hoveredAmuletIndex >= 0 && _hoveredAmuletIndex < AmuletDescriptors.Length)
        {
            AmuletDescriptor desc = AmuletDescriptors[_hoveredAmuletIndex];
            PanelContainer? anchor = _localAmuletBadges[_hoveredAmuletIndex]?.Container;
            float remaining = _cachedAmuletTimers[_hoveredAmuletIndex];
            if (anchor == null || !anchor.IsVisibleInTree() || remaining <= 0.0f)
            {
                _hoveredAmuletIndex = -1;
                _itemTooltipPanel.Visible = false;
                return;
            }

            _itemTooltipIcon.Texture = _amuletTextures[_hoveredAmuletIndex];
            _itemTooltipIcon.Modulate = Colors.White;
            _itemTooltipTitleLabel.Text = desc.DisplayName;
            _itemTooltipTitleLabel.AddThemeColorOverride("font_color", desc.AccentColor);
            _itemTooltipCategoryLabel.Text = desc.Category;
            _itemTooltipDescriptionLabel.Text = desc.Description;
            _itemTooltipStatusLabel.Text = $"Active: {remaining:0.0}s remaining";
            _itemTooltipStatusLabel.AddThemeColorOverride("font_color", GoldBright);
            _itemTooltipHintLabel.Visible = false;
            _itemTooltipStyle.BorderColor = desc.AccentColor with { A = 0.94f };

            _itemTooltipPanel.Visible = true;
            _itemTooltipPanel.ResetSize();
            PositionItemTooltip(anchor);
            return;
        }

        _itemTooltipPanel.Visible = false;
    }

    private string GetActionKeyDisplay(BindableAction action, string fallback)
    {
        if (_keybinds == null)
        {
            return fallback;
        }

        ActionBindingPair pair = _keybinds.GetBindings(action);
        if (!pair.Primary.IsEmpty)
        {
            return pair.Primary.GetDisplayName();
        }

        if (!pair.Secondary.IsEmpty)
        {
            return pair.Secondary.GetDisplayName();
        }

        return "Unbound";
    }

    private void PositionItemTooltip(Control anchor)
    {
        if (_itemTooltipPanel == null)
        {
            return;
        }

        Viewport? viewport = GetViewport();
        Vector2 viewportSize = viewport != null ? viewport.GetVisibleRect().Size : new Vector2(1280.0f, 720.0f);
        Rect2 anchorRect = anchor.GetGlobalRect();
        Vector2 tooltipSize = _itemTooltipPanel.GetCombinedMinimumSize();
        if (_itemTooltipPanel.Size.X > tooltipSize.X)
        {
            tooltipSize.X = _itemTooltipPanel.Size.X;
        }

        if (_itemTooltipPanel.Size.Y > tooltipSize.Y)
        {
            tooltipSize.Y = _itemTooltipPanel.Size.Y;
        }

        const float margin = 10.0f;
        const float verticalGap = 10.0f;

        float x = anchorRect.Position.X + (anchorRect.Size.X - tooltipSize.X) * 0.5f;
        float y = anchorRect.Position.Y - tooltipSize.Y - verticalGap;

        if (y < margin)
        {
            y = anchorRect.End.Y + verticalGap;
        }

        float maxX = MathF.Max(margin, viewportSize.X - tooltipSize.X - margin);
        float maxY = MathF.Max(margin, viewportSize.Y - tooltipSize.Y - margin);
        _itemTooltipPanel.Position = new Vector2(
            Mathf.Clamp(x, margin, maxX),
            Mathf.Clamp(y, margin, maxY));
    }

    private static string BuildPermanentItemStatusText(PermanentItemKind kind, int count)
    {
        if (kind == PermanentItemKind.SoulAnkh)
        {
            return count > 0 ? "Held — Ready to auto-revive" : "Not yet collected";
        }

        if (count <= 0)
        {
            return "Not yet collected";
        }

        return kind switch
        {
            PermanentItemKind.IronbarkDraught =>
                $"Owned: x{count} (−{(int)MathF.Round((1.0f - MathF.Pow(0.90f, count)) * 100.0f)}% incoming damage)",
            PermanentItemKind.ArcaneDraught =>
                $"Owned: x{count} (+{count * 20}% magic damage)",
            PermanentItemKind.OgresDraught =>
                $"Owned: x{count} (+{count * 20}% shot damage)",
            PermanentItemKind.QuicksilverDraught => BuildQuicksilverStatusText(count),
            PermanentItemKind.BerserkersDraught =>
                $"Owned: x{count} (+{count * 20}% melee damage)",
            PermanentItemKind.MulesSatchel =>
                $"Owned: x{count} (+{count * 5} carry capacity)",
            _ => $"Owned: x{count}",
        };
    }

    private static string BuildQuicksilverStatusText(int count)
    {
        int speedPct = (int)MathF.Round((MathF.Min(2.2f, 1.0f + 0.15f * count) - 1.0f) * 100.0f);
        float cooldownMult = MathF.Max(0.45f, 1.0f / (1.0f + 0.12f * count));
        int ratePct = (int)MathF.Round(((1.0f / cooldownMult) - 1.0f) * 100.0f);
        return $"Owned: x{count} (+{speedPct}% shot speed, +{ratePct}% fire rate)";
    }

    private CarriedItemSlotWidgets BuildCarriedItemRow(
        int descriptorIndex,
        Texture2D? texture,
        string initialValue,
        int iconSizePx)
    {
        CarriedItemDescriptor desc = CarriedItemDescriptors[descriptorIndex];

        PanelContainer rowPanel = new()
        {
            Name = $"CarriedSlot_{desc.Kind}",
            MouseFilter = Control.MouseFilterEnum.Pass,
        };
        int itemIdx = descriptorIndex;
        rowPanel.MouseEntered += () => OnCarriedItemMouseEntered(itemIdx);
        rowPanel.MouseExited += () => OnCarriedItemMouseExited(itemIdx);

        StyleBoxFlat rowStyle = CreatePanelStyle(
            new Color(0.0f, 0.0f, 0.0f, 0.0f),
            new Color(0.0f, 0.0f, 0.0f, 0.0f),
            borderWidthLeft: 1,
            borderWidthTop: 1,
            borderWidthRight: 1,
            borderWidthBottom: 1,
            cornerRadius: 4,
            contentMarginH: 3,
            contentMarginV: 1);
        rowPanel.AddThemeStyleboxOverride("panel", rowStyle);

        HBoxContainer row = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Alignment = BoxContainer.AlignmentMode.Begin,
        };
        row.AddThemeConstantOverride("separation", 7);
        rowPanel.AddChild(row);

        TextureRect icon = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Texture = texture,
            CustomMinimumSize = new Vector2(iconSizePx, iconSizePx),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        row.AddChild(icon);

        Label countLabel = CreateStyledLabel(initialValue, 16, TextPrimary, HorizontalAlignment.Right);
        countLabel.CustomMinimumSize = new Vector2(28.0f, 0.0f);
        countLabel.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(countLabel);

        return new CarriedItemSlotWidgets
        {
            RowPanel = rowPanel,
            RowStyle = rowStyle,
            CountLabel = countLabel,
            AccentColor = desc.AccentColor,
            Kind = desc.Kind,
        };
    }

    private static Label AddCompactCounter(HBoxContainer parent, Texture2D? texture, string initialText, int iconSizePx)
    {
        HBoxContainer pair = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        pair.AddThemeConstantOverride("separation", 3);
        parent.AddChild(pair);

        TextureRect icon = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Texture = texture,
            CustomMinimumSize = new Vector2(iconSizePx, iconSizePx),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        pair.AddChild(icon);

        Label countLabel = CreateStyledLabel(initialText, 11, TextPrimary, HorizontalAlignment.Left);
        countLabel.VerticalAlignment = VerticalAlignment.Center;
        pair.AddChild(countLabel);

        return countLabel;
    }

    private static ColorRect CreateVerticalDivider()
    {
        return new ColorRect
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            CustomMinimumSize = new Vector2(2.0f, 62.0f),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            Color = GoldMuted with { A = 0.55f },
        };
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
        if (_playfieldOverlay == null || _bottomDockPanel == null)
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

        // Scale orbs, portrait, item sockets, and boss bar cleanly across 720p..1440p+ viewports.
        float scale = Mathf.Clamp(viewportSize.X / ReferenceViewportWidth, 0.68f, 1.25f);

        float orbDiameter = Mathf.Round(Mathf.Clamp(114.0f * scale, 78.0f, 124.0f));
        _healthOrb?.SetOrbDiameter(orbDiameter);
        _magicOrb?.SetOrbDiameter(orbDiameter);
        _staminaOrb?.SetOrbDiameter(orbDiameter);
        _cachedBottomBarHeightPixels = orbDiameter + 20.0f;

        if (_localPortraitFrame != null)
        {
            float portraitSize = Mathf.Round(Mathf.Clamp(68.0f * scale, 48.0f, 74.0f));
            _localPortraitFrame.CustomMinimumSize = new Vector2(portraitSize, portraitSize);
        }

        float slotSize = Mathf.Round(Mathf.Clamp(52.0f * scale, 38.0f, 56.0f));
        for (int i = 0; i < _permanentItemSlots.Length; i++)
        {
            if (_permanentItemSlots[i] != null)
            {
                _permanentItemSlots[i].SlotPanel.CustomMinimumSize = new Vector2(slotSize, slotSize);
            }
        }

        if (_bossBarPanel != null)
        {
            float halfBossWidth = Mathf.Round(Mathf.Clamp(240.0f * scale, 165.0f, 280.0f));
            _bossBarPanel.OffsetLeft = -halfBossWidth;
            _bossBarPanel.OffsetRight = halfBossWidth;
        }
    }

    private void UpdateLocalBottomHud(
        int slot,
        SimHeroState hero,
        SimSoulStone soulStone,
        bool isHexed,
        bool isAwaitingSoloContinue,
        bool isHardcore,
        int exitedHeroCount,
        int livingHeroCount,
        string? npcPartyLeaderName,
        bool snapOrbs)
    {
        if (_bottomDockPanel == null)
        {
            return;
        }

        _bottomDockPanel.Visible = hero.IsActive;
        if (!hero.IsActive)
        {
            if (_floatingStatusRow != null)
            {
                _floatingStatusRow.Visible = false;
            }

            ClearHoveredTooltip();
            return;
        }

        HeroProfile profile = HeroData.GetProfile(hero.HeroClass);
        Color slotColor = GetSolidSlotColor(slot);

        // Portrait & hero identity
        if (_lastLocalPortraitClass != hero.HeroClass && _localPortraitTexture != null)
        {
            _lastLocalPortraitClass = hero.HeroClass;
            int classIdx = (int)hero.HeroClass;
            _localPortraitTexture.Texture = classIdx >= 0 && classIdx < _portraitTextures.Length
                ? _portraitTextures[classIdx]
                : null;
        }

        if (_localPortraitFrameStyle != null)
        {
            _localPortraitFrameStyle.BorderColor = slotColor;
        }

        if (_localPortraitTexture != null)
        {
            _localPortraitTexture.Modulate = !hero.IsAlive
                ? new Color(0.42f, 0.40f, 0.46f, 0.82f)
                : (hero.HasReachedExit
                    ? new Color(0.66f, 1.00f, 0.82f, 0.92f)
                    : Colors.White);
        }

        if (_localNameLabel != null)
        {
            _localNameLabel.Text = string.IsNullOrEmpty(_playerNames[slot])
                ? profile.DisplayName
                : _playerNames[slot];
        }

        if (_localClassLabel != null)
        {
            if (!string.Equals(_lastLocalClassTitle, profile.Title, StringComparison.Ordinal))
            {
                _lastLocalClassTitle = profile.Title;
                _localClassLabel.Text = profile.Title;
            }

            if (!_lastLocalClassColor.IsEqualApprox(slotColor))
            {
                _lastLocalClassColor = slotColor;
                _localClassLabel.AddThemeColorOverride(ThemeFontColor, slotColor);
            }
        }

        if (_localScoreLabel != null && hero.Score != _lastLocalScore)
        {
            _lastLocalScore = hero.Score;
            _localScoreLabel.Text = $"{hero.Score:N0}";
        }

        // Keys & Potions (left of Health orb)
        _cachedCarriedItemCounts[0] = hero.Keys;
        _cachedCarriedItemCounts[1] = hero.Potions;
        _cachedCarryCapacity = hero.CarryCapacity;

        if (_localKeyCountLabel != null && hero.Keys != _lastLocalKeys)
        {
            _lastLocalKeys = hero.Keys;
            _localKeyCountLabel.Text = hero.Keys.ToString();
        }

        if (_localVialCountLabel != null && hero.Potions != _lastLocalPotions)
        {
            _lastLocalPotions = hero.Potions;
            _localVialCountLabel.Text = hero.Potions.ToString();
        }

        for (int i = 0; i < _carriedItemSlots.Length; i++)
        {
            CarriedItemSlotWidgets? carriedSlot = _carriedItemSlots[i];
            if (carriedSlot == null)
            {
                continue;
            }

            bool hovered = _hoveredCarriedItemIndex == i;
            bool owned = _cachedCarriedItemCounts[i] > 0;
            Color targetBorder = hovered
                ? (owned ? GoldBright : GoldTrim)
                : new Color(0.0f, 0.0f, 0.0f, 0.0f);
            Color targetBg = hovered
                ? new Color(0.14f, 0.125f, 0.18f, 0.85f)
                : new Color(0.0f, 0.0f, 0.0f, 0.0f);
            if (!carriedSlot.RowStyle.BorderColor.IsEqualApprox(targetBorder))
            {
                carriedSlot.RowStyle.BorderColor = targetBorder;
            }

            if (!carriedSlot.RowStyle.BgColor.IsEqualApprox(targetBg))
            {
                carriedSlot.RowStyle.BgColor = targetBg;
            }
        }

        if (_localCarryCapLabel != null)
        {
            if (hero.CarriedItemCount != _lastLocalCarriedCount || hero.CarryCapacity != _lastLocalCarryCap)
            {
                _lastLocalCarriedCount = hero.CarriedItemCount;
                _lastLocalCarryCap = hero.CarryCapacity;
                _localCarryCapLabel.Text = $"{hero.CarriedItemCount} / {hero.CarryCapacity}";
            }

            if (!_lastLocalCarryCapInit || _lastLocalHasInvSpace != hero.HasInventorySpace)
            {
                _lastLocalCarryCapInit = true;
                _lastLocalHasInvSpace = hero.HasInventorySpace;
                _localCarryCapLabel.AddThemeColorOverride(
                    ThemeFontColor,
                    hero.HasInventorySpace ? TextMuted : HpCautionColor);
            }
        }

        // Health Crystal Orb (Red) + unmistakable visual low-health warning
        int maxHp = Math.Max(1, hero.MaxHealth);
        int currentHp = Math.Clamp(hero.Health, 0, Math.Max(maxHp, hero.Health));
        bool isLowHealth = hero.IsInPlay && currentHp <= LowHealthThreshold;
        bool isCriticalHealth = hero.IsAlive && currentHp <= CriticalHealthThreshold;

        if (_healthOrb != null)
        {
            _healthOrb.SetInactive(!hero.IsAlive);
            _healthOrb.SetValue(currentHp, Math.Max(maxHp, currentHp), null, snapOrbs);

            if (!hero.IsAlive)
            {
                _healthOrb.SetWarningPulse(0.0f);
                _healthOrb.SetValueLabelColor(TextMuted);
            }
            else if (isCriticalHealth)
            {
                float pulse = ComputePulse(11.0f);
                _healthOrb.SetWarningPulse(0.35f + 0.65f * pulse);
                _healthOrb.SetValueLabelColor(TextPrimary.Lerp(HpCriticalColor, 0.45f + 0.55f * pulse));
            }
            else if (isLowHealth)
            {
                float pulse = ComputePulse(6.5f);
                _healthOrb.SetWarningPulse(0.15f + 0.50f * pulse);
                _healthOrb.SetValueLabelColor(TextPrimary.Lerp(HpCautionColor, 0.35f + 0.50f * pulse));
            }
            else
            {
                _healthOrb.SetWarningPulse(0.0f);
                _healthOrb.SetValueLabelColor(TextPrimary);
            }
        }

        // Subtle pulsing crimson dock trim when low/critical health so the warning stands out visually
        if (_bottomDockStyle != null)
        {
            if (isCriticalHealth)
            {
                float pulse = ComputePulse(11.0f);
                _bottomDockStyle.BorderColor = GoldTrim.Lerp(HpCriticalColor, 0.45f + 0.55f * pulse);
            }
            else if (isLowHealth)
            {
                float pulse = ComputePulse(6.5f);
                _bottomDockStyle.BorderColor = GoldTrim.Lerp(HpCautionColor, 0.25f + 0.45f * pulse);
            }
            else
            {
                _bottomDockStyle.BorderColor = GoldTrim;
            }
        }

        // Low-health flashing roast haunch icon on local portrait
        if (_localLowHealthIcon != null)
        {
            _localLowHealthIcon.Visible = isLowHealth;
            if (isLowHealth)
            {
                float speed = isCriticalHealth ? 10.5f : 6.0f;
                float pulse = ComputePulse(speed);
                _localLowHealthIcon.Modulate = new Color(1.0f, 1.0f, 1.0f, Mathf.Lerp(0.25f, 1.0f, pulse));
            }
        }

        // Brief shattered flask flash on local portrait when local player shoots food
        if (_localFlaskAlertIcon != null)
        {
            bool showLocalFlask = _shatteredFlaskTimer > 0.0f && _shatteredFlaskSlot == slot;
            _localFlaskAlertIcon.Visible = showLocalFlask;
            if (showLocalFlask)
            {
                float fadeOut = Mathf.Clamp(_shatteredFlaskTimer / 0.45f, 0.0f, 1.0f);
                float flash = ComputePulse(12.0f);
                _localFlaskAlertIcon.Modulate = new Color(1.0f, 1.0f, 1.0f, fadeOut * Mathf.Lerp(0.35f, 1.0f, flash));
            }
        }

        // Magic Crystal Orb (Blue) — spent per ranged shot, regenerates over time or refills on potion pickup
        if (_magicOrb != null)
        {
            float magicMax = _hasExplicitMagicValue ? _magicMax : MathF.Max(1.0f, hero.MaxMagic);
            float magicVal = _hasExplicitMagicValue ? _magicCurrent : (hero.IsAlive ? Math.Clamp(hero.Magic, 0.0f, magicMax) : 0.0f);
            bool magicDepleted = hero.IsAlive && magicVal < profile.ShotMagicCost;

            _magicOrb.SetInactive(!hero.IsAlive);
            _magicOrb.SetValue(magicVal, magicMax, $"{MathF.Floor(magicVal):0}", snapOrbs);

            if (!hero.IsAlive)
            {
                _magicOrb.SetWarningPulse(0.0f);
                _magicOrb.SetValueLabelColor(TextMuted);
            }
            else if (magicDepleted)
            {
                float pulse = ComputePulse(7.5f);
                _magicOrb.SetWarningPulse(0.18f + 0.40f * pulse);
                _magicOrb.SetValueLabelColor(TextMuted.Lerp(MagicOrbHighlight, 0.30f + 0.40f * pulse));
            }
            else
            {
                _magicOrb.SetWarningPulse(0.0f);
                _magicOrb.SetValueLabelColor(TextPrimary);
            }
        }

        // Stamina Crystal Orb (Green) — spent per melee swing, regenerates over time or refills on potion pickup
        if (_staminaOrb != null)
        {
            float staminaMax = _hasExplicitStaminaValue ? _staminaMax : MathF.Max(1.0f, hero.MaxStamina);
            float staminaVal = _hasExplicitStaminaValue ? _staminaCurrent : (hero.IsAlive ? Math.Clamp(hero.Stamina, 0.0f, staminaMax) : 0.0f);
            bool staminaDepleted = hero.IsAlive && staminaVal < profile.MeleeStaminaCost;

            _staminaOrb.SetInactive(!hero.IsAlive);
            _staminaOrb.SetValue(staminaVal, staminaMax, $"{MathF.Floor(staminaVal):0}", snapOrbs);

            if (!hero.IsAlive)
            {
                _staminaOrb.SetWarningPulse(0.0f);
                _staminaOrb.SetValueLabelColor(TextMuted);
            }
            else if (staminaDepleted)
            {
                float pulse = ComputePulse(7.5f);
                _staminaOrb.SetWarningPulse(0.18f + 0.40f * pulse);
                _staminaOrb.SetValueLabelColor(TextMuted.Lerp(StaminaOrbHighlight, 0.30f + 0.40f * pulse));
            }
            else
            {
                _staminaOrb.SetWarningPulse(0.0f);
                _staminaOrb.SetValueLabelColor(TextPrimary);
            }
        }

        // Permanent Items tray (right of the orbs)
        for (int i = 0; i < _permanentItemSlots.Length; i++)
        {
            PermanentItemSlotWidgets itemSlot = _permanentItemSlots[i];
            int count = GetPermanentItemCount(hero, itemSlot.Kind);
            _cachedPermanentItemCounts[i] = count;
            bool owned = count > 0;
            bool hovered = _hoveredPermanentSlotIndex == i;

            if (owned)
            {
                itemSlot.SlotStyle.BorderColor = hovered
                    ? GoldBright
                    : itemSlot.AccentColor with { A = 0.92f };
                itemSlot.SlotStyle.BgColor = hovered
                    ? new Color(0.16f, 0.14f, 0.20f, 0.98f)
                    : new Color(0.12f, 0.105f, 0.15f, 0.96f);
                itemSlot.Icon.Modulate = Colors.White;

                if (itemSlot.Kind == PermanentItemKind.SoulAnkh)
                {
                    itemSlot.CountBadge.Visible = true;
                    itemSlot.CountBadge.Text = "★";
                }
                else
                {
                    itemSlot.CountBadge.Visible = true;
                    itemSlot.CountBadge.Text = $"x{count}";
                }
            }
            else
            {
                itemSlot.SlotStyle.BorderColor = hovered
                    ? GoldTrim
                    : SocketEmptyBorder;
                itemSlot.SlotStyle.BgColor = hovered
                    ? new Color(0.095f, 0.085f, 0.120f, 0.95f)
                    : new Color(0.055f, 0.048f, 0.070f, 0.90f);
                itemSlot.Icon.Modulate = hovered
                    ? new Color(0.72f, 0.69f, 0.78f, 0.52f)
                    : new Color(0.45f, 0.43f, 0.50f, 0.24f);
                itemSlot.CountBadge.Visible = false;
            }
        }

        // Floating status / timed amulets / fallen banner above the bottom dock
        bool anyFloatingVisible = false;

        if (_localStatusBadge != null && _localStatusLabel != null)
        {
            string statusText = BuildHeroStatusText(hero, isHexed, exitedHeroCount, livingHeroCount, npcPartyLeaderName);
            bool hasStatus = statusText.Length > 0;
            _localStatusBadge.Visible = hasStatus;
            if (hasStatus)
            {
                anyFloatingVisible = true;
                _localStatusLabel.Text = statusText;
                _localStatusLabel.AddThemeColorOverride(
                    "font_color",
                    isHexed ? new Color(0.92f, 0.42f, 0.96f, 1.0f) : GoldBright);
            }
        }

        bool anyAmuletActive = false;
        for (int i = 0; i < AmuletDescriptors.Length; i++)
        {
            float remaining = GetAmuletTimer(hero, AmuletDescriptors[i].Kind);
            AmuletBadgeWidgets badge = _localAmuletBadges[i];
            bool active = hero.IsAlive && remaining > 0.0f;
            _cachedAmuletTimers[i] = active ? remaining : 0.0f;
            badge.Container.Visible = active;
            if (active)
            {
                anyAmuletActive = true;
                badge.TimerBar.MaxValue = MathF.Max(SimHeroState.DefaultAmuletDuration, remaining);
                badge.TimerBar.Value = remaining;
                badge.TimerLabel.Text = $"{MathF.Ceiling(remaining):0}s";
            }
            else if (_hoveredAmuletIndex == i)
            {
                _hoveredAmuletIndex = -1;
            }
        }

        if (_localAmuletRow != null)
        {
            _localAmuletRow.Visible = anyAmuletActive;
            if (anyAmuletActive)
            {
                anyFloatingVisible = true;
            }
        }

        if (_localFallenBanner != null
            && _localSoulStoneIcon != null
            && _localFallenStatusLabel != null
            && _localReviveProgressBar != null)
        {
            bool isFallen = !hero.IsAlive && !isAwaitingSoloContinue;
            _localFallenBanner.Visible = isFallen;
            if (isFallen)
            {
                anyFloatingVisible = true;
                bool hasSoulStone = soulStone.IsActive;
                _localSoulStoneIcon.Visible = hasSoulStone;
                _localReviveProgressBar.Visible = hasSoulStone;

                if (hasSoulStone)
                {
                    float progress = soulStone.ReviveProgress;
                    _localReviveProgressBar.Value = progress;
                    _localFallenStatusLabel.Text = soulStone.ReviveTicks > 0
                        ? $"REVIVING {(int)MathF.Round(progress * 100.0f)}%"
                        : "SOUL STONE";
                }
                else
                {
                    _localFallenStatusLabel.Text = isHardcore
                        ? "FALLEN — HARDCORE (NO REVIVE)"
                        : "FALLEN";
                }
            }
        }

        if (_floatingStatusRow != null)
        {
            _floatingStatusRow.Visible = anyFloatingVisible;
        }

        RefreshItemTooltip();
    }

    private void UpdateTeammateCard(int slot, SimHeroState hero, SimSoulStone soulStone)
    {
        TeammateCardWidgets card = _teammateCards[slot];
        HeroProfile profile = HeroData.GetProfile(hero.HeroClass);

        if (card.LastPortraitClass != hero.HeroClass)
        {
            card.LastPortraitClass = hero.HeroClass;
            int classIdx = (int)hero.HeroClass;
            card.PortraitTexture.Texture = classIdx >= 0 && classIdx < _portraitTextures.Length
                ? _portraitTextures[classIdx]
                : null;
        }

        card.NameLabel.Text = string.IsNullOrEmpty(_playerNames[slot])
            ? profile.DisplayName
            : _playerNames[slot];

        int maxHp = Math.Max(1, hero.MaxHealth);
        int currentHp = Math.Clamp(hero.Health, 0, Math.Max(maxHp, hero.Health));
        card.HpBar.MaxValue = Math.Max(maxHp, currentHp);
        card.HpBar.Value = currentHp;
        card.HpValueLabel.Text = !hero.IsAlive
            ? "FALLEN"
            : (hero.HasReachedExit ? "AT EXIT" : $"{currentHp}");

        if (!hero.IsAlive)
        {
            card.HpBarFillStyle.BgColor = new Color(0.32f, 0.28f, 0.36f, 1.0f);
            card.PortraitTexture.Modulate = new Color(0.42f, 0.40f, 0.46f, 0.82f);
        }
        else if (hero.HasReachedExit)
        {
            card.HpBarFillStyle.BgColor = new Color(0.22f, 0.88f, 0.58f, 1.0f);
            card.PortraitTexture.Modulate = new Color(0.68f, 1.00f, 0.84f, 0.90f);
        }
        else if (currentHp <= CriticalHealthThreshold)
        {
            float pulse = ComputePulse(9.0f);
            card.HpBarFillStyle.BgColor = HpCriticalColor.Lerp(new Color(1.0f, 0.46f, 0.24f, 1.0f), 0.35f * pulse);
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

        bool isLowHealth = hero.IsInPlay && currentHp <= LowHealthThreshold;
        card.LowHealthAlertIcon.Visible = isLowHealth;
        if (isLowHealth)
        {
            float speed = currentHp <= CriticalHealthThreshold ? 10.5f : 6.0f;
            float pulse = ComputePulse(speed);
            card.LowHealthAlertIcon.Modulate = new Color(1.0f, 1.0f, 1.0f, Mathf.Lerp(0.20f, 1.0f, pulse));
        }

        card.KeyCountLabel.Text = $"{hero.Keys}";
        card.VialCountLabel.Text = $"{hero.Potions}";

        bool showRevive = !hero.IsAlive && soulStone.IsActive;
        card.SoulStoneIcon.Visible = showRevive;
        card.ReviveProgressBar.Visible = showRevive;
        if (showRevive)
        {
            card.ReviveProgressBar.Value = soulStone.ReviveProgress;
        }
    }

    private static int GetPermanentItemCount(SimHeroState hero, PermanentItemKind kind)
    {
        return kind switch
        {
            PermanentItemKind.IronbarkDraught => hero.IronbarkStacks,
            PermanentItemKind.ArcaneDraught => hero.ArcaneStacks,
            PermanentItemKind.OgresDraught => hero.OgresStacks,
            PermanentItemKind.QuicksilverDraught => hero.QuicksilverStacks,
            PermanentItemKind.BerserkersDraught => hero.BerserkersStacks,
            PermanentItemKind.MulesSatchel => hero.MulesSatchelStacks,
            PermanentItemKind.SoulAnkh => hero.HasSoulAnkh ? 1 : 0,
            _ => 0,
        };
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
        BiomeTheme biomeTheme = BiomeTheme.ForFloor(simulation.CurrentFloor, simulation.IsInTreasureRoom);

        if (simulation.IsInTreasureRoom)
        {
            _lastFloorPlaqueTreasure = true;
            _lastFloorPlaqueNumber = simulation.CurrentFloor;
            float remaining = MathF.Max(0.0f, simulation.TreasureRoomTimer);
            _floorLabel.Text = $"TREASURE ROOM — {remaining:0.0}s";
            bool urgent = remaining <= 5.0f;
            float pulse = urgent ? ComputePulse(9.0f) : 1.0f;
            _floorLabel.AddThemeColorOverride(
                ThemeFontColor,
                urgent ? GoldBright.Lerp(HpCriticalColor, 0.55f * (1.0f - pulse)) : GoldBright);
            _floorPlaqueStyle.BorderColor = urgent
                ? GoldBright.Lerp(HpCriticalColor, 0.65f * (1.0f - pulse))
                : GoldBright;
        }
        else if (_lastFloorPlaqueTreasure
            || _lastFloorPlaqueNumber != simulation.CurrentFloor
            || _lastFloorPlaqueBoss != isBossFloor
            || _lastFloorPlaqueEndless != simulation.IsEndlessLoop)
        {
            _lastFloorPlaqueTreasure = false;
            _lastFloorPlaqueNumber = simulation.CurrentFloor;
            _lastFloorPlaqueBoss = isBossFloor;
            _lastFloorPlaqueEndless = simulation.IsEndlessLoop;

            if (simulation.IsEndlessLoop)
            {
                _floorLabel.Text = isBossFloor
                    ? $"ENDLESS FLOOR {simulation.CurrentFloor} — BOSS"
                    : $"ENDLESS FLOOR {simulation.CurrentFloor}";
                _floorLabel.AddThemeColorOverride(ThemeFontColor, isBossFloor ? new Color(1.0f, 0.62f, 0.36f, 1.0f) : GoldBright);
                _floorPlaqueStyle.BorderColor = isBossFloor ? new Color(0.86f, 0.34f, 0.28f, 0.95f) : biomeTheme.HudAccentColor;
            }
            else if (isBossFloor)
            {
                _floorLabel.Text = $"FLOOR {simulation.CurrentFloor} — BOSS";
                _floorLabel.AddThemeColorOverride(ThemeFontColor, new Color(1.0f, 0.62f, 0.36f, 1.0f));
                _floorPlaqueStyle.BorderColor = new Color(0.86f, 0.34f, 0.28f, 0.95f);
            }
            else
            {
                _floorLabel.Text = $"FLOOR {simulation.CurrentFloor}";
                _floorLabel.AddThemeColorOverride(ThemeFontColor, GoldBright);
                _floorPlaqueStyle.BorderColor = biomeTheme.HudAccentColor;
            }
        }

        if (simulation.IsAwaitingSoloContinue)
        {
            _floorSubLabel.Text = $"CONTINUE AVAILABLE ({simulation.NextSoloContinueCost:N0} PTS)";
            _floorSubLabel.AddThemeColorOverride(ThemeFontColor, GoldBright);
            _floorSubLabel.Visible = true;
        }
        else if (simulation.IsCampaignVictoryPromptActive)
        {
            _floorSubLabel.Text = "CAMPAIGN CLEARED";
            _floorSubLabel.AddThemeColorOverride(ThemeFontColor, GoldBright);
            _floorSubLabel.Visible = true;
        }
        else if (simulation.IsRunOver)
        {
            _floorSubLabel.Text = "RUN OVER";
            _floorSubLabel.AddThemeColorOverride(ThemeFontColor, HpCriticalColor);
            _floorSubLabel.Visible = true;
        }
        else
        {
            string diffSuffix = simulation.Difficulty != GameDifficulty.Normal
                ? $"  •  {GameplaySettingsStore.GetDisplayName(simulation.Difficulty).ToUpperInvariant()}"
                : string.Empty;
            _floorSubLabel.Text = biomeTheme.HudLabel + diffSuffix;
            _floorSubLabel.AddThemeColorOverride(
                ThemeFontColor,
                simulation.IsHardcore ? HpCriticalColor : biomeTheme.HudAccentColor);
            _floorSubLabel.Visible = true;
        }
    }

    private void UpdateSoloRespawnPrompt(GameSimulation simulation)
    {
        if (_soloRespawnContainer == null
            || _soloRespawnPanelStyle == null
            || _soloRespawnPromptLabel == null
            || _soloRespawnSubLabel == null)
        {
            return;
        }

        bool showPrompt = simulation.IsAwaitingSoloContinue;
        _soloRespawnContainer.Visible = showPrompt;
        if (!showPrompt)
        {
            return;
        }

        string respawnBinding = _keybinds != null
            ? _keybinds.GetBindings(BindableAction.Respawn).GetShortSummary()
            : "Space";
        bool hasRespawnBinding = !string.IsNullOrWhiteSpace(respawnBinding)
            && !string.Equals(respawnBinding, "Unbound", StringComparison.OrdinalIgnoreCase);

        _soloRespawnPromptLabel.Text = hasRespawnBinding
            ? $"Press {respawnBinding} to respawn"
            : "Bind Respawn in Keybinds to respawn";

        string declineBinding = _keybinds != null
            ? _keybinds.GetBindings(BindableAction.Pause).GetShortSummary()
            : "Esc";
        if (string.IsNullOrWhiteSpace(declineBinding)
            || string.Equals(declineBinding, "Unbound", StringComparison.OrdinalIgnoreCase))
        {
            declineBinding = "Esc";
        }

        _soloRespawnSubLabel.Text = $"Cost: {simulation.NextSoloContinueCost:N0} pts   •   Press {declineBinding} to end run";

        float pulse = ComputePulse(3.5f);
        _soloRespawnPanelStyle.BorderColor = GoldTrim.Lerp(GoldBright, pulse);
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

    private static string BuildHeroStatusText(
        SimHeroState hero,
        bool isHexed,
        int exitedHeroCount,
        int livingHeroCount,
        string? npcPartyLeaderName)
    {
        if (!hero.IsAlive)
        {
            return string.Empty;
        }

        if (hero.HasReachedExit)
        {
            if (livingHeroCount > 1)
            {
                return !string.IsNullOrEmpty(npcPartyLeaderName)
                    ? $"WAITING AT EXIT ({exitedHeroCount}/{livingHeroCount}) • LEADER: {npcPartyLeaderName.ToUpperInvariant()}"
                    : $"WAITING AT EXIT ({exitedHeroCount}/{livingHeroCount})";
            }

            return "AT EXIT";
        }

        if (exitedHeroCount > 0 && livingHeroCount > 1)
        {
            return $"EXIT WAITING ({exitedHeroCount}/{livingHeroCount})";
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
        StyleBoxFlat box = new()
        {
            BgColor = bgColor,
            CornerRadiusTopLeft = cornerRadius,
            CornerRadiusTopRight = cornerRadius,
            CornerRadiusBottomLeft = cornerRadius,
            CornerRadiusBottomRight = cornerRadius,
        };

        if (borderColor.HasValue && borderWidth > 0)
        {
            box.BorderColor = borderColor.Value;
            box.BorderWidthLeft = borderWidth;
            box.BorderWidthTop = borderWidth;
            box.BorderWidthRight = borderWidth;
            box.BorderWidthBottom = borderWidth;
        }

        return box;
    }
}
