using System;
using System.Collections.Generic;
using Godot;

namespace ArcaneGuantlet.Net;

/// <summary>
/// Concrete <see cref="INetTransport"/> wrapping Godot's <see cref="ENetMultiplayerPeer"/>
/// over UDP with two channels: channel 0 (Reliable) and channel 1 (UnreliableOrdered).
/// </summary>
public sealed class ENetTransport : INetTransport
{
    public const int ChannelCount = 2;
    public const long DefaultConnectTimeoutMs = 10_000;

    private ENetMultiplayerPeer? _peer;
    private readonly HashSet<int> _connectedPeers = new();
    private readonly Queue<DelayedPacket> _delayedPackets = new();
    private long _connectStartedAtMs;
    private bool _disposed;

    private readonly record struct DelayedPacket(long DeliverAtMs, int SenderPeerId, byte[] Data, bool Reliable);

    public NetTransportState State { get; private set; } = NetTransportState.Disconnected;
    public bool IsActive => State != NetTransportState.Disconnected && _peer != null;
    public bool IsHost => State == NetTransportState.Hosting;
    public int LocalPeerId { get; private set; }
    public IReadOnlyCollection<int> ConnectedPeers => _connectedPeers;
    public long ConnectTimeoutMs { get; set; } = DefaultConnectTimeoutMs;

    /// <summary>
    /// Optional artificial one-way receive latency in milliseconds for testing prediction/interpolation
    /// at high ping (default 0 = disabled with zero overhead).
    /// </summary>
    public int SimulatedLatencyMs { get; set; }

    public event Action<int>? PeerConnected;
    public event Action<int>? PeerDisconnected;
    public event Action? ConnectedToHost;
    public event Action<string>? ConnectionFailed;
    public event Action<string>? DisconnectedFromHost;
    public event Action<int, byte[], bool>? PacketReceived;

    public bool StartHost(int port, int maxClients, out string error)
    {
        error = string.Empty;
        if (_disposed)
        {
            error = "Transport has been disposed.";
            return false;
        }

        if (port < 1 || port > 65535)
        {
            error = $"Invalid UDP port {port}.";
            return false;
        }

        if (maxClients < 1)
        {
            error = "Max clients must be at least 1.";
            return false;
        }

        Disconnect();

        ENetMultiplayerPeer peer = new();
        Error err = peer.CreateServer(port, maxClients, ChannelCount);
        if (err != Error.Ok)
        {
            peer.Dispose();
            error = $"Failed to open UDP server on port {port} ({err}).";
            return false;
        }

        _peer = peer;
        _peer.PeerConnected += OnPeerConnected;
        _peer.PeerDisconnected += OnPeerDisconnected;

        State = NetTransportState.Hosting;
        LocalPeerId = _peer.GetUniqueId();
        return true;
    }

