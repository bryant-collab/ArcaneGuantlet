using System;
using System.Collections.Generic;
using ArcaneGuantlet.Audio;
using ArcaneGuantlet.Combat;
using ArcaneGuantlet.Entities;
using ArcaneGuantlet.Levels;
using ArcaneGuantlet.Net;
using ArcaneGuantlet.UI;
using Godot;

namespace ArcaneGuantlet.Core;

/// <summary>High-level UI/gameplay flow state managed by <see cref="GameRoot"/>.</summary>
public enum AppFlowState : byte
{
    MainMenu = 0,
    Lobby = 1,
    Playing = 2,
    GameOver = 3,
    Paused = 4,
}

/// <summary>
/// Root scene controller for Arcane Gauntlet.
/// Hosts the 2.5D dungeon arena, shared camera, hero controllers (slots 0..3),
/// projectile &amp; impact VFX presentation, local input gatherer,
/// and fixed-timestep 60 Hz deterministic simulation.
/// </summary>
public partial class GameRoot : Node3D
{
    public const ulong DefaultSimulationSeed = 1337UL;
    public const int LocalPlayerSlot = 0;
    public const double MaxFrameDelta = 0.25;
    public const int MaxTicksPerFrame = 8;

    private const double FixedDeltaDouble = 1.0 / GameSimulation.TickRate;
    private const float ProjectileBaseHeightY = 0.96f;

    public DungeonRenderer Dungeon { get; private set; } = null!;
    public SharedCamera? Camera { get; private set; }
    public GameSimulation? Simulation { get; private set; }
    public InputGatherer? InputGatherer { get; private set; }
    public EnemyVisualController? EnemyVisuals { get; private set; }
    public AudioManager? Audio { get; private set; }
    public GameHud? Hud { get; private set; }
    public HighScoreStore HighScores { get; } = new();
    public KeybindStore Keybinds { get; } = new();
    public DisplaySettingsStore DisplaySettings { get; } = new();
    public GameplaySettingsStore GameplaySettings { get; } = new();
    public StatBoostStore StatBoosts { get; } = new();
    public HeroAppearanceStore HeroAppearance { get; } = new();
    public MainMenu? MainMenu { get; private set; }
    public LobbyScreen? LobbyScreen { get; private set; }
    public GameOverScreen? GameOverScreen { get; private set; }
    public PauseMenu? PauseMenu { get; private set; }
    public StatBoostShopScreen? StatBoostShopScreen { get; private set; }
    public ENetTransport? Transport { get; private set; }
    public LobbyNetSession? LobbySession { get; private set; }
    public MatchNetSession? MatchSession { get; private set; }
    public AppFlowState FlowState { get; private set; } = AppFlowState.MainMenu;
    public bool IsPauseMenuOpen => PauseMenu is { Visible: true };
    public bool IsStatBoostShopOpen => StatBoostShopScreen is { Visible: true };
    public int ActiveLocalSlot => _activeMatchConfig != null
        ? Math.Clamp(_activeMatchConfig.LocalSlot, 0, GameSimulation.MaxPlayers - 1)
        : LocalPlayerSlot;
    private bool IsOnlineMatch => _activeMatchConfig is { IsOnlineCoop: true } && MatchSession is { IsActive: true };
    private bool IsOnlineClient => IsOnlineMatch && !MatchSession!.IsHost;
    public IReadOnlyList<HeroController?> HeroControllers => _heroControllers;
    public HeroController? LocalHeroController => _heroControllers[ActiveLocalSlot];

    private CanvasLayer? _menuLayer;
    private MatchConfig? _activeMatchConfig;
    private bool _gameOverShownForCurrentRun;
    private bool _soloStatBoostShopOpen;
    private StatBoostMilestoneTier _soloStatBoostShopTiers;
    private bool _milestoneShopPurchasedThisScreen;
    private StatBoostId? _milestoneShopPurchasedBoostId;
    private bool _victoryShopPurchasedThisRun;
    private StatBoostId? _victoryShopPurchasedBoostId;
    private HighScoreEntry? _pendingVictoryScoreEntry;
    private readonly string[] _playerNames = new string[GameSimulation.MaxPlayers];

    private readonly HeroController?[] _heroControllers = new HeroController?[GameSimulation.MaxPlayers];
    private readonly PlayerInput[] _tickInputs = new PlayerInput[GameSimulation.MaxPlayers];
    private readonly NpcTeammateAI _offlineNpcAi = new();
    private readonly List<Vector3> _livingHeroPositions = new(GameSimulation.MaxPlayers);

    public ProjectileVisualController? ProjectileVisuals { get; private set; }
    private Node3D? _turretContainer;
    private Node3D? _pickupContainer;
    private Node3D? _soulStoneContainer;
    private Node3D? _vfxContainer;

    private readonly Dictionary<uint, TurretVisualEntry> _turretVisuals = new(8);
    private readonly HashSet<uint> _activeTurretIds = new(8);
    private readonly List<uint> _staleTurretIds = new(8);

    private readonly Dictionary<uint, PickupVisualEntry> _pickupVisuals = new(32);
    private readonly HashSet<uint> _activePickupIds = new(32);
    private readonly List<uint> _stalePickupIds = new(16);
    private readonly SoulStoneVisualEntry?[] _soulStoneVisuals = new SoulStoneVisualEntry?[GameSimulation.MaxPlayers];

    private const int MaxActiveRootVfxParticles = 140;
    private static readonly StringName ParamProgress = new("progress");
    private readonly List<int> _cachedJoypadIds = new(4);
    private double _joypadCacheRefreshTimer;
    private const string ShockwaveShaderPath = "res://assets/shaders/vfx_shockwave_ring.gdshader";
    private const string ImpactSpriteShaderPath = "res://assets/shaders/vfx_impact_sprite.gdshader";
    private const string SmokePuffShaderPath = "res://assets/shaders/vfx_smoke_puff.gdshader";

    private readonly List<ImpactPuff> _activeImpactPuffs = new(64);
    private readonly List<PotionBurstRing> _activePotionRings = new(12);
    private SphereMesh? _impactPuffMesh;
    private QuadMesh? _vfxQuadMesh;
    private PlaneMesh? _vfxRingPlaneMesh;
    private BoxMesh? _coinGlintMesh;
    private TorusMesh? _potionRingMesh;
    private TorusMesh? _soulStoneRingMesh;
    private CylinderMesh? _turretPedestalMesh;
    private StandardMaterial3D? _turretPedestalMaterial;
    private Shader? _shockwaveShader;
    private Shader? _impactSpriteShader;
    private Shader? _smokePuffShader;
    private uint _vfxCounter;

    private Texture2D? _soulVialTexture;
    private Texture2D? _blackVialTexture;
    private Texture2D? _goldHoardTexture;
    private Texture2D? _roastHaunchTexture;
    private Texture2D? _meadFlaskTexture;
    private Texture2D? _taintedMeadTexture;
    private Texture2D? _boneKeyTexture;
    private Texture2D? _cursedChestTexture;
    private Texture2D? _upgradeIronbarkTexture;
    private Texture2D? _upgradeArcaneTexture;
    private Texture2D? _upgradeOgresTexture;
    private Texture2D? _upgradeQuicksilverTexture;
    private Texture2D? _upgradeBerserkersTexture;
    private Texture2D? _upgradeMulesSatchelTexture;
    private Texture2D? _amuletShadowCloakTexture;
    private Texture2D? _amuletAegisWardTexture;
    private Texture2D? _amuletStenchCharmTexture;
    private Texture2D? _amuletMirrorRuneTexture;
    private Texture2D? _amuletBlinkStoneTexture;
    private Texture2D? _amuletInfernoSigilTexture;
    private Texture2D? _soulAnkhTexture;
    private Texture2D? _soulStoneTexture;

    private double _simAccumulator;
    private DungeonMap? _renderedMap;
    private bool _awaitingInitialDropInSnap;
    private bool _allHeroesDebugActive;
    private bool _debugGodModeEnabled;
    private bool _prevKey1;
    private bool _prevKey2;
    private bool _prevKey3;
    private bool _prevKey4;
    private bool _prevKeyF5;
    private bool _prevKeyF6;
    private bool _prevKeyF7;
    private bool _prevKeyF8;
    private bool _prevKeyF9;
    private bool _prevKeyF10;
    private bool _prevKeyF11;
    private bool _prevKeyF12;
    private bool _prevKeyBracketLeft;
    private bool _prevKeyBracketRight;
    private bool _prevKeyContinueAccept;
    private bool _prevKeyContinueDecline;
    private bool _prevKeyRespawn;
    private bool _prevKeyPause;
    private bool _prevPauseActionDown;

    private sealed class ImpactPuff
    {
        public required MeshInstance3D Mesh { get; init; }
        public StandardMaterial3D? Material { get; init; }
        public ShaderMaterial? ShaderMat { get; init; }
        public Vector3 Velocity { get; set; }
        public Vector3 AngularVelocity { get; init; }
        public float Gravity { get; init; }
        public float Drag { get; init; }
        public float FloorBounce { get; init; }
        public bool UseOrbitHelix { get; init; }
        public Vector2 OrbitCenter { get; init; }
        public float OrbitRadius { get; init; }
        public float OrbitAngle { get; set; }
        public float OrbitAngularSpeed { get; init; }
        public Color BaseColor { get; init; }
        public float Elapsed { get; set; }
        public float Duration { get; init; }
        public float StartScale { get; init; }
        public float EndScale { get; init; }
    }

    private sealed class TurretVisualEntry
    {
        public required Node3D Root { get; init; }
        public required Hero3DActor Actor { get; init; }
        public float BobTime { get; set; }
    }

    private sealed class PickupVisualEntry
    {
        public required BillboardActor Actor { get; init; }
        public float BobTime { get; set; }
    }

    private sealed class SoulStoneVisualEntry
    {
        public required Node3D Root { get; init; }
        public required BillboardActor Actor { get; init; }
        public required MeshInstance3D RingMesh { get; init; }
        public required StandardMaterial3D RingMaterial { get; init; }
        public float PulseTime { get; set; }
    }

    private sealed class PotionBurstRing
    {
        public required MeshInstance3D Mesh { get; init; }
        public StandardMaterial3D? Material { get; init; }
        public ShaderMaterial? ShaderMat { get; init; }
        public Color BaseColor { get; init; }
        public float Elapsed { get; set; }
        public float Duration { get; init; }
        public float StartScale { get; init; }
        public float EndScale { get; init; }
    }

    public override void _Ready()
    {
        Dungeon = new DungeonRenderer { Name = "DungeonRenderer" };
        AddChild(Dungeon);

        ProjectileVisuals = new ProjectileVisualController { Name = "ProjectileVisuals" };
        AddChild(ProjectileVisuals);

        _turretContainer = new Node3D { Name = "ImpTurrets" };
        AddChild(_turretContainer);

        _pickupContainer = new Node3D { Name = "FloorPickups" };
        AddChild(_pickupContainer);

        _soulStoneContainer = new Node3D { Name = "SoulStones" };
        AddChild(_soulStoneContainer);

        EnemyVisuals = new EnemyVisualController { Name = "EnemyVisuals" };
        AddChild(EnemyVisuals);

        _vfxContainer = new Node3D { Name = "CombatVfx" };
        AddChild(_vfxContainer);

        _shockwaveShader = ResourceLoader.Load<Shader>(ShockwaveShaderPath);
        _impactSpriteShader = ResourceLoader.Load<Shader>(ImpactSpriteShaderPath);
        _smokePuffShader = ResourceLoader.Load<Shader>(SmokePuffShaderPath);

        _soulVialTexture = ResourceLoader.Load<Texture2D>("res://assets/sprites/items/soul_vial.png");
        _blackVialTexture = ResourceLoader.Load<Texture2D>("res://assets/sprites/items/black_vial.png");
        _goldHoardTexture = ResourceLoader.Load<Texture2D>("res://assets/sprites/items/gold_hoard.png");
        _roastHaunchTexture = ResourceLoader.Load<Texture2D>("res://assets/sprites/items/roast_haunch.png");
        _meadFlaskTexture = ResourceLoader.Load<Texture2D>("res://assets/sprites/items/mead_flask.png");
        _taintedMeadTexture = ResourceLoader.Load<Texture2D>("res://assets/sprites/items/tainted_mead.png");
        _boneKeyTexture = ResourceLoader.Load<Texture2D>("res://assets/sprites/items/bone_key.png");
        _cursedChestTexture = ResourceLoader.Load<Texture2D>("res://assets/sprites/items/cursed_chest.png");
        _upgradeIronbarkTexture = ResourceLoader.Load<Texture2D>("res://assets/sprites/items/upgrade_ironbark_draught.png");
        _upgradeArcaneTexture = ResourceLoader.Load<Texture2D>("res://assets/sprites/items/upgrade_arcane_draught.png");
        _upgradeOgresTexture = ResourceLoader.Load<Texture2D>("res://assets/sprites/items/upgrade_ogres_draught.png");
        _upgradeQuicksilverTexture = ResourceLoader.Load<Texture2D>("res://assets/sprites/items/upgrade_quicksilver_draught.png");
        _upgradeBerserkersTexture = ResourceLoader.Load<Texture2D>("res://assets/sprites/items/upgrade_berserkers_draught.png");
        _upgradeMulesSatchelTexture = ResourceLoader.Load<Texture2D>("res://assets/sprites/items/upgrade_mules_satchel.png");
        _amuletShadowCloakTexture = ResourceLoader.Load<Texture2D>("res://assets/sprites/items/amulet_shadow_cloak.png");
        _amuletAegisWardTexture = ResourceLoader.Load<Texture2D>("res://assets/sprites/items/amulet_aegis_ward.png");
        _amuletStenchCharmTexture = ResourceLoader.Load<Texture2D>("res://assets/sprites/items/amulet_stench_charm.png");
        _amuletMirrorRuneTexture = ResourceLoader.Load<Texture2D>("res://assets/sprites/items/amulet_mirror_rune.png");
        _amuletBlinkStoneTexture = ResourceLoader.Load<Texture2D>("res://assets/sprites/items/amulet_blink_stone.png");
        _amuletInfernoSigilTexture = ResourceLoader.Load<Texture2D>("res://assets/sprites/items/amulet_inferno_sigil.png");
        _soulAnkhTexture = ResourceLoader.Load<Texture2D>("res://assets/sprites/items/soul_ankh.png");
        _soulStoneTexture = ResourceLoader.Load<Texture2D>("res://assets/sprites/items/soul_stone.png");

        Simulation = new GameSimulation(DefaultSimulationSeed, new Rect2(-10.0f, -10.0f, 20.0f, 20.0f));
        SimHeroState p1State = Simulation.SpawnHero(
            LocalPlayerSlot,
            Vector2.Zero,
            HeroClass.Grokk);

        DungeonMap floor1 = Simulation.LoadFloor(1, preserveHeroState: true);
        Dungeon.BuildFromMap(floor1);
        _renderedMap = floor1;

        for (int slot = 0; slot < GameSimulation.MaxPlayers; slot++)
        {
            HeroClass initialClass = slot == LocalPlayerSlot ? p1State.HeroClass : (HeroClass)slot;
            var controller = new HeroController();
            AddChild(controller);
            controller.Initialize(slot, initialClass);
            controller.Visible = Simulation.Heroes[slot].IsActive;
            _heroControllers[slot] = controller;
        }

        _heroControllers[LocalPlayerSlot]?.SyncFromSimulation(p1State, alpha: 1.0f, delta: 0.0f);

        Keybinds.Load();
        DisplaySettings.Load();
        DisplaySettings.ApplyToWindow();
        DisplaySettings.MultiplayerNameplatesChanged += SyncHeroNameplates;
        GameplaySettings.Load();
        HeroAppearance.Load();
        InputGatherer = new InputGatherer(Keybinds);

        Camera = new SharedCamera
        {
            Name = "SharedCamera",
            RoomBounds = Simulation.PlayableBounds,
            Current = true,
        };
        AddChild(Camera);

        _livingHeroPositions.Clear();
        _livingHeroPositions.Add(new Vector3(p1State.Position.X, 0.0f, p1State.Position.Y));
        Camera.SetFollowTargets(_livingHeroPositions);
        Camera.SnapToTarget();

        HighScores.Load();

        Audio = new AudioManager { Name = "AudioManager" };
        AddChild(Audio);

        Hud = InstantiateSceneOrDefault<GameHud>("res://scenes/UI/GameHud.tscn");
        Hud.Name = "GameHud";
        Hud.Visible = false;
        AddChild(Hud);
        Hud.SetKeybindStore(Keybinds);

        AimAssistOverlay aimAssist = new() { Name = "AimAssistOverlay" };
        aimAssist.Initialize(this, DisplaySettings);
        AddChild(aimAssist);

        _menuLayer = new CanvasLayer { Name = "MenuLayer", Layer = 20 };
        AddChild(_menuLayer);

        MainMenu = InstantiateSceneOrDefault<MainMenu>("res://scenes/UI/MainMenu.tscn");
        MainMenu.Name = "MainMenu";
        _menuLayer.AddChild(MainMenu);
        MainMenu.SetKeybindStore(Keybinds);
        MainMenu.SetDisplaySettingsStore(DisplaySettings);
        MainMenu.SetGameplaySettingsStore(GameplaySettings);
        MainMenu.SetHeroAppearanceStore(HeroAppearance);

        LobbyScreen = InstantiateSceneOrDefault<LobbyScreen>("res://scenes/UI/LobbyScreen.tscn");
        LobbyScreen.Name = "LobbyScreen";
        LobbyScreen.Visible = false;
        _menuLayer.AddChild(LobbyScreen);
        LobbyScreen.SetHeroAppearanceStore(HeroAppearance);

        GameOverScreen = InstantiateSceneOrDefault<GameOverScreen>("res://scenes/UI/GameOverScreen.tscn");
        GameOverScreen.Name = "GameOverScreen";
        GameOverScreen.Visible = false;
        _menuLayer.AddChild(GameOverScreen);

        PauseMenu = InstantiateSceneOrDefault<PauseMenu>("res://scenes/UI/PauseMenu.tscn");
        PauseMenu.Name = "PauseMenu";
        PauseMenu.Visible = false;
        _menuLayer.AddChild(PauseMenu);
        PauseMenu.SetDisplaySettingsStore(DisplaySettings);

        StatBoosts.Load();
        StatBoostShopScreen = new StatBoostShopScreen
        {
            Name = "StatBoostShopScreen",
            Visible = false,
        };
        _menuLayer.AddChild(StatBoostShopScreen);

        Transport = new ENetTransport();
        LobbySession = new LobbyNetSession(Transport);
        LobbySession.LocalMultiplayerStatBoosts.CopyFrom(StatBoosts.Multiplayer);
        LobbySession.LobbyStateChanged += OnLobbyNetworkStateChanged;
        LobbySession.UpnpCompleted += OnLobbyUpnpCompleted;
        LobbySession.StatusChanged += OnLobbyStatusChanged;
        LobbySession.MatchStarting += StartMatchFromConfig;
        LobbySession.DropInMatchJoined += OnDropInMatchJoined;
        LobbySession.Disconnected += OnLobbyDisconnected;

        MatchSession = new MatchNetSession(Transport, LobbySession);
        MatchSession.RemoteSimEventsReceived += OnRemoteSimEventsReceived;
        MatchSession.FloorTransitionReceived += OnRemoteFloorTransitionReceived;
        MatchSession.RosterUpdated += OnMatchRosterUpdated;
        MatchSession.PauseBetweenFloorsChanged += OnPauseBetweenFloorsChanged;
        MatchSession.MatchOverReceived += OnRemoteMatchOverReceived;
        MatchSession.StatBoostShopStateChanged += OnOnlineStatBoostShopStateChanged;
        MatchSession.StatBoostPurchaseResultReceived += OnOnlineStatBoostPurchaseResultReceived;
        MatchSession.HostDisconnected += OnHostDisconnected;

        MainMenu.StartMatchRequested += StartMatchFromConfig;
        MainMenu.DebugJumpToLevelRequested += OnMainMenuDebugJumpToLevelRequested;
        MainMenu.DebugGodModeToggled += SetDebugGodMode;
        MainMenu.StartSoloRequested += OnMainMenuStartSoloRequested;
        MainMenu.OpenLobbyRequested += OpenCoopLobby;
        MainMenu.QuitRequested += OnQuitRequested;

        LobbyScreen.StartMatchRequested += OnLobbyStartMatchRequested;
        LobbyScreen.BackRequested += ShowMainMenu;
        LobbyScreen.ModeChanged += OnLobbyModeChanged;
        LobbyScreen.JoinByCodeRequested += OnLobbyJoinByCodeRequested;
        LobbyScreen.LocalPlayerChanged += OnLobbyLocalPlayerChanged;
        LobbyScreen.FriendlyFireChanged += OnLobbyFriendlyFireChanged;
        LobbyScreen.DifficultyChanged += OnLobbyDifficultyChanged;
        LobbyScreen.AddNpcRequested += OnLobbyAddNpcRequested;
        LobbyScreen.RemoveNpcRequested += OnLobbyRemoveNpcRequested;
        LobbyScreen.CycleNpcHeroRequested += OnLobbyCycleNpcHeroRequested;

        GameOverScreen.PlayAgainRequested += RestartCurrentMatch;
        GameOverScreen.ReturnToTitleRequested += ShowMainMenu;
        GameOverScreen.ContinueEndlessRequested += ContinueEndlessFromVictoryScreen;
        GameOverScreen.HeroStatBoostsRequested += OpenLevel20VictoryStatBoostShop;

        StatBoostShopScreen.PurchaseRequested += OnStatBoostPurchaseRequested;
        StatBoostShopScreen.ContinueOrReadyRequested += OnStatBoostShopContinueOrReadyRequested;
        StatBoostShopScreen.HostForceContinueRequested += OnStatBoostShopHostForceContinueRequested;

        PauseMenu.ResumeRequested += OnPauseResumeRequested;
        PauseMenu.MainMenuRequested += OnPauseMainMenuRequested;
        PauseMenu.DebugJumpToLevelRequested += OnPauseDebugJumpToLevelRequested;
        PauseMenu.DebugGodModeToggled += SetDebugGodMode;

        ShowMainMenu();
    }

