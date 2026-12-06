using System;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Numerics;
using ArcaneGuantlet.Core;

namespace ArcaneGuantlet.Net;

/// <summary>
/// Pure C# encoder/decoder for IPv4 + UDP port &lt;-&gt; compact human-readable join codes
/// in <c>XXXX-XXXX-XX</c> format (10 Base32 characters = 50 bits: 32-bit IPv4 + 16-bit port + 2-bit checksum).
/// </summary>
public static class JoinCode
{
    public const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    public const int RawCodeLength = 10;

    // Constant 48-bit mask so common LAN / loopback addresses produce varied, readable join codes.
    private const ulong ObfuscationMask48 = 0x5A3C_96A5_69C3UL;

    /// <summary>
    /// Encodes an IPv4 address and UDP port (1..65535) into a <c>XXXX-XXXX-XX</c> join code.
    /// </summary>
    public static string Encode(IPAddress ipv4, int port)
    {
        ArgumentNullException.ThrowIfNull(ipv4);
        if (ipv4.AddressFamily != AddressFamily.InterNetwork)
        {
            throw new ArgumentException("Join codes only support IPv4 addresses.", nameof(ipv4));
        }

        if (IPAddress.Any.Equals(ipv4))
        {
            throw new ArgumentException("0.0.0.0 is not a valid host address for a join code.", nameof(ipv4));
        }

        if (port < 1 || port > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), "Port must be between 1 and 65535.");
        }

        Span<byte> ipBytes = stackalloc byte[4];
        if (!ipv4.TryWriteBytes(ipBytes, out int written) || written != 4)
        {
            throw new ArgumentException("Failed to extract IPv4 address bytes.", nameof(ipv4));
        }

        uint ipUInt = ((uint)ipBytes[0] << 24)
            | ((uint)ipBytes[1] << 16)
            | ((uint)ipBytes[2] << 8)
            | ipBytes[3];

        ulong payload48 = ((ulong)ipUInt << 16) | (ushort)port;
        ulong checksum2 = ComputeChecksum2(payload48);
        ulong masked48 = payload48 ^ ObfuscationMask48;
        ulong packed50 = (masked48 << 2) | checksum2;

        Span<char> formatted = stackalloc char[12];
        int charIndex = 0;
        for (int i = 0; i < RawCodeLength; i++)
        {
            if (i == 4 || i == 8)
            {
                formatted[charIndex++] = '-';
            }

            int shift = (RawCodeLength - 1 - i) * 5;
            int digit = (int)((packed50 >> shift) & 0x1FUL);
            formatted[charIndex++] = Alphabet[digit];
        }

        return new string(formatted);
    }

    /// <summary>
    /// Encodes an IPv4 string and UDP port (1..65535) into a <c>XXXX-XXXX-XX</c> join code.
    /// </summary>
    public static string Encode(string ipv4, int port)
    {
        if (!IPAddress.TryParse(ipv4?.Trim(), out IPAddress? parsed)
            || parsed.AddressFamily != AddressFamily.InterNetwork)
        {
            throw new ArgumentException($"'{ipv4}' is not a valid IPv4 address.", nameof(ipv4));
        }

        return Encode(parsed, port);
    }

    /// <summary>
    /// Attempts to decode a <c>XXXX-XXXX-XX</c> join code (case-insensitive, hyphens/spaces ignored)
    /// into an IPv4 address string and UDP port.
    /// </summary>
    public static bool TryDecode(string? code, out string address, out int port)
    {
        address = string.Empty;
        port = 0;

        if (string.IsNullOrWhiteSpace(code))
        {
            return false;
        }

        Span<char> normalized = stackalloc char[RawCodeLength];
        int count = 0;
        for (int i = 0; i < code.Length; i++)
        {
            char c = code[i];
            if (c == '-' || char.IsWhiteSpace(c))
            {
                continue;
            }

            if (count >= RawCodeLength)
            {
                return false;
            }

            normalized[count++] = char.ToUpperInvariant(c);
        }

        if (count != RawCodeLength)
        {
            return false;
        }

        ulong packed50 = 0;
        for (int i = 0; i < RawCodeLength; i++)
        {
            int digit = Alphabet.IndexOf(normalized[i]);
            if (digit < 0)
            {
                return false;
            }

            packed50 = (packed50 << 5) | (uint)digit;
        }

        ulong checksum2 = packed50 & 0x3UL;
        ulong masked48 = packed50 >> 2;
        ulong payload48 = masked48 ^ ObfuscationMask48;

        if (ComputeChecksum2(payload48) != checksum2)
        {
            return false;
        }

        int decodedPort = (int)(payload48 & 0xFFFFUL);
        uint ipUInt = (uint)(payload48 >> 16);
        if (decodedPort < 1 || ipUInt == 0)
        {
            return false;
        }

        Span<byte> ipBytes = stackalloc byte[4];
        ipBytes[0] = (byte)(ipUInt >> 24);
        ipBytes[1] = (byte)(ipUInt >> 16);
        ipBytes[2] = (byte)(ipUInt >> 8);
        ipBytes[3] = (byte)ipUInt;

        address = new IPAddress(ipBytes).ToString();
        port = decodedPort;
        return true;
    }

    /// <summary>
    /// Parses a user-entered join target supporting:
    /// join codes (<c>GRKK-7Q2M-XV</c>), direct <c>IPv4:Port</c>, direct <c>IPv4</c>,
    /// <c>localhost</c>, and <c>localhost:Port</c>.
    /// </summary>
    public static bool TryParseJoinTarget(
        string? input,
        out string address,
        out int port,
        out string error)
    {
        address = string.Empty;
        port = 0;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(input))
        {
            error = "Enter a Join Code (e.g. GRKK-7Q2M-XV) or Host IP address.";
            return false;
        }

        string trimmed = input.Trim();

        // 1. Check localhost / localhost:port
        if (trimmed.Equals("localhost", StringComparison.OrdinalIgnoreCase))
        {
            address = "127.0.0.1";
            port = MatchConfig.DefaultPort;
            return true;
        }

        if (trimmed.StartsWith("localhost:", StringComparison.OrdinalIgnoreCase))
        {
            string portPart = trimmed["localhost:".Length..].Trim();
            if (!TryParsePort(portPart, out port))
            {
                error = $"Invalid port in '{trimmed}'. Use a port between 1 and 65535.";
                return false;
            }

            address = "127.0.0.1";
            return true;
        }

        // 2. Check IPv4:Port
        int colonIdx = trimmed.LastIndexOf(':');
        if (colonIdx > 0)
        {
            string hostPart = trimmed[..colonIdx].Trim();
            string portPart = trimmed[(colonIdx + 1)..].Trim();
            if (TryParseStrictIPv4(hostPart, out IPAddress? parsedIp))
            {
                if (!TryParsePort(portPart, out port))
                {
                    error = $"Invalid port in '{trimmed}'. Use a port between 1 and 65535.";
                    return false;
                }

                address = parsedIp.ToString();
                return true;
            }

            error = $"Invalid host IP '{hostPart}'. Use IPv4:Port (e.g. 127.0.0.1:{MatchConfig.DefaultPort}) or a Join Code.";
            return false;
        }

        // 3. Check direct IPv4 (defaults to MatchConfig.DefaultPort)
        if (TryParseStrictIPv4(trimmed, out IPAddress? directIp))
        {
            address = directIp.ToString();
            port = MatchConfig.DefaultPort;
            return true;
        }

        // 4. Check Join Code
        if (TryDecode(trimmed, out address, out port))
        {
            return true;
        }

        error = $"'{trimmed}' is not a valid Join Code or IPv4 address.";
        return false;
    }

    private static bool TryParseStrictIPv4(string value, out IPAddress ip)
    {
        ip = IPAddress.None;
        if (string.IsNullOrWhiteSpace(value) || value.IndexOf('.') < 0)
        {
            return false;
        }

        // Require dotted-quad format so integers or partial IPs are not misparsed.
        int dotCount = 0;
        for (int i = 0; i < value.Length; i++)
        {
            if (value[i] == '.')
            {
                dotCount++;
            }
        }

        if (dotCount != 3)
        {
            return false;
        }

        if (!IPAddress.TryParse(value, out IPAddress? parsed)
            || parsed.AddressFamily != AddressFamily.InterNetwork
            || IPAddress.Any.Equals(parsed))
        {
            return false;
        }

        ip = parsed;
        return true;
    }

    private static bool TryParsePort(string portText, out int port)
    {
        if (int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed)
            && parsed >= 1
            && parsed <= 65535)
        {
            port = parsed;
            return true;
        }

        port = 0;
        return false;
    }

    private static ulong ComputeChecksum2(ulong payload48)
    {
        // Bit 0: exact overall parity of all 48 payload bits (catches 100% of single-bit flips).
        ulong parityBit = (ulong)(BitOperations.PopCount(payload48) & 1);

        // Bit 1: mixed hash bit for additional multi-bit error detection.
        uint h = 0x9E3779B9u;
        h ^= (uint)(payload48 & 0xFFFFFFFFUL);
        h *= 0x85EBCA6Bu;
        h ^= (uint)(payload48 >> 32);
        h *= 0xC2B2AE35u;
        h ^= h >> 16;
        ulong hashBit = (h & 1u) << 1;

        return hashBit | parityBit;
    }
}
