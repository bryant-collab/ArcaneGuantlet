using System;
using System.Collections.Generic;
using System.Diagnostics;
using ArcaneGuantlet.Combat;
using ArcaneGuantlet.Core;
using ArcaneGuantlet.Entities;
using Godot;

namespace ArcaneGuantlet.Net;

/// <summary>
/// Event payload emitted on clients when the host transitions to a new floor or treasure room.
/// </summary>
public readonly record struct FloorTransitionInfo(
    int FloorNumber,
    ulong RunSeed,
    bool IsTreasureRoom,
    int TreasureReturnFloor,
    float TreasureTimer,
    DungeonMutationState DungeonMutations);

/// <summary>
/// Event payload emitted on clients when the host declares match victory or game over.
/// </summary>
public readonly record struct MatchOverInfo(
    bool IsVictory,
    bool CanContinueEndless,
    int FloorReached,
    int[] FinalScores);

/// <summary>
/// Synchronized milestone Stat Boost Shop state broadcast from host to clients.
/// </summary>
public readonly record struct StatBoostShopStateInfo(
    bool IsOpen,
    StatBoostMilestoneTier Tiers,
    int FloorNumber,
    byte ReadySlotMask,
    byte ActiveHumanMask);

/// <summary>
/// Authoritative result of a stat boost purchase request.
/// </summary>
public readonly record struct StatBoostPurchaseResultInfo(
    int Slot,
    StatBoostId BoostId,
    int NewRank,
    int NewScore,
    bool Success,
    string Message);

/// <summary>
/// Host-authoritative online match coordinator over <see cref="INetTransport"/>.
/// Manages 60 Hz client inputs, 30 Hz packed <see cref="WorldSnapshot"/> broadcasts,
/// reliable <see cref="SimEvent"/> / floor / roster / pause / match-over messages,
/// client-side prediction &amp; ~100ms interpolation, mid-run drop-in, graceful leave,
/// 60-second Soul Stone disconnect hold &amp; reconnection, and host-disconnect handling.
/// </summary>
public sealed class MatchNetSession : IDisposable
{
    public const float DisconnectHoldDurationSeconds = 60.0f;
    public const int SnapshotSendIntervalTicks = 2; // 60 Hz / 2 = 30 Hz
    public const int MaxQueuedInputsPerClient = 10;
    public const int MaxInputRepeatTicksOnJitter = 6;
    private const long RejectDisconnectDelayMs = 250;

    private readonly INetTransport _transport;
    private readonly LobbyNetSession _lobbySession;
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private readonly Dictionary<int, int> _peerToSlot = new();
    private readonly int[] _slotToPeer = new int[GameSimulation.MaxPlayers];
    private readonly HashSet<int> _gracefulLeavePeers = new();
    private readonly Dictionary<int, long> _pendingRejectDisconnects = new();
    private readonly List<int> _expiredRejectPeers = new();

    private readonly PlayerSlotConfig[] _slots = new PlayerSlotConfig[GameSimulation.MaxPlayers];
    private readonly ulong[] _slotSessionTokens = new ulong[GameSimulation.MaxPlayers];
    private readonly bool[] _slotConnected = new bool[GameSimulation.MaxPlayers];
    private readonly float[] _disconnectHoldSeconds = new float[GameSimulation.MaxPlayers];
    private readonly uint[] _lastProcessedInputSeq = new uint[GameSimulation.MaxPlayers];
    private readonly uint[] _highestReceivedInputSeq = new uint[GameSimulation.MaxPlayers];
    private readonly bool[] _hasReceivedInputSeq = new bool[GameSimulation.MaxPlayers];
    private readonly Queue<NetProtocol.SequencedPlayerInput>[] _clientInputQueues = new Queue<NetProtocol.SequencedPlayerInput>[GameSimulation.MaxPlayers];
    private readonly PlayerInput[] _lastAppliedInputs = new PlayerInput[GameSimulation.MaxPlayers];
    private readonly int[] _missedInputTicks = new int[GameSimulation.MaxPlayers];
    private readonly PlayerInput[] _hostTickInputs = new PlayerInput[GameSimulation.MaxPlayers];
    private readonly NpcTeammateAI _npcAi = new();

    private readonly WorldSnapshot _hostSnapshot = new();
    private readonly NetPacketWriter _snapshotWriter = new(1024);
    private readonly DungeonMutationState _scratchMutations = new();
    private readonly List<SimEvent> _scratchEvents = new(32);
    private readonly NetProtocol.RosterSlotInfo[] _scratchRoster = new NetProtocol.RosterSlotInfo[GameSimulation.MaxPlayers];

    private GameSimulation? _simulation;
    private MatchConfig? _config;
    private uint _snapshotSeq;
    private int _ticksSinceSnapshot;
    private float _maintenanceSnapshotAccumulator;
    private float _floorElapsed;
    private bool _matchOverBroadcasted;
    private byte _statBoostShopPurchasedMask;
    private byte _victoryStatBoostPurchasedMask;
    private bool _disposed;

    public ClientPredictor Predictor { get; } = new();
    public SnapshotInterpolator Interpolator { get; } = new();

    public bool IsActive { get; private set; }
    public bool IsHost { get; private set; }
    public int LocalSlot { get; private set; }
    public bool IsPausedBetweenFloors { get; private set; }
    public bool IsStatBoostShopOpen { get; private set; }
    public StatBoostMilestoneTier ActiveStatBoostShopTiers { get; private set; }
    public int ActiveStatBoostShopFloor { get; private set; }
    public byte StatBoostShopReadyMask { get; private set; }
    public byte StatBoostShopActiveHumanMask { get; private set; }
    public double NowSeconds => _clock.Elapsed.TotalSeconds;

    public event Action<IReadOnlyList<SimEvent>>? RemoteSimEventsReceived;
    public event Action<FloorTransitionInfo>? FloorTransitionReceived;
    public event Action<NetProtocol.RosterSlotInfo[]>? RosterUpdated;
    public event Action<bool>? PauseBetweenFloorsChanged;
    public event Action<MatchOverInfo>? MatchOverReceived;
    public event Action<StatBoostShopStateInfo>? StatBoostShopStateChanged;
    public event Action<StatBoostPurchaseResultInfo>? StatBoostPurchaseResultReceived;
    public event Action<string>? HostDisconnected;