    public override void _ExitTree()
    {
        DisplaySettings.MultiplayerNameplatesChanged -= SyncHeroNameplates;
        if (MatchSession != null)
        {
            MatchSession.RemoteSimEventsReceived -= OnRemoteSimEventsReceived;
            MatchSession.FloorTransitionReceived -= OnRemoteFloorTransitionReceived;
            MatchSession.RosterUpdated -= OnMatchRosterUpdated;
            MatchSession.PauseBetweenFloorsChanged -= OnPauseBetweenFloorsChanged;
            MatchSession.MatchOverReceived -= OnRemoteMatchOverReceived;
            MatchSession.StatBoostShopStateChanged -= OnOnlineStatBoostShopStateChanged;
            MatchSession.StatBoostPurchaseResultReceived -= OnOnlineStatBoostPurchaseResultReceived;
            MatchSession.HostDisconnected -= OnHostDisconnected;
            MatchSession.Dispose();
            MatchSession = null;
        }

        if (LobbySession != null)
        {
            LobbySession.LobbyStateChanged -= OnLobbyNetworkStateChanged;
            LobbySession.UpnpCompleted -= OnLobbyUpnpCompleted;
            LobbySession.StatusChanged -= OnLobbyStatusChanged;
            LobbySession.MatchStarting -= StartMatchFromConfig;
            LobbySession.DropInMatchJoined -= OnDropInMatchJoined;
            LobbySession.Disconnected -= OnLobbyDisconnected;
            LobbySession.Dispose();
            LobbySession = null;
        }

        Transport?.Dispose();
        Transport = null;
    }

    public override void _Process(double delta)
    {
        LobbySession?.Poll();

        if (Simulation == null || InputGatherer == null || Camera == null)
        {
            return;
        }

        RefreshJoypadCacheIfNeeded(delta);
        bool pauseActionDown = IsPauseActionDown();
        bool pauseActionJustPressed = pauseActionDown && !_prevPauseActionDown;
        _prevPauseActionDown = pauseActionDown;

        if (FlowState == AppFlowState.Paused)
        {
            if (pauseActionJustPressed)
            {
                if (PauseMenu is { IsOptionsOpen: true })
                {
                    PauseMenu.CloseOptions();
                }
                else
                {
                    ResumeSinglePlayer();
                }
            }

            return;
        }

        if (FlowState != AppFlowState.Playing)
        {
            if (FlowState == AppFlowState.GameOver && IsOnlineMatch && MatchSession!.IsHost)
            {
                MatchSession.StepHostMaintenance((float)Math.Clamp(delta, 0.0, MaxFrameDelta));
                HandleOnlineBetweenFloorsPauseHotkey();
            }

            return;
        }

        if (pauseActionJustPressed)
        {
            if (IsOnlineMatch)
            {
                if (IsPauseMenuOpen)
                {
                    if (PauseMenu is { IsOptionsOpen: true })
                    {
                        PauseMenu.CloseOptions();
                    }
                    else
                    {
                        CloseMultiplayerMenu();
                    }
                }
                else if (!Simulation.IsCampaignVictoryPromptActive
                    && !Simulation.IsRunOver
                    && !Simulation.IsRunVictoryComplete
                    && !(MatchSession?.IsStatBoostShopOpen ?? false))
                {
                    OpenMultiplayerMenu();
                }
            }
            else if (!Simulation.IsAwaitingSoloContinue
                && !Simulation.IsCampaignVictoryPromptActive
                && !Simulation.IsRunOver
                && !Simulation.IsRunVictoryComplete
                && !_soloStatBoostShopOpen
                && !(MatchSession?.IsStatBoostShopOpen ?? false))
            {
                PauseSinglePlayer();
                return;
            }
        }

        int localSlot = ActiveLocalSlot;
        if (_soloStatBoostShopOpen)
        {
            InputGatherer.ConsumeLatchedEdges();
            Hud?.SyncFromSimulation(Simulation, localSlot, Math.Clamp(delta, 0.0, MaxFrameDelta));
            Audio?.UpdateFromSimulation(Simulation, localSlot, Math.Clamp(delta, 0.0, MaxFrameDelta));
            return;
        }
        DropTargetKind hoveredDropTarget = Hud?.GetHoveredDropTarget() ?? DropTargetKind.Auto;
        InputGatherer.PollFrameInputs(GetViewport(), hoveredDropTarget);
        HandleDebugHotkeys();

        double clampedDelta = Math.Clamp(delta, 0.0, MaxFrameDelta);
        _simAccumulator += clampedDelta;

        if (IsOnlineClient)
        {
            ProcessOnlineClientFrame(localSlot, clampedDelta);
            return;
        }

        int ticksRun = 0;
        while (_simAccumulator >= FixedDeltaDouble && ticksRun < MaxTicksPerFrame)
        {
            Array.Clear(_tickInputs, 0, _tickInputs.Length);

            SimHeroState localHero = Simulation.Heroes[localSlot];
            PlayerInput localInput = PlayerInput.Empty;
            if (localHero.IsInPlay
                && !IsPauseMenuOpen
                && !Simulation.IsAwaitingSoloContinue
                && !Simulation.IsRunOver
                && !Simulation.IsCampaignVictoryPromptActive
                && !Simulation.IsRunVictoryComplete
                && !(MatchSession?.IsStatBoostShopOpen ?? false))
            {
                Vector3 heroWorldPos = new(localHero.Position.X, 0.0f, localHero.Position.Y);
                localInput = InputGatherer.SampleForTick(
                    Camera,
                    heroWorldPos,
                    consumeLatchedEdges: true);
                _tickInputs[localSlot] = localInput;
            }
            else
            {
                InputGatherer.ConsumeLatchedEdges();
            }

            if (IsOnlineMatch)
            {
                MatchSession!.StepHostTick(localInput);
            }
            else
            {
                if (_activeMatchConfig != null)
                {
                    for (int slot = 0; slot < GameSimulation.MaxPlayers; slot++)
                    {
                        if (slot == localSlot)
                        {
                            continue;
                        }

                        PlayerSlotConfig slotCfg = _activeMatchConfig.Slots[slot];
                        if (slotCfg.Occupied && slotCfg.IsNpc)
                        {
                            _tickInputs[slot] = _offlineNpcAi.ComputeInput(Simulation, slot, _activeMatchConfig.Slots);
                        }
                    }
                }

                Simulation.Step(_tickInputs);
                if (Simulation.TryConsumePendingMilestoneShop(out StatBoostMilestoneTier soloTiers, out int soloMilestoneFloor))
                {
                    ConsumeSimulationEvents();
                    OpenSoloStatBoostShop(soloTiers, soloMilestoneFloor);
                    _simAccumulator = 0.0;
                    break;
                }
            }

            ConsumeSimulationEvents();

            _simAccumulator -= FixedDeltaDouble;
            ticksRun++;
        }

        if (ticksRun == MaxTicksPerFrame && _simAccumulator >= FixedDeltaDouble)
        {
            _simAccumulator %= FixedDeltaDouble;
        }

        float alpha = Mathf.Clamp((float)(_simAccumulator / FixedDeltaDouble), 0.0f, 1.0f);
        float dt = (float)clampedDelta;

        _livingHeroPositions.Clear();
        int npcLeaderSlot = Simulation.HasActiveNpcPartyLeader ? Simulation.NpcPartyLeaderSlot : -1;
        for (int i = 0; i < Simulation.Heroes.Count; i++)
        {
            SimHeroState slotHero = Simulation.Heroes[i];
            HeroController? controller = _heroControllers[i];
            controller?.SyncFromSimulation(slotHero, alpha, dt);

            if (slotHero.IsInPlay && (npcLeaderSlot < 0 || i == npcLeaderSlot))
            {
                Vector2 interpPos = slotHero.PrevPosition.Lerp(slotHero.Position, alpha);
                _livingHeroPositions.Add(new Vector3(interpPos.X, 0.0f, interpPos.Y));
            }
        }

        EnemyVisuals?.SyncFromSimulation(Simulation, alpha, dt);
        SyncProjectileVisuals(alpha, dt);
        SyncImpTurretVisuals(dt);
        SyncFloorPickupVisuals(dt);
        SyncSoulStoneVisuals(dt);
        UpdateImpactPuffs(dt);
        UpdatePotionBurstRings(dt);

        if (_livingHeroPositions.Count > 0)
        {
            Camera.SetFollowTargets(_livingHeroPositions);
        }

        Dungeon.SyncFloorHazards(Simulation.FloorHazards);
        Dungeon.UpdateExitProgress(Simulation.ExitedHeroCount, Simulation.LivingHeroCount);
        Dungeon.UpdateWallTransparency(Camera, Simulation, alpha, dt);

        Hud?.SyncFromSimulation(Simulation, localSlot, clampedDelta);
        Audio?.UpdateFromSimulation(Simulation, localSlot, clampedDelta);

        if (!_gameOverShownForCurrentRun
            && (Simulation.IsRunOver || Simulation.IsCampaignVictoryPromptActive || Simulation.IsRunVictoryComplete))
        {
            ShowGameOverOrVictory(
                isVictory: !Simulation.IsRunOver,
                canContinueEndless: Simulation.IsCampaignVictoryPromptActive);
        }
    }

    private static T InstantiateSceneOrDefault<T>(string scenePath) where T : Node, new()
    {
        if (ResourceLoader.Exists(scenePath))
        {
            PackedScene? packed = ResourceLoader.Load<PackedScene>(scenePath);
            if (packed != null && packed.Instantiate() is T instance)
            {
                return instance;
            }
        }

        return new T();
    }

    public void ShowMainMenu()
    {
        ShowMainMenuWithNotice(noticeMessage: null, isError: false);
    }

    public void ShowMainMenuWithNotice(string? noticeMessage, bool isError = false)
    {
        CommitPendingVictoryScoreIfNeeded();
        MatchSession?.EndMatch(sendGracefulLeave: true);
        LobbySession?.LeaveLobby(disconnectTransport: true);
        FlowState = AppFlowState.MainMenu;
        _prevPauseActionDown = IsPauseActionDown();
        if (Hud != null) Hud.Visible = false;
        if (LobbyScreen != null) LobbyScreen.Visible = false;
        if (GameOverScreen != null) GameOverScreen.Visible = false;
        if (PauseMenu != null) PauseMenu.Visible = false;
        if (StatBoostShopScreen != null) StatBoostShopScreen.CloseShop();
        _soloStatBoostShopOpen = false;
        _soloStatBoostShopTiers = StatBoostMilestoneTier.None;
        if (MainMenu != null)
        {
            MainMenu.RefreshHighScores(HighScores);
            MainMenu.ShowMainPanel();
            if (!string.IsNullOrWhiteSpace(noticeMessage))
            {
                MainMenu.ShowNotice(noticeMessage, isError);
            }
            else
            {
                MainMenu.ClearNotice();
            }

            MainMenu.Visible = true;
        }

        Audio?.PlayMusic(MusicTrack.Title);
    }

    private void OnMainMenuStartSoloRequested()
    {
        Audio?.PlaySfx(SfxId.UiClick);
        if (MainMenu != null && !MainMenu.UseInlineSoloSetup)
        {
            FlowState = AppFlowState.Lobby;
            MainMenu.Visible = false;
            if (Hud != null) Hud.Visible = false;
            if (GameOverScreen != null) GameOverScreen.Visible = false;
            if (PauseMenu != null) PauseMenu.Visible = false;
            if (LobbyScreen != null)
            {
                LobbyScreen.ConfigureForMode(isOnlineCoop: false, isHost: true);
                LobbyScreen.SetDifficulty(GameplaySettings.Difficulty, GameplaySettings.CustomSpawnRate);
                LobbyScreen.Visible = true;
            }
        }
    }

    public void OpenCoopLobby()
    {
        Audio?.PlaySfx(SfxId.UiClick);
        FlowState = AppFlowState.Lobby;
        if (Hud != null) Hud.Visible = false;
        if (MainMenu != null) MainMenu.Visible = false;
        if (GameOverScreen != null) GameOverScreen.Visible = false;
        if (PauseMenu != null) PauseMenu.Visible = false;
        if (StatBoostShopScreen != null) StatBoostShopScreen.CloseShop();
        _soloStatBoostShopOpen = false;
        _soloStatBoostShopTiers = StatBoostMilestoneTier.None;
        if (LobbyScreen != null)
        {
            LobbyScreen.ConfigureForMode(isOnlineCoop: true, isHost: true);
            LobbyScreen.SetDifficulty(GameplaySettings.Difficulty, GameplaySettings.CustomSpawnRate);
            LobbyScreen.Visible = true;
        }

        StartOnlineHostLobby();
        Audio?.PlayMusic(MusicTrack.Title);
    }

    private void StartOnlineHostLobby()
    {
        if (LobbySession == null || LobbyScreen == null)
        {
            return;
        }

        StatBoosts.Load();
        LobbySession.LocalMultiplayerStatBoosts.CopyFrom(StatBoosts.Multiplayer);
        MatchConfig current = LobbyScreen.BuildMatchConfig();
        PlayerSlotConfig local = current.LocalPlayer;
        if (!LobbySession.StartHostLobby(
                hostDisplayName: local.DisplayName,
                hostHero: local.HeroClass,
                friendlyFireEnabled: current.FriendlyFireEnabled,
                port: MatchConfig.DefaultPort,
                out string error,
                difficulty: current.Difficulty,
                customSpawnRate: current.CustomSpawnRate,
                hostClothingColors: local.ClothingColors))
        {
            LobbyScreen.SetHostServerReady(false);
            LobbyScreen.SetHostFallbackInfo(
                joinCodeOrDirectIp: "SERVER ERROR",
                hintText: error,
                upnpSucceeded: false);
            return;
        }

        LobbyScreen.SetHostServerReady(true);
        LobbyScreen.SetHostFallbackInfo(
            joinCodeOrDirectIp: "OPENING...",
            hintText: $"UDP Port {MatchConfig.DefaultPort} open • Discovering UPnP gateway...",
            upnpSucceeded: true);
    }

    private void OnLobbyModeChanged(bool isHost)
    {
        Audio?.PlaySfx(SfxId.UiClick);
        if (isHost)
        {
            LobbyScreen?.SetDifficulty(GameplaySettings.Difficulty, GameplaySettings.CustomSpawnRate);
            StartOnlineHostLobby();
        }
        else
        {
            LobbySession?.LeaveLobby(disconnectTransport: true);
            LobbyScreen?.SetConnectionStatus("Enter a host join code or direct IP to join.", isError: false);
        }
    }

    private void OnLobbyJoinByCodeRequested(string joinCodeOrAddress)
    {
        if (LobbySession == null || LobbyScreen == null)
        {
            return;
        }

        Audio?.PlaySfx(SfxId.UiClick);
        StatBoosts.Load();
        LobbySession.LocalMultiplayerStatBoosts.CopyFrom(StatBoosts.Multiplayer);
        MatchConfig current = LobbyScreen.BuildMatchConfig();
        PlayerSlotConfig local = current.LocalPlayer;
        LobbySession.JoinLobby(joinCodeOrAddress, local.DisplayName, local.HeroClass, out _, local.ClothingColors);
    }

    private void OnLobbyLocalPlayerChanged(string displayName, HeroClass heroClass, bool ready, HeroClothingColors clothingColors)
    {
        if (LobbySession is { IsActive: true })
        {
            LobbySession.UpdateLocalPlayer(displayName, heroClass, ready, clothingColors);
        }
    }

    private void OnLobbyFriendlyFireChanged(bool enabled)
    {
        if (LobbySession is { IsActive: true, IsHost: true })
        {
            LobbySession.SetFriendlyFire(enabled);
        }
    }

    private void OnLobbyDifficultyChanged(GameDifficulty difficulty, float customSpawnRate)
    {
        GameplaySettings.SetCustomSpawnRate(customSpawnRate);
        GameplaySettings.SetDifficulty(difficulty);
        if (LobbySession is { IsActive: true, IsHost: true })
        {
            LobbySession.SetDifficulty(difficulty, customSpawnRate);
        }
    }

