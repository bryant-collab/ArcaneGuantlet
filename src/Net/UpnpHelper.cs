using System;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Godot;

namespace ArcaneGuantlet.Net;

/// <summary>
/// Result of attempting automatic UPnP UDP port mapping for a hosted co-op lobby.
/// </summary>
public sealed record UpnpMappingResult(
    bool Succeeded,
    string ExternalIp,
    string LocalIp,
    int Port,
    string JoinCode,
    string FallbackHint,
    string? ErrorDetail);

/// <summary>
/// Async wrapper around Godot's <see cref="Upnp"/> executed off the main thread
/// so UPnP discovery and port mapping never block the UI.
/// </summary>
public sealed class UpnpHelper : IDisposable
{
    public const int DefaultDiscoverTimeoutMs = 2000;
    private const string MappingDescription = "Arcane Gauntlet";
    private const string MappingProtocol = "UDP";

    private readonly object _sync = new();
    private Upnp? _activeUpnp;
    private int _mappedPort;
    private int _operationId;
    private bool _disposed;

    public bool HasActiveMapping
    {
        get
        {
            lock (_sync)
            {
                return _activeUpnp != null && _mappedPort > 0;
            }
        }
    }

    public int MappedPort
    {
        get
        {
            lock (_sync)
            {
                return _mappedPort;
            }
        }
    }

