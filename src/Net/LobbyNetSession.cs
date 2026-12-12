using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ArcaneGuantlet.Core;
using ArcaneGuantlet.Entities;

namespace ArcaneGuantlet.Net;

/// <summary>
/// Payload emitted by <see cref="LobbyNetSession"/> when a client joins an already-running
/// online match mid-run (either as a fresh drop-in or reconnecting within the 60s hold window).
/// </summary>
public sealed class DropInMatchInfo
{
    public required MatchConfig Config { get; init; }
    public required bool IsReconnect { get; init; }
    public required int FloorNumber { get; init; }
    public required bool IsTreasureRoom { get; init; }
    public required int TreasureReturnFloor { get; init; }
    public required float TreasureTimer { get; init; }
    public required DungeonMutationState DungeonMutations { get; init; }
}

/// <summary>
/// Manages online host and client lobby state over <see cref="INetTransport"/> and <see cref="UpnpHelper"/>:
/// slot assignment, first-come locked hero selection, display name sanitization, friendly fire sync,
/// and synchronized match start.
/// </summary>
public sealed class LobbyNetSession : IDisposable
{
    private const long RejectDisconnectDelayMs = 250;

    private readonly INetTransport _transport;
    private readonly UpnpHelper _upnpHelper;
    private readonly MatchConfig _config = MatchConfig.CreateHostLobby(MatchConfig.DefaultPlayerName, HeroClass.Grokk);
    private readonly Dictionary<int, int> _peerToSlot = new();
    private readonly int[] _slotToPeer = new int[GameSimulation.MaxPlayers];
    private readonly ulong[] _slotSessionTokens = new ulong[GameSimulation.MaxPlayers];
    private readonly Dictionary<int, long> _pendingRejectDisconnects = new();
    private readonly List<int> _expiredRejectPeers = new();

    private readonly object _upnpLock = new();
    private CancellationTokenSource? _upnpCts;
    private UpnpMappingResult? _pendingUpnpResult;
    private int _upnpRequestId;

    private string _pendingClientName = MatchConfig.DefaultPlayerName;
    private HeroClass _pendingClientHero = HeroClass.Grokk;
    private readonly ulong _localClientSessionToken = NetProtocol.GenerateSessionToken();
    public StatBoostLoadout LocalMultiplayerStatBoosts { get; } = new();
    private bool _hasJoinedLobbyAsClient;
    private bool _disposed;

    public INetTransport Transport => _transport;
    public bool IsActive => _transport.IsActive;
    public bool IsHost => _config.IsHost && _transport.IsHost;
    public bool IsMatchStarted { get; private set; }
    public bool DelegateMidRunJoinsExternally { get; set; }
    public int LocalSlot => _config.LocalSlot;
    public ulong LocalClientSessionToken => _localClientSessionToken;
    public UpnpMappingResult? LastUpnpResult { get; private set; }
    public IReadOnlyDictionary<int, int> PeerToSlot => _peerToSlot;
    public IReadOnlyList<ulong> SlotSessionTokens => _slotSessionTokens;

    public event Action<MatchConfig>? LobbyStateChanged;
    public event Action<UpnpMappingResult>? UpnpCompleted;
    public event Action<string, bool>? StatusChanged;
    public event Action<MatchConfig>? MatchStarting;
    public event Action<DropInMatchInfo>? DropInMatchJoined;
    public event Action<string>? Disconnected;

    public LobbyNetSession(INetTransport transport, UpnpHelper? upnpHelper = null)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _upnpHelper = upnpHelper ?? new UpnpHelper();