    private void OnLobbyAddNpcRequested(int slotIndex)
    {
        if (LobbySession is { IsActive: true, IsHost: true } && LobbySession.TryAddNpcTeammate(slotIndex))
        {
            Audio?.PlaySfx(SfxId.UiClick);
        }
    }

    private void OnLobbyRemoveNpcRequested(int slotIndex)
    {
        if (LobbySession is { IsActive: true, IsHost: true } && LobbySession.TryRemoveNpcTeammate(slotIndex))
        {
            Audio?.PlaySfx(SfxId.UiClick);
        }
    }

    private void OnLobbyCycleNpcHeroRequested(int slotIndex)
    {
        if (LobbySession is { IsActive: true, IsHost: true } && LobbySession.TryCycleNpcHero(slotIndex))
        {
            Audio?.PlaySfx(SfxId.UiClick);
        }
    }

    private void OnLobbyStartMatchRequested(MatchConfig config)
    {
        if (config.IsOnlineCoop)
        {
            if (config.IsHost && LobbySession is { IsActive: true, IsHost: true })
            {
                if (!LobbySession.TryStartMatch(out _, out string error))
                {
                    LobbyScreen?.SetHostFallbackInfo(
                        joinCodeOrDirectIp: config.JoinCode,
                        hintText: error,
                        upnpSucceeded: false);
                }
            }
            else
            {
                LobbyScreen?.SetHostServerReady(false);
                LobbyScreen?.SetHostFallbackInfo(
                    joinCodeOrDirectIp: "SERVER ERROR",
                    hintText: "Host server is not active. Switch tabs or reopen the lobby to retry.",
                    upnpSucceeded: false);
            }

            return;
        }

        StartMatchFromConfig(config);
    }

    private void OnLobbyNetworkStateChanged(MatchConfig synced)
    {
        LobbyScreen?.ApplyNetworkState(synced);
    }

    private void OnLobbyUpnpCompleted(UpnpMappingResult result)
    {
        if (LobbyScreen == null)
        {
            return;
        }

        if (result.Succeeded)
        {
            string backupAddress = !string.IsNullOrWhiteSpace(result.ExternalIp)
                ? $"{result.ExternalIp}:{result.Port}"
                : string.Empty;
            LobbyScreen.SetHostFallbackInfo(
                result.JoinCode,
                result.FallbackHint,
                upnpSucceeded: true,
                backupAddress: backupAddress);
        }
        else
        {
            LobbyScreen.SetHostFallbackInfo(
                $"{result.LocalIp}:{result.Port}",
                result.FallbackHint,
                upnpSucceeded: false);
        }
    }

    private void OnLobbyStatusChanged(string statusText, bool isError)
    {
        LobbyScreen?.SetConnectionStatus(statusText, isError);
    }

    private void OnLobbyDisconnected(string reason)
    {
        LobbyScreen?.ResetToDisconnectedClientState();
        LobbyScreen?.SetConnectionStatus(reason, isError: true);
    }

    public void StartMatchFromConfig(MatchConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        Audio?.PlaySfx(SfxId.UiConfirm);
        MatchSession?.EndMatch(sendGracefulLeave: false);
        _activeMatchConfig = config.Clone();
        _offlineNpcAi.Reset();
        _simAccumulator = 0.0;
        _gameOverShownForCurrentRun = false;
        _milestoneShopPurchasedThisScreen = false;
        _milestoneShopPurchasedBoostId = null;
        _victoryShopPurchasedThisRun = false;
        _victoryShopPurchasedBoostId = null;
        _pendingVictoryScoreEntry = null;
        _awaitingInitialDropInSnap = false;
        _allHeroesDebugActive = false;

        ClearDynamicVisuals();
        Hud?.ResetSessionState();
        Audio?.ResetSessionState();

        ulong seed = _activeMatchConfig.Seed != 0UL
            ? _activeMatchConfig.Seed
            : MatchConfig.GenerateRandomSeed();

        Simulation = new GameSimulation(seed, new Rect2(-10.0f, -10.0f, 20.0f, 20.0f))
        {
            FriendlyFireEnabled = _activeMatchConfig.FriendlyFireEnabled,
            Difficulty = _activeMatchConfig.Difficulty,
            CustomSpawnRate = _activeMatchConfig.CustomSpawnRate,
        };

        StatBoosts.Load();
        int localSlot = ActiveLocalSlot;
        bool spawnedAny = false;
        for (int slot = 0; slot < GameSimulation.MaxPlayers; slot++)
        {
            PlayerSlotConfig slotCfg = _activeMatchConfig.Slots[slot];
            if (slotCfg.Occupied)
            {
                Simulation.SpawnHero(slot, Vector2.Zero, slotCfg.HeroClass, isNpc: slotCfg.IsNpc);
                if (!slotCfg.IsNpc)
                {
                    StatBoostLoadout boostsToApply = _activeMatchConfig.IsOnlineCoop
                        ? slotCfg.StatBoosts
                        : (slot == localSlot ? StatBoosts.Solo : new StatBoostLoadout());
                    if (_activeMatchConfig.IsOnlineCoop && slot == localSlot)
                    {
                        boostsToApply = StatBoosts.Multiplayer;
                        slotCfg.StatBoosts.CopyFrom(StatBoosts.Multiplayer);
                    }

                    Simulation.SetHeroStatBoosts(slot, boostsToApply, refillHealthToNewMax: true);
                }

                _playerNames[slot] = MatchConfig.SanitizeDisplayName(slotCfg.DisplayName);
                spawnedAny = true;
            }
            else
            {
                _playerNames[slot] = string.Empty;
            }
        }

        if (!spawnedAny)
        {
            HeroClass fallbackClass = _activeMatchConfig.Slots[localSlot].HeroClass;
            Simulation.SpawnHero(localSlot, Vector2.Zero, fallbackClass);
            Simulation.SetHeroStatBoosts(
                localSlot,
                _activeMatchConfig.IsOnlineCoop ? StatBoosts.Multiplayer : StatBoosts.Solo,
                refillHealthToNewMax: true);
            _playerNames[localSlot] = MatchConfig.SanitizeDisplayName(_activeMatchConfig.Slots[localSlot].DisplayName);
        }

        bool isOnlineClient = _activeMatchConfig.IsOnlineCoop && !_activeMatchConfig.IsHost;
        DungeonMap floor1;
        if (isOnlineClient)
        {
            floor1 = DungeonGenerator.GenerateFloor(seed, 1);
            Simulation.LoadClientDungeonMap(floor1);
        }
        else
        {
            floor1 = Simulation.LoadFloor(1, preserveHeroState: true);
        }

        Simulation.SetDebugGodMode(OS.IsDebugBuild() && !_activeMatchConfig.IsOnlineCoop && _debugGodModeEnabled);

        _renderedMap = null;
        ApplyLoadedFloorVisuals(floor1);

        if (_activeMatchConfig.IsOnlineCoop && MatchSession != null)
        {
            MatchSession.BeginMatch(_activeMatchConfig, Simulation);
        }

        _livingHeroPositions.Clear();
        int npcLeaderSlot = Simulation.HasActiveNpcPartyLeader ? Simulation.NpcPartyLeaderSlot : -1;
        for (int slot = 0; slot < GameSimulation.MaxPlayers; slot++)
        {
            SimHeroState hero = Simulation.Heroes[slot];
            HeroController? controller = _heroControllers[slot];
            if (controller != null)
            {
                PlayerSlotConfig slotCfg = _activeMatchConfig.Slots[slot];
                controller.SetClothingColors(slotCfg.Occupied ? slotCfg.ClothingColors : HeroClothingColors.Default);
                controller.Visible = hero.IsActive;
                controller.SyncFromSimulation(hero, alpha: 1.0f, delta: 0.0f);
            }

            if (hero.IsInPlay && (npcLeaderSlot < 0 || slot == npcLeaderSlot))
            {
                _livingHeroPositions.Add(new Vector3(hero.Position.X, 0.0f, hero.Position.Y));
            }
        }

        if (Camera != null && _livingHeroPositions.Count > 0)
        {
            Camera.SetFollowTargets(_livingHeroPositions);
            Camera.SnapToTarget();
        }

        InputGatherer?.ConsumeLatchedEdges();

        if (MainMenu != null) MainMenu.Visible = false;
        if (LobbyScreen != null) LobbyScreen.Visible = false;
        if (GameOverScreen != null) GameOverScreen.Visible = false;
        if (PauseMenu != null) PauseMenu.Visible = false;
        if (StatBoostShopScreen != null) StatBoostShopScreen.CloseShop();
        _soloStatBoostShopOpen = false;
        _soloStatBoostShopTiers = StatBoostMilestoneTier.None;
        if (Hud != null)
        {
            Hud.SetPlayerNames(_playerNames);
            Hud.Visible = true;
            Hud.SyncFromSimulation(Simulation, localSlot, 0.0);
        }
        SyncHeroNameplates();

        FlowState = AppFlowState.Playing;
        _prevPauseActionDown = IsPauseActionDown();
        Audio?.UpdateFromSimulation(Simulation, localSlot, 0.0);
    }

    public void PauseSinglePlayer()
    {
        if (FlowState != AppFlowState.Playing || IsOnlineMatch)
        {
            return;
        }

        FlowState = AppFlowState.Paused;
        _simAccumulator = 0.0;
        InputGatherer?.ConsumeLatchedEdges();
        Audio?.PlaySfx(SfxId.UiClick);
        PauseMenu?.ShowPauseMenu(
            Keybinds.GetBindings(BindableAction.Pause).GetShortSummary(),
            isGamePaused: true,
            currentLevel: Simulation?.CurrentFloor ?? 1);
    }

    public void ResumeSinglePlayer()
    {
        if (FlowState != AppFlowState.Paused)
        {
            return;
        }

        if (PauseMenu != null) PauseMenu.Visible = false;
        _simAccumulator = 0.0;
        InputGatherer?.ConsumeLatchedEdges();
        _prevPauseActionDown = IsPauseActionDown();
        FlowState = AppFlowState.Playing;
        Audio?.PlaySfx(SfxId.UiClick);
    }

    public void OpenMultiplayerMenu()
    {
        if (FlowState != AppFlowState.Playing || !IsOnlineMatch || IsPauseMenuOpen)
        {
            return;
        }

        InputGatherer?.ConsumeLatchedEdges();
        Audio?.PlaySfx(SfxId.UiClick);
        PauseMenu?.ShowPauseMenu(
            Keybinds.GetBindings(BindableAction.Pause).GetShortSummary(),
            isGamePaused: false);
    }

    public void CloseMultiplayerMenu()
    {
        if (!IsPauseMenuOpen)
        {
            return;
        }

        if (PauseMenu != null) PauseMenu.Visible = false;
        InputGatherer?.ConsumeLatchedEdges();
        _prevPauseActionDown = IsPauseActionDown();
        Audio?.PlaySfx(SfxId.UiClick);
    }

    private void OnPauseResumeRequested()
    {
        if (FlowState == AppFlowState.Paused)
        {
            ResumeSinglePlayer();
        }
        else if (IsPauseMenuOpen)
        {
            CloseMultiplayerMenu();
        }
    }

    private void OnPauseDebugJumpToLevelRequested(int targetFloor)
    {
        if (!OS.IsDebugBuild() || Simulation == null || IsOnlineMatch)
        {
            return;
        }

        JumpToDebugFloor(targetFloor);
        ResumeSinglePlayer();
    }

    private void SetDebugGodMode(bool enabled)
    {
        if (!OS.IsDebugBuild())
        {
            return;
        }

        _debugGodModeEnabled = enabled;
        MainMenu?.SetDebugGodMode(enabled);
        PauseMenu?.SetDebugGodMode(enabled);

        if (Simulation != null && !IsOnlineMatch)
        {
            Simulation.SetDebugGodMode(enabled);
            Hud?.SyncFromSimulation(Simulation, ActiveLocalSlot, 0.0);
        }
    }

    private void OnMainMenuDebugJumpToLevelRequested(MatchConfig config, int targetFloor)
    {
        if (!OS.IsDebugBuild())
        {
            return;
        }

        StartMatchFromConfig(config);
        if (targetFloor > 1)
        {
            JumpToDebugFloor(targetFloor);
        }
    }

    private void JumpToDebugFloor(int targetFloor)
    {
        if (Simulation == null)
        {
            return;
        }

        int clampedFloor = Math.Max(1, targetFloor);
        DungeonMap map = Simulation.LoadFloor(clampedFloor, preserveHeroState: true);
        ApplyLoadedFloorVisuals(map);
        ConsumeSimulationEvents();
        Hud?.SyncFromSimulation(Simulation, ActiveLocalSlot, 0.0);
    }

    private void OnPauseMainMenuRequested()
    {
        Audio?.PlaySfx(SfxId.UiClick);
        ShowMainMenu();
    }

    private void RefreshJoypadCacheIfNeeded(double delta)
    {
        _joypadCacheRefreshTimer -= delta;
        if (_joypadCacheRefreshTimer > 0.0)
        {
            return;
        }

        _joypadCacheRefreshTimer = 1.0;
        _cachedJoypadIds.Clear();
        Godot.Collections.Array<int> joypads = Input.GetConnectedJoypads();
        for (int i = 0; i < joypads.Count; i++)
        {
            _cachedJoypadIds.Add(joypads[i]);
        }
    }