    /// <summary>
    /// Discovers an Internet Gateway Device, queries the public IPv4 address,
    /// and opens a UDP port mapping on a background thread.
    /// </summary>
    public Task<UpnpMappingResult> TryOpenPortAsync(int port, CancellationToken cancellationToken = default)
    {
        int opId;
        lock (_sync)
        {
            opId = ++_operationId;
        }

        return Task.Run(() => TryOpenPortWorker(port, opId, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Removes the active UPnP UDP port mapping asynchronously on a background thread.
    /// </summary>
    public Task RemovePortMappingAsync()
    {
        return Task.Run(RemovePortMappingSync);
    }

    /// <summary>
    /// Synchronously removes any active UPnP UDP port mapping and releases the Godot <see cref="Upnp"/> object.
    /// Safe to call during <c>_ExitTree()</c> or <see cref="Dispose"/>.
    /// </summary>
    public void RemovePortMappingSync()
    {
        Upnp? upnp;
        int port;

        lock (_sync)
        {
            _operationId++;
            upnp = _activeUpnp;
            port = _mappedPort;
            _activeUpnp = null;
            _mappedPort = 0;
        }

        CleanupUpnpInstance(upnp, port);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        RemovePortMappingSync();
    }

    /// <summary>
    /// Finds the best local LAN IPv4 address for fallback display, defaulting to <c>127.0.0.1</c>.
    /// </summary>
    public static string GetBestLocalIPv4()
    {
        try
        {
            // Ask the OS routing table for the preferred outbound LAN IPv4 without sending any packets.
            using Socket probe = new(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            probe.Connect("1.1.1.1", 65530);
            if (probe.LocalEndPoint is IPEndPoint localEndPoint
                && localEndPoint.Address.AddressFamily == AddressFamily.InterNetwork
                && !IPAddress.IsLoopback(localEndPoint.Address)
                && !IPAddress.Any.Equals(localEndPoint.Address))
            {
                string routedIp = localEndPoint.Address.ToString();
                if (!routedIp.StartsWith("169.254.", StringComparison.Ordinal))
                {
                    return routedIp;
                }
            }
        }
        catch
        {
            // Fall through to interface enumeration (e.g. offline LAN without a default route).
        }

        try
        {
            string? fallbackCandidate = null;
            foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up)
                {
                    continue;
                }

                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback
                    || nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                IPInterfaceProperties ipProps = nic.GetIPProperties();
                bool hasGateway = ipProps.GatewayAddresses.Count > 0;

                foreach (UnicastIPAddressInformation unicast in ipProps.UnicastAddresses)
                {
                    IPAddress addr = unicast.Address;
                    if (addr.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(addr))
                    {
                        continue;
                    }

                    string ipStr = addr.ToString();
                    if (ipStr.StartsWith("169.254.", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (hasGateway)
                    {
                        return ipStr;
                    }

                    fallbackCandidate ??= ipStr;
                }
            }

            if (!string.IsNullOrWhiteSpace(fallbackCandidate))
            {
                return fallbackCandidate;
            }
        }
        catch
        {
            // Fall through to loopback.
        }

        return "127.0.0.1";
    }

    private UpnpMappingResult TryOpenPortWorker(int port, int opId, CancellationToken cancellationToken)
    {
        string localIp = GetBestLocalIPv4();
        string fallbackHint = BuildFallbackHint(localIp, port);

        lock (_sync)
        {
            if (_disposed || opId != _operationId)
            {
                return BuildFailure(localIp, port, fallbackHint, _disposed ? "UPnP helper is disposed." : "UPnP setup superseded.");
            }
        }

        RemoveExistingMappingWithoutBumpingOpId();

        Upnp upnp = new();
        bool retained = false;
        bool mappingAdded = false;

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            int discoverErr = upnp.Discover(DefaultDiscoverTimeoutMs, 2, "InternetGatewayDevice");
            cancellationToken.ThrowIfCancellationRequested();

            if (discoverErr != (int)Upnp.UpnpResult.Success)
            {
                return BuildFailure(localIp, port, fallbackHint, $"UPnP discover failed ({(Upnp.UpnpResult)discoverErr}).");
            }

            UpnpDevice? gateway = upnp.GetGateway();
            if (gateway == null || !gateway.IsValidGateway())
            {
                return BuildFailure(localIp, port, fallbackHint, "No valid UPnP Internet Gateway Device found.");
            }

            string externalIp = upnp.QueryExternalAddress()?.Trim() ?? string.Empty;
            cancellationToken.ThrowIfCancellationRequested();

            if (!IPAddress.TryParse(externalIp, out IPAddress? parsedExt)
                || parsedExt.AddressFamily != AddressFamily.InterNetwork
                || IPAddress.Any.Equals(parsedExt))
            {
                return BuildFailure(localIp, port, fallbackHint, "Gateway did not return a valid public IPv4 address.");
            }

            int mapErr = upnp.AddPortMapping(port, port, MappingDescription, MappingProtocol, 0);
            if (mapErr != (int)Upnp.UpnpResult.Success)
            {
                // Some routers reject permanent lease (duration 0); retry with 1-hour lease.
                mapErr = upnp.AddPortMapping(port, port, MappingDescription, MappingProtocol, 3600);
            }

            if (mapErr != (int)Upnp.UpnpResult.Success)
            {
                return BuildFailure(localIp, port, fallbackHint, $"UPnP AddPortMapping failed ({(Upnp.UpnpResult)mapErr}).");
            }

            mappingAdded = true;
            cancellationToken.ThrowIfCancellationRequested();

            string joinCode = JoinCode.Encode(parsedExt, port);

            Upnp? displacedUpnp = null;
            int displacedPort = 0;

            lock (_sync)
            {
                if (_disposed || opId != _operationId || cancellationToken.IsCancellationRequested)
                {
                    return BuildFailure(localIp, port, fallbackHint, "UPnP setup cancelled.");
                }

                displacedUpnp = _activeUpnp;
                displacedPort = _mappedPort;
                _activeUpnp = upnp;
                _mappedPort = port;
                retained = true;
            }

            if (displacedUpnp != null)
            {
                CleanupUpnpInstance(displacedUpnp, displacedPort);
            }

            return new UpnpMappingResult(
                Succeeded: true,
                ExternalIp: externalIp,
                LocalIp: localIp,
                Port: port,
                JoinCode: joinCode,
                FallbackHint: $"UDP Port {port} open via UPnP • Share Join Code online, or Local IP on same network",
                ErrorDetail: null);
        }
        catch (OperationCanceledException)
        {
            return BuildFailure(localIp, port, fallbackHint, "UPnP setup cancelled.");
        }
        catch (Exception ex)
        {
            return BuildFailure(localIp, port, fallbackHint, ex.Message);
        }
        finally
        {
            if (!retained)
            {
                if (mappingAdded)
                {
                    try
                    {
                        upnp.DeletePortMapping(port, MappingProtocol);
                    }
                    catch
                    {
                        // Ignore cleanup errors on cancellation/shutdown.
                    }
                }

                upnp.Dispose();
            }
        }
    }

    private void RemoveExistingMappingWithoutBumpingOpId()
    {
        Upnp? upnp;
        int port;

        lock (_sync)
        {
            upnp = _activeUpnp;
            port = _mappedPort;
            _activeUpnp = null;
            _mappedPort = 0;
        }

        CleanupUpnpInstance(upnp, port);
    }

    private static void CleanupUpnpInstance(Upnp? upnp, int port)
    {
        if (upnp == null)
        {
            return;
        }

        try
        {
            if (port > 0)
            {
                upnp.DeletePortMapping(port, MappingProtocol);
            }
        }
        catch
        {
            // Ignore shutdown errors when gateway is unreachable.
        }
        finally
        {
            upnp.Dispose();
        }
    }

    private static UpnpMappingResult BuildFailure(string localIp, int port, string fallbackHint, string detail)
    {
        return new UpnpMappingResult(
            Succeeded: false,
            ExternalIp: string.Empty,
            LocalIp: localIp,
            Port: port,
            JoinCode: string.Empty,
            FallbackHint: fallbackHint,
            ErrorDetail: detail);
    }

    private static string BuildFallbackHint(string localIp, int port)
    {
        return $"UPnP unavailable — forward UDP port {port} manually, or join via LAN / Tailscale / ZeroTier using {localIp}:{port}";
    }
}