    public bool Connect(string address, int port, out string error)
    {
        error = string.Empty;
        if (_disposed)
        {
            error = "Transport has been disposed.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(address))
        {
            error = "Host address cannot be empty.";
            return false;
        }

        if (port < 1 || port > 65535)
        {
            error = $"Invalid UDP port {port}.";
            return false;
        }

        Disconnect();

        ENetMultiplayerPeer peer = new();
        Error err = peer.CreateClient(address.Trim(), port, ChannelCount);
        if (err != Error.Ok)
        {
            peer.Dispose();
            error = $"Failed to initiate connection to {address}:{port} ({err}).";
            return false;
        }

        _peer = peer;
        _peer.PeerConnected += OnPeerConnected;
        _peer.PeerDisconnected += OnPeerDisconnected;

        State = NetTransportState.Connecting;
        LocalPeerId = 0;
        _connectStartedAtMs = System.Environment.TickCount64;
        return true;
    }

    public void DisconnectPeer(int peerId)
    {
        DisconnectPeer(peerId, force: false);
    }

    public void DisconnectPeer(int peerId, bool force)
    {
        if (_peer == null || !IsHost || peerId <= 0 || peerId == LocalPeerId)
        {
            return;
        }

        _peer.DisconnectPeer(peerId, force);
    }

    public void Disconnect()
    {
        CleanupPeer();
    }

    public void Poll()
    {
        if (_peer == null || State == NetTransportState.Disconnected)
        {
            return;
        }

        _peer.Poll();

        // Guard in case signal callbacks triggered Disconnect() during Poll().
        if (_peer == null)
        {
            return;
        }

        MultiplayerPeer.ConnectionStatus status = _peer.GetConnectionStatus();
        switch (State)
        {
            case NetTransportState.Connecting:
                if (status == MultiplayerPeer.ConnectionStatus.Connected)
                {
                    State = NetTransportState.Connected;
                    LocalPeerId = _peer.GetUniqueId();
                    ConnectedToHost?.Invoke();
                }
                else if (status == MultiplayerPeer.ConnectionStatus.Disconnected)
                {
                    CleanupPeer();
                    ConnectionFailed?.Invoke("Could not connect to host.");
                    return;
                }
                else if (System.Environment.TickCount64 - _connectStartedAtMs >= ConnectTimeoutMs)
                {
                    CleanupPeer();
                    ConnectionFailed?.Invoke("Connection timed out.");
                    return;
                }
                break;

            case NetTransportState.Connected:
                if (status == MultiplayerPeer.ConnectionStatus.Disconnected)
                {
                    CleanupPeer();
                    DisconnectedFromHost?.Invoke("Lost connection to host.");
                    return;
                }
                break;

            case NetTransportState.Hosting:
                if (status == MultiplayerPeer.ConnectionStatus.Disconnected)
                {
                    CleanupPeer();
                    return;
                }
                break;
        }

        while (_peer != null && _peer.GetAvailablePacketCount() > 0)
        {
            int senderPeerId = _peer.GetPacketPeer();
            int channel = _peer.GetPacketChannel();
            MultiplayerPeer.TransferModeEnum mode = _peer.GetPacketMode();
            byte[] data = _peer.GetPacket();
            Error packetErr = _peer.GetPacketError();

            if (packetErr != Error.Ok || data.Length == 0)
            {
                continue;
            }

            bool reliable = mode == MultiplayerPeer.TransferModeEnum.Reliable;

            int latencyMs = SimulatedLatencyMs;
            if (latencyMs > 0)
            {
                _delayedPackets.Enqueue(new DelayedPacket(
                    System.Environment.TickCount64 + latencyMs,
                    senderPeerId,
                    data,
                    reliable));
            }
            else
            {
                PacketReceived?.Invoke(senderPeerId, data, reliable);
            }
        }

        if (_delayedPackets.Count > 0)
        {
            long nowMs = System.Environment.TickCount64;
            while (_peer != null && _delayedPackets.Count > 0 && _delayedPackets.Peek().DeliverAtMs <= nowMs)
            {
                DelayedPacket ready = _delayedPackets.Dequeue();
                PacketReceived?.Invoke(ready.SenderPeerId, ready.Data, ready.Reliable);
            }
        }
    }

    public bool SendReliable(int peerId, ReadOnlySpan<byte> payload)
    {
        if (peerId <= 0)
        {
            return false;
        }

        return SendInternal(
            targetPeer: peerId,
            channel: INetTransport.ReliableChannel,
            mode: MultiplayerPeer.TransferModeEnum.Reliable,
            payload: payload);
    }

    public bool BroadcastReliable(ReadOnlySpan<byte> payload, int excludePeerId = 0)
    {
        int targetPeer = excludePeerId > 0
            ? -excludePeerId
            : (int)MultiplayerPeer.TargetPeerBroadcast;

        return SendInternal(
            targetPeer: targetPeer,
            channel: INetTransport.ReliableChannel,
            mode: MultiplayerPeer.TransferModeEnum.Reliable,
            payload: payload);
    }

    public bool SendUnreliable(int peerId, ReadOnlySpan<byte> payload)
    {
        if (peerId <= 0)
        {
            return false;
        }

        return SendInternal(
            targetPeer: peerId,
            channel: INetTransport.UnreliableChannel,
            mode: MultiplayerPeer.TransferModeEnum.UnreliableOrdered,
            payload: payload);
    }

    public bool BroadcastUnreliable(ReadOnlySpan<byte> payload, int excludePeerId = 0)
    {
        int targetPeer = excludePeerId > 0
            ? -excludePeerId
            : (int)MultiplayerPeer.TargetPeerBroadcast;

        return SendInternal(
            targetPeer: targetPeer,
            channel: INetTransport.UnreliableChannel,
            mode: MultiplayerPeer.TransferModeEnum.UnreliableOrdered,
            payload: payload);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CleanupPeer();
    }

    private bool SendInternal(
        int targetPeer,
        int channel,
        MultiplayerPeer.TransferModeEnum mode,
        ReadOnlySpan<byte> payload)
    {
        if (_peer == null || payload.IsEmpty)
        {
            return false;
        }

        if (State != NetTransportState.Hosting && State != NetTransportState.Connected)
        {
            return false;
        }

        if (State == NetTransportState.Hosting && targetPeer <= 0 && _connectedPeers.Count == 0)
        {
            return true;
        }

        _peer.TransferChannel = channel;
        _peer.TransferMode = mode;
        _peer.SetTargetPeer(targetPeer);

        Error err = _peer.PutPacket(payload);
        return err == Error.Ok;
    }

    private void OnPeerConnected(long peerIdLong)
    {
        if (_peer != null && State == NetTransportState.Connecting)
        {
            State = NetTransportState.Connected;
            LocalPeerId = _peer.GetUniqueId();
            ConnectedToHost?.Invoke();
        }

        int peerId = (int)peerIdLong;
        if (peerId <= 0 || peerId == LocalPeerId)
        {
            return;
        }

        if (_connectedPeers.Add(peerId))
        {
            PeerConnected?.Invoke(peerId);
        }
    }

    private void OnPeerDisconnected(long peerIdLong)
    {
        int peerId = (int)peerIdLong;
        if (_connectedPeers.Remove(peerId))
        {
            PeerDisconnected?.Invoke(peerId);
        }
    }

    private void CleanupPeer()
    {
        if (_peer != null)
        {
            _peer.PeerConnected -= OnPeerConnected;
            _peer.PeerDisconnected -= OnPeerDisconnected;
            _peer.Close();
            _peer.Dispose();
            _peer = null;
        }

        _connectedPeers.Clear();
        _delayedPackets.Clear();
        State = NetTransportState.Disconnected;
        LocalPeerId = 0;
        _connectStartedAtMs = 0;
    }
}