    private bool IsPauseActionDown()
    {
        if (Keybinds.IsActionPressed(BindableAction.Pause))
        {
            return true;
        }

        for (int i = 0; i < _cachedJoypadIds.Count; i++)
        {
            if (Input.IsJoyButtonPressed(_cachedJoypadIds[i], JoyButton.Start))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsRespawnActionDown()
    {
        if (Keybinds.IsActionPressed(BindableAction.Respawn))
        {
            return true;
        }

        for (int i = 0; i < _cachedJoypadIds.Count; i++)
        {
            if (Input.IsJoyButtonPressed(_cachedJoypadIds[i], JoyButton.A))
            {
                return true;
            }
        }

        return false;
    }

    private void RestartCurrentMatch()
    {
        if (IsOnlineMatch)
        {
            // Online matches return to Title/Lobby cleanly rather than resetting solo-style with stale peers.
            ShowMainMenu();
            return;
        }

        CommitPendingVictoryScoreIfNeeded();
        MatchConfig next = _activeMatchConfig != null
            ? _activeMatchConfig.Clone()
            : MatchConfig.CreateSolo(MatchConfig.DefaultPlayerName, HeroClass.Grokk, difficulty: GameplaySettings.Difficulty, customSpawnRate: GameplaySettings.CustomSpawnRate);
        next.Seed = MatchConfig.GenerateRandomSeed();
        StartMatchFromConfig(next);
    }

    private void ContinueEndlessFromVictoryScreen()
    {
        if (Simulation == null)
        {
            ShowMainMenu();
            return;
        }

        Audio?.PlaySfx(SfxId.UiConfirm);
        _pendingVictoryScoreEntry = null;
        if (Simulation.TryContinueEndlessLoop())
        {
            InputGatherer?.ConsumeLatchedEdges();
            ConsumeSimulationEvents();
            if (IsOnlineMatch && MatchSession!.IsHost)
            {
                MatchSession.NotifyHostEndlessLoopContinued();
            }

            if (Simulation.CurrentMap != null)
            {
                ApplyLoadedFloorVisuals(Simulation.CurrentMap);
            }

            _gameOverShownForCurrentRun = false;
            if (GameOverScreen != null) GameOverScreen.Visible = false;
            if (Hud != null) Hud.Visible = true;
            FlowState = AppFlowState.Playing;
            Audio?.UpdateFromSimulation(Simulation, ActiveLocalSlot, 0.0);
        }
        else
        {
            ShowMainMenu();
        }
    }

    private void ShowGameOverOrVictory(bool isVictory, bool canContinueEndless, bool? deferScoreOverride = null)
    {
        if (Simulation == null)
        {
            return;
        }

        _gameOverShownForCurrentRun = true;
        FlowState = AppFlowState.GameOver;
        if (PauseMenu != null) PauseMenu.Visible = false;

        int localSlot = ActiveLocalSlot;
        SimHeroState localHero = Simulation.Heroes[localSlot];
        string displayName = !string.IsNullOrWhiteSpace(_playerNames[localSlot])
            ? _playerNames[localSlot]
            : MatchConfig.DefaultPlayerName;

        bool deferScoreUntilRunEnds = deferScoreOverride ?? (isVictory && canContinueEndless);
        _pendingVictoryScoreEntry = deferScoreUntilRunEnds
            ? HighScoreEntry.Create(displayName, localHero.HeroClass, Simulation.CurrentFloor, localHero.Score, victory: true)
            : null;

        if (GameOverScreen != null)
        {
            GameOverScreen.ShowResult(
                playerName: displayName,
                heroClass: localHero.HeroClass,
                floorReached: Simulation.CurrentFloor,
                finalScore: localHero.Score,
                isVictory: isVictory,
                canContinueEndless: canContinueEndless,
                highScoreStore: HighScores,
                recordScore: !deferScoreUntilRunEnds,
                allowPlayAgain: !IsOnlineMatch);
        }

        Audio?.PlayMusic(MusicTrack.Title);

        if (isVictory)
        {
            OpenLevel20VictoryStatBoostShop();
        }
    }

    private void OpenSoloStatBoostShop(StatBoostMilestoneTier tiers, int floorNumber)
    {
        if (Simulation == null || StatBoostShopScreen == null || tiers == StatBoostMilestoneTier.None)
        {
            return;
        }

        int localSlot = ActiveLocalSlot;
        SimHeroState hero = Simulation.Heroes[localSlot];
        _soloStatBoostShopOpen = true;
        _soloStatBoostShopTiers = tiers;
        _milestoneShopPurchasedThisScreen = false;
        _milestoneShopPurchasedBoostId = null;

        Audio?.PlaySfx(SfxId.UiConfirm);
        StatBoostShopScreen.OpenShop(
            tiers: tiers,
            floorNumber: floorNumber,
            heroClass: hero.HeroClass,
            playerName: _playerNames[localSlot],
            availableScore: hero.Score,
            loadout: hero.StatBoosts,
            isMultiplayer: false,
            isHost: true,
            isPostVictoryModal: false,
            hasPurchasedOnThisScreen: false);
    }

    private void OpenLevel20VictoryStatBoostShop()
    {
        if (Simulation == null || StatBoostShopScreen == null)
        {
            return;
        }

        int localSlot = ActiveLocalSlot;
        SimHeroState hero = Simulation.Heroes[localSlot];
        bool isMultiplayer = _activeMatchConfig?.IsOnlineCoop ?? false;
        bool isHost = _activeMatchConfig?.IsHost ?? true;

        StatBoostShopScreen.OpenShop(
            tiers: StatBoostMilestoneTier.Level20,
            floorNumber: Simulation.CurrentFloor,
            heroClass: hero.HeroClass,
            playerName: _playerNames[localSlot],
            availableScore: hero.Score,
            loadout: hero.StatBoosts,
            isMultiplayer: isMultiplayer,
            isHost: isHost,
            isPostVictoryModal: true,
            hasPurchasedOnThisScreen: _victoryShopPurchasedThisRun,
            purchasedBoostId: _victoryShopPurchasedBoostId);
    }

    private void OnOnlineStatBoostShopStateChanged(StatBoostShopStateInfo info)
    {
        if (Simulation == null || StatBoostShopScreen == null)
        {
            return;
        }

        if (!info.IsOpen)
        {
            _milestoneShopPurchasedThisScreen = false;
            _milestoneShopPurchasedBoostId = null;
            StatBoostShopScreen.CloseShop();
            return;
        }

        int localSlot = ActiveLocalSlot;
        SimHeroState hero = Simulation.Heroes[localSlot];
        bool isLocalReady = (info.ReadySlotMask & (1 << localSlot)) != 0;
        int readyCount = CountBits(info.ReadySlotMask);
        int activeHumanCount = Math.Max(1, CountBits(info.ActiveHumanMask));

        if (!StatBoostShopScreen.Visible || StatBoostShopScreen.IsPostVictoryModal)
        {
            if (PauseMenu != null) PauseMenu.Visible = false;
            _milestoneShopPurchasedThisScreen = false;
            _milestoneShopPurchasedBoostId = null;
            Audio?.PlaySfx(SfxId.UiConfirm);
            StatBoostShopScreen.OpenShop(
                tiers: info.Tiers,
                floorNumber: info.FloorNumber,
                heroClass: hero.HeroClass,
                playerName: _playerNames[localSlot],
                availableScore: hero.Score,
                loadout: hero.StatBoosts,
                isMultiplayer: true,
                isHost: MatchSession?.IsHost ?? false,
                isPostVictoryModal: false,
                readyCount: readyCount,
                activeHumanCount: activeHumanCount,
                isLocalReady: isLocalReady,
                hasPurchasedOnThisScreen: false);
        }
        else
        {
            StatBoostShopScreen.UpdateShopState(
                availableScore: hero.Score,
                loadout: hero.StatBoosts,
                readyCount: readyCount,
                activeHumanCount: activeHumanCount,
                isLocalReady: isLocalReady,
                hasPurchasedOnThisScreen: _milestoneShopPurchasedThisScreen,
                purchasedBoostId: _milestoneShopPurchasedBoostId);
        }
    }

    private void OnOnlineStatBoostPurchaseResultReceived(StatBoostPurchaseResultInfo result)
    {
        if (Simulation == null)
        {
            return;
        }

        int localSlot = ActiveLocalSlot;
        if (result.Slot != localSlot)
        {
            return;
        }

        if (result.Success)
        {
            bool isVictoryModal = StatBoostShopScreen?.IsPostVictoryModal ?? false;
            if (isVictoryModal)
            {
                _victoryShopPurchasedThisRun = true;
                _victoryShopPurchasedBoostId = result.BoostId;
            }
            else
            {
                _milestoneShopPurchasedThisScreen = true;
                _milestoneShopPurchasedBoostId = result.BoostId;
            }

            StatBoosts.RecordPurchase(isMultiplayer: true, result.BoostId, result.NewRank);
            LobbySession?.LocalMultiplayerStatBoosts.CopyFrom(StatBoosts.Multiplayer);
            Audio?.PlaySfx(SfxId.UiConfirm);

            StatBoostDefinition def = StatBoostCatalog.Get(result.BoostId);
            SimHeroState hero = Simulation.Heroes[localSlot];
            StatBoostShopScreen?.SetFeedback(
                $"Purchased {def.Name} Rank {result.NewRank} — saved to Multiplayer profile! (1 per screen)",
                isError: false);

            int readyCount = MatchSession != null ? CountBits(MatchSession.StatBoostShopReadyMask) : 0;
            int activeHumanCount = MatchSession != null ? Math.Max(1, CountBits(MatchSession.StatBoostShopActiveHumanMask)) : 1;
            bool isLocalReady = MatchSession != null && (MatchSession.StatBoostShopReadyMask & (1 << localSlot)) != 0;
            StatBoostShopScreen?.UpdateShopState(
                hero.Score,
                hero.StatBoosts,
                readyCount,
                activeHumanCount,
                isLocalReady,
                hasPurchasedOnThisScreen: true,
                purchasedBoostId: result.BoostId);
            GameOverScreen?.UpdateDisplayedScore(hero.Score);
            if (_pendingVictoryScoreEntry != null)
            {
                _pendingVictoryScoreEntry = _pendingVictoryScoreEntry with { Score = hero.Score };
            }
        }
        else
        {
            Audio?.PlaySfx(SfxId.UiClick);
            StatBoostShopScreen?.SetFeedback(result.Message, isError: true);
        }
    }

    private void OnStatBoostPurchaseRequested(StatBoostId boostId)
    {
        if (Simulation == null || StatBoostShopScreen == null)
        {
            return;
        }

        bool isVictoryModal = StatBoostShopScreen.IsPostVictoryModal;
        bool alreadyPurchased = isVictoryModal
            ? _victoryShopPurchasedThisRun
            : _milestoneShopPurchasedThisScreen;
        if (alreadyPurchased)
        {
            Audio?.PlaySfx(SfxId.UiClick);
            StatBoostShopScreen.SetFeedback("Only 1 stat boost purchase is allowed per milestone screen.", isError: true);
            return;
        }

        if (IsOnlineMatch && MatchSession != null)
        {
            MatchSession.RequestStatBoostPurchase(boostId);
            return;
        }

        int localSlot = ActiveLocalSlot;
        StatBoostMilestoneTier allowedTiers = isVictoryModal
            ? StatBoostMilestoneTier.Level20
            : _soloStatBoostShopTiers;

        if (Simulation.TryPurchaseStatBoost(
            localSlot,
            boostId,
            allowedTiers,
            out int newRank,
            out _,
            out int remainingScore,
            out string error))
        {
            if (isVictoryModal)
            {
                _victoryShopPurchasedThisRun = true;
                _victoryShopPurchasedBoostId = boostId;
            }
            else
            {
                _milestoneShopPurchasedThisScreen = true;
                _milestoneShopPurchasedBoostId = boostId;
            }

            StatBoosts.RecordPurchase(isMultiplayer: false, boostId, newRank);
            Audio?.PlaySfx(SfxId.UiConfirm);

            StatBoostDefinition def = StatBoostCatalog.Get(boostId);
            SimHeroState hero = Simulation.Heroes[localSlot];
            StatBoostShopScreen.SetFeedback(
                $"Purchased {def.Name} Rank {newRank} — saved to Solo profile! (1 per screen)",
                isError: false);
            StatBoostShopScreen.UpdateShopState(
                remainingScore,
                hero.StatBoosts,
                hasPurchasedOnThisScreen: true,
                purchasedBoostId: boostId);
            GameOverScreen?.UpdateDisplayedScore(remainingScore);
            if (_pendingVictoryScoreEntry != null)
            {
                _pendingVictoryScoreEntry = _pendingVictoryScoreEntry with { Score = remainingScore };
            }
        }
        else
        {
            Audio?.PlaySfx(SfxId.UiClick);
            StatBoostShopScreen.SetFeedback(error, isError: true);
        }
    }

    private void OnStatBoostShopContinueOrReadyRequested()
    {
        if (StatBoostShopScreen == null)
        {
            return;
        }

        Audio?.PlaySfx(SfxId.UiClick);
        if (StatBoostShopScreen.IsPostVictoryModal)
        {
            StatBoostShopScreen.CloseShop();
            return;
        }

        if (IsOnlineMatch && MatchSession != null)
        {
            MatchSession.SetLocalStatBoostShopReady(!StatBoostShopScreen.IsLocalReady);
            return;
        }

        _soloStatBoostShopOpen = false;
        _soloStatBoostShopTiers = StatBoostMilestoneTier.None;
        StatBoostShopScreen.CloseShop();
    }

    private void OnStatBoostShopHostForceContinueRequested()
    {
        if (IsOnlineMatch && MatchSession is { IsHost: true })
        {
            Audio?.PlaySfx(SfxId.UiConfirm);
            MatchSession.CloseStatBoostShop();
        }
    }

    private static int CountBits(byte mask)
    {
        int count = 0;
        for (int i = 0; i < 8; i++)
        {
            if ((mask & (1 << i)) != 0)
            {
                count++;
            }
        }

        return count;
    }

    private void CommitPendingVictoryScoreIfNeeded()
    {
        if (_pendingVictoryScoreEntry == null)
        {
            return;
        }

        HighScores.Load();
        HighScores.AddScore(_pendingVictoryScoreEntry);
        _pendingVictoryScoreEntry = null;
    }

    private void OnQuitRequested()
    {
        Audio?.PlaySfx(SfxId.UiClick);
        GetTree().Quit();
    }

    private void ClearDynamicVisuals()
    {
        EnemyVisuals?.ClearAllVisuals();
        ProjectileVisuals?.ClearAll();

        foreach (TurretVisualEntry entry in _turretVisuals.Values)
        {
            entry.Root.QueueFree();
        }
        _turretVisuals.Clear();

        foreach (PickupVisualEntry entry in _pickupVisuals.Values)
        {
            entry.Actor.QueueFree();
        }
        _pickupVisuals.Clear();

        for (int i = 0; i < _soulStoneVisuals.Length; i++)
        {
            if (_soulStoneVisuals[i] != null)
            {
                _soulStoneVisuals[i]!.Root.QueueFree();
                _soulStoneVisuals[i] = null;
            }
        }

        for (int i = 0; i < _activeImpactPuffs.Count; i++)
        {
            _activeImpactPuffs[i].Mesh.QueueFree();
        }
        _activeImpactPuffs.Clear();

        for (int i = 0; i < _activePotionRings.Count; i++)
        {
            _activePotionRings[i].Mesh.QueueFree();
        }
        _activePotionRings.Clear();
    }

    private void HandleDebugHotkeys()
    {
        if (Simulation == null)
        {
            return;
        }

        if (IsOnlineMatch)
        {
            HandleOnlineBetweenFloorsPauseHotkey();
            return;
        }

        _prevKeyPause = Input.IsKeyPressed(Key.P);

        bool key1 = Input.IsKeyPressed(Key.Key1);
        bool key2 = Input.IsKeyPressed(Key.Key2);
        bool key3 = Input.IsKeyPressed(Key.Key3);
        bool key4 = Input.IsKeyPressed(Key.Key4);
        bool keyF5 = Input.IsKeyPressed(Key.F5);
        bool keyF6 = Input.IsKeyPressed(Key.F6);
        bool keyF7 = Input.IsKeyPressed(Key.F7);
        bool keyF8 = Input.IsKeyPressed(Key.F8);
        bool keyF9 = Input.IsKeyPressed(Key.F9);
        bool keyF10 = Input.IsKeyPressed(Key.F10);
        bool keyF11 = Input.IsKeyPressed(Key.F11);
        bool keyF12 = Input.IsKeyPressed(Key.F12);
        bool keyBracketLeft = Input.IsKeyPressed(Key.Bracketleft);
        bool keyBracketRight = Input.IsKeyPressed(Key.Bracketright);
        bool keyRespawn = IsRespawnActionDown();
        bool keyContinueAccept = Input.IsKeyPressed(Key.Enter) || Input.IsKeyPressed(Key.KpEnter) || Input.IsKeyPressed(Key.Space);
        bool keyContinueDecline = Keybinds.IsActionPressed(BindableAction.Pause) || Input.IsKeyPressed(Key.Escape);

        if (Simulation.IsAwaitingSoloContinue)
        {
            if (keyRespawn && !_prevKeyRespawn)
            {
                if (Simulation.TryAcceptSoloContinue())
                {
                    InputGatherer?.ConsumeLatchedEdges();
                    ConsumeSimulationEvents();
                }
            }
            else if (keyContinueDecline && !_prevKeyContinueDecline)
            {
                Simulation.DeclineSoloContinue();
                ConsumeSimulationEvents();
            }
        }
        else if (Simulation.IsCampaignVictoryPromptActive)
        {
            if (keyContinueAccept && !_prevKeyContinueAccept)
            {
                if (Simulation.TryContinueEndlessLoop())
                {
                    InputGatherer?.ConsumeLatchedEdges();
                    ConsumeSimulationEvents();
                    if (Simulation.CurrentMap != null)
                    {
                        ApplyLoadedFloorVisuals(Simulation.CurrentMap);
                    }
                }
            }
            else if (keyContinueDecline && !_prevKeyContinueDecline)
            {
                if (Simulation.FinishCampaignVictory())
                {
                    InputGatherer?.ConsumeLatchedEdges();
                    GD.Print("[ArcaneGuantlet] CAMPAIGN VICTORY! Run completed after Floor 20.");
                }
            }
        }

        int localSlot = ActiveLocalSlot;
        SimHeroState localHero = Simulation.Heroes[localSlot];
        bool canSwitchClass = localHero.IsInPlay
            && !Simulation.IsAwaitingSoloContinue
            && !Simulation.IsRunOver
            && !Simulation.IsCampaignVictoryPromptActive
            && !Simulation.IsRunVictoryComplete;

        if (canSwitchClass)
        {
            if (key1 && !_prevKey1)
            {
                Simulation.SetHeroClass(localSlot, HeroClass.Grokk);
            }
            else if (key2 && !_prevKey2)
            {
                Simulation.SetHeroClass(localSlot, HeroClass.Vesper);
            }
            else if (key3 && !_prevKey3)
            {
                Simulation.SetHeroClass(localSlot, HeroClass.Malachar);
            }
            else if (key4 && !_prevKey4)
            {
                Simulation.SetHeroClass(localSlot, HeroClass.Nyx);
            }
        }

        if (keyF5 && !_prevKeyF5)
        {
            ToggleAllHeroesDebug();
        }

        if (keyF6 && !_prevKeyF6)
        {
            SpawnDebugPickupCluster();
        }

        if (keyF7 && !_prevKeyF7)
        {
            Simulation.GrantPotion(LocalPlayerSlot, 1);
        }

        if (keyF8 && !_prevKeyF8)
        {
            SpawnDebugGeneratorWave();
        }

        if (keyF9 && !_prevKeyF9)
        {
            SpawnDebugExtraEnemiesWave();
        }

        if (keyF10 && !_prevKeyF10)
        {
            SpawnDebugBoneDragonBoss();
        }

        if (keyF11 && !_prevKeyF11)
        {
            SpawnDebugUpgradesAndAmuletsGrid();
        }

        if (keyF12 && !_prevKeyF12)
        {
            Simulation.ApplyDamageToHero(LocalPlayerSlot, 1000, ignoreArmor: true, sourceSlot: -1);
            ConsumeSimulationEvents();
        }

        if (keyBracketRight && !_prevKeyBracketRight)
        {
            DungeonMap nextMap = Simulation.LoadFloor(Simulation.CurrentFloor + 1, preserveHeroState: true);
            ApplyLoadedFloorVisuals(nextMap);
        }
        else if (keyBracketLeft && !_prevKeyBracketLeft)
        {
            if (Simulation.CurrentFloor > 1)
            {
                DungeonMap prevMap = Simulation.LoadFloor(Simulation.CurrentFloor - 1, preserveHeroState: true);
                ApplyLoadedFloorVisuals(prevMap);
            }
        }

        _prevKey1 = key1;
        _prevKey2 = key2;
        _prevKey3 = key3;
        _prevKey4 = key4;
        _prevKeyF5 = keyF5;
        _prevKeyF6 = keyF6;
        _prevKeyF7 = keyF7;
        _prevKeyF8 = keyF8;
        _prevKeyF9 = keyF9;
        _prevKeyF10 = keyF10;
        _prevKeyF11 = keyF11;
        _prevKeyF12 = keyF12;
        _prevKeyBracketLeft = keyBracketLeft;
        _prevKeyBracketRight = keyBracketRight;
        _prevKeyContinueAccept = keyContinueAccept;
        _prevKeyContinueDecline = keyContinueDecline;
        _prevKeyRespawn = keyRespawn;
    }

    private void SpawnDebugPickupCluster()
    {
        if (Simulation == null)
        {
            return;
        }

        SimHeroState localHero = Simulation.Heroes[LocalPlayerSlot];
        Vector2 anchor = localHero.IsActive ? localHero.Position : Vector2.Zero;
        Vector2 forward = localHero.AimDirection.LengthSquared() > 0.001f
            ? localHero.AimDirection.Normalized()
            : Vector2.Right;
        float baseAngle = MathF.Atan2(forward.Y, forward.X);

        FloorPickupKind[] kinds =
        [
            FloorPickupKind.RoastHaunch,
            FloorPickupKind.MeadFlask,
            FloorPickupKind.TaintedMead,
            FloorPickupKind.BoneKey,
            FloorPickupKind.GoldHoard,
            FloorPickupKind.CursedChest,
            FloorPickupKind.SoulVial,
            FloorPickupKind.BlackVial,
        ];

        const float arcRadius = 4.2f;
        const float arcSpanRad = 1.85f;
        for (int i = 0; i < kinds.Length; i++)
        {
            float t = kinds.Length > 1 ? (float)i / (kinds.Length - 1) : 0.5f;
            float angle = baseAngle + Mathf.Lerp(-arcSpanRad * 0.5f, arcSpanRad * 0.5f, t);
            Vector2 pos = anchor + new Vector2(MathF.Cos(angle) * arcRadius, MathF.Sin(angle) * arcRadius);
            Simulation.SpawnFloorPickup(kinds[i], pos);
        }
    }

    private void SpawnDebugGeneratorWave()
    {
        if (Simulation == null)
        {
            return;
        }

        // Spawn all 6 core generators with a Tier 3/2/1 mix around the arena for immediate testing.
        Simulation.SpawnGenerator(GeneratorKind.BonePile, tier: 1, new Vector2(4.6f, -4.0f));
        Simulation.SpawnGenerator(GeneratorKind.HauntedCrypt, tier: 2, new Vector2(6.2f, -0.8f));
        Simulation.SpawnGenerator(GeneratorKind.HellPortal, tier: 3, new Vector2(5.0f, 3.6f));
        Simulation.SpawnGenerator(GeneratorKind.GoblinHut, tier: 2, new Vector2(-5.4f, -4.2f));
        Simulation.SpawnGenerator(GeneratorKind.RitualCircle, tier: 1, new Vector2(0.0f, -4.6f));
        Simulation.SpawnGenerator(GeneratorKind.BlackObelisk, tier: 3, new Vector2(0.2f, 4.4f));
    }

    private void SpawnDebugExtraEnemiesWave()
    {
        if (Simulation == null)
        {
            return;
        }

        // Spawn all 5 generator-less extra enemies around the arena for immediate testing.
        Simulation.SpawnEnemy(EnemyKind.KoboldPickpocket, tier: 1, new Vector2(5.2f, -3.4f));
        Simulation.SpawnEnemy(EnemyKind.BloodLeech, tier: 1, new Vector2(4.6f, 2.8f));
        Simulation.SpawnEnemy(EnemyKind.CursedHex, tier: 1, new Vector2(0.6f, -3.8f));
        Simulation.SpawnEnemy(EnemyKind.CultArchmage, tier: 1, new Vector2(6.0f, 0.0f));
        Simulation.SpawnEnemy(EnemyKind.CorrosiveSlime, tier: 1, new Vector2(0.0f, 3.6f));
    }

    private void SpawnDebugBoneDragonBoss()
    {
        if (Simulation == null)
        {
            return;
        }

        Simulation.SpawnEnemy(EnemyKind.BoneDragon, tier: 1, new Vector2(5.2f, 0.0f));
    }

    private void SpawnDebugUpgradesAndAmuletsGrid()
    {
        if (Simulation == null)
        {
            return;
        }

        FloorPickupKind[] upgrades =
        [
            FloorPickupKind.UpgradeIronbarkDraught,
            FloorPickupKind.UpgradeArcaneDraught,
            FloorPickupKind.UpgradeOgresDraught,
            FloorPickupKind.UpgradeQuicksilverDraught,
            FloorPickupKind.UpgradeBerserkersDraught,
            FloorPickupKind.UpgradeMulesSatchel,
        ];

        FloorPickupKind[] amulets =
        [
            FloorPickupKind.AmuletShadowCloak,
            FloorPickupKind.AmuletAegisWard,
            FloorPickupKind.AmuletStenchCharm,
            FloorPickupKind.AmuletMirrorRune,
            FloorPickupKind.AmuletBlinkStone,
            FloorPickupKind.AmuletInfernoSigil,
        ];

        for (int i = 0; i < upgrades.Length; i++)
        {
            float x = -5.0f + i * 2.0f;
            Simulation.SpawnFloorPickup(upgrades[i], new Vector2(x, -3.0f));
        }

        for (int i = 0; i < amulets.Length; i++)
        {
            float x = -5.0f + i * 2.0f;
            Simulation.SpawnFloorPickup(amulets[i], new Vector2(x, 3.0f));
        }

        Simulation.SpawnFloorPickup(FloorPickupKind.SoulAnkh, new Vector2(0.0f, 0.0f));
    }

    private void ToggleAllHeroesDebug()
    {
        if (Simulation == null)
        {
            return;
        }

        _allHeroesDebugActive = !_allHeroesDebugActive;
        if (_allHeroesDebugActive)
        {
            DungeonMap? map = Simulation.CurrentMap;
            Vector2 p1Anchor = Simulation.Heroes[LocalPlayerSlot].IsActive
                ? Simulation.Heroes[LocalPlayerSlot].Position
                : (map != null ? map.HeroSpawns[LocalPlayerSlot] : Vector2.Zero);

            Vector2[] fallbackOffsets =
            [
                Vector2.Zero,
                new Vector2(1.4f, 0.0f),
                new Vector2(0.0f, 1.4f),
                new Vector2(1.4f, 1.4f),
            ];

            if (!Simulation.Heroes[LocalPlayerSlot].IsActive)
            {
                Vector2 p1Spawn = map != null ? map.HeroSpawns[LocalPlayerSlot] : new Vector2(-4.2f, 0.8f);
                Simulation.SpawnHero(LocalPlayerSlot, p1Spawn, HeroClass.Grokk);
                p1Anchor = Simulation.Heroes[LocalPlayerSlot].Position;
            }

            HeroClass localClass = Simulation.Heroes[LocalPlayerSlot].HeroClass;
            int nextSlot = 1;
            for (int c = 0; c < GameSimulation.MaxPlayers && nextSlot < GameSimulation.MaxPlayers; c++)
            {
                HeroClass candidate = (HeroClass)c;
                if (candidate == localClass)
                {
                    continue;
                }

                float radius = HeroData.GetProfile(candidate).CollisionRadius;
                Vector2 spawnPos = map != null
                    ? map.HeroSpawns[nextSlot]
                    : p1Anchor + fallbackOffsets[nextSlot];
                if (map != null && !map.IsWalkableWorldPosition(spawnPos, radius))
                {
                    spawnPos = map.FindNearestWalkablePosition(p1Anchor + fallbackOffsets[nextSlot], radius);
                }

                Simulation.SpawnHero(nextSlot, spawnPos, candidate);
                nextSlot++;
            }
        }
        else
        {
            for (int slot = 1; slot < GameSimulation.MaxPlayers; slot++)
            {
                Simulation.DespawnHero(slot);
            }
        }

        SyncHeroNameplates();
    }

    private void ApplyLoadedFloorVisuals(DungeonMap map)
    {
        if (ReferenceEquals(_renderedMap, map))
        {
            return;
        }

        _renderedMap = map;
        Dungeon.BuildFromMap(map);
        if (Simulation == null || Camera == null)
        {
            return;
        }

        Camera.RoomBounds = Simulation.PlayableBounds;
        _livingHeroPositions.Clear();
        int npcLeaderSlot = Simulation.HasActiveNpcPartyLeader ? Simulation.NpcPartyLeaderSlot : -1;
        for (int h = 0; h < Simulation.Heroes.Count; h++)
        {
            SimHeroState hero = Simulation.Heroes[h];
            if (hero.IsInPlay && (npcLeaderSlot < 0 || h == npcLeaderSlot))
            {
                _livingHeroPositions.Add(new Vector3(hero.Position.X, 0.0f, hero.Position.Y));
            }
        }

        if (_livingHeroPositions.Count > 0)
        {
            Camera.SetFollowTargets(_livingHeroPositions);
        }

        Camera.SnapToTarget();
    }

    private void HandleOnlineBetweenFloorsPauseHotkey()
    {
        bool keyPause = Input.IsKeyPressed(Key.P);
        if (Simulation != null
            && IsOnlineMatch
            && MatchSession!.IsHost
            && (Simulation.IsCampaignVictoryPromptActive || MatchSession.IsPausedBetweenFloors)
            && keyPause
            && !_prevKeyPause)
        {
            MatchSession.TrySetPauseBetweenFloors(!MatchSession.IsPausedBetweenFloors);
        }

        _prevKeyPause = keyPause;
    }

    private void ProcessOnlineClientFrame(int localSlot, double clampedDelta)
    {
        if (Simulation == null || InputGatherer == null || Camera == null || MatchSession == null)
        {
            return;
        }

        int ticksRun = 0;
        while (_simAccumulator >= FixedDeltaDouble && ticksRun < MaxTicksPerFrame)
        {
            SimHeroState localHero = Simulation.Heroes[localSlot];
            PlayerInput localInput = PlayerInput.Empty;
            if (localHero.IsInPlay
                && !IsPauseMenuOpen
                && !MatchSession.IsPausedBetweenFloors
                && !MatchSession.IsStatBoostShopOpen
                && !Simulation.IsRunOver
                && !Simulation.IsCampaignVictoryPromptActive
                && !Simulation.IsRunVictoryComplete)
            {
                Vector2 predPos = MatchSession.Predictor.IsInitialized
                    ? MatchSession.Predictor.PredictedPosition
                    : localHero.Position;
                Vector3 heroWorldPos = new(predPos.X, 0.0f, predPos.Y);
                localInput = InputGatherer.SampleForTick(
                    Camera,
                    heroWorldPos,
                    consumeLatchedEdges: true);
            }
            else
            {
                InputGatherer.ConsumeLatchedEdges();
            }

            MatchSession.StepClientTick(localInput);
            _simAccumulator -= FixedDeltaDouble;
            ticksRun++;
        }

        if (ticksRun == MaxTicksPerFrame && _simAccumulator >= FixedDeltaDouble)
        {
            _simAccumulator %= FixedDeltaDouble;
        }

        float alpha = Mathf.Clamp((float)(_simAccumulator / FixedDeltaDouble), 0.0f, 1.0f);
        float dt = (float)clampedDelta;

        MatchSession.Predictor.DecayVisualError(dt);

        if (MatchSession.TrySampleClientSnapshot(out WorldSnapshot sampled))
        {
            // Safety net: if a snapshot references a different floor/treasure room than our loaded map, rebuild it.
            if (Simulation.CurrentMap == null
                || Simulation.CurrentMap.FloorNumber != sampled.FloorNumber
                || Simulation.CurrentMap.IsTreasureRoom != sampled.IsTreasureRoom)
            {
                DungeonMap syncedMap = sampled.IsTreasureRoom
                    ? DungeonGenerator.GenerateTreasureRoom(Simulation.RunSeed, sampled.FloorNumber)
                    : DungeonGenerator.GenerateFloor(Simulation.RunSeed, sampled.FloorNumber);
                Simulation.LoadClientDungeonMap(
                    syncedMap,
                    treasureReturnFloor: sampled.FloorNumber + 1,
                    treasureTimer: sampled.TreasureTimer,
                    mutations: sampled.DungeonMutations);
                ClearDynamicVisuals();
                ApplyLoadedFloorVisuals(syncedMap);
                Dungeon.SyncMutationsFromMap(syncedMap);

                HeroSnapshot localSnap = sampled.Heroes[localSlot];
                Vector2 resetPos = localSnap.IsOccupied ? localSnap.Position : syncedMap.HeroSpawns[localSlot];
                MatchSession.Predictor.Reset(resetPos, localSnap.AimDirection);
            }

            Vector2? predictedPos = MatchSession.Predictor.IsInitialized
                ? MatchSession.Predictor.GetSmoothedRenderPosition(alpha)
                : null;
            bool dungeonMutated = Simulation.ApplyClientSnapshot(
                snapshot: sampled,
                localSlot: localSlot,
                predictedLocalPos: predictedPos,
                predictedLocalAim: MatchSession.Predictor.IsInitialized ? MatchSession.Predictor.PredictedAimDirection : null,
                predictedWalkTime: MatchSession.Predictor.IsInitialized ? MatchSession.Predictor.PredictedWalkTime : null,
                predictedIsMoving: MatchSession.Predictor.IsInitialized ? MatchSession.Predictor.PredictedIsMoving : null);

            if (dungeonMutated && Simulation.CurrentMap != null)
            {
                Dungeon.SyncMutationsFromMap(Simulation.CurrentMap);
            }

            if (_awaitingInitialDropInSnap)
            {
                _awaitingInitialDropInSnap = false;
                HeroSnapshot localSnap = sampled.Heroes[localSlot];
                if (localSnap.IsOccupied)
                {
                    MatchSession.Predictor.Reset(localSnap.Position, localSnap.AimDirection);
                    Simulation.ApplyClientSnapshot(
                        snapshot: sampled,
                        localSlot: localSlot,
                        predictedLocalPos: localSnap.Position,
                        predictedLocalAim: localSnap.AimDirection);
                }

                _livingHeroPositions.Clear();
                int snapNpcLeaderSlot = Simulation.HasActiveNpcPartyLeader ? Simulation.NpcPartyLeaderSlot : -1;
                for (int i = 0; i < Simulation.Heroes.Count; i++)
                {
                    SimHeroState h = Simulation.Heroes[i];
                    if (h.IsInPlay && (snapNpcLeaderSlot < 0 || i == snapNpcLeaderSlot))
                    {
                        _livingHeroPositions.Add(new Vector3(h.Position.X, 0.0f, h.Position.Y));
                    }
                }

                if (_livingHeroPositions.Count > 0)
                {
                    Camera.SetFollowTargets(_livingHeroPositions);
                    Camera.SnapToTarget();
                }
            }
        }

        _livingHeroPositions.Clear();
        int clientNpcLeaderSlot = Simulation.HasActiveNpcPartyLeader ? Simulation.NpcPartyLeaderSlot : -1;
        for (int i = 0; i < Simulation.Heroes.Count; i++)
        {
            SimHeroState slotHero = Simulation.Heroes[i];
            HeroController? controller = _heroControllers[i];
            controller?.SyncFromSimulation(slotHero, alpha: 1.0f, dt);

            if (slotHero.IsInPlay && (clientNpcLeaderSlot < 0 || i == clientNpcLeaderSlot))
            {
                _livingHeroPositions.Add(new Vector3(slotHero.Position.X, 0.0f, slotHero.Position.Y));
            }
        }

        EnemyVisuals?.SyncFromSimulation(Simulation, alpha: 1.0f, dt);
        SyncProjectileVisuals(alpha: 1.0f, dt);
        SyncImpTurretVisuals(dt);
        SyncFloorPickupVisuals(dt);
        SyncSoulStoneVisuals(dt);
        UpdateImpactPuffs(dt);
        UpdatePotionBurstRings(dt);

        if (_livingHeroPositions.Count > 0)
        {
            Camera.SetFollowTargets(_livingHeroPositions);
        }

        Dungeon.SyncFloorHazards(Simulation.FloorHazards);
        Dungeon.UpdateExitProgress(Simulation.ExitedHeroCount, Simulation.LivingHeroCount);
        Dungeon.UpdateWallTransparency(Camera, Simulation, alpha: 1.0f, dt);

        Hud?.SyncFromSimulation(Simulation, localSlot, clampedDelta);
        Audio?.UpdateFromSimulation(Simulation, localSlot, clampedDelta);

        if (!_gameOverShownForCurrentRun
            && (Simulation.IsRunOver || Simulation.IsCampaignVictoryPromptActive || Simulation.IsRunVictoryComplete))
        {
            ShowGameOverOrVictory(
                isVictory: !Simulation.IsRunOver,
                canContinueEndless: false);
        }
    }

    private void OnDropInMatchJoined(DropInMatchInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);

        Audio?.PlaySfx(SfxId.UiConfirm);
        MatchSession?.EndMatch(sendGracefulLeave: false);
        _activeMatchConfig = info.Config.Clone();
        _simAccumulator = 0.0;
        _gameOverShownForCurrentRun = false;
        _milestoneShopPurchasedThisScreen = false;
        _milestoneShopPurchasedBoostId = null;
        _victoryShopPurchasedThisRun = false;
        _victoryShopPurchasedBoostId = null;
        _pendingVictoryScoreEntry = null;
        _awaitingInitialDropInSnap = false;
        _allHeroesDebugActive = false;

        ClearDynamicVisuals();
        Hud?.ResetSessionState();
        Audio?.ResetSessionState();

        ulong seed = _activeMatchConfig.Seed != 0UL ? _activeMatchConfig.Seed : DefaultSimulationSeed;
        Simulation = new GameSimulation(seed, new Rect2(-10.0f, -10.0f, 20.0f, 20.0f))
        {
            FriendlyFireEnabled = _activeMatchConfig.FriendlyFireEnabled,
            Difficulty = _activeMatchConfig.Difficulty,
            CustomSpawnRate = _activeMatchConfig.CustomSpawnRate,
        };

        StatBoosts.Load();
        int localSlot = ActiveLocalSlot;
        for (int slot = 0; slot < GameSimulation.MaxPlayers; slot++)
        {
            PlayerSlotConfig slotCfg = _activeMatchConfig.Slots[slot];
            if (slotCfg.Occupied)
            {
                Simulation.SpawnHero(slot, Vector2.Zero, slotCfg.HeroClass, isNpc: slotCfg.IsNpc);
                if (!slotCfg.IsNpc)
                {
                    StatBoostLoadout boostsToApply = slot == localSlot ? StatBoosts.Multiplayer : slotCfg.StatBoosts;
                    Simulation.SetHeroStatBoosts(slot, boostsToApply, refillHealthToNewMax: true);
                }
                _playerNames[slot] = MatchConfig.SanitizeDisplayName(slotCfg.DisplayName);
            }
            else
            {
                _playerNames[slot] = string.Empty;
            }
        }

        DungeonMap map = info.IsTreasureRoom
            ? DungeonGenerator.GenerateTreasureRoom(seed, info.FloorNumber)
            : DungeonGenerator.GenerateFloor(seed, info.FloorNumber);
        Simulation.LoadClientDungeonMap(map, info.TreasureReturnFloor, info.TreasureTimer, info.DungeonMutations);
        _renderedMap = null;
        ApplyLoadedFloorVisuals(map);
        Dungeon.SyncMutationsFromMap(map);

        _awaitingInitialDropInSnap = true;
        MatchSession?.BeginMatch(_activeMatchConfig, Simulation, resetPredictorToMapSpawn: false);

        for (int slot = 0; slot < GameSimulation.MaxPlayers; slot++)
        {
            SimHeroState hero = Simulation.Heroes[slot];
            HeroController? controller = _heroControllers[slot];
            if (controller != null)
            {
                PlayerSlotConfig slotCfg = _activeMatchConfig.Slots[slot];
                controller.SetClothingColors(slotCfg.Occupied ? slotCfg.ClothingColors : HeroClothingColors.Default);
                controller.Visible = hero.IsActive;
                controller.SyncFromSimulation(hero, alpha: 1.0f, delta: 0.0f);
            }
        }

        InputGatherer?.ConsumeLatchedEdges();

        if (MainMenu != null) MainMenu.Visible = false;
        if (LobbyScreen != null) LobbyScreen.Visible = false;
        if (GameOverScreen != null) GameOverScreen.Visible = false;
        if (PauseMenu != null) PauseMenu.Visible = false;
        if (StatBoostShopScreen != null) StatBoostShopScreen.CloseShop();
        _soloStatBoostShopOpen = false;
        _soloStatBoostShopTiers = StatBoostMilestoneTier.None;
        if (Hud != null)
        {
            Hud.SetPlayerNames(_playerNames);
            Hud.Visible = true;
            Hud.SyncFromSimulation(Simulation, localSlot, 0.0);
        }
        SyncHeroNameplates();

        FlowState = AppFlowState.Playing;
        _prevPauseActionDown = IsPauseActionDown();
        Audio?.UpdateFromSimulation(Simulation, localSlot, 0.0);
    }

    private void OnRemoteSimEventsReceived(IReadOnlyList<SimEvent> events)
    {
        for (int i = 0; i < events.Count; i++)
        {
            ProcessSimEvent(events[i]);
        }
    }

    private void OnRemoteFloorTransitionReceived(FloorTransitionInfo info)
    {
        if (Simulation == null)
        {
            return;
        }

        ulong seed = info.RunSeed != 0UL ? info.RunSeed : Simulation.RunSeed;
        DungeonMap nextMap = info.IsTreasureRoom
            ? DungeonGenerator.GenerateTreasureRoom(seed, info.FloorNumber)
            : DungeonGenerator.GenerateFloor(seed, info.FloorNumber);

        Simulation.LoadClientDungeonMap(
            nextMap,
            treasureReturnFloor: info.TreasureReturnFloor,
            treasureTimer: info.TreasureTimer,
            mutations: info.DungeonMutations);

        ClearDynamicVisuals();
        _renderedMap = null;
        ApplyLoadedFloorVisuals(nextMap);
        Dungeon.SyncMutationsFromMap(nextMap);

        int localSlot = ActiveLocalSlot;
        MatchSession?.Predictor.Reset(nextMap.HeroSpawns[localSlot]);

        if (_gameOverShownForCurrentRun && !Simulation.IsRunOver)
        {
            _gameOverShownForCurrentRun = false;
            _pendingVictoryScoreEntry = null;
            if (GameOverScreen != null) GameOverScreen.Visible = false;
            if (Hud != null) Hud.Visible = true;
            FlowState = AppFlowState.Playing;
        }
    }

    private void OnMatchRosterUpdated(NetProtocol.RosterSlotInfo[] roster)
    {
        for (int i = 0; i < GameSimulation.MaxPlayers && i < roster.Length; i++)
        {
            _playerNames[i] = roster[i].Occupied ? roster[i].DisplayName : string.Empty;
            Simulation?.SetHeroIsNpc(i, roster[i].Occupied && roster[i].IsNpc);
            HeroClothingColors slotColors = roster[i].Occupied ? roster[i].ClothingColors : HeroClothingColors.Default;
            if (_activeMatchConfig != null && i < _activeMatchConfig.Slots.Length)
            {
                _activeMatchConfig.Slots[i].ClothingColors = slotColors;
            }
            _heroControllers[i]?.SetClothingColors(slotColors);
        }

        Hud?.SetPlayerNames(_playerNames);
        SyncHeroNameplates();
    }

    private void SyncHeroNameplates()
    {
        int activeCount = 0;
        if (Simulation != null)
        {
            for (int i = 0; i < Simulation.Heroes.Count; i++)
            {
                if (Simulation.Heroes[i].IsActive)
                {
                    activeCount++;
                }
            }
        }

        bool showNameplates = DisplaySettings.ShowMultiplayerNameplates && (IsOnlineMatch || activeCount > 1);
        for (int slot = 0; slot < GameSimulation.MaxPlayers; slot++)
        {
            _heroControllers[slot]?.SetNameplate(_playerNames[slot], showNameplates);
        }
    }

    private void OnPauseBetweenFloorsChanged(bool paused)
    {
        Hud?.SetBetweenFloorsPaused(paused);
        GD.Print(paused
            ? "[ArcaneGuantlet] Host paused between floors."
            : "[ArcaneGuantlet] Host resumed from between-floors pause.");
    }

    private void OnRemoteMatchOverReceived(MatchOverInfo info)
    {
        if (Simulation == null || _gameOverShownForCurrentRun)
        {
            return;
        }

        int localSlot = ActiveLocalSlot;
        if (localSlot >= 0 && localSlot < info.FinalScores.Length)
        {
            Simulation.Heroes[localSlot].Score = info.FinalScores[localSlot];
        }

        ShowGameOverOrVictory(
            isVictory: info.IsVictory,
            canContinueEndless: false,
            deferScoreOverride: info.IsVictory && info.CanContinueEndless);
    }

    private void OnHostDisconnected(string message)
    {
        ShowMainMenuWithNotice(message, isError: true);
    }

    private void ConsumeSimulationEvents()
    {
        if (Simulation == null)
        {
            return;
        }

        IReadOnlyList<SimEvent> events = Simulation.Events;
        for (int i = 0; i < events.Count; i++)
        {
            ProcessSimEvent(events[i]);
        }
    }

    private void ProcessSimEvent(in SimEvent ev)
    {
        if (Simulation == null)
        {
            return;
        }

        {
            Hud?.NotifySimEvent(in ev);
            Audio?.HandleSimEvent(in ev);
            switch (ev.Kind)
            {
                case SimEventKind.HeroDamaged:
                    if (ev.TargetSlot >= 0 && ev.TargetSlot < _heroControllers.Length)
                    {
                        _heroControllers[ev.TargetSlot]?.TriggerHitFlash();
                    }

                    SpawnImpactPuff(ev.Position, GetHeroImpactColor(ev.HeroClass), 0.24f, 0.80f);
                    break;

                case SimEventKind.ProjectileImpacted:
                    if (ev.ImpactReason == ProjectileImpactReason.Wall
                        || ev.ImpactReason == ProjectileImpactReason.TargetHit
                        || ev.ImpactReason == ProjectileImpactReason.GroundImpact)
                    {
                        ProjectileVisuals?.SpawnImpactEffect(ev.ProjectileKind, ev.Position);
                    }

                    break;

                case SimEventKind.AllyResourceTransferred:
                    ProjectileVisuals?.SpawnAllyTransferEffect(ev.Position, isMagic: ev.Value == 0);
                    break;

                case SimEventKind.PotionTriggered:
                {
                    bool isShotVial = ev.TargetSlot != 0;
                    SpawnPotionBurstRing(ev.Position, GetPotionBurstColor(ev.HeroClass), isShotVial);
                    Camera?.AddShake(isShotVial ? 0.16f : 0.28f);
                    break;
                }

                case SimEventKind.StoneFormHit:
                    if (ev.TargetSlot >= 0 && ev.TargetSlot < _heroControllers.Length)
                    {
                        _heroControllers[ev.TargetSlot]?.TriggerStoneFormHitEffect();
                    }

                    break;

                case SimEventKind.PickupCollected:
                    SpawnPickupGrabVfx((FloorPickupKind)ev.SourceSlot, ev.Position, isDestroyed: false, isDropped: false);
                    break;

                case SimEventKind.PickupDestroyed:
                    SpawnPickupGrabVfx((FloorPickupKind)ev.TargetSlot, ev.Position, isDestroyed: true, isDropped: false);
                    break;

                case SimEventKind.PickupDropped:
                    SpawnPickupGrabVfx((FloorPickupKind)ev.SourceSlot, ev.Position, isDestroyed: false, isDropped: true);
                    break;

                case SimEventKind.CursedChestTriggered:
                {
                    Color burstColor = ev.Value > 0
                        ? new Color(0.76f, 0.30f, 0.96f, 0.92f)
                        : new Color(0.96f, 0.36f, 0.54f, 0.92f);
                    SpawnImpactPuff(ev.Position, burstColor, 0.32f, 1.25f);
                    Camera?.AddShake(0.20f);
                    break;
                }

                case SimEventKind.AegisWardBlocked:
                    SpawnImpactPuff(ev.Position, new Color(1.00f, 0.86f, 0.28f, 0.90f), 0.26f, 0.95f);
                    break;

                case SimEventKind.SoulStoneDropped:
                    SpawnImpactPuff(ev.Position, new Color(0.46f, 0.86f, 1.00f, 0.92f), 0.30f, 1.20f);
                    GD.Print($"[ArcaneGuantlet] Hero slot {ev.TargetSlot} ({ev.HeroClass}) fell! Soul Stone dropped.");
                    break;

                case SimEventKind.HeroRevived:
                    SpawnImpactPuff(ev.Position, new Color(1.00f, 0.92f, 0.42f, 0.95f), 0.34f, 1.45f);
                    Camera?.AddShake(0.16f);
                    GD.Print($"[ArcaneGuantlet] Hero slot {ev.TargetSlot} ({ev.HeroClass}) revived! (Score cost paid: {ev.Value})");
                    break;

                case SimEventKind.SoloContinuePrompted:
                {
                    SpawnImpactPuff(ev.Position, new Color(0.96f, 0.78f, 0.26f, 0.92f), 0.30f, 1.15f);
                    string respawnKey = Keybinds.GetBindings(BindableAction.Respawn).GetShortSummary();
                    string declineKey = Keybinds.GetBindings(BindableAction.Pause).GetShortSummary();
                    GD.Print($"[ArcaneGuantlet] SOLO CONTINUE? Cost: {ev.Value} score. Press {respawnKey} to respawn or {declineKey} to end run.");
                    break;
                }

                case SimEventKind.RunOver:
                    SpawnImpactPuff(ev.Position, new Color(0.74f, 0.44f, 0.96f, 0.92f), 0.36f, 1.55f);
                    Camera?.AddShake(0.28f);
                    GD.Print("[ArcaneGuantlet] RUN OVER! All heroes have fallen.");
                    break;

                case SimEventKind.FloorLoaded:
                    if (Simulation.CurrentMap != null)
                    {
                        ApplyLoadedFloorVisuals(Simulation.CurrentMap);
                    }

                    break;

                case SimEventKind.DoorUnlocked:
                    Dungeon.HandleSimulationEvent(ev);
                    SpawnImpactPuff(ev.Position, new Color(1.00f, 0.86f, 0.34f, 0.94f), 0.28f, 1.15f);
                    Camera?.AddShake(0.10f);
                    break;

                case SimEventKind.WallCracked:
                    Dungeon.HandleSimulationEvent(ev);
                    SpawnImpactPuff(ev.Position, new Color(0.72f, 0.70f, 0.66f, 0.88f), 0.22f, 0.78f);
                    Camera?.AddShake(0.06f);
                    break;

                case SimEventKind.WallBroken:
                    Dungeon.HandleSimulationEvent(ev);
                    SpawnImpactPuff(ev.Position, new Color(0.76f, 0.73f, 0.68f, 0.92f), 0.36f, 1.45f);
                    Camera?.AddShake(0.16f);
                    break;

                case SimEventKind.SecretWallRevealed:
                    Dungeon.HandleSimulationEvent(ev);
                    SpawnImpactPuff(ev.Position, new Color(0.56f, 0.88f, 1.00f, 0.92f), 0.30f, 1.25f);
                    break;

                case SimEventKind.HeroTeleported:
                    Dungeon.HandleSimulationEvent(ev);
                    SpawnImpactPuff(ev.Position, new Color(0.68f, 0.50f, 1.00f, 0.94f), 0.32f, 1.35f);
                    Camera?.AddShake(0.10f);
                    break;

                case SimEventKind.BossDefeated:
                    Dungeon.HandleSimulationEvent(ev);
                    SpawnImpactPuff(ev.Position, new Color(1.00f, 0.86f, 0.28f, 0.96f), 0.48f, 2.10f);
                    Camera?.AddShake(0.36f);
                    GD.Print($"[ArcaneGuantlet] Floor {ev.Value} boss defeated! Exit unlocked.");
                    break;

                case SimEventKind.HeroReachedExit:
                    Dungeon.TriggerExitEntryPulse();
                    SpawnImpactPuff(ev.Position, new Color(0.24f, 0.98f, 0.64f, 0.96f), 0.44f, 1.70f);
                    GD.Print($"[ArcaneGuantlet] {HeroData.GetProfile(ev.HeroClass).DisplayName} reached the exit ({ev.Value}/{ev.TargetSlot}).");
                    break;

                case SimEventKind.FloorTransitioned:
                    SpawnImpactPuff(ev.Position, new Color(0.56f, 0.88f, 1.00f, 0.94f), 0.36f, 1.55f);
                    GD.Print($"[ArcaneGuantlet] Transitioned to Floor {ev.Value}.");
                    break;

                case SimEventKind.ExitWarpTriggered:
                    SpawnImpactPuff(ev.Position, new Color(0.86f, 0.54f, 1.00f, 0.95f), 0.40f, 1.75f);
                    Camera?.AddShake(0.18f);
                    GD.Print($"[ArcaneGuantlet] Exit Warp triggered! Skipping ahead to Floor {ev.Value}.");
                    break;

                case SimEventKind.TreasureRoomEntered:
                    SpawnImpactPuff(ev.Position, new Color(1.00f, 0.86f, 0.26f, 0.96f), 0.42f, 1.80f);
                    GD.Print($"[ArcaneGuantlet] Entered Timed Treasure Room! Grab the loot before {GameSimulation.TreasureRoomDuration:0}s expires.");
                    break;

                case SimEventKind.TreasureRoomEnded:
                    SpawnImpactPuff(ev.Position, new Color(1.00f, 0.84f, 0.28f, 0.94f), 0.38f, 1.60f);
                    GD.Print($"[ArcaneGuantlet] Treasure Room ended! Advancing to Floor {ev.Value}.");
                    break;

                case SimEventKind.CampaignVictory:
                    SpawnImpactPuff(ev.Position, new Color(1.00f, 0.90f, 0.32f, 0.98f), 0.52f, 2.25f);
                    Camera?.AddShake(0.24f);
                    GD.Print($"[ArcaneGuantlet] FLOOR {ev.Value} CLEARED — CAMPAIGN VICTORY! Press ENTER/SPACE for Endless Loop (Floor {GameSimulation.CampaignFinalFloor + 1}+) or ESC to finish run.");
                    break;

                case SimEventKind.EndlessLoopStarted:
                    GD.Print($"[ArcaneGuantlet] ENDLESS LOOP STARTED — Descending to Floor {ev.Value}!");
                    break;

                case SimEventKind.HazardTriggered:
                {
                    BiomeHazardKind kind = (BiomeHazardKind)ev.Value;
                    Color puffColor = kind switch
                    {
                        BiomeHazardKind.SporeMushroom => new Color(0.28f, 0.96f, 0.80f, 0.92f),
                        BiomeHazardKind.LavaPool => new Color(1.00f, 0.44f, 0.12f, 0.88f),
                        BiomeHazardKind.ArcaneRune => new Color(0.86f, 0.42f, 1.00f, 0.92f),
                        BiomeHazardKind.BoneCluster => new Color(0.88f, 0.86f, 0.76f, 0.90f),
                        _ => Colors.White,
                    };
                    SpawnImpactPuff(ev.Position, puffColor, 0.34f, 1.25f);
                    break;
                }

                case SimEventKind.HazardDestroyed:
                {
                    BiomeHazardKind kind = (BiomeHazardKind)ev.Value;
                    Color puffColor = kind == BiomeHazardKind.SporeMushroom
                        ? new Color(0.26f, 0.88f, 0.74f, 0.86f)
                        : new Color(0.88f, 0.85f, 0.76f, 0.88f);
                    SpawnImpactPuff(ev.Position, puffColor, 0.28f, 1.05f);
                    break;
                }

                case SimEventKind.HazardExploded:
                    SpawnImpactPuff(ev.Position, new Color(0.92f, 0.44f, 1.00f, 0.98f), 0.46f, 2.35f);
                    Camera?.AddShake(0.20f);
                    break;

                case SimEventKind.EnemyDamaged:
                case SimEventKind.EnemyKilled:
                case SimEventKind.EnemyVanished:
                case SimEventKind.GeneratorDamaged:
                case SimEventKind.GeneratorTierDown:
                case SimEventKind.GeneratorDestroyed:
                case SimEventKind.BombExploded:
                    EnemyVisuals?.HandleSimulationEvent(ev);
                    if (ev.Kind == SimEventKind.BombExploded || ev.Kind == SimEventKind.GeneratorTierDown)
                    {
                        Camera?.AddShake(0.14f);
                    }
                    else if (ev.Kind == SimEventKind.GeneratorDestroyed
                        || (ev.Kind == SimEventKind.EnemyKilled
                            && (ev.EnemyKind == EnemyKind.Reaper || ev.EnemyKind == EnemyKind.BoneDragon)))
                    {
                        Camera?.AddShake(ev.EnemyKind == EnemyKind.BoneDragon ? 0.36f : 0.24f);
                    }

                    break;
            }
        }
    }

    private void SyncProjectileVisuals(float alpha, float delta)
    {
        if (Simulation == null || ProjectileVisuals == null)
        {
            return;
        }

        ProjectileVisuals.SyncProjectiles(Simulation.Projectiles.Projectiles, alpha, delta);
    }

    private void SpawnImpactPuff(Vector2 position, Color color, float startScale, float endScale, float heightY = ProjectileBaseHeightY, float duration = 0.20f)
    {
        if (_vfxContainer == null || _activeImpactPuffs.Count >= MaxActiveRootVfxParticles)
        {
            return;
        }

        Mesh mesh;
        StandardMaterial3D? stdMat = null;
        ShaderMaterial? shaderMat = null;
        Material overrideMat;
        float sStart = startScale;
        float sEnd = endScale;

        if (_impactSpriteShader != null)
        {
            _vfxQuadMesh ??= new QuadMesh { Size = new Vector2(1.0f, 1.0f) };
            mesh = _vfxQuadMesh;
            shaderMat = new ShaderMaterial { Shader = _impactSpriteShader };
            shaderMat.SetShaderParameter("mode", 0.0f); // Crisp starburst flare
            shaderMat.SetShaderParameter("tint_color", color);
            shaderMat.SetShaderParameter("core_color", new Color(1.0f, 0.99f, 0.92f, 1.0f));
            shaderMat.SetShaderParameter("progress", 0.0f);
            shaderMat.SetShaderParameter("seed", (++_vfxCounter % 1000U) * 0.019f);
            shaderMat.SetShaderParameter("spin", (_vfxCounter % 360U) * Mathf.Pi / 180.0f);
            overrideMat = shaderMat;
            sStart = startScale * 1.35f;
            sEnd = endScale * 1.45f;
        }
        else
        {
            _impactPuffMesh ??= new SphereMesh
            {
                Radius = 0.45f,
                Height = 0.90f,
                RadialSegments = 10,
                Rings = 6,
            };
            mesh = _impactPuffMesh;
            stdMat = new StandardMaterial3D
            {
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = color,
                RenderPriority = 4,
            };
            overrideMat = stdMat;
        }

        var meshInstance = new MeshInstance3D
        {
            Name = "ImpactPuff",
            Mesh = mesh,
            MaterialOverride = overrideMat,
            Position = new Vector3(position.X, heightY, position.Y),
            Scale = Vector3.One * sStart,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _vfxContainer.AddChild(meshInstance);

        _activeImpactPuffs.Add(new ImpactPuff
        {
            Mesh = meshInstance,
            Material = stdMat,
            ShaderMat = shaderMat,
            BaseColor = color,
            Elapsed = 0.0f,
            Duration = duration,
            StartScale = sStart,
            EndScale = sEnd,
        });
    }

    private void SpawnPickupGrabVfx(FloorPickupKind kind, Vector2 position, bool isDestroyed, bool isDropped)
    {
        if (_vfxContainer == null)
        {
            return;
        }

        Color primary = GetPickupCollectColor(kind);

        if (isDropped)
        {
            // Subtle settling dust ring + a few soft settling motes
            SpawnGroundWaveRing(position, new Color(primary.R, primary.G, primary.B, 0.55f), 0.16f, 0.72f, 0.24f, ringThickness: 0.10f, noiseStrength: 0.35f);
            SpawnPickupSparkles(position, 0.45f, primary, Colors.White.Lerp(primary, 0.4f), count: 4, riseSpeed: 1.1f, spread: 0.45f, duration: 0.32f, helix: false);
            return;
        }

        if (isDestroyed)
        {
            // Shattered/destroyed pickup: soft smoke puff + scattered falling embers
            SpawnImpactPuff(position, primary, 0.20f, 0.75f, heightY: 0.65f, duration: 0.16f);
            SpawnPickupSmokePuffs(position, 0.55f, count: 3, smokeColor: new Color(0.22f, 0.20f, 0.22f, 0.70f), emberColor: primary, emberStrength: 0.55f, duration: 0.44f);
            SpawnPickupSparkles(position, 0.60f, primary, new Color(1.0f, 0.85f, 0.55f, 0.92f), count: 6, riseSpeed: 1.8f, spread: 0.35f, duration: 0.36f, helix: false, gravity: 7.5f);
            return;
        }

        // Collected! Category-tailored celebratory grab VFX
        switch (kind)
        {
            case FloorPickupKind.RoastHaunch:
            case FloorPickupKind.MeadFlask:
            {
                // Health / Food: crisp starburst + delicate healing ring + ascending spiral healing sparkles
                Color secondary = kind == FloorPickupKind.RoastHaunch
                    ? new Color(0.84f, 1.00f, 0.72f, 0.95f)
                    : new Color(1.00f, 0.94f, 0.64f, 0.95f);
                SpawnImpactPuff(position, primary, 0.24f, 0.88f, heightY: 0.85f, duration: 0.20f);
                SpawnGroundWaveRing(position, new Color(primary.R, primary.G, primary.B, 0.78f), 0.22f, 1.15f, 0.30f, ringThickness: 0.11f, noiseStrength: 0.42f);
                SpawnPickupSparkles(position, 0.35f, primary, secondary, count: 10, riseSpeed: 2.65f, spread: 0.52f, duration: 0.54f, helix: true);
                break;
            }

            case FloorPickupKind.GoldHoard:
            {
                // Gold Hoard: radiant gold glint + bouncing metallic gold coin chips + rising gold shimmer
                Color brightGold = new(1.00f, 0.96f, 0.62f, 0.98f);
                SpawnImpactPuff(position, primary, 0.24f, 0.92f, heightY: 0.78f, duration: 0.18f);
                SpawnGroundWaveRing(position, new Color(1.00f, 0.88f, 0.28f, 0.72f), 0.20f, 1.05f, 0.26f, ringThickness: 0.10f, noiseStrength: 0.38f);
                SpawnCoinGlintChips(position, 0.55f, count: 7);
                SpawnPickupSparkles(position, 0.50f, primary, brightGold, count: 6, riseSpeed: 2.3f, spread: 0.48f, duration: 0.44f, helix: true);
                break;
            }

            case FloorPickupKind.SoulVial:
            {
                // Soul Vial: arcane violet flare + thin energy wave + ascending spirit wisps
                Color coreViolet = new(0.88f, 0.74f, 1.00f, 0.96f);
                SpawnImpactPuff(position, primary, 0.26f, 0.96f, heightY: 0.88f, duration: 0.22f);
                SpawnGroundWaveRing(position, new Color(0.72f, 0.44f, 1.00f, 0.82f), 0.22f, 1.25f, 0.32f, ringThickness: 0.12f, noiseStrength: 0.52f);
                SpawnPickupSparkles(position, 0.38f, primary, coreViolet, count: 10, riseSpeed: 2.9f, spread: 0.56f, duration: 0.56f, helix: true);
                break;
            }

            case FloorPickupKind.BoneKey:
            {
                // Bone Key: ivory-gold chime starburst + crisp glint ring + rising chime sparkles
                Color goldAccent = new(1.00f, 0.92f, 0.56f, 0.96f);
                SpawnImpactPuff(position, goldAccent, 0.24f, 0.90f, heightY: 0.85f, duration: 0.20f);
                SpawnGroundWaveRing(position, new Color(0.98f, 0.92f, 0.68f, 0.78f), 0.20f, 1.08f, 0.28f, ringThickness: 0.10f, noiseStrength: 0.36f);
                SpawnPickupSparkles(position, 0.42f, primary, goldAccent, count: 8, riseSpeed: 2.5f, spread: 0.46f, duration: 0.48f, helix: true);
                break;
            }

            case FloorPickupKind.TaintedMead:
            case FloorPickupKind.BlackVial:
            case FloorPickupKind.CursedChest:
            {
                // Tainted / Cursed: ominous starburst + swirling dark toxic/cursed smoke + erratic motes
                SpawnImpactPuff(position, primary, 0.26f, 0.95f, heightY: 0.82f, duration: 0.20f);
                SpawnGroundWaveRing(position, new Color(primary.R, primary.G, primary.B, 0.75f), 0.24f, 1.25f, 0.30f, ringThickness: 0.13f, noiseStrength: 0.68f);
                SpawnPickupSmokePuffs(position, 0.60f, count: 4, smokeColor: new Color(0.12f, 0.14f, 0.12f, 0.76f), emberColor: primary, emberStrength: 0.65f, duration: 0.56f);
                SpawnPickupSparkles(position, 0.45f, primary, new Color(0.75f, 1.00f, 0.45f, 0.90f), count: 8, riseSpeed: 2.2f, spread: 0.58f, duration: 0.48f, helix: true);
                break;
            }

            default:
            {
                // Permanent Upgrades, Amulets, and Soul Ankh: grand celebratory loot grab!
                bool isAnkh = kind == FloorPickupKind.SoulAnkh;
                Color goldSpark = new(1.00f, 0.96f, 0.64f, 0.98f);
                SpawnImpactPuff(position, primary, 0.32f, isAnkh ? 1.45f : 1.18f, heightY: 0.92f, duration: 0.26f);
                SpawnGroundWaveRing(position, new Color(primary.R, primary.G, primary.B, 0.88f), 0.26f, isAnkh ? 2.15f : 1.65f, 0.38f, ringThickness: 0.13f, noiseStrength: 0.50f);
                SpawnPickupSparkles(position, 0.32f, primary, goldSpark, count: isAnkh ? 16 : 12, riseSpeed: 3.1f, spread: 0.64f, duration: 0.64f, helix: true);
                break;
            }
        }
    }

    private void SpawnPickupSparkles(
        Vector2 position,
        float heightY,
        Color colorA,
        Color colorB,
        int count,
        float riseSpeed,
        float spread,
        float duration,
        bool helix,
        float gravity = -0.8f)
    {
        if (_vfxContainer == null || count <= 0)
        {
            return;
        }

        int spawnCount = Math.Min(count, MaxActiveRootVfxParticles - _activeImpactPuffs.Count);
        if (spawnCount <= 0)
        {
            return;
        }

        uint seedBase = ++_vfxCounter * 2654435761U;
        for (int i = 0; i < spawnCount; i++)
        {
            float angle = ((float)i / spawnCount) * Mathf.Tau + ((seedBase + (uint)i * 3571U) % 100U) * 0.008f;
            float radius = spread * (0.45f + ((seedBase + (uint)i * 1993U) % 100U) * 0.006f);
            float vy = riseSpeed * (0.72f + ((seedBase + (uint)i * 4099U) % 100U) * 0.006f);
            Color col = (i & 1) == 0 ? colorA : colorB;

            Mesh mesh;
            StandardMaterial3D? stdMat = null;
            ShaderMaterial? shaderMat = null;
            Material overrideMat;
            float sStart;
            float sEnd;

            if (_impactSpriteShader != null)
            {
                _vfxQuadMesh ??= new QuadMesh { Size = new Vector2(1.0f, 1.0f) };
                mesh = _vfxQuadMesh;
                shaderMat = new ShaderMaterial { Shader = _impactSpriteShader };
                shaderMat.SetShaderParameter("mode", 2.0f); // Pinpoint glowing sparkle / wisp
                shaderMat.SetShaderParameter("tint_color", col);
                shaderMat.SetShaderParameter("core_color", new Color(1.0f, 0.99f, 0.92f, 1.0f));
                shaderMat.SetShaderParameter("progress", 0.0f);
                shaderMat.SetShaderParameter("seed", ((seedBase + (uint)i * 173U) % 1000U) * 0.017f);
                shaderMat.SetShaderParameter("spin", 0.0f);
                overrideMat = shaderMat;
                sStart = 0.24f + (i % 3) * 0.05f;
                sEnd = 0.04f;
            }
            else
            {
                _impactPuffMesh ??= new SphereMesh { Radius = 0.45f, Height = 0.90f, RadialSegments = 10, Rings = 6 };
                mesh = _impactPuffMesh;
                stdMat = new StandardMaterial3D
                {
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    AlbedoColor = col,
                    RenderPriority = 5,
                };
                overrideMat = stdMat;
                sStart = 0.14f;
                sEnd = 0.03f;
            }

            Vector3 spawnPos = new(
                position.X + MathF.Cos(angle) * radius,
                heightY + (i % 3) * 0.14f,
                position.Y + MathF.Sin(angle) * radius);

            var meshInst = new MeshInstance3D
            {
                Name = "PickupSparkle",
                Mesh = mesh,
                MaterialOverride = overrideMat,
                Position = spawnPos,
                Scale = Vector3.One * sStart,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            _vfxContainer.AddChild(meshInst);

            float outSpeed = helix ? 0.0f : (1.6f + ((seedBase + (uint)i * 2203U) % 100U) * 0.024f);
            float orbitDir = (i & 1) == 0 ? 1.0f : -1.0f;

            _activeImpactPuffs.Add(new ImpactPuff
            {
                Mesh = meshInst,
                Material = stdMat,
                ShaderMat = shaderMat,
                Velocity = new Vector3(MathF.Cos(angle) * outSpeed, vy, MathF.Sin(angle) * outSpeed),
                Gravity = gravity,
                Drag = helix ? 0.0f : 3.4f,
                FloorBounce = gravity > 0.0f ? 0.35f : 0.0f,
                UseOrbitHelix = helix,
                OrbitCenter = position,
                OrbitRadius = radius,
                OrbitAngle = angle,
                OrbitAngularSpeed = orbitDir * (3.6f + (i % 3) * 0.9f),
                BaseColor = col,
                Elapsed = 0.0f,
                Duration = duration * (0.82f + (i % 3) * 0.14f),
                StartScale = sStart,
                EndScale = sEnd,
            });
        }
    }

    private void SpawnCoinGlintChips(Vector2 position, float heightY, int count)
    {
        if (_vfxContainer == null || count <= 0)
        {
            return;
        }

        _coinGlintMesh ??= new BoxMesh { Size = new Vector3(0.11f, 0.035f, 0.11f) };
        int spawnCount = Math.Min(count, MaxActiveRootVfxParticles - _activeImpactPuffs.Count);
        uint seedBase = ++_vfxCounter * 2246822519U;

        for (int i = 0; i < spawnCount; i++)
        {
            float angle = ((float)i / spawnCount) * Mathf.Tau + ((seedBase + (uint)i * 5113U) % 100U) * 0.01f;
            float speed = 1.8f + ((seedBase + (uint)i * 2719U) % 100U) * 0.022f;
            float vy = 3.2f + ((seedBase + (uint)i * 1559U) % 100U) * 0.025f;

            Color goldCol = new(1.00f, 0.88f, 0.22f, 1.0f);
            var mat = new StandardMaterial3D
            {
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                AlbedoColor = goldCol,
                EmissionEnabled = true,
                Emission = new Color(1.00f, 0.80f, 0.16f),
                EmissionEnergyMultiplier = 1.45f,
                Roughness = 0.22f,
                Metallic = 0.88f,
            };

            var meshInst = new MeshInstance3D
            {
                Name = "PickupCoinGlint",
                Mesh = _coinGlintMesh,
                MaterialOverride = mat,
                Position = new Vector3(position.X, heightY, position.Y),
                Scale = Vector3.One * 0.95f,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            _vfxContainer.AddChild(meshInst);

            _activeImpactPuffs.Add(new ImpactPuff
            {
                Mesh = meshInst,
                Material = mat,
                Velocity = new Vector3(MathF.Cos(angle) * speed, vy, MathF.Sin(angle) * speed),
                AngularVelocity = new Vector3(12.0f + i * 2.1f, 9.0f + i * 1.7f, 10.0f),
                Gravity = 13.5f,
                FloorBounce = 0.48f,
                BaseColor = goldCol,
                Elapsed = 0.0f,
                Duration = 0.48f + (i % 3) * 0.08f,
                StartScale = 0.95f,
                EndScale = 0.30f,
            });
        }
    }

    private void SpawnPickupSmokePuffs(
        Vector2 position,
        float heightY,
        int count,
        Color smokeColor,
        Color emberColor,
        float emberStrength,
        float duration)
    {
        if (_vfxContainer == null || _smokePuffShader == null || count <= 0)
        {
            return;
        }

        _vfxQuadMesh ??= new QuadMesh { Size = new Vector2(1.0f, 1.0f) };
        int spawnCount = Math.Min(count, MaxActiveRootVfxParticles - _activeImpactPuffs.Count);
        uint seedBase = ++_vfxCounter * 1664525U;

        for (int i = 0; i < spawnCount; i++)
        {
            float angle = ((float)i / spawnCount) * Mathf.Tau + ((seedBase + (uint)i * 4099U) % 100U) * 0.01f;
            float speed = 0.75f + ((seedBase + (uint)i * 2203U) % 100U) * 0.010f;
            float upSpeed = 1.25f + ((seedBase + (uint)i * 997U) % 100U) * 0.010f;

            var shaderMat = new ShaderMaterial { Shader = _smokePuffShader };
            shaderMat.SetShaderParameter("smoke_color", smokeColor);
            shaderMat.SetShaderParameter("ember_color", emberColor);
            shaderMat.SetShaderParameter("ember_strength", emberStrength);
            shaderMat.SetShaderParameter("progress", 0.0f);
            shaderMat.SetShaderParameter("seed", ((seedBase + (uint)i * 197U) % 1000U) * 0.017f);
            shaderMat.SetShaderParameter("spin", angle * 0.75f);

            var meshInst = new MeshInstance3D
            {
                Name = "PickupSmokePuff",
                Mesh = _vfxQuadMesh,
                MaterialOverride = shaderMat,
                Position = new Vector3(position.X + MathF.Cos(angle) * 0.16f, heightY + (i % 2) * 0.10f, position.Y + MathF.Sin(angle) * 0.16f),
                Scale = Vector3.One * 0.42f,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            _vfxContainer.AddChild(meshInst);

            _activeImpactPuffs.Add(new ImpactPuff
            {
                Mesh = meshInst,
                ShaderMat = shaderMat,
                Velocity = new Vector3(MathF.Cos(angle) * speed, upSpeed, MathF.Sin(angle) * speed),
                Gravity = -0.8f,
                Drag = 2.8f,
                BaseColor = smokeColor,
                Elapsed = 0.0f,
                Duration = duration * (0.85f + (i % 3) * 0.12f),
                StartScale = 0.42f,
                EndScale = 1.15f,
            });
        }
    }

    private void SpawnGroundWaveRing(
        Vector2 position,
        Color color,
        float startScale,
        float endScale,
        float duration,
        float ringThickness = 0.12f,
        float noiseStrength = 0.48f)
    {
        if (_vfxContainer == null)
        {
            return;
        }

        Mesh mesh;
        StandardMaterial3D? stdMat = null;
        ShaderMaterial? shaderMat = null;
        Material overrideMat;

        if (_shockwaveShader != null)
        {
            _vfxRingPlaneMesh ??= new PlaneMesh { Size = new Vector2(2.0f, 2.0f) };
            mesh = _vfxRingPlaneMesh;
            shaderMat = new ShaderMaterial { Shader = _shockwaveShader };
            shaderMat.SetShaderParameter("ring_color", color);
            shaderMat.SetShaderParameter("core_color", new Color(1.0f, 0.98f, 0.90f, 1.0f));
            shaderMat.SetShaderParameter("progress", 0.0f);
            shaderMat.SetShaderParameter("ring_thickness", ringThickness);
            shaderMat.SetShaderParameter("noise_strength", noiseStrength);
            shaderMat.SetShaderParameter("seed", (++_vfxCounter % 1000U) * 0.023f);
            overrideMat = shaderMat;
        }
        else
        {
            _potionRingMesh ??= new TorusMesh
            {
                InnerRadius = 0.82f,
                OuterRadius = 1.0f,
                Rings = 28,
                RingSegments = 8,
            };
            mesh = _potionRingMesh;
            stdMat = new StandardMaterial3D
            {
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = color,
                EmissionEnabled = true,
                Emission = new Color(color.R, color.G, color.B),
                EmissionEnergyMultiplier = 1.8f,
                RenderPriority = 5,
            };
            overrideMat = stdMat;
        }

        var meshInstance = new MeshInstance3D
        {
            Name = "GroundWaveRing",
            Mesh = mesh,
            MaterialOverride = overrideMat,
            Position = new Vector3(position.X, 0.08f, position.Y),
            Scale = shaderMat != null ? new Vector3(startScale, 1.0f, startScale) : new Vector3(startScale, 0.18f, startScale),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _vfxContainer.AddChild(meshInstance);

        _activePotionRings.Add(new PotionBurstRing
        {
            Mesh = meshInstance,
            Material = stdMat,
            ShaderMat = shaderMat,
            BaseColor = color,
            Elapsed = 0.0f,
            Duration = duration,
            StartScale = startScale,
            EndScale = endScale,
        });
    }

    private void SyncImpTurretVisuals(float delta)
    {
        if (Simulation == null || _turretContainer == null)
        {
            return;
        }

        _activeTurretIds.Clear();
        IReadOnlyList<SimImpTurret> turrets = Simulation.Potions.ImpTurrets;

        for (int i = 0; i < turrets.Count; i++)
        {
            SimImpTurret turret = turrets[i];
            if (!turret.IsActive)
            {
                continue;
            }

            _activeTurretIds.Add(turret.Id);

            if (!_turretVisuals.TryGetValue(turret.Id, out TurretVisualEntry? entry))
            {
                entry = CreateImpTurretVisual(turret);
                _turretContainer.AddChild(entry.Root);
                _turretVisuals[turret.Id] = entry;
            }

            entry.Root.Position = new Vector3(turret.Position.X, 0.0f, turret.Position.Y);
            entry.BobTime = (entry.BobTime + MathF.Max(0.0f, delta) * 4.2f) % Mathf.Tau;
            entry.Actor.SetFacingDirection(turret.FacingDirection, delta);
            entry.Actor.UpdateAnimationState(
                isMoving: false,
                isAttacking: false,
                isStoneForm: false,
                attackPoseTimer: 0.0f,
                hoverHeightUnits: 0.24f,
                delta: delta,
                isBloodrage: false);
        }

        _staleTurretIds.Clear();
        foreach (uint id in _turretVisuals.Keys)
        {
            if (!_activeTurretIds.Contains(id))
            {
                _staleTurretIds.Add(id);
            }
        }

        for (int i = 0; i < _staleTurretIds.Count; i++)
        {
            uint staleId = _staleTurretIds[i];
            if (_turretVisuals.TryGetValue(staleId, out TurretVisualEntry? entry))
            {
                entry.Root.QueueFree();
                _turretVisuals.Remove(staleId);
            }
        }
    }

    private TurretVisualEntry CreateImpTurretVisual(SimImpTurret turret)
    {
        var root = new Node3D
        {
            Name = $"ImpTurret_{turret.Id}",
            Position = new Vector3(turret.Position.X, 0.0f, turret.Position.Y),
        };

        _turretPedestalMesh ??= new CylinderMesh
        {
            TopRadius = 0.56f,
            BottomRadius = 0.64f,
            Height = 0.08f,
            RadialSegments = 16,
        };

        _turretPedestalMaterial ??= new StandardMaterial3D
        {
            AlbedoColor = new Color(0.96f, 0.56f, 0.14f, 0.85f),
            EmissionEnabled = true,
            Emission = new Color(1.00f, 0.52f, 0.10f),
            EmissionEnergyMultiplier = 1.85f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            Roughness = 0.45f,
        };

        root.AddChild(new MeshInstance3D
        {
            Name = "AmberPedestal",
            Mesh = _turretPedestalMesh,
            MaterialOverride = _turretPedestalMaterial,
            Position = new Vector3(0.0f, 0.04f, 0.0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });

        var actor = new Hero3DActor
        {
            Name = "ImpTurret3D",
            Position = new Vector3(0.0f, 0.08f, 0.0f),
        };
        root.AddChild(actor);
        actor.Initialize(
            modelPath: "res://assets/models/heroes/malachar_imp.glb",
            heightUnits: 1.15f,
            shadowRadius: 0.45f,
            playerRingColor: new Color(1.00f, 0.64f, 0.16f, 0.88f),
            isAlwaysFlying: true,
            preferredIdleAnims: ["Fly_Idle", "Idle_3"],
            preferredMoveAnims: ["Fly_Idle"],
            preferredAttackAnims: ["Fly_Attack", "mage_soell_cast_4"]);

        return new TurretVisualEntry
        {
            Root = root,
            Actor = actor,
        };
    }

    private void SyncFloorPickupVisuals(float delta)
    {
        if (Simulation == null || _pickupContainer == null)
        {
            return;
        }

        _activePickupIds.Clear();
        IReadOnlyList<SimFloorPickup> pickups = Simulation.Potions.FloorPickups;

        Vector2 camFocusXZ = Camera != null
            ? new Vector2(Camera.CurrentFocus.X, Camera.CurrentFocus.Z)
            : Vector2.Zero;
        bool hasCamFocus = Camera != null;
        float safeDelta = MathF.Max(0.0f, delta);

        for (int i = 0; i < pickups.Count; i++)
        {
            SimFloorPickup pickup = pickups[i];
            if (!pickup.IsActive)
            {
                continue;
            }

            _activePickupIds.Add(pickup.Id);

            if (!_pickupVisuals.TryGetValue(pickup.Id, out PickupVisualEntry? entry))
            {
                var actor = new BillboardActor
                {
                    Name = $"Pickup_{pickup.Kind}_{pickup.Id}",
                    Position = new Vector3(pickup.Position.X, 0.0f, pickup.Position.Y),
                };
                _pickupContainer.AddChild(actor);

                (Texture2D? tex, float height, float shadowRadius, Color? ringColor) = pickup.Kind switch
                {
                    FloorPickupKind.SoulVial => (_soulVialTexture, 0.96f, 0.34f, (Color?)new Color(0.66f, 0.34f, 1.00f, 0.68f)),
                    FloorPickupKind.GoldHoard => (_goldHoardTexture, 0.92f, 0.38f, (Color?)new Color(1.00f, 0.84f, 0.22f, 0.68f)),
                    FloorPickupKind.RoastHaunch => (_roastHaunchTexture, 0.94f, 0.36f, (Color?)new Color(0.38f, 0.88f, 0.44f, 0.52f)),
                    FloorPickupKind.MeadFlask => (_meadFlaskTexture, 0.94f, 0.34f, (Color?)new Color(0.96f, 0.72f, 0.28f, 0.58f)),
                    FloorPickupKind.TaintedMead => (_taintedMeadTexture, 0.94f, 0.34f, (Color?)new Color(0.54f, 0.92f, 0.22f, 0.68f)),
                    FloorPickupKind.BoneKey => (_boneKeyTexture, 0.96f, 0.34f, (Color?)new Color(0.92f, 0.88f, 0.72f, 0.68f)),
                    FloorPickupKind.CursedChest => (_cursedChestTexture, 1.18f, 0.48f, (Color?)new Color(0.86f, 0.24f, 0.62f, 0.74f)),
                    FloorPickupKind.BlackVial => (_blackVialTexture, 0.96f, 0.34f, (Color?)new Color(0.34f, 0.18f, 0.52f, 0.76f)),
                    FloorPickupKind.UpgradeIronbarkDraught => (_upgradeIronbarkTexture, 1.02f, 0.36f, (Color?)new Color(0.56f, 0.74f, 0.46f, 0.72f)),
                    FloorPickupKind.UpgradeArcaneDraught => (_upgradeArcaneTexture, 1.02f, 0.36f, (Color?)new Color(0.56f, 0.42f, 1.00f, 0.74f)),
                    FloorPickupKind.UpgradeOgresDraught => (_upgradeOgresTexture, 1.02f, 0.36f, (Color?)new Color(0.98f, 0.52f, 0.24f, 0.72f)),
                    FloorPickupKind.UpgradeQuicksilverDraught => (_upgradeQuicksilverTexture, 1.02f, 0.36f, (Color?)new Color(0.68f, 0.92f, 1.00f, 0.74f)),
                    FloorPickupKind.UpgradeBerserkersDraught => (_upgradeBerserkersTexture, 1.02f, 0.36f, (Color?)new Color(0.96f, 0.28f, 0.24f, 0.74f)),
                    FloorPickupKind.UpgradeMulesSatchel => (_upgradeMulesSatchelTexture, 1.04f, 0.40f, (Color?)new Color(0.84f, 0.64f, 0.34f, 0.72f)),
                    FloorPickupKind.AmuletShadowCloak => (_amuletShadowCloakTexture, 1.02f, 0.36f, (Color?)new Color(0.38f, 0.24f, 0.64f, 0.76f)),
                    FloorPickupKind.AmuletAegisWard => (_amuletAegisWardTexture, 1.02f, 0.36f, (Color?)new Color(1.00f, 0.84f, 0.24f, 0.80f)),
                    FloorPickupKind.AmuletStenchCharm => (_amuletStenchCharmTexture, 1.02f, 0.36f, (Color?)new Color(0.56f, 0.92f, 0.22f, 0.76f)),
                    FloorPickupKind.AmuletMirrorRune => (_amuletMirrorRuneTexture, 1.02f, 0.36f, (Color?)new Color(0.58f, 0.92f, 1.00f, 0.78f)),
                    FloorPickupKind.AmuletBlinkStone => (_amuletBlinkStoneTexture, 1.02f, 0.36f, (Color?)new Color(0.46f, 0.76f, 1.00f, 0.78f)),
                    FloorPickupKind.AmuletInfernoSigil => (_amuletInfernoSigilTexture, 1.02f, 0.36f, (Color?)new Color(1.00f, 0.44f, 0.14f, 0.80f)),
                    FloorPickupKind.SoulAnkh => (_soulAnkhTexture, 1.12f, 0.40f, (Color?)new Color(1.00f, 0.92f, 0.40f, 0.88f)),
                    _ => (_goldHoardTexture, 0.92f, 0.36f, null),
                };

                actor.Initialize(tex, height, shadowRadius, ringColor);
                entry = new PickupVisualEntry
                {
                    Actor = actor,
                    BobTime = (pickup.Id * 0.85f) % Mathf.Tau,
                };
                _pickupVisuals[pickup.Id] = entry;
            }

            if (hasCamFocus)
            {
                float dx = pickup.Position.X - camFocusXZ.X;
                float dz = pickup.Position.Y - camFocusXZ.Y;
                if (dx * dx + dz * dz > 26.0f * 26.0f)
                {
                    continue;
                }
            }

            entry.BobTime = (entry.BobTime + safeDelta * 3.0f) % Mathf.Tau;
            entry.Actor.UpdateWalkAnimation(entry.BobTime, isMoving: false, delta);
        }

        _stalePickupIds.Clear();
        foreach (uint id in _pickupVisuals.Keys)
        {
            if (!_activePickupIds.Contains(id))
            {
                _stalePickupIds.Add(id);
            }
        }

        for (int i = 0; i < _stalePickupIds.Count; i++)
        {
            uint staleId = _stalePickupIds[i];
            if (_pickupVisuals.TryGetValue(staleId, out PickupVisualEntry? entry))
            {
                entry.Actor.QueueFree();
                _pickupVisuals.Remove(staleId);
            }
        }
    }

    private void SyncSoulStoneVisuals(float delta)
    {
        if (Simulation == null || _soulStoneContainer == null)
        {
            return;
        }

        IReadOnlyList<SimSoulStone> stones = Simulation.SoulStones;
        for (int i = 0; i < stones.Count && i < _soulStoneVisuals.Length; i++)
        {
            SimSoulStone stone = stones[i];
            SoulStoneVisualEntry? entry = _soulStoneVisuals[i];

            if (!stone.IsActive)
            {
                if (entry != null)
                {
                    entry.Root.QueueFree();
                    _soulStoneVisuals[i] = null;
                }

                continue;
            }

            if (entry == null)
            {
                entry = CreateSoulStoneVisual(stone);
                _soulStoneContainer.AddChild(entry.Root);
                _soulStoneVisuals[i] = entry;
            }

            entry.Root.Position = new Vector3(stone.Position.X, 0.0f, stone.Position.Y);
            entry.PulseTime = (entry.PulseTime + MathF.Max(0.0f, delta) * 4.0f) % Mathf.Tau;
            entry.Actor.UpdateWalkAnimation(entry.PulseTime, isMoving: false, delta);

            float progress = stone.ReviveProgress;
            float pulse = 0.06f * MathF.Sin(entry.PulseTime * (1.0f + progress * 2.5f));
            float ringScale = Mathf.Lerp(0.85f, GameSimulation.CoopReviveRadius, progress) + pulse;
            entry.RingMesh.Scale = new Vector3(ringScale, 0.16f, ringScale);

            Color baseColor = new Color(0.42f, 0.86f, 1.00f, 0.65f).Lerp(
                new Color(1.00f, 0.92f, 0.36f, 0.95f),
                progress);
            entry.RingMaterial.AlbedoColor = baseColor;
            entry.RingMaterial.Emission = new Color(baseColor.R, baseColor.G, baseColor.B);
            entry.RingMaterial.EmissionEnergyMultiplier = Mathf.Lerp(1.2f, 3.0f, progress);
        }
    }

    private SoulStoneVisualEntry CreateSoulStoneVisual(SimSoulStone stone)
    {
        var root = new Node3D
        {
            Name = $"SoulStone_Slot{stone.OwnerSlot}",
            Position = new Vector3(stone.Position.X, 0.0f, stone.Position.Y),
        };

        _soulStoneRingMesh ??= new TorusMesh
        {
            InnerRadius = 0.84f,
            OuterRadius = 1.00f,
            Rings = 24,
            RingSegments = 8,
        };

        var ringMat = new StandardMaterial3D
        {
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = new Color(0.42f, 0.86f, 1.00f, 0.68f),
            EmissionEnabled = true,
            Emission = new Color(0.42f, 0.86f, 1.00f),
            EmissionEnergyMultiplier = 1.2f,
            RenderPriority = 3,
        };

        var ringMesh = new MeshInstance3D
        {
            Name = "ReviveRing",
            Mesh = _soulStoneRingMesh,
            MaterialOverride = ringMat,
            Position = new Vector3(0.0f, 0.06f, 0.0f),
            Scale = new Vector3(0.85f, 0.16f, 0.85f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        root.AddChild(ringMesh);

        var actor = new BillboardActor
        {
            Name = "SoulStoneBillboard",
        };
        root.AddChild(actor);
        actor.Initialize(
            texture: _soulStoneTexture,
            heightUnits: 1.45f,
            shadowRadius: 0.48f,
            playerRingColor: null);

        return new SoulStoneVisualEntry
        {
            Root = root,
            Actor = actor,
            RingMesh = ringMesh,
            RingMaterial = ringMat,
        };
    }

    private void SpawnPotionBurstRing(Vector2 position, Color color, bool isShotVial)
    {
        float startScale = 0.7f;
        float endScale = isShotVial ? 8.5f : 14.0f;
        float duration = isShotVial ? 0.36f : 0.48f;
        SpawnGroundWaveRing(position, color, startScale, endScale, duration, ringThickness: 0.14f, noiseStrength: 0.58f);
    }

    private void UpdatePotionBurstRings(float delta)
    {
        for (int i = _activePotionRings.Count - 1; i >= 0; i--)
        {
            PotionBurstRing ring = _activePotionRings[i];
            ring.Elapsed += delta;
            float t = Mathf.Clamp(ring.Elapsed / ring.Duration, 0.0f, 1.0f);
            if (t >= 1.0f)
            {
                ring.Mesh.QueueFree();
                _activePotionRings.RemoveAt(i);
                continue;
            }

            float easeOut = 1.0f - MathF.Pow(1.0f - t, 2.5f);
            float scale = Mathf.Lerp(ring.StartScale, ring.EndScale, easeOut);
            if (ring.ShaderMat != null)
            {
                ring.Mesh.Scale = new Vector3(scale, 1.0f, scale);
                ring.ShaderMat.SetShaderParameter(ParamProgress, t);
            }
            else
            {
                ring.Mesh.Scale = new Vector3(scale, 0.18f, scale);
                if (ring.Material != null)
                {
                    Color c = ring.BaseColor;
                    ring.Material.AlbedoColor = new Color(c.R, c.G, c.B, c.A * (1.0f - t));
                }
            }
        }
    }

    private void UpdateImpactPuffs(float delta)
    {
        for (int i = _activeImpactPuffs.Count - 1; i >= 0; i--)
        {
            ImpactPuff puff = _activeImpactPuffs[i];
            puff.Elapsed += delta;
            float t = Mathf.Clamp(puff.Elapsed / puff.Duration, 0.0f, 1.0f);
            if (t >= 1.0f)
            {
                puff.Mesh.QueueFree();
                _activeImpactPuffs.RemoveAt(i);
                continue;
            }

            if (puff.UseOrbitHelix)
            {
                puff.OrbitAngle += puff.OrbitAngularSpeed * delta;
                float radius = puff.OrbitRadius * (1.0f - t * 0.25f);
                float nextY = puff.Mesh.Position.Y + puff.Velocity.Y * delta;
                puff.Mesh.Position = new Vector3(
                    puff.OrbitCenter.X + MathF.Cos(puff.OrbitAngle) * radius,
                    nextY,
                    puff.OrbitCenter.Y + MathF.Sin(puff.OrbitAngle) * radius);
            }
            else if (puff.Velocity != Vector3.Zero || puff.Gravity != 0.0f)
            {
                Vector3 vel = puff.Velocity;
                if (puff.Drag > 0.0f)
                {
                    vel *= MathF.Exp(-puff.Drag * delta);
                }

                vel.Y -= puff.Gravity * delta;
                puff.Velocity = vel;

                Vector3 nextPos = puff.Mesh.Position + vel * delta;
                if (nextPos.Y < 0.06f && vel.Y < 0.0f)
                {
                    nextPos.Y = 0.06f;
                    if (puff.FloorBounce > 0.0f)
                    {
                        puff.Velocity = new Vector3(vel.X * 0.60f, -vel.Y * puff.FloorBounce, vel.Z * 0.60f);
                    }
                }

                puff.Mesh.Position = nextPos;
            }

            if (puff.AngularVelocity != Vector3.Zero)
            {
                puff.Mesh.Rotation += puff.AngularVelocity * delta;
            }

            float ease = puff.UseOrbitHelix ? t : (1.0f - (1.0f - t) * (1.0f - t));
            float scale = Mathf.Lerp(puff.StartScale, puff.EndScale, ease);
            puff.Mesh.Scale = Vector3.One * scale;
            if (puff.ShaderMat != null)
            {
                puff.ShaderMat.SetShaderParameter(ParamProgress, t);
            }
            else if (puff.Material != null)
            {
                Color c = puff.BaseColor;
                puff.Material.AlbedoColor = new Color(c.R, c.G, c.B, c.A * (1.0f - t));
            }
        }
    }

    private static Color GetHeroImpactColor(HeroClass heroClass)
    {
        // Strict no-gore feedback: stone dust/pebble flash for Vesper, arcane sparks for others.
        return heroClass switch
        {
            HeroClass.Vesper => new Color(0.72f, 0.78f, 0.86f, 0.85f),
            HeroClass.Grokk => new Color(1.00f, 0.68f, 0.42f, 0.82f),
            HeroClass.Malachar => new Color(1.00f, 0.82f, 0.34f, 0.82f),
            HeroClass.Nyx => new Color(0.55f, 0.96f, 0.62f, 0.82f),
            HeroClass.Mythic => new Color(0.56f, 0.99f, 0.96f, 0.86f),
            _ => new Color(0.95f, 0.95f, 0.95f, 0.80f),
        };
    }

    private static Color GetPotionBurstColor(HeroClass heroClass)
    {
        return heroClass switch
        {
            HeroClass.Grokk => new Color(1.00f, 0.24f, 0.14f, 0.88f),    // Bloodrage crimson
            HeroClass.Vesper => new Color(0.52f, 0.78f, 1.00f, 0.88f),   // Petrify stone-ice blue
            HeroClass.Malachar => new Color(1.00f, 0.64f, 0.14f, 0.92f), // Summon Pit hellmouth amber
            HeroClass.Nyx => new Color(0.28f, 0.92f, 0.56f, 0.86f),      // Shadowstep emerald-shadow
            HeroClass.Mythic => new Color(0.32f, 0.98f, 0.94f, 0.90f),   // Sanctuary Bloom moonlight cyan
            _ => new Color(0.82f, 0.64f, 1.00f, 0.85f),
        };
    }

    private static Color GetPickupCollectColor(FloorPickupKind kind)
    {
        return kind switch
        {
            FloorPickupKind.GoldHoard => new Color(1.00f, 0.86f, 0.24f, 0.88f),
            FloorPickupKind.SoulVial => new Color(0.68f, 0.38f, 1.00f, 0.88f),
            FloorPickupKind.RoastHaunch => new Color(0.38f, 0.96f, 0.48f, 0.86f),
            FloorPickupKind.MeadFlask => new Color(0.98f, 0.78f, 0.32f, 0.86f),
            FloorPickupKind.TaintedMead => new Color(0.56f, 0.96f, 0.24f, 0.88f),
            FloorPickupKind.BoneKey => new Color(0.94f, 0.90f, 0.74f, 0.88f),
            FloorPickupKind.CursedChest => new Color(0.88f, 0.28f, 0.66f, 0.90f),
            FloorPickupKind.BlackVial => new Color(0.46f, 0.26f, 0.68f, 0.90f),
            FloorPickupKind.UpgradeIronbarkDraught => new Color(0.56f, 0.78f, 0.46f, 0.90f),
            FloorPickupKind.UpgradeArcaneDraught => new Color(0.58f, 0.44f, 1.00f, 0.90f),
            FloorPickupKind.UpgradeOgresDraught => new Color(0.98f, 0.54f, 0.24f, 0.90f),
            FloorPickupKind.UpgradeQuicksilverDraught => new Color(0.70f, 0.94f, 1.00f, 0.90f),
            FloorPickupKind.UpgradeBerserkersDraught => new Color(0.98f, 0.30f, 0.24f, 0.90f),
            FloorPickupKind.UpgradeMulesSatchel => new Color(0.88f, 0.68f, 0.34f, 0.90f),
            FloorPickupKind.AmuletShadowCloak => new Color(0.42f, 0.26f, 0.72f, 0.92f),
            FloorPickupKind.AmuletAegisWard => new Color(1.00f, 0.86f, 0.28f, 0.92f),
            FloorPickupKind.AmuletStenchCharm => new Color(0.58f, 0.94f, 0.24f, 0.92f),
            FloorPickupKind.AmuletMirrorRune => new Color(0.60f, 0.94f, 1.00f, 0.92f),
            FloorPickupKind.AmuletBlinkStone => new Color(0.48f, 0.78f, 1.00f, 0.92f),
            FloorPickupKind.AmuletInfernoSigil => new Color(1.00f, 0.46f, 0.14f, 0.92f),
            FloorPickupKind.SoulAnkh => new Color(1.00f, 0.94f, 0.42f, 0.95f),
            _ => new Color(0.95f, 0.95f, 0.95f, 0.82f),
        };
    }
}