        _transport.PeerConnected += OnPeerConnected;
        _transport.PeerDisconnected += OnPeerDisconnected;
        _transport.ConnectedToHost += OnConnectedToHost;
        _transport.ConnectionFailed += OnConnectionFailed;
        _transport.DisconnectedFromHost += OnDisconnectedFromHost;
        _transport.PacketReceived += OnPacketReceived;
    }

    public MatchConfig GetConfigSnapshot()
    {
        return _config.Clone();
    }

    public bool StartHostLobby(
        string hostDisplayName,
        HeroClass hostHero,
        bool friendlyFireEnabled,
        int port,
        out string error,
        GameDifficulty difficulty = GameplaySettingsStore.DefaultDifficulty,
        float customSpawnRate = GameplaySettingsStore.DefaultCustomSpawnRate)
    {
        LeaveLobby(disconnectTransport: true);

        if (!_transport.StartHost(port, maxClients: GameSimulation.MaxPlayers + 2, out error))
        {
            StatusChanged?.Invoke(error, true);
            return false;
        }

        IsMatchStarted = false;
        _hasJoinedLobbyAsClient = false;
        _config.IsOnlineCoop = true;
        _config.IsHost = true;
        _config.HostPort = port;
        _config.HostAddress = UpnpHelper.GetBestLocalIPv4();
        _config.JoinCode = string.Empty;
        _config.FriendlyFireEnabled = friendlyFireEnabled;
        _config.Difficulty = difficulty;
        _config.CustomSpawnRate = GameplaySettingsStore.SanitizeCustomSpawnRate(customSpawnRate);
        _config.LocalSlot = 0;

        ResetAllSlots();
        _config.Slots[0] = new PlayerSlotConfig(
            slotIndex: 0,
            occupied: true,
            displayName: MatchConfig.SanitizeDisplayName(hostDisplayName),
            heroClass: hostHero,
            ready: true,
            isNpc: false,
            statBoosts: LocalMultiplayerStatBoosts);

        LobbyStateChanged?.Invoke(_config.Clone());
        StartUpnpDiscovery(port);
        return true;
    }

    public bool JoinLobby(
        string joinCodeOrAddress,
        string displayName,
        HeroClass preferredHero,
        out string error)
    {
        LeaveLobby(disconnectTransport: true);

        if (!JoinCode.TryParseJoinTarget(joinCodeOrAddress, out string address, out int port, out error))
        {
            StatusChanged?.Invoke(error, true);
            return false;
        }

        _pendingClientName = MatchConfig.SanitizeDisplayName(displayName);
        _pendingClientHero = preferredHero;
        IsMatchStarted = false;
        _hasJoinedLobbyAsClient = false;

        _config.IsOnlineCoop = true;
        _config.IsHost = false;
        _config.HostAddress = address;
        _config.HostPort = port;
        _config.JoinCode = joinCodeOrAddress.Trim();
        _config.LocalSlot = 0;
        ResetAllSlots();

        if (!_transport.Connect(address, port, out error))
        {
            StatusChanged?.Invoke(error, true);
            return false;
        }

        StatusChanged?.Invoke($"Connecting to {address}:{port}...", false);
        return true;
    }

    public void UpdateLocalPlayer(string displayName, HeroClass heroClass, bool ready)
    {
        string sanitized = MatchConfig.SanitizeDisplayName(displayName);

        if (IsHost)
        {
            PlayerSlotConfig hostSlot = _config.Slots[0];
            hostSlot.Occupied = true;
            hostSlot.DisplayName = sanitized;
            hostSlot.Ready = ready;

            if (!_config.IsHeroTakenByOtherSlot(heroClass, excludingSlot: 0))
            {
                hostSlot.HeroClass = heroClass;
            }
            else
            {
                // If an NPC holds the hero the host wants, swap heroes with that NPC seamlessly.
                for (int i = 1; i < GameSimulation.MaxPlayers; i++)
                {
                    PlayerSlotConfig other = _config.Slots[i];
                    if (other.Occupied && other.IsNpc && other.HeroClass == heroClass)
                    {
                        HeroClass previousHostHero = hostSlot.HeroClass;
                        hostSlot.HeroClass = heroClass;
                        other.HeroClass = previousHostHero;
                        other.DisplayName = PlayerSlotConfig.FormatNpcDisplayName(previousHostHero);
                        break;
                    }
                }
            }

            BroadcastLobbyState();
            LobbyStateChanged?.Invoke(_config.Clone());
            return;
        }

        if (!IsHost && !IsMatchStarted)
        {
            _pendingClientName = sanitized;
            _pendingClientHero = heroClass;

            if (_transport.State == NetTransportState.Connected)
            {
                byte[] packet = NetProtocol.WriteLobbyPlayerUpdate(sanitized, heroClass, ready);
                _transport.SendReliable(INetTransport.HostPeerId, packet);
            }
        }
    }

    public void SetFriendlyFire(bool enabled)
    {
        if (!IsHost || IsMatchStarted)
        {
            return;
        }

        _config.FriendlyFireEnabled = enabled;
        BroadcastLobbyState();
        LobbyStateChanged?.Invoke(_config.Clone());
    }

    public void SetDifficulty(GameDifficulty difficulty, float customSpawnRate = GameplaySettingsStore.DefaultCustomSpawnRate)
    {
        if (!IsHost || IsMatchStarted)
        {
            return;
        }

        _config.Difficulty = difficulty;
        _config.CustomSpawnRate = GameplaySettingsStore.SanitizeCustomSpawnRate(customSpawnRate);
        BroadcastLobbyState();
        LobbyStateChanged?.Invoke(_config.Clone());
    }

    public bool TryAddNpcTeammate(int slotIndex, HeroClass? preferredHero = null)
    {
        if (!IsHost || IsMatchStarted || slotIndex <= 0 || slotIndex >= GameSimulation.MaxPlayers)
        {
            return false;
        }

        if (_config.Slots[slotIndex].Occupied)
        {
            return false;
        }

        HeroClass assignedHero = preferredHero.HasValue && !_config.IsHeroTakenByOtherSlot(preferredHero.Value, excludingSlot: slotIndex)
            ? preferredHero.Value
            : FindFirstAvailableHero(slotIndex);

        _slotToPeer[slotIndex] = 0;
        _slotSessionTokens[slotIndex] = 0;
        _config.Slots[slotIndex] = new PlayerSlotConfig(
            slotIndex: slotIndex,
            occupied: true,
            displayName: PlayerSlotConfig.FormatNpcDisplayName(assignedHero),
            heroClass: assignedHero,
            ready: true,
            isNpc: true);

        BroadcastLobbyState();
        LobbyStateChanged?.Invoke(_config.Clone());
        return true;
    }

    public bool TryRemoveNpcTeammate(int slotIndex)
    {
        if (!IsHost || IsMatchStarted || slotIndex <= 0 || slotIndex >= GameSimulation.MaxPlayers)
        {
            return false;
        }

        if (!_config.Slots[slotIndex].Occupied || !_config.Slots[slotIndex].IsNpc)
        {
            return false;
        }

        FreeSlot(slotIndex);
        BroadcastLobbyState();
        LobbyStateChanged?.Invoke(_config.Clone());
        return true;
    }

    public bool TryCycleNpcHero(int slotIndex)
    {
        if (!IsHost || IsMatchStarted || slotIndex <= 0 || slotIndex >= GameSimulation.MaxPlayers)
        {
            return false;
        }

        PlayerSlotConfig slot = _config.Slots[slotIndex];
        if (!slot.Occupied || !slot.IsNpc)
        {
            return false;
        }

        int heroCount = HeroData.Profiles.Count;
        int startIndex = (int)slot.HeroClass;
        for (int offset = 1; offset < heroCount; offset++)
        {
            HeroClass candidate = HeroData.Profiles[(startIndex + offset) % heroCount].HeroClass;
            if (!_config.IsHeroTakenByOtherSlot(candidate, excludingSlot: slotIndex))
            {
                slot.HeroClass = candidate;
                slot.DisplayName = PlayerSlotConfig.FormatNpcDisplayName(candidate);
                BroadcastLobbyState();
                LobbyStateChanged?.Invoke(_config.Clone());
                return true;
            }
        }

        return false;
    }

    public bool TryStartMatch(out MatchConfig? matchConfig, out string error)
    {
        matchConfig = null;
        error = string.Empty;

        if (!IsHost || !_transport.IsActive)
        {
            error = "Only an active host can start an online match.";
            return false;
        }

        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            if (_config.Slots[i].Occupied && !_config.Slots[i].Ready)
            {
                error = "Waiting for all players to ready up.";
                return false;
            }
        }

        _config.Seed = MatchConfig.GenerateRandomSeed();
        _config.LocalSlot = 0;
        IsMatchStarted = true;

        foreach (KeyValuePair<int, int> pair in _peerToSlot)
        {
            byte[] startPacket = NetProtocol.WriteLobbyStartMatch(
                _config.Seed,
                _config.FriendlyFireEnabled,
                _config.Difficulty,
                assignedLocalSlot: pair.Value,
                _config.Slots,
                _config.CustomSpawnRate);
            _transport.SendReliable(pair.Key, startPacket);
        }

        matchConfig = _config.Clone();
        MatchStarting?.Invoke(matchConfig);
        return true;
    }

    public void LeaveLobby(bool disconnectTransport = true)
    {
        CancelUpnpDiscovery();

        if (_upnpHelper.HasActiveMapping)
        {
            _ = _upnpHelper.RemovePortMappingAsync();
        }

        if (disconnectTransport)
        {
            if (_transport.State == NetTransportState.Connected && !_transport.IsHost)
            {
                _transport.SendReliable(INetTransport.HostPeerId, NetProtocol.WriteLobbyLeave());
                _transport.Poll();
            }

            _transport.Disconnect();
        }

        _peerToSlot.Clear();
        _pendingRejectDisconnects.Clear();
        Array.Clear(_slotToPeer, 0, _slotToPeer.Length);
        Array.Clear(_slotSessionTokens, 0, _slotSessionTokens.Length);
        IsMatchStarted = false;
        _hasJoinedLobbyAsClient = false;
        LastUpnpResult = null;
    }

    public void Poll()
    {
        _transport.Poll();

        if (IsHost && _pendingRejectDisconnects.Count > 0)
        {
            long now = Environment.TickCount64;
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

        UpnpMappingResult? completedUpnp = null;
        lock (_upnpLock)
        {
            if (_pendingUpnpResult != null)
            {
                completedUpnp = _pendingUpnpResult;
                _pendingUpnpResult = null;
            }
        }

        if (completedUpnp != null && IsHost)
        {
            LastUpnpResult = completedUpnp;
            _config.JoinCode = completedUpnp.Succeeded
                ? completedUpnp.JoinCode
                : $"{completedUpnp.LocalIp}:{completedUpnp.Port}";
            UpnpCompleted?.Invoke(completedUpnp);
        }
    }

    public void ShutdownSync()
    {
        CancelUpnpDiscovery();
        _upnpHelper.RemovePortMappingSync();
        _transport.Disconnect();
        _peerToSlot.Clear();
        _pendingRejectDisconnects.Clear();
        Array.Clear(_slotToPeer, 0, _slotToPeer.Length);
        Array.Clear(_slotSessionTokens, 0, _slotSessionTokens.Length);
        IsMatchStarted = false;
        _hasJoinedLobbyAsClient = false;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _transport.PeerConnected -= OnPeerConnected;
        _transport.PeerDisconnected -= OnPeerDisconnected;
        _transport.ConnectedToHost -= OnConnectedToHost;
        _transport.ConnectionFailed -= OnConnectionFailed;
        _transport.DisconnectedFromHost -= OnDisconnectedFromHost;
        _transport.PacketReceived -= OnPacketReceived;

        ShutdownSync();
        _upnpHelper.Dispose();
    }

    private void StartUpnpDiscovery(int port)
    {
        CancelUpnpDiscovery();

        CancellationTokenSource cts = new();
        CancellationToken token = cts.Token;
        int requestId;
        lock (_upnpLock)
        {
            _upnpCts = cts;
            _pendingUpnpResult = null;
            requestId = ++_upnpRequestId;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                UpnpMappingResult result = await _upnpHelper.TryOpenPortAsync(port, token).ConfigureAwait(false);
                lock (_upnpLock)
                {
                    if (requestId == _upnpRequestId && !token.IsCancellationRequested)
                    {
                        _pendingUpnpResult = result;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Discovery was cancelled because host left or switched modes.
            }
            catch (Exception)
            {
                // Unexpected worker error is safely ignored.
            }
        });
    }

    private void CancelUpnpDiscovery()
    {
        lock (_upnpLock)
        {
            _upnpRequestId++;
            _pendingUpnpResult = null;
            if (_upnpCts != null)
            {
                try
                {
                    _upnpCts.Cancel();
                }
                catch
                {
                    // Ignore cancellation races.
                }

                _upnpCts.Dispose();
                _upnpCts = null;
            }
        }
    }

    private void OnPeerConnected(int peerId)
    {
        if (!IsHost)
        {
            return;
        }

        if (IsMatchStarted)
        {
            // Mid-run drop-in will be handled in Task 7.2.
            return;
        }

        if (FindSlotForJoiningHuman() < 0)
        {
            RejectPeer(peerId, "Lobby is full (4/4 players).");
        }
    }

    private void OnPeerDisconnected(int peerId)
    {
        _pendingRejectDisconnects.Remove(peerId);

        if (!IsHost || IsMatchStarted)
        {
            return;
        }

        if (_peerToSlot.Remove(peerId, out int slot))
        {
            FreeSlot(slot);
            BroadcastLobbyState();
            LobbyStateChanged?.Invoke(_config.Clone());
        }
    }

    private void OnConnectedToHost()
    {
        if (IsHost)
        {
            return;
        }

        StatusChanged?.Invoke("Connected! Joining lobby...", false);
        byte[] hello = NetProtocol.WriteLobbyHello(
            _pendingClientName,
            _pendingClientHero,
            _localClientSessionToken,
            LocalMultiplayerStatBoosts);
        _transport.SendReliable(INetTransport.HostPeerId, hello);
    }

    private void OnConnectionFailed(string reason)
    {
        if (IsHost)
        {
            return;
        }

        _hasJoinedLobbyAsClient = false;
        StatusChanged?.Invoke(reason, true);
        Disconnected?.Invoke(reason);
    }

    private void OnDisconnectedFromHost(string reason)
    {
        if (IsHost)
        {
            return;
        }

        _hasJoinedLobbyAsClient = false;
        if (!IsMatchStarted)
        {
            StatusChanged?.Invoke(reason, true);
            Disconnected?.Invoke(reason);
        }
    }

    private void OnPacketReceived(int senderPeerId, byte[] data, bool reliable)
    {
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
        if (IsMatchStarted)
        {
            if (messageType == NetMessageType.LobbyHello && !DelegateMidRunJoinsExternally)
            {
                RejectPeer(senderPeerId, "Match already in progress.");
            }

            return;
        }

        switch (messageType)
        {
            case NetMessageType.LobbyHello:
                HandleHostLobbyHello(senderPeerId, data);
                break;

            case NetMessageType.LobbyPlayerUpdate:
                HandleHostPlayerUpdate(senderPeerId, data);
                break;

            case NetMessageType.LobbyLeave:
                if (_peerToSlot.Remove(senderPeerId, out int leavingSlot))
                {
                    FreeSlot(leavingSlot);
                    BroadcastLobbyState();
                    LobbyStateChanged?.Invoke(_config.Clone());
                }
                break;
        }
    }

    private void HandleHostLobbyHello(int senderPeerId, byte[] data)
    {
        if (!NetProtocol.TryReadLobbyHello(
            data,
            out byte version,
            out string displayName,
            out HeroClass preferredHero,
            out ulong clientSessionToken,
            out StatBoostLoadout clientStatBoosts))
        {
            RejectPeer(senderPeerId, "Malformed lobby handshake.");
            return;
        }

        if (version != NetProtocol.ProtocolVersion)
        {
            RejectPeer(senderPeerId, "Incompatible game version.");
            return;
        }

        if (_peerToSlot.ContainsKey(senderPeerId))
        {
            BroadcastLobbyState();
            return;
        }

        int slot = FindSlotForJoiningHuman();
        if (slot < 0)
        {
            RejectPeer(senderPeerId, "Lobby is full (4/4 players).");
            return;
        }

        // If replacing an NPC slot to make room for a human friend, free it first.
        if (_config.Slots[slot].Occupied && _config.Slots[slot].IsNpc)
        {
            FreeSlot(slot);
        }

        HeroClass assignedHero = _config.IsHeroTakenByOtherSlot(preferredHero, excludingSlot: slot)
            ? FindFirstAvailableHero(slot)
            : preferredHero;

        _peerToSlot[senderPeerId] = slot;
        _slotToPeer[slot] = senderPeerId;
        _slotSessionTokens[slot] = clientSessionToken;
        _config.Slots[slot] = new PlayerSlotConfig(
            slotIndex: slot,
            occupied: true,
            displayName: MatchConfig.SanitizeDisplayName(displayName),
            heroClass: assignedHero,
            ready: false,
            isNpc: false,
            statBoosts: clientStatBoosts);

        BroadcastLobbyState();
        LobbyStateChanged?.Invoke(_config.Clone());
    }

    private void HandleHostPlayerUpdate(int senderPeerId, byte[] data)
    {
        if (!_peerToSlot.TryGetValue(senderPeerId, out int slot))
        {
            return;
        }

        if (!NetProtocol.TryReadLobbyPlayerUpdate(data, out string displayName, out HeroClass heroClass, out bool ready))
        {
            return;
        }

        PlayerSlotConfig slotCfg = _config.Slots[slot];
        slotCfg.DisplayName = MatchConfig.SanitizeDisplayName(displayName);
        slotCfg.Ready = ready;

        // First-come hero locking: reject duplicate hero picks and keep previous hero.
        if (!_config.IsHeroTakenByOtherSlot(heroClass, excludingSlot: slot))
        {
            slotCfg.HeroClass = heroClass;
        }

        BroadcastLobbyState();
        LobbyStateChanged?.Invoke(_config.Clone());
    }

    private void HandleClientPacket(int senderPeerId, NetMessageType messageType, byte[] data)
    {
        if (senderPeerId != INetTransport.HostPeerId || IsMatchStarted)
        {
            return;
        }

        switch (messageType)
        {
            case NetMessageType.LobbyStateSync:
                if (NetProtocol.TryReadLobbyStateSync(data, out int assignedSlot, out bool friendlyFire, out GameDifficulty syncedDifficulty, out float syncedRate, out PlayerSlotConfig[] slots))
                {
                    _config.LocalSlot = assignedSlot;
                    _config.FriendlyFireEnabled = friendlyFire;
                    _config.Difficulty = syncedDifficulty;
                    _config.CustomSpawnRate = syncedRate;
                    for (int i = 0; i < GameSimulation.MaxPlayers; i++)
                    {
                        _config.Slots[i] = slots[i];
                    }

                    if (!_hasJoinedLobbyAsClient)
                    {
                        _hasJoinedLobbyAsClient = true;
                        StatusChanged?.Invoke($"Connected to lobby as P{assignedSlot + 1}. Waiting for host to start...", false);
                    }

                    LobbyStateChanged?.Invoke(_config.Clone());
                }
                break;

            case NetMessageType.LobbyFriendlyFireUpdate:
                if (NetProtocol.TryReadLobbyFriendlyFireUpdate(data, out bool ffEnabled))
                {
                    _config.FriendlyFireEnabled = ffEnabled;
                    LobbyStateChanged?.Invoke(_config.Clone());
                }
                break;

            case NetMessageType.LobbyStartMatch:
                if (NetProtocol.TryReadLobbyStartMatch(data, out ulong seed, out bool matchFf, out GameDifficulty matchDifficulty, out float matchRate, out int localSlot, out PlayerSlotConfig[] matchSlots))
                {
                    _config.Seed = seed;
                    _config.FriendlyFireEnabled = matchFf;
                    _config.Difficulty = matchDifficulty;
                    _config.CustomSpawnRate = matchRate;
                    _config.LocalSlot = localSlot;
                    for (int i = 0; i < GameSimulation.MaxPlayers; i++)
                    {
                        _config.Slots[i] = matchSlots[i];
                    }

                    IsMatchStarted = true;
                    MatchStarting?.Invoke(_config.Clone());
                }
                break;

            case NetMessageType.LobbyReject:
                if (NetProtocol.TryReadLobbyReject(data, out string reason))
                {
                    _transport.Disconnect();
                    _hasJoinedLobbyAsClient = false;
                    StatusChanged?.Invoke(reason, true);
                    Disconnected?.Invoke(reason);
                }
                break;

            case NetMessageType.DropInAccepted:
            {
                DungeonMutationState mutations = new();
                if (NetProtocol.TryReadDropInAccepted(
                        data,
                        out ulong dropInSeed,
                        out bool dropInFf,
                        out GameDifficulty dropInDifficulty,
                        out float dropInRate,
                        out int dropInLocalSlot,
                        out bool isReconnect,
                        out int floorNumber,
                        out bool isTreasureRoom,
                        out int treasureReturnFloor,
                        out float treasureTimer,
                        out PlayerSlotConfig[] dropInSlots,
                        mutations))
                {
                    _config.Seed = dropInSeed;
                    _config.FriendlyFireEnabled = dropInFf;
                    _config.Difficulty = dropInDifficulty;
                    _config.CustomSpawnRate = dropInRate;
                    _config.LocalSlot = dropInLocalSlot;
                    for (int i = 0; i < GameSimulation.MaxPlayers; i++)
                    {
                        _config.Slots[i] = dropInSlots[i];
                    }

                    IsMatchStarted = true;
                    DropInMatchJoined?.Invoke(new DropInMatchInfo
                    {
                        Config = _config.Clone(),
                        IsReconnect = isReconnect,
                        FloorNumber = floorNumber,
                        IsTreasureRoom = isTreasureRoom,
                        TreasureReturnFloor = treasureReturnFloor,
                        TreasureTimer = treasureTimer,
                        DungeonMutations = mutations,
                    });
                }
                break;
            }

            case NetMessageType.DropInRejected:
                if (NetProtocol.TryReadDropInRejected(data, out string dropInReason))
                {
                    _transport.Disconnect();
                    _hasJoinedLobbyAsClient = false;
                    StatusChanged?.Invoke(dropInReason, true);
                    Disconnected?.Invoke(dropInReason);
                }
                break;
        }
    }

    private void RejectPeer(int peerId, string reason)
    {
        _transport.SendReliable(peerId, NetProtocol.WriteLobbyReject(reason));
        _pendingRejectDisconnects[peerId] = Environment.TickCount64 + RejectDisconnectDelayMs;
    }

    private void BroadcastLobbyState()
    {
        foreach (KeyValuePair<int, int> pair in _peerToSlot)
        {
            byte[] packet = NetProtocol.WriteLobbyStateSync(
                assignedLocalSlot: pair.Value,
                friendlyFireEnabled: _config.FriendlyFireEnabled,
                difficulty: _config.Difficulty,
                slots: _config.Slots,
                customSpawnRate: _config.CustomSpawnRate);
            _transport.SendReliable(pair.Key, packet);
        }
    }

    private void ResetAllSlots()
    {
        _peerToSlot.Clear();
        Array.Clear(_slotToPeer, 0, _slotToPeer.Length);
        Array.Clear(_slotSessionTokens, 0, _slotSessionTokens.Length);

        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            _config.Slots[i] = new PlayerSlotConfig(
                slotIndex: i,
                occupied: false,
                displayName: string.Empty,
                heroClass: (HeroClass)i,
                ready: false);
        }
    }

    private void FreeSlot(int slot)
    {
        if (slot <= 0 || slot >= GameSimulation.MaxPlayers)
        {
            return;
        }

        _slotToPeer[slot] = 0;
        _slotSessionTokens[slot] = 0;
        _config.Slots[slot].Occupied = false;
        _config.Slots[slot].DisplayName = string.Empty;
        _config.Slots[slot].Ready = false;
        _config.Slots[slot].IsNpc = false;
    }

    private int FindFirstOpenClientSlot()
    {
        for (int i = 1; i < GameSimulation.MaxPlayers; i++)
        {
            if (!_config.Slots[i].Occupied)
            {
                return i;
            }
        }

        return -1;
    }

    private int FindSlotForJoiningHuman()
    {
        int openSlot = FindFirstOpenClientSlot();
        if (openSlot >= 0)
        {
            return openSlot;
        }

        for (int i = GameSimulation.MaxPlayers - 1; i >= 1; i--)
        {
            if (_config.Slots[i].Occupied && _config.Slots[i].IsNpc)
            {
                return i;
            }
        }

        return -1;
    }

    private HeroClass FindFirstAvailableHero(int excludingSlot)
    {
        foreach (HeroProfile profile in HeroData.Profiles)
        {
            if (!_config.IsHeroTakenByOtherSlot(profile.HeroClass, excludingSlot))
            {
                return profile.HeroClass;
            }
        }

        return HeroClass.Grokk;
    }
}