    public MatchNetSession(INetTransport transport, LobbyNetSession lobbySession)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _lobbySession = lobbySession ?? throw new ArgumentNullException(nameof(lobbySession));

        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            _slots[i] = new PlayerSlotConfig(i, false, string.Empty, (HeroClass)i, false);
            _clientInputQueues[i] = new Queue<NetProtocol.SequencedPlayerInput>(MaxQueuedInputsPerClient);
        }

        _transport.PeerDisconnected += OnPeerDisconnected;
        _transport.DisconnectedFromHost += OnDisconnectedFromHost;
        _transport.PacketReceived += OnPacketReceived;
    }

    /// <summary>
    /// Takes ownership of the active online match over <see cref="INetTransport"/>.
    /// Pass <paramref name="resetPredictorToMapSpawn"/> = false for mid-run drop-in so the client
    /// waits for the first authoritative <see cref="WorldSnapshot"/> before initializing prediction.
    /// </summary>
    public void BeginMatch(MatchConfig config, GameSimulation simulation, bool resetPredictorToMapSpawn = true)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(simulation);

        ResetInternalState();

        _config = config.Clone();
        _simulation = simulation;
        IsActive = true;
        IsHost = _config.IsHost && _transport.IsHost;
        LocalSlot = Math.Clamp(_config.LocalSlot, 0, GameSimulation.MaxPlayers - 1);
        IsPausedBetweenFloors = false;
        IsStatBoostShopOpen = false;
        ActiveStatBoostShopTiers = StatBoostMilestoneTier.None;
        ActiveStatBoostShopFloor = 0;
        StatBoostShopReadyMask = 0;
        StatBoostShopActiveHumanMask = 0;
        _statBoostShopPurchasedMask = 0;
        _victoryStatBoostPurchasedMask = 0;
        _matchOverBroadcasted = false;

        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            _slots[i] = _config.Slots[i].Clone();
            _slotSessionTokens[i] = i < _lobbySession.SlotSessionTokens.Count ? _lobbySession.SlotSessionTokens[i] : 0UL;
            _slotConnected[i] = false;
            _disconnectHoldSeconds[i] = 0.0f;
            _lastProcessedInputSeq[i] = 0;
            _highestReceivedInputSeq[i] = 0;
            _hasReceivedInputSeq[i] = false;
            _clientInputQueues[i].Clear();
            _lastAppliedInputs[i] = PlayerInput.Empty;
            _missedInputTicks[i] = 0;
        }

        if (IsHost)
        {
            _lobbySession.DelegateMidRunJoinsExternally = true;
            _slotConnected[0] = true;
            _slotToPeer[0] = _transport.LocalPeerId;

            foreach (KeyValuePair<int, int> kvp in _lobbySession.PeerToSlot)
            {
                int peerId = kvp.Key;
                int slot = kvp.Value;
                if (slot > 0 && slot < GameSimulation.MaxPlayers)
                {
                    _peerToSlot[peerId] = slot;
                    _slotToPeer[slot] = peerId;
                    _slotConnected[slot] = true;
                }
            }

            for (int i = 1; i < GameSimulation.MaxPlayers; i++)
            {
                if (_slots[i].Occupied && _slots[i].IsNpc)
                {
                    _slotConnected[i] = true;
                }
            }

            BroadcastRosterSync();
        }
        else
        {
            for (int i = 0; i < GameSimulation.MaxPlayers; i++)
            {
                _slotConnected[i] = _slots[i].Occupied;
            }

            if (resetPredictorToMapSpawn)
            {
                SimHeroState localHero = simulation.Heroes[LocalSlot];
                Vector2 startPos = localHero.IsActive
                    ? localHero.Position
                    : (simulation.CurrentMap != null ? simulation.CurrentMap.HeroSpawns[LocalSlot] : Vector2.Zero);
                Predictor.Reset(startPos, localHero.AimDirection);
            }
        }
    }

    /// <summary>
    /// Ends the online match cleanly. If called by a client with <paramref name="sendGracefulLeave"/>,
    /// sends <see cref="NetMessageType.MatchLeave"/> reliably so the host drops their items and frees their slot.
    /// </summary>
    public void EndMatch(bool sendGracefulLeave)
    {
        if (!IsActive)
        {
            return;
        }

        if (!IsHost && sendGracefulLeave && _transport.State == NetTransportState.Connected)
        {
            _transport.SendReliable(INetTransport.HostPeerId, NetProtocol.WriteMatchLeave());
            _transport.Poll();
        }

        _lobbySession.DelegateMidRunJoinsExternally = false;
        ResetInternalState();
    }

    /// <summary>
    /// Host-only: toggles between-levels pause state and syncs it reliably to all clients.
    /// Per design rules, pausing is only permitted between levels (e.g. during victory prompt).
    /// </summary>
    public bool TrySetPauseBetweenFloors(bool paused)
    {
        if (!IsActive || !IsHost || _simulation == null)
        {
            return false;
        }

        if (IsPausedBetweenFloors == paused)
        {
            return true;
        }

        IsPausedBetweenFloors = paused;
        _transport.BroadcastReliable(NetProtocol.WritePauseBetweenFloors(paused));
        PauseBetweenFloorsChanged?.Invoke(paused);
        return true;
    }

    /// <summary>
    /// Host-only: notifies clients that the host continued into the Endless Loop (Floor 21+)
    /// from the Campaign Victory prompt.
    /// </summary>
    public void NotifyHostEndlessLoopContinued()
    {
        if (!IsActive || !IsHost || _simulation == null)
        {
            return;
        }

        _matchOverBroadcasted = false;
        IsPausedBetweenFloors = false;
        IsStatBoostShopOpen = false;
        ActiveStatBoostShopTiers = StatBoostMilestoneTier.None;
        ActiveStatBoostShopFloor = 0;
        StatBoostShopReadyMask = 0;
        StatBoostShopActiveHumanMask = 0;
        _statBoostShopPurchasedMask = 0;
        _victoryStatBoostPurchasedMask = 0;
        _floorElapsed = 0.0f;
        BroadcastFloorTransition();
    }

    /// <summary>
    /// Host-only: opens the synchronized milestone Stat Boost Shop for all players.
    /// </summary>
    public bool OpenStatBoostShop(StatBoostMilestoneTier tiers, int floorNumber)
    {
        if (!IsActive || !IsHost || _simulation == null || tiers == StatBoostMilestoneTier.None)
        {
            return false;
        }

        IsStatBoostShopOpen = true;
        ActiveStatBoostShopTiers = tiers;
        ActiveStatBoostShopFloor = Math.Max(1, floorNumber);
        StatBoostShopReadyMask = 0;
        _statBoostShopPurchasedMask = 0;
        StatBoostShopActiveHumanMask = ComputeActiveHumanSlotMask();
        BroadcastStatBoostShopState();
        return true;
    }

    /// <summary>
    /// Host-only: closes the synchronized milestone Stat Boost Shop and resumes gameplay.
    /// </summary>
    public void CloseStatBoostShop()
    {
        if (!IsActive || !IsHost || !IsStatBoostShopOpen)
        {
            return;
        }

        IsStatBoostShopOpen = false;
        ActiveStatBoostShopTiers = StatBoostMilestoneTier.None;
        ActiveStatBoostShopFloor = 0;
        StatBoostShopReadyMask = 0;
        StatBoostShopActiveHumanMask = 0;
        BroadcastStatBoostShopState();
    }

    /// <summary>
    /// Requests a stat boost purchase for the local player (executed authoritatively on host).
    /// </summary>
    public void RequestStatBoostPurchase(StatBoostId boostId)
    {
        if (!IsActive || _simulation == null || !StatBoostCatalog.IsValidId(boostId))
        {
            return;
        }

        if (IsHost)
        {
            ProcessAuthoritativeStatBoostPurchase(LocalSlot, boostId, senderPeerId: -1);
            return;
        }

        _transport.SendReliable(INetTransport.HostPeerId, NetProtocol.WriteStatBoostPurchaseRequest(boostId));
    }

    /// <summary>
    /// Marks the local player ready (or not ready) to leave the milestone Stat Boost Shop.
    /// When all connected human players are ready, the host closes the shop automatically.
    /// </summary>
    public void SetLocalStatBoostShopReady(bool ready)
    {
        if (!IsActive || !IsStatBoostShopOpen)
        {
            return;
        }

        if (IsHost)
        {
            UpdateHostStatBoostShopReady(LocalSlot, ready);
            return;
        }

        _transport.SendReliable(INetTransport.HostPeerId, NetProtocol.WriteStatBoostShopReady(ready));
    }

    private byte ComputeActiveHumanSlotMask()
    {
        byte mask = 0;
        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            if (_slots[i].Occupied && !_slots[i].IsNpc && (i == 0 || _slotConnected[i]))
            {
                mask |= (byte)(1 << i);
            }
        }

        return mask;
    }

    private void BroadcastStatBoostShopState()
    {
        byte[] packet = NetProtocol.WriteStatBoostShopState(
            IsStatBoostShopOpen,
            ActiveStatBoostShopTiers,
            ActiveStatBoostShopFloor,
            StatBoostShopReadyMask,
            StatBoostShopActiveHumanMask);
        _transport.BroadcastReliable(packet);
        StatBoostShopStateChanged?.Invoke(new StatBoostShopStateInfo(
            IsStatBoostShopOpen,
            ActiveStatBoostShopTiers,
            ActiveStatBoostShopFloor,
            StatBoostShopReadyMask,
            StatBoostShopActiveHumanMask));
    }

    private void UpdateHostStatBoostShopReady(int slot, bool ready)
    {
        if (!IsHost || !IsStatBoostShopOpen || slot < 0 || slot >= GameSimulation.MaxPlayers)
        {
            return;
        }

        byte bit = (byte)(1 << slot);
        if (ready)
        {
            StatBoostShopReadyMask |= bit;
        }
        else
        {
            StatBoostShopReadyMask &= (byte)~bit;
        }

        StatBoostShopActiveHumanMask = ComputeActiveHumanSlotMask();
        if (StatBoostShopActiveHumanMask != 0
            && (StatBoostShopReadyMask & StatBoostShopActiveHumanMask) == StatBoostShopActiveHumanMask)
        {
            CloseStatBoostShop();
            return;
        }

        BroadcastStatBoostShopState();
    }

    private void ProcessAuthoritativeStatBoostPurchase(int slot, StatBoostId boostId, int senderPeerId)
    {
        if (_simulation == null)
        {
            return;
        }

        StatBoostMilestoneTier allowedTiers = StatBoostMilestoneTier.None;
        if (IsStatBoostShopOpen)
        {
            allowedTiers |= ActiveStatBoostShopTiers;
        }

        if (_simulation.IsCampaignVictoryPromptActive || _simulation.IsRunVictoryComplete)
        {
            allowedTiers |= StatBoostMilestoneTier.Level20;
        }

        bool isVictoryPurchase = !IsStatBoostShopOpen
            && (_simulation.IsCampaignVictoryPromptActive || _simulation.IsRunVictoryComplete);
        byte slotBit = (byte)(1 << Math.Clamp(slot, 0, GameSimulation.MaxPlayers - 1));
        bool alreadyPurchased = isVictoryPurchase
            ? (_victoryStatBoostPurchasedMask & slotBit) != 0
            : (_statBoostShopPurchasedMask & slotBit) != 0;

        bool success;
        int newRank = 0;
        int remainingScore = slot >= 0 && slot < GameSimulation.MaxPlayers ? _simulation.Heroes[slot].Score : 0;
        string error;
        if (alreadyPurchased)
        {
            success = false;
            error = "Only 1 stat boost purchase is allowed per milestone screen.";
        }
        else
        {
            success = _simulation.TryPurchaseStatBoost(
                slot,
                boostId,
                allowedTiers,
                out newRank,
                out _,
                out remainingScore,
                out error,
                isMultiplayer: true);
        }

        if (success)
        {
            if (isVictoryPurchase)
            {
                _victoryStatBoostPurchasedMask |= slotBit;
            }
            else
            {
                _statBoostShopPurchasedMask |= slotBit;
            }

            _slots[slot].StatBoosts.CopyFrom(_simulation.Heroes[slot].StatBoosts);
            byte[] packet = NetProtocol.WriteStatBoostPurchaseResult(
                slot,
                boostId,
                newRank,
                remainingScore,
                success: true,
                message: string.Empty);
            _transport.BroadcastReliable(packet);
            StatBoostPurchaseResultReceived?.Invoke(new StatBoostPurchaseResultInfo(
                slot,
                boostId,
                newRank,
                remainingScore,
                Success: true,
                Message: string.Empty));
        }
        else
        {
            if (senderPeerId > 0)
            {
                byte[] packet = NetProtocol.WriteStatBoostPurchaseResult(
                    slot,
                    boostId,
                    newRank,
                    remainingScore,
                    success: false,
                    message: error);
                _transport.SendReliable(senderPeerId, packet);
            }
            else
            {
                StatBoostPurchaseResultReceived?.Invoke(new StatBoostPurchaseResultInfo(
                    slot,
                    boostId,
                    newRank,
                    remainingScore,
                    Success: false,
                    Message: error));
            }
        }
    }

    /// <summary>
    /// Host-only: advances one 60 Hz authoritative simulation tick, consumes queued client inputs,
    /// ticks 60s disconnect hold timers, broadcasts reliable events/transitions, and broadcasts
    /// 30 Hz packed <see cref="WorldSnapshot"/>s on the unreliable channel.
    /// </summary>
    public void StepHostTick(PlayerInput hostLocalInput)
    {
        if (!IsActive || !IsHost || _simulation == null)
        {
            return;
        }

        ProcessPendingRejectDisconnects();
        TickDisconnectHoldTimers(GameSimulation.FixedDelta);

        if (!IsPausedBetweenFloors && !IsStatBoostShopOpen)
        {
            _floorElapsed += GameSimulation.FixedDelta;
            BuildHostTickInputs(hostLocalInput);
            _simulation.Step(_hostTickInputs);

            IReadOnlyList<SimEvent> tickEvents = _simulation.Events;
            if (tickEvents.Count > 0)
            {
                bool floorLoaded = false;
                for (int i = 0; i < tickEvents.Count; i++)
                {
                    if (tickEvents[i].Kind == SimEventKind.FloorLoaded)
                    {
                        floorLoaded = true;
                        break;
                    }
                }

                if (floorLoaded)
                {
                    _floorElapsed = 0.0f;
                    BroadcastFloorTransition();
                    if (_simulation.TryConsumePendingMilestoneShop(out StatBoostMilestoneTier tiers, out int milestoneFloor))
                    {
                        OpenStatBoostShop(tiers, milestoneFloor);
                    }
                }

                _transport.BroadcastReliable(NetProtocol.WriteSimEventsBatch(tickEvents));
            }

            if (!_matchOverBroadcasted
                && (_simulation.IsRunOver
                    || _simulation.IsCampaignVictoryPromptActive
                    || _simulation.IsRunVictoryComplete))
            {
                _matchOverBroadcasted = true;
                Span<int> scores = stackalloc int[GameSimulation.MaxPlayers];
                for (int i = 0; i < GameSimulation.MaxPlayers; i++)
                {
                    scores[i] = _simulation.Heroes[i].Score;
                }

                bool isVictory = !_simulation.IsRunOver;
                bool canContinue = _simulation.IsCampaignVictoryPromptActive;
                _transport.BroadcastReliable(NetProtocol.WriteMatchOver(
                    isVictory,
                    canContinue,
                    _simulation.CurrentFloor,
                    scores));
            }
        }

        _ticksSinceSnapshot++;
        if (_ticksSinceSnapshot >= SnapshotSendIntervalTicks)
        {
            _ticksSinceSnapshot = 0;
            BroadcastWorldSnapshot();
        }
    }

    /// <summary>
    /// Host-only maintenance tick used when the match is paused between levels or showing the
    /// Floor 20 Victory / Game Over overlay so pending reject disconnects, 60s hold timers,
    /// and periodic keepalive snapshots continue operating cleanly.
    /// </summary>
    public void StepHostMaintenance(float dt)
    {
        if (!IsActive || !IsHost || _simulation == null)
        {
            return;
        }

        float safeDt = MathF.Max(0.0f, dt);
        ProcessPendingRejectDisconnects();
        TickDisconnectHoldTimers(safeDt);

        _maintenanceSnapshotAccumulator += safeDt;
        if (_maintenanceSnapshotAccumulator >= 0.10f)
        {
            _maintenanceSnapshotAccumulator = 0.0f;
            BroadcastWorldSnapshot();
        }
    }

    /// <summary>
    /// Client-only: runs one 60 Hz local prediction tick and sends the sequenced input
    /// (with 3-tick redundancy) to the host on the unreliable channel.
    /// Skips sending when the local hero cannot be controlled (dead, paused, or Game Over).
    /// </summary>
    public void StepClientTick(PlayerInput localInput)
    {
        if (!IsActive || IsHost || _simulation == null)
        {
            return;
        }

        SimHeroState localHero = _simulation.Heroes[LocalSlot];
        bool canControl = localHero.IsInPlay
            && !IsPausedBetweenFloors
            && !_simulation.IsRunOver
            && !_simulation.IsCampaignVictoryPromptActive
            && !_simulation.IsRunVictoryComplete;

        if (!canControl || !Predictor.IsInitialized)
        {
            return;
        }

        PlayerInput effectiveInput = localInput.Sanitize();
        WorldSnapshot? latest = Interpolator.LatestSnapshot;
        Rect2? sharedBounds = GameSimulation.ComputeSharedScreenBounds(_simulation.Heroes);

        Span<NetProtocol.SequencedPlayerInput> recentInputs = stackalloc NetProtocol.SequencedPlayerInput[NetProtocol.MaxRedundantInputsPerPacket];
        Predictor.PredictStep(
            rawInput: effectiveInput,
            map: _simulation.CurrentMap,
            playableBounds: _simulation.PlayableBounds,
            moveSpeed: GameSimulation.GetHeroMoveSpeed(localHero),
            collisionRadius: localHero.CollisionRadius,
            ignoresInteriorWalls: localHero.IgnoresInteriorWalls,
            generators: latest?.Generators,
            recentPacketOutputs: recentInputs,
            out int recentCount,
            sharedScreenBounds: sharedBounds);

        if (recentCount > 0 && _transport.State == NetTransportState.Connected)
        {
            byte[] packet = NetProtocol.WriteClientInput(recentInputs[..recentCount]);
            _transport.SendUnreliable(INetTransport.HostPeerId, packet);
        }
    }

    /// <summary>
    /// Client-only: samples the ~100ms interpolated world snapshot for rendering.
    /// </summary>
    public bool TrySampleClientSnapshot(out WorldSnapshot sampled)
    {
        return Interpolator.TrySample(NowSeconds, out sampled);
    }

    /// <summary>
    /// Returns a copy of the current 4-slot display names array for HUD sync.
    /// </summary>
    public void CopyPlayerNames(string[] destination)
    {
        int count = Math.Min(destination.Length, GameSimulation.MaxPlayers);
        for (int i = 0; i < count; i++)
        {
            destination[i] = _slots[i].Occupied ? _slots[i].DisplayName : string.Empty;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _transport.PeerDisconnected -= OnPeerDisconnected;
        _transport.DisconnectedFromHost -= OnDisconnectedFromHost;
        _transport.PacketReceived -= OnPacketReceived;
        EndMatch(sendGracefulLeave: false);
    }

    private void BuildHostTickInputs(PlayerInput hostLocalInput)
    {
        Array.Clear(_hostTickInputs, 0, _hostTickInputs.Length);
        _hostTickInputs[0] = hostLocalInput.Sanitize();

        for (int slot = 1; slot < GameSimulation.MaxPlayers; slot++)
        {
            if (!_slots[slot].Occupied || !_slotConnected[slot])
            {
                continue;
            }

            if (_slots[slot].IsNpc)
            {
                if (_simulation != null)
                {
                    _hostTickInputs[slot] = _npcAi.ComputeInput(_simulation, slot, _slots);
                }

                continue;
            }

            Queue<NetProtocol.SequencedPlayerInput> queue = _clientInputQueues[slot];
            if (queue.Count > 0)
            {
                NetProtocol.SequencedPlayerInput entry = queue.Dequeue();
                _lastProcessedInputSeq[slot] = entry.Sequence;
                _lastAppliedInputs[slot] = entry.Input;
                _missedInputTicks[slot] = 0;
                _hostTickInputs[slot] = entry.Input;
            }
            else
            {
                // Brief UDP jitter guard: repeat movement/aim for a few ticks without re-triggering edge buttons.
                _missedInputTicks[slot]++;
                if (_missedInputTicks[slot] <= MaxInputRepeatTicksOnJitter)
                {
                    PlayerInput prev = _lastAppliedInputs[slot];
                    InputButtons heldButtons = prev.Buttons & (InputButtons.Fire | InputButtons.Melee);
                    _hostTickInputs[slot] = new PlayerInput(prev.Move, prev.Aim, heldButtons);
                }
                else
                {
                    _hostTickInputs[slot] = PlayerInput.Empty;
                }
            }
        }
    }

    private void TickDisconnectHoldTimers(float dt)
    {
        if (_simulation == null)
        {
            return;
        }

        bool rosterChanged = false;
        for (int slot = 1; slot < GameSimulation.MaxPlayers; slot++)
        {
            if (_disconnectHoldSeconds[slot] <= 0.0f)
            {
                continue;
            }

            _disconnectHoldSeconds[slot] = MathF.Max(0.0f, _disconnectHoldSeconds[slot] - dt);
            if (_disconnectHoldSeconds[slot] <= 0.0f)
            {
                _simulation.ExpireDisconnectedHero(slot);
                ClearSlotConfig(slot);
                rosterChanged = true;
            }
        }

        if (rosterChanged)
        {
            BroadcastRosterSync();
        }
    }

    private void BroadcastWorldSnapshot()
    {
        if (_simulation == null)
        {
            return;
        }

        _snapshotSeq++;
        _hostSnapshot.CaptureFromHost(
            simulation: _simulation,
            snapshotSeq: _snapshotSeq,
            floorElapsed: _floorElapsed,
            isPausedBetweenFloors: IsPausedBetweenFloors,
            lastProcessedInputSeq: _lastProcessedInputSeq,
            slotConnected: _slotConnected,
            slotDisconnectHoldSeconds: _disconnectHoldSeconds);

        _snapshotWriter.Reset();
        _hostSnapshot.WriteTo(_snapshotWriter);
        _transport.BroadcastUnreliable(_snapshotWriter.WrittenSpan);
    }

    private void BroadcastFloorTransition()
    {
        if (_simulation == null)
        {
            return;
        }

        _simulation.CaptureDungeonMutations(_scratchMutations);
        byte[] packet = NetProtocol.WriteFloorTransition(
            floorNumber: _simulation.CurrentFloor,
            runSeed: _simulation.RunSeed,
            isTreasureRoom: _simulation.IsInTreasureRoom,
            treasureReturnFloor: _simulation.TreasureReturnFloor,
            treasureTimer: _simulation.TreasureRoomTimer,
            snapshotSeqWatermark: _snapshotSeq,
            mutations: _scratchMutations);
        _transport.BroadcastReliable(packet);
    }

    private void BroadcastRosterSync()
    {
        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            _scratchRoster[i] = new NetProtocol.RosterSlotInfo(
                SlotIndex: i,
                Occupied: _slots[i].Occupied,
                Connected: _slots[i].Occupied && _slotConnected[i],
                DisconnectHoldSeconds: _disconnectHoldSeconds[i],
                DisplayName: _slots[i].DisplayName,
                HeroClass: _slots[i].HeroClass,
                IsNpc: _slots[i].Occupied && _slots[i].IsNpc);
        }

        _transport.BroadcastReliable(NetProtocol.WriteRosterSync(_scratchRoster));
        RosterUpdated?.Invoke(_scratchRoster);
    }

    private void OnPacketReceived(int senderPeerId, byte[] data, bool reliable)
    {
        if (!IsActive || _simulation == null)
        {
            return;
        }

        if (!NetProtocol.TryPeekMessageType(data, out NetMessageType messageType))
        {
            return;
        }

        if (IsHost)
        {
            HandleHostPacket(senderPeerId, messageType, data);
        }
        else
        {
            HandleClientPacket(senderPeerId, messageType, data);
        }
    }

    private void HandleHostPacket(int senderPeerId, NetMessageType messageType, byte[] data)
    {
        switch (messageType)
        {
            case NetMessageType.ClientInput:
                HandleHostClientInput(senderPeerId, data);
                break;

            case NetMessageType.MatchLeave:
            case NetMessageType.LobbyLeave:
                HandleHostGracefulLeave(senderPeerId);
                break;

            case NetMessageType.LobbyHello:
                if (NetProtocol.TryReadLobbyHello(
                    data,
                    out byte helloVer,
                    out string helloName,
                    out HeroClass helloHero,
                    out ulong helloToken,
                    out StatBoostLoadout helloBoosts))
                {
                    HandleHostDropInOrReconnect(senderPeerId, helloVer, helloName, helloHero, helloToken, helloBoosts);
                }
                else
                {
                    RejectDropInPeer(senderPeerId, "Malformed join handshake.");
                }
                break;

            case NetMessageType.DropInRequest:
                if (NetProtocol.TryReadDropInRequest(
                    data,
                    out byte dropVer,
                    out string dropName,
                    out HeroClass dropHero,
                    out ulong dropToken,
                    out StatBoostLoadout dropBoosts))
                {
                    HandleHostDropInOrReconnect(senderPeerId, dropVer, dropName, dropHero, dropToken, dropBoosts);
                }
                else
                {
                    RejectDropInPeer(senderPeerId, "Malformed drop-in request.");
                }
                break;

            case NetMessageType.StatBoostPurchaseRequest:
                if (_peerToSlot.TryGetValue(senderPeerId, out int buyerSlot)
                    && NetProtocol.TryReadStatBoostPurchaseRequest(data, out StatBoostId reqBoostId))
                {
                    ProcessAuthoritativeStatBoostPurchase(buyerSlot, reqBoostId, senderPeerId);
                }
                break;

            case NetMessageType.StatBoostShopReady:
                if (_peerToSlot.TryGetValue(senderPeerId, out int readySlot)
                    && NetProtocol.TryReadStatBoostShopReady(data, out bool isReady))
                {
                    UpdateHostStatBoostShopReady(readySlot, isReady);
                }
                break;
        }
    }

    private void HandleHostClientInput(int senderPeerId, byte[] data)
    {
        // Security: ALWAYS derive slot from authenticated senderPeerId, never trust a client-supplied slot.
        if (!_peerToSlot.TryGetValue(senderPeerId, out int slot)
            || slot <= 0
            || slot >= GameSimulation.MaxPlayers
            || !_slotConnected[slot])
        {
            return;
        }

        Span<NetProtocol.SequencedPlayerInput> parsed = stackalloc NetProtocol.SequencedPlayerInput[NetProtocol.MaxRedundantInputsPerPacket];
        if (!NetProtocol.TryReadClientInput(data, parsed, out int count))
        {
            return;
        }

        Queue<NetProtocol.SequencedPlayerInput> queue = _clientInputQueues[slot];
        for (int i = 0; i < count; i++)
        {
            NetProtocol.SequencedPlayerInput entry = parsed[i];
            if (_hasReceivedInputSeq[slot] && !NetProtocol.IsSeqNewer(entry.Sequence, _highestReceivedInputSeq[slot]))
            {
                continue;
            }

            _highestReceivedInputSeq[slot] = entry.Sequence;
            _hasReceivedInputSeq[slot] = true;
            while (queue.Count >= MaxQueuedInputsPerClient)
            {
                queue.Dequeue();
            }

            queue.Enqueue(entry);
        }
    }

    private void HandleHostGracefulLeave(int senderPeerId)
    {
        if (_simulation == null || !_peerToSlot.Remove(senderPeerId, out int slot))
        {
            return;
        }

        _gracefulLeavePeers.Add(senderPeerId);
        _simulation.RemoveHeroAndDropItems(slot);
        ClearSlotConfig(slot);
        BroadcastRosterSync();
    }

    private void HandleHostDropInOrReconnect(
        int senderPeerId,
        byte protocolVersion,
        string displayName,
        HeroClass preferredHero,
        ulong clientSessionToken,
        StatBoostLoadout? clientStatBoosts = null)
    {
        if (_simulation == null)
        {
            return;
        }

        if (_simulation.IsRunOver || _simulation.IsRunVictoryComplete)
        {
            RejectDropInPeer(senderPeerId, "Match has already ended.");
            return;
        }

        if (protocolVersion != NetProtocol.ProtocolVersion)
        {
            RejectDropInPeer(senderPeerId, "Incompatible game version.");
            return;
        }

        if (_peerToSlot.ContainsKey(senderPeerId))
        {
            return;
        }

        string sanitizedName = MatchConfig.SanitizeDisplayName(displayName);

        // 1. Check if this client matches a 60-second held disconnected slot by authenticated ClientSessionToken.
        int heldSlot = -1;
        if (clientSessionToken != 0UL)
        {
            for (int i = 1; i < GameSimulation.MaxPlayers; i++)
            {
                if (_slots[i].Occupied
                    && !_slotConnected[i]
                    && _disconnectHoldSeconds[i] > 0.0f
                    && _slotSessionTokens[i] == clientSessionToken)
                {
                    heldSlot = i;
                    break;
                }
            }
        }

        if (heldSlot >= 0)
        {
            _peerToSlot[senderPeerId] = heldSlot;
            _slotToPeer[heldSlot] = senderPeerId;
            _slotConnected[heldSlot] = true;
            _disconnectHoldSeconds[heldSlot] = 0.0f;
            _lastProcessedInputSeq[heldSlot] = 0;
            _highestReceivedInputSeq[heldSlot] = 0;
            _hasReceivedInputSeq[heldSlot] = false;
            _clientInputQueues[heldSlot].Clear();
            _missedInputTicks[heldSlot] = 0;

            _simulation.ReconnectHeldHero(heldSlot);
            SendDropInAccepted(senderPeerId, heldSlot, isReconnect: true);
            BroadcastRosterSync();
            return;
        }

        // 2. Otherwise check for an open slot (or replace an NPC slot) for mid-run drop-in.
        int freeSlot = -1;
        for (int i = 1; i < GameSimulation.MaxPlayers; i++)
        {
            if (!_slots[i].Occupied)
            {
                freeSlot = i;
                break;
            }
        }

        if (freeSlot < 0)
        {
            for (int i = GameSimulation.MaxPlayers - 1; i >= 1; i--)
            {
                if (_slots[i].Occupied && _slots[i].IsNpc)
                {
                    freeSlot = i;
                    break;
                }
            }
        }

        if (freeSlot < 0)
        {
            RejectDropInPeer(senderPeerId, "Match is full (4/4 players).");
            return;
        }

        if (_slots[freeSlot].Occupied && _slots[freeSlot].IsNpc)
        {
            _simulation.RemoveHeroAndDropItems(freeSlot);
            ClearSlotConfig(freeSlot);
        }

        HeroClass assignedHero = IsHeroTaken(preferredHero, excludingSlot: freeSlot)
            ? FindFirstFreeHero(excludingSlot: freeSlot)
            : preferredHero;

        _peerToSlot[senderPeerId] = freeSlot;
        _slotToPeer[freeSlot] = senderPeerId;
        _slotSessionTokens[freeSlot] = clientSessionToken;
        _slotConnected[freeSlot] = true;
        _disconnectHoldSeconds[freeSlot] = 0.0f;
        _lastProcessedInputSeq[freeSlot] = 0;
        _highestReceivedInputSeq[freeSlot] = 0;
        _hasReceivedInputSeq[freeSlot] = false;
        _clientInputQueues[freeSlot].Clear();
        _missedInputTicks[freeSlot] = 0;

        _slots[freeSlot] = new PlayerSlotConfig(
            slotIndex: freeSlot,
            occupied: true,
            displayName: sanitizedName,
            heroClass: assignedHero,
            ready: true,
            isNpc: false,
            statBoosts: clientStatBoosts);

        _simulation.AddDropInHero(freeSlot, assignedHero);
        _simulation.SetHeroStatBoosts(freeSlot, clientStatBoosts, refillHealthToNewMax: true);
        SendDropInAccepted(senderPeerId, freeSlot, isReconnect: false);
        BroadcastRosterSync();
        if (IsStatBoostShopOpen)
        {
            StatBoostShopActiveHumanMask = ComputeActiveHumanSlotMask();
            BroadcastStatBoostShopState();
        }
    }

    private void SendDropInAccepted(int peerId, int assignedSlot, bool isReconnect)
    {
        if (_simulation == null)
        {
            return;
        }

        _simulation.CaptureDungeonMutations(_scratchMutations);
        byte[] packet = NetProtocol.WriteDropInAccepted(
            runSeed: _simulation.RunSeed,
            friendlyFireEnabled: _simulation.FriendlyFireEnabled,
            difficulty: _simulation.Difficulty,
            assignedLocalSlot: assignedSlot,
            isReconnect: isReconnect,
            floorNumber: _simulation.CurrentFloor,
            isTreasureRoom: _simulation.IsInTreasureRoom,
            treasureReturnFloor: _simulation.TreasureReturnFloor,
            treasureTimer: _simulation.TreasureRoomTimer,
            slots: _slots,
            mutations: _scratchMutations,
            customSpawnRate: _simulation.CustomSpawnRate);
        _transport.SendReliable(peerId, packet);
    }

    private void RejectDropInPeer(int peerId, string reason)
    {
        _transport.SendReliable(peerId, NetProtocol.WriteDropInRejected(reason));
        _pendingRejectDisconnects[peerId] = System.Environment.TickCount64 + RejectDisconnectDelayMs;
    }

    private void ProcessPendingRejectDisconnects()
    {
        if (_pendingRejectDisconnects.Count == 0)
        {
            return;
        }

        long now = System.Environment.TickCount64;
        _expiredRejectPeers.Clear();
        foreach (KeyValuePair<int, long> entry in _pendingRejectDisconnects)
        {
            if (now >= entry.Value)
            {
                _expiredRejectPeers.Add(entry.Key);
            }
        }

        for (int i = 0; i < _expiredRejectPeers.Count; i++)
        {
            int peerId = _expiredRejectPeers[i];
            _pendingRejectDisconnects.Remove(peerId);
            _transport.DisconnectPeer(peerId);
        }
    }

    private void OnPeerDisconnected(int peerId)
    {
        _pendingRejectDisconnects.Remove(peerId);

        if (!IsActive || !IsHost || _simulation == null)
        {
            return;
        }

        if (_gracefulLeavePeers.Remove(peerId))
        {
            return;
        }

        if (!_peerToSlot.Remove(peerId, out int slot))
        {
            return;
        }

        // Unexpected disconnect: turn hero into a Soul Stone and hold slot/hero/score for 60s.
        _slotToPeer[slot] = 0;
        _slotConnected[slot] = false;
        _disconnectHoldSeconds[slot] = DisconnectHoldDurationSeconds;
        _clientInputQueues[slot].Clear();
        _lastAppliedInputs[slot] = PlayerInput.Empty;

        _simulation.ConvertHeroToDisconnectedSoulStone(slot);
        BroadcastRosterSync();
    }

    private void HandleClientPacket(int senderPeerId, NetMessageType messageType, byte[] data)
    {
        if (senderPeerId != INetTransport.HostPeerId || _simulation == null)
        {
            return;
        }

        switch (messageType)
        {
            case NetMessageType.WorldSnapshot:
                if (WorldSnapshot.TryReadFrom(data, out WorldSnapshot snap))
                {
                    if (Interpolator.PushSnapshot(snap, NowSeconds))
                    {
                        ReconcileLocalPrediction(snap);
                    }
                }
                break;

            case NetMessageType.SimEventsBatch:
                if (NetProtocol.TryReadSimEventsBatch(data, _scratchEvents) && _scratchEvents.Count > 0)
                {
                    RemoteSimEventsReceived?.Invoke(_scratchEvents);
                }
                break;

            case NetMessageType.FloorTransition:
            {
                DungeonMutationState mutations = new();
                if (NetProtocol.TryReadFloorTransition(
                        data,
                        out int floorNumber,
                        out ulong runSeed,
                        out bool isTreasureRoom,
                        out int treasureReturnFloor,
                        out float treasureTimer,
                        out uint snapshotSeqWatermark,
                        mutations))
                {
                    Interpolator.ClearBufferKeepSequence(snapshotSeqWatermark);
                    FloorTransitionReceived?.Invoke(new FloorTransitionInfo(
                        floorNumber,
                        runSeed,
                        isTreasureRoom,
                        treasureReturnFloor,
                        treasureTimer,
                        mutations));
                }
                break;
            }

            case NetMessageType.RosterSync:
                if (NetProtocol.TryReadRosterSync(data, _scratchRoster))
                {
                    for (int i = 0; i < GameSimulation.MaxPlayers; i++)
                    {
                        NetProtocol.RosterSlotInfo info = _scratchRoster[i];
                        _slots[i].Occupied = info.Occupied;
                        _slots[i].DisplayName = info.DisplayName;
                        _slots[i].HeroClass = info.HeroClass;
                        _slots[i].IsNpc = info.Occupied && info.IsNpc;
                        _slotConnected[i] = info.Connected;
                        _disconnectHoldSeconds[i] = info.DisconnectHoldSeconds;
                    }

                    RosterUpdated?.Invoke(_scratchRoster);
                }
                break;

            case NetMessageType.PauseBetweenFloors:
                if (NetProtocol.TryReadPauseBetweenFloors(data, out bool paused))
                {
                    IsPausedBetweenFloors = paused;
                    PauseBetweenFloorsChanged?.Invoke(paused);
                }
                break;

            case NetMessageType.MatchOver:
            {
                int[] scores = new int[GameSimulation.MaxPlayers];
                if (NetProtocol.TryReadMatchOver(data, out bool isVictory, out bool canContinue, out int floorReached, scores))
                {
                    MatchOverReceived?.Invoke(new MatchOverInfo(isVictory, canContinue, floorReached, scores));
                }
                break;
            }

            case NetMessageType.StatBoostShopState:
                if (NetProtocol.TryReadStatBoostShopState(
                    data,
                    out bool shopOpen,
                    out StatBoostMilestoneTier shopTiers,
                    out int shopFloor,
                    out byte readyMask,
                    out byte activeMask))
                {
                    IsStatBoostShopOpen = shopOpen;
                    ActiveStatBoostShopTiers = shopTiers;
                    ActiveStatBoostShopFloor = shopFloor;
                    StatBoostShopReadyMask = readyMask;
                    StatBoostShopActiveHumanMask = activeMask;
                    StatBoostShopStateChanged?.Invoke(new StatBoostShopStateInfo(
                        shopOpen,
                        shopTiers,
                        shopFloor,
                        readyMask,
                        activeMask));
                }
                break;

            case NetMessageType.StatBoostPurchaseResult:
                if (NetProtocol.TryReadStatBoostPurchaseResult(
                    data,
                    out int resSlot,
                    out StatBoostId resBoostId,
                    out int resNewRank,
                    out int resNewScore,
                    out bool resSuccess,
                    out string resMsg))
                {
                    if (resSuccess && _simulation != null)
                    {
                        _simulation.ApplyRemoteStatBoostPurchase(resSlot, resBoostId, resNewRank, resNewScore);
                        if (resSlot >= 0 && resSlot < _slots.Length)
                        {
                            _slots[resSlot].StatBoosts.SetRank(resBoostId, resNewRank);
                        }
                    }

                    StatBoostPurchaseResultReceived?.Invoke(new StatBoostPurchaseResultInfo(
                        resSlot,
                        resBoostId,
                        resNewRank,
                        resNewScore,
                        resSuccess,
                        resMsg));
                }
                break;
        }
    }

    private void ReconcileLocalPrediction(WorldSnapshot snap)
    {
        if (_simulation == null || LocalSlot < 0 || LocalSlot >= GameSimulation.MaxPlayers)
        {
            return;
        }

        HeroSnapshot localSnap = snap.Heroes[LocalSlot];
        if (!localSnap.IsOccupied)
        {
            return;
        }

        if (!localSnap.IsAlive || localSnap.HasReachedExit)
        {
            Predictor.Reset(localSnap.Position, localSnap.AimDirection);
            return;
        }

        HeroProfile profile = HeroData.GetProfile(localSnap.HeroClass);
        float baseMoveSpeed = profile.MoveSpeedUnits * _simulation.Heroes[LocalSlot].StatBoosts.MoveSpeedMultiplier;
        float moveSpeed = localSnap.BloodrageTimer > 0.0f
            ? baseMoveSpeed * PotionConstants.BloodrageMoveSpeedMultiplier
            : baseMoveSpeed;
        Rect2? sharedBounds = GameSimulation.ComputeSharedScreenBounds(_simulation.Heroes);
        Predictor.Reconcile(
            authoritativePosition: localSnap.Position,
            lastAckedInputSeq: snap.LastProcessedInputSeq[LocalSlot],
            map: _simulation.CurrentMap,
            playableBounds: _simulation.PlayableBounds,
            moveSpeed: moveSpeed,
            collisionRadius: profile.CollisionRadius,
            ignoresInteriorWalls: localSnap.BlinkStoneTimer > 0.0f,
            generators: snap.Generators,
            sharedScreenBounds: sharedBounds);
    }

    private void OnDisconnectedFromHost(string reason)
    {
        if (!IsActive || IsHost)
        {
            return;
        }

        EndMatch(sendGracefulLeave: false);
        HostDisconnected?.Invoke("Host disconnected — the run has ended.");
    }

    private void ClearSlotConfig(int slot)
    {
        if (slot <= 0 || slot >= GameSimulation.MaxPlayers)
        {
            return;
        }

        _slotToPeer[slot] = 0;
        _slotSessionTokens[slot] = 0;
        _slotConnected[slot] = false;
        _disconnectHoldSeconds[slot] = 0.0f;
        _lastProcessedInputSeq[slot] = 0;
        _highestReceivedInputSeq[slot] = 0;
        _hasReceivedInputSeq[slot] = false;
        _clientInputQueues[slot].Clear();
        _lastAppliedInputs[slot] = PlayerInput.Empty;
        _missedInputTicks[slot] = 0;

        _slots[slot].Occupied = false;
        _slots[slot].DisplayName = string.Empty;
        _slots[slot].Ready = false;
        _slots[slot].IsNpc = false;
        _npcAi.ResetSlot(slot);
    }

    private bool IsHeroTaken(HeroClass heroClass, int excludingSlot)
    {
        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            if (i != excludingSlot && _slots[i].Occupied && _slots[i].HeroClass == heroClass)
            {
                return true;
            }
        }

        return false;
    }

    private HeroClass FindFirstFreeHero(int excludingSlot)
    {
        foreach (HeroProfile profile in HeroData.Profiles)
        {
            if (!IsHeroTaken(profile.HeroClass, excludingSlot))
            {
                return profile.HeroClass;
            }
        }

        return HeroClass.Grokk;
    }

    private void ResetInternalState()
    {
        IsActive = false;
        IsHost = false;
        IsPausedBetweenFloors = false;
        _simulation = null;
        _config = null;
        _snapshotSeq = 0;
        _ticksSinceSnapshot = 0;
        _maintenanceSnapshotAccumulator = 0.0f;
        _floorElapsed = 0.0f;
        _matchOverBroadcasted = false;

        _peerToSlot.Clear();
        Array.Clear(_slotToPeer, 0, _slotToPeer.Length);
        Array.Clear(_slotSessionTokens, 0, _slotSessionTokens.Length);
        _gracefulLeavePeers.Clear();
        _pendingRejectDisconnects.Clear();
        _expiredRejectPeers.Clear();
        Array.Clear(_slotConnected, 0, _slotConnected.Length);
        Array.Clear(_disconnectHoldSeconds, 0, _disconnectHoldSeconds.Length);
        Array.Clear(_lastProcessedInputSeq, 0, _lastProcessedInputSeq.Length);
        Array.Clear(_highestReceivedInputSeq, 0, _highestReceivedInputSeq.Length);
        Array.Clear(_hasReceivedInputSeq, 0, _hasReceivedInputSeq.Length);
        Array.Clear(_missedInputTicks, 0, _missedInputTicks.Length);

        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            _clientInputQueues[i].Clear();
            _lastAppliedInputs[i] = PlayerInput.Empty;
        }

        Predictor.ResetSession();
        Interpolator.Clear();
        _npcAi.Reset();
    }
}
