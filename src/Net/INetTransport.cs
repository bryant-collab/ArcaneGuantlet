using System;
using System.Collections.Generic;

namespace ArcaneGuantlet.Net;

/// <summary>
/// Connection lifecycle state for an <see cref="INetTransport"/> instance.
/// </summary>
public enum NetTransportState : byte
{
    Disconnected = 0,
    Connecting = 1,
    Connected = 2,
    Hosting = 3,
}

/// <summary>
/// Swap-ready network transport abstraction so ENet can later be replaced
/// by Steam / GodotSteam without modifying lobby or gameplay code.
/// </summary>
public interface INetTransport : IDisposable
{
    public const int ReliableChannel = 0;
    public const int UnreliableChannel = 1;
    public const int HostPeerId = 1;

    NetTransportState State { get; }
    bool IsActive { get; }
    bool IsHost { get; }
    int LocalPeerId { get; }
    IReadOnlyCollection<int> ConnectedPeers { get; }

    event Action<int>? PeerConnected;
    event Action<int>? PeerDisconnected;
    event Action? ConnectedToHost;
    event Action<string>? ConnectionFailed;
    event Action<string>? DisconnectedFromHost;
    event Action<int, byte[], bool>? PacketReceived;

    bool StartHost(int port, int maxClients, out string error);
    bool Connect(string address, int port, out string error);
    void DisconnectPeer(int peerId);
    void Disconnect();
    void Poll();

    bool SendReliable(int peerId, ReadOnlySpan<byte> payload);
    bool BroadcastReliable(ReadOnlySpan<byte> payload, int excludePeerId = 0);
    bool SendUnreliable(int peerId, ReadOnlySpan<byte> payload);
    bool BroadcastUnreliable(ReadOnlySpan<byte> payload, int excludePeerId = 0);
}
