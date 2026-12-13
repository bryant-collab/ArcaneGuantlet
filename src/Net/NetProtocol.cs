using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;
using ArcaneGuantlet.Combat;
using ArcaneGuantlet.Core;
using ArcaneGuantlet.Entities;
using Godot;

namespace ArcaneGuantlet.Net;

/// <summary>
/// Wire message identifiers for Arcane Gauntlet networking.
/// Ranges: 1..19 Lobby, 20..49 Gameplay (Task 7.2).
/// </summary>
public enum NetMessageType : byte
{
    // Lobby messages (1..19)
    LobbyHello = 1,
    LobbyStateSync = 2,
    LobbyPlayerUpdate = 3,
    LobbyFriendlyFireUpdate = 4,
    LobbyStartMatch = 5,
    LobbyReject = 6,
    LobbyLeave = 7,

    // Gameplay messages (20..49)
    ClientInput = 20,
    WorldSnapshot = 21,
    SimEventsBatch = 22,
    FloorTransition = 23,
    RosterSync = 24,
    DropInRequest = 25,
    DropInAccepted = 26,
    DropInRejected = 27,
    MatchLeave = 28,
    PauseBetweenFloors = 29,
    MatchOver = 30,
    StatBoostShopState = 31,
    StatBoostPurchaseRequest = 32,
    StatBoostPurchaseResult = 33,
    StatBoostShopReady = 34,
}

/// <summary>
/// Simple little-endian binary writer backed by a resizable byte buffer.
/// </summary>
public sealed class NetPacketWriter
{
    private byte[] _buffer;
    private int _position;

    public NetPacketWriter(int initialCapacity = 128)
    {
        _buffer = new byte[Math.Max(16, initialCapacity)];
    }

    public int Length => _position;
    public ReadOnlySpan<byte> WrittenSpan => _buffer.AsSpan(0, _position);

    public void Reset()
    {
        _position = 0;
    }

    public void WriteByte(byte value)
    {
        EnsureCapacity(1);
        _buffer[_position++] = value;
    }

    public void WriteSByte(sbyte value)
    {
        WriteByte(unchecked((byte)value));
    }

    public void WriteBool(bool value)
    {
        WriteByte(value ? (byte)1 : (byte)0);
    }

    public void WriteInt16(short value)
    {
        EnsureCapacity(2);
        BinaryPrimitives.WriteInt16LittleEndian(_buffer.AsSpan(_position, 2), value);
        _position += 2;
    }

    public void WriteUInt16(ushort value)
    {
        EnsureCapacity(2);
        BinaryPrimitives.WriteUInt16LittleEndian(_buffer.AsSpan(_position, 2), value);
        _position += 2;
    }

    public void WriteInt32(int value)
    {
        EnsureCapacity(4);
        BinaryPrimitives.WriteInt32LittleEndian(_buffer.AsSpan(_position, 4), value);
        _position += 4;
    }

    public void WriteUInt32(uint value)
    {
        EnsureCapacity(4);
        BinaryPrimitives.WriteUInt32LittleEndian(_buffer.AsSpan(_position, 4), value);
        _position += 4;
    }

    public void WriteSingle(float value)
    {
        EnsureCapacity(4);
        BinaryPrimitives.WriteSingleLittleEndian(_buffer.AsSpan(_position, 4), float.IsFinite(value) ? value : 0.0f);
        _position += 4;
    }

    public void WriteVector2(Vector2 value)
    {
        WriteSingle(value.X);
        WriteSingle(value.Y);
    }

    public void WriteUInt64(ulong value)
    {
        EnsureCapacity(8);
        BinaryPrimitives.WriteUInt64LittleEndian(_buffer.AsSpan(_position, 8), value);
        _position += 8;
    }

    public void WriteString(string? value, int maxUtf8Bytes = 128)
    {
        if (string.IsNullOrEmpty(value))
        {
            WriteUInt16(0);
            return;
        }

        byte[] utf8 = Encoding.UTF8.GetBytes(value);
        int maxLen = Math.Min(maxUtf8Bytes, ushort.MaxValue);
        int byteLen = Math.Min(utf8.Length, maxLen);
        if (byteLen < utf8.Length)
        {
            // Avoid splitting a multi-byte UTF-8 sequence by backing up past continuation bytes (10xxxxxx).
            while (byteLen > 0 && (utf8[byteLen] & 0xC0) == 0x80)
            {
                byteLen--;
            }
        }

        WriteUInt16((ushort)byteLen);
        EnsureCapacity(byteLen);
        utf8.AsSpan(0, byteLen).CopyTo(_buffer.AsSpan(_position, byteLen));
        _position += byteLen;
    }

    public byte[] ToArray()
    {
        return _buffer.AsSpan(0, _position).ToArray();
    }

    private void EnsureCapacity(int additionalBytes)
    {
        int required = _position + additionalBytes;
        if (required <= _buffer.Length)
        {
            return;
        }

        int newSize = Math.Max(required, _buffer.Length * 2);
        Array.Resize(ref _buffer, newSize);
    }
}

/// <summary>
/// Bounds-checked little-endian binary reader that never throws on truncated or malformed packets.
/// </summary>
public ref struct NetPacketReader
{
    private readonly ReadOnlySpan<byte> _data;
    private int _position;

    public NetPacketReader(ReadOnlySpan<byte> data)
    {
        _data = data;
        _position = 0;
    }

    public int Remaining => _data.Length - _position;

    public bool TryReadByte(out byte value)
    {
        if (Remaining < 1)
        {
            value = 0;
            return false;
        }

        value = _data[_position++];
        return true;
    }

    public bool TryReadSByte(out sbyte value)
    {
        if (!TryReadByte(out byte raw))
        {
            value = 0;
            return false;
        }

        value = unchecked((sbyte)raw);
        return true;
    }

    public bool TryReadBool(out bool value)
    {
        if (!TryReadByte(out byte raw))
        {
            value = false;
            return false;
        }

        value = raw != 0;
        return true;
    }

    public bool TryReadInt16(out short value)
    {
        if (Remaining < 2)
        {
            value = 0;
            return false;
        }

        value = BinaryPrimitives.ReadInt16LittleEndian(_data.Slice(_position, 2));
        _position += 2;
        return true;
    }

    public bool TryReadUInt16(out ushort value)
    {
        if (Remaining < 2)
        {
            value = 0;
            return false;
        }

        value = BinaryPrimitives.ReadUInt16LittleEndian(_data.Slice(_position, 2));
        _position += 2;
        return true;
    }

    public bool TryReadInt32(out int value)
    {
        if (Remaining < 4)
        {
            value = 0;
            return false;
        }

        value = BinaryPrimitives.ReadInt32LittleEndian(_data.Slice(_position, 4));
        _position += 4;
        return true;
    }

    public bool TryReadUInt32(out uint value)
    {
        if (Remaining < 4)
        {
            value = 0;
            return false;
        }

        value = BinaryPrimitives.ReadUInt32LittleEndian(_data.Slice(_position, 4));
        _position += 4;
        return true;
    }

    public bool TryReadSingle(out float value)
    {
        if (Remaining < 4)
        {
            value = 0.0f;
            return false;
        }

        value = BinaryPrimitives.ReadSingleLittleEndian(_data.Slice(_position, 4));
        _position += 4;
        return true;
    }

    public bool TryReadVector2(out Vector2 value)
    {
        if (!TryReadSingle(out float x) || !TryReadSingle(out float y))
        {
            value = Vector2.Zero;
            return false;
        }

        value = new Vector2(float.IsFinite(x) ? x : 0.0f, float.IsFinite(y) ? y : 0.0f);
        return true;
    }

    public bool TryReadUInt64(out ulong value)
    {
        if (Remaining < 8)
        {
            value = 0;
            return false;
        }

        value = BinaryPrimitives.ReadUInt64LittleEndian(_data.Slice(_position, 8));
        _position += 8;
        return true;
    }

    public bool TryReadString(int maxUtf8Bytes, out string value)
    {
        value = string.Empty;
        if (!TryReadUInt16(out ushort byteLen))
        {
            return false;
        }

        if (byteLen > maxUtf8Bytes || Remaining < byteLen)
        {
            return false;
        }

        if (byteLen == 0)
        {
            return true;
        }

        value = Encoding.UTF8.GetString(_data.Slice(_position, byteLen));
        _position += byteLen;
        return true;
    }
}

/// <summary>
/// Serialization helpers for lobby protocol packets.
/// </summary>
public static class NetProtocol
{
    public const byte ProtocolVersion = 1;
    public const int MaxDisplayNameBytes = 64;
    public const int MaxRejectReasonBytes = 160;

    /// <summary>RFC 1982 wrap-safe sequence comparison: returns true if <paramref name="a"/> is strictly newer than <paramref name="b"/>.</summary>
    public static bool IsSeqNewer(uint a, uint b) => unchecked((int)(a - b)) > 0;

    /// <summary>RFC 1982 wrap-safe sequence comparison: returns true if <paramref name="a"/> is newer than or equal to <paramref name="b"/>.</summary>
    public static bool IsSeqNewerOrEqual(uint a, uint b) => unchecked((int)(a - b)) >= 0;

    /// <summary>Generates a non-zero random 64-bit client session token for 60s reconnect authentication.</summary>
    public static ulong GenerateSessionToken()
    {
        ulong token = (ulong)Random.Shared.NextInt64(1, long.MaxValue);
        return token == 0UL ? 1UL : token;
    }

    public static bool TryPeekMessageType(ReadOnlySpan<byte> payload, out NetMessageType messageType)
    {
        if (payload.IsEmpty)
        {
            messageType = 0;
            return false;
        }

        messageType = (NetMessageType)payload[0];
        return true;
    }

    public static byte[] WriteLobbyHello(
        string displayName,
        HeroClass preferredHero,
        ulong clientSessionToken = 0,
        StatBoostLoadout? statBoosts = null,
        HeroClothingColors? clothingColors = null)
    {
        HeroClothingColors colors = clothingColors ?? HeroClothingColors.Default;
        NetPacketWriter w = new(120);
        w.WriteByte((byte)NetMessageType.LobbyHello);
        w.WriteByte(ProtocolVersion);
        w.WriteString(MatchConfig.SanitizeDisplayName(displayName), MaxDisplayNameBytes);
        w.WriteByte((byte)preferredHero);
        w.WriteUInt64(clientSessionToken);
        WriteStatBoostLoadout(w, statBoosts);
        w.WriteUInt32(colors.ToPackedPrimaryRgba());
        w.WriteUInt32(colors.ToPackedSecondaryRgba());
        return w.ToArray();
    }

    public static bool TryReadLobbyHello(
        ReadOnlySpan<byte> payload,
        out byte protocolVersion,
        out string displayName,
        out HeroClass preferredHero,
        out ulong clientSessionToken,
        out StatBoostLoadout statBoosts)
    {
        return TryReadLobbyHello(
            payload,
            out protocolVersion,
            out displayName,
            out preferredHero,
            out clientSessionToken,
            out statBoosts,
            out _);
    }

    public static bool TryReadLobbyHello(
        ReadOnlySpan<byte> payload,
        out byte protocolVersion,
        out string displayName,
        out HeroClass preferredHero,
        out ulong clientSessionToken,
        out StatBoostLoadout statBoosts,
        out HeroClothingColors clothingColors)
    {
        protocolVersion = 0;
        displayName = MatchConfig.DefaultPlayerName;
        preferredHero = HeroClass.Grokk;
        clientSessionToken = 0;
        statBoosts = new StatBoostLoadout();
        clothingColors = HeroClothingColors.Default;

        NetPacketReader r = new(payload);
        if (!r.TryReadByte(out byte type) || type != (byte)NetMessageType.LobbyHello)
        {
            return false;
        }

        if (!r.TryReadByte(out protocolVersion)
            || !r.TryReadString(MaxDisplayNameBytes, out string rawName)
            || !r.TryReadByte(out byte heroByte))
        {
            return false;
        }

        if (r.Remaining >= 8)
        {
            if (!r.TryReadUInt64(out clientSessionToken))
            {
                return false;
            }
        }

        if (r.Remaining > 0)
        {
            TryReadStatBoostLoadout(ref r, statBoosts);
        }

        if (r.Remaining >= 8
            && r.TryReadUInt32(out uint packedPrimary)
            && r.TryReadUInt32(out uint packedSecondary))
        {
            clothingColors = HeroClothingColors.FromPacked(packedPrimary, packedSecondary);
        }

        displayName = MatchConfig.SanitizeDisplayName(rawName);
        preferredHero = SanitizeHeroClass(heroByte);
        return true;
    }

    public static byte[] WriteLobbyPlayerUpdate(
        string displayName,
        HeroClass heroClass,
        bool ready,
        HeroClothingColors? clothingColors = null)
    {
        HeroClothingColors colors = clothingColors ?? HeroClothingColors.Default;
        NetPacketWriter w = new(72);
        w.WriteByte((byte)NetMessageType.LobbyPlayerUpdate);
        w.WriteString(MatchConfig.SanitizeDisplayName(displayName), MaxDisplayNameBytes);
        w.WriteByte((byte)heroClass);
        w.WriteBool(ready);
        w.WriteUInt32(colors.ToPackedPrimaryRgba());
        w.WriteUInt32(colors.ToPackedSecondaryRgba());
        return w.ToArray();
    }

    public static bool TryReadLobbyPlayerUpdate(
        ReadOnlySpan<byte> payload,
        out string displayName,
        out HeroClass heroClass,
        out bool ready)
    {
        return TryReadLobbyPlayerUpdate(payload, out displayName, out heroClass, out ready, out _);
    }

    public static bool TryReadLobbyPlayerUpdate(
        ReadOnlySpan<byte> payload,
        out string displayName,
        out HeroClass heroClass,
        out bool ready,
        out HeroClothingColors clothingColors)
    {
        displayName = MatchConfig.DefaultPlayerName;
        heroClass = HeroClass.Grokk;
        ready = false;
        clothingColors = HeroClothingColors.Default;

        NetPacketReader r = new(payload);
        if (!r.TryReadByte(out byte type) || type != (byte)NetMessageType.LobbyPlayerUpdate)
        {
            return false;
        }

        if (!r.TryReadString(MaxDisplayNameBytes, out string rawName)
            || !r.TryReadByte(out byte heroByte)
            || !r.TryReadBool(out ready))
        {
            return false;
        }

        if (r.Remaining >= 8
            && r.TryReadUInt32(out uint packedPrimary)
            && r.TryReadUInt32(out uint packedSecondary))
        {
            clothingColors = HeroClothingColors.FromPacked(packedPrimary, packedSecondary);
        }

        displayName = MatchConfig.SanitizeDisplayName(rawName);
        heroClass = SanitizeHeroClass(heroByte);
        return true;
    }

    public static byte[] WriteLobbyFriendlyFireUpdate(bool enabled)
    {
        NetPacketWriter w = new(8);
        w.WriteByte((byte)NetMessageType.LobbyFriendlyFireUpdate);
        w.WriteBool(enabled);
        return w.ToArray();
    }

    public static bool TryReadLobbyFriendlyFireUpdate(ReadOnlySpan<byte> payload, out bool enabled)
    {
        enabled = false;
        NetPacketReader r = new(payload);
        return r.TryReadByte(out byte type)
            && type == (byte)NetMessageType.LobbyFriendlyFireUpdate
            && r.TryReadBool(out enabled);
    }

    public static byte[] WriteLobbyStateSync(
        int assignedLocalSlot,
        bool friendlyFireEnabled,
        GameDifficulty difficulty,
        PlayerSlotConfig[] slots,
        float customSpawnRate = 1.0f)
    {
        NetPacketWriter w = new(192);
        w.WriteByte((byte)NetMessageType.LobbyStateSync);
        w.WriteByte((byte)Math.Clamp(assignedLocalSlot, 0, GameSimulation.MaxPlayers - 1));
        w.WriteBool(friendlyFireEnabled);
        w.WriteByte((byte)difficulty);
        w.WriteSingle(customSpawnRate);
        WriteSlots(w, slots);
        return w.ToArray();
    }

    public static bool TryReadLobbyStateSync(
        ReadOnlySpan<byte> payload,
        out int assignedLocalSlot,
        out bool friendlyFireEnabled,
        out GameDifficulty difficulty,
        out float customSpawnRate,
        out PlayerSlotConfig[] slots)
    {
        assignedLocalSlot = 0;
        friendlyFireEnabled = false;
        difficulty = GameplaySettingsStore.DefaultDifficulty;
        customSpawnRate = GameplaySettingsStore.DefaultCustomSpawnRate;
        slots = CreateEmptySlots();

        NetPacketReader r = new(payload);
        if (!r.TryReadByte(out byte type) || type != (byte)NetMessageType.LobbyStateSync)
        {
            return false;
        }

        if (!r.TryReadByte(out byte slotByte)
            || slotByte >= GameSimulation.MaxPlayers
            || !r.TryReadBool(out friendlyFireEnabled)
            || !r.TryReadByte(out byte difficultyByte)
            || !r.TryReadSingle(out float rawCustomRate))
        {
            return false;
        }

        if (!TryReadSlots(ref r, slots))
        {
            return false;
        }

        assignedLocalSlot = slotByte;
        difficulty = GameplaySettingsStore.SanitizeDifficulty(difficultyByte);
        customSpawnRate = GameplaySettingsStore.SanitizeCustomSpawnRate(rawCustomRate);
        return true;
    }

    public static byte[] WriteLobbyStartMatch(
        ulong seed,
        bool friendlyFireEnabled,
        GameDifficulty difficulty,
        int assignedLocalSlot,
        PlayerSlotConfig[] slots,
        float customSpawnRate = 1.0f)
    {
        NetPacketWriter w = new(200);
        w.WriteByte((byte)NetMessageType.LobbyStartMatch);
        w.WriteUInt64(seed);
        w.WriteBool(friendlyFireEnabled);
        w.WriteByte((byte)difficulty);
        w.WriteSingle(customSpawnRate);
        w.WriteByte((byte)Math.Clamp(assignedLocalSlot, 0, GameSimulation.MaxPlayers - 1));
        WriteSlots(w, slots);
        return w.ToArray();
    }

    public static bool TryReadLobbyStartMatch(
        ReadOnlySpan<byte> payload,
        out ulong seed,
        out bool friendlyFireEnabled,
        out GameDifficulty difficulty,
        out float customSpawnRate,
        out int assignedLocalSlot,
        out PlayerSlotConfig[] slots)
    {
        seed = 0;
        friendlyFireEnabled = false;
        difficulty = GameplaySettingsStore.DefaultDifficulty;
        customSpawnRate = GameplaySettingsStore.DefaultCustomSpawnRate;
        assignedLocalSlot = 0;
        slots = CreateEmptySlots();

        NetPacketReader r = new(payload);
        if (!r.TryReadByte(out byte type) || type != (byte)NetMessageType.LobbyStartMatch)
        {
            return false;
        }

        if (!r.TryReadUInt64(out seed)
            || !r.TryReadBool(out friendlyFireEnabled)
            || !r.TryReadByte(out byte difficultyByte)
            || !r.TryReadSingle(out float rawCustomRate)
            || !r.TryReadByte(out byte slotByte)
            || slotByte >= GameSimulation.MaxPlayers)
        {
            return false;
        }

        if (!TryReadSlots(ref r, slots))
        {
            return false;
        }

        difficulty = GameplaySettingsStore.SanitizeDifficulty(difficultyByte);
        customSpawnRate = GameplaySettingsStore.SanitizeCustomSpawnRate(rawCustomRate);
        assignedLocalSlot = slotByte;
        return true;
    }

    public static byte[] WriteLobbyReject(string reason)
    {
        NetPacketWriter w = new(96);
        w.WriteByte((byte)NetMessageType.LobbyReject);
        w.WriteString(reason, MaxRejectReasonBytes);
        return w.ToArray();
    }

    public static bool TryReadLobbyReject(ReadOnlySpan<byte> payload, out string reason)
    {
        reason = "Connection rejected by host.";
        NetPacketReader r = new(payload);
        if (!r.TryReadByte(out byte type) || type != (byte)NetMessageType.LobbyReject)
        {
            return false;
        }

        if (!r.TryReadString(MaxRejectReasonBytes, out string rawReason))
        {
            return false;
        }

        reason = string.IsNullOrWhiteSpace(rawReason) ? "Connection rejected by host." : rawReason;
        return true;
    }

    public static byte[] WriteLobbyLeave()
    {
        return [(byte)NetMessageType.LobbyLeave];
    }

    // -------------------------------------------------------------------------
    // Gameplay Protocol (Message IDs 20..49)
    // -------------------------------------------------------------------------

    public const int MaxRedundantInputsPerPacket = 3;
    public const int MaxEventsPerBatch = 128;

    public readonly record struct SequencedPlayerInput(uint Sequence, PlayerInput Input);

    public readonly record struct RosterSlotInfo(
        int SlotIndex,
        bool Occupied,
        bool Connected,
        float DisconnectHoldSeconds,
        string DisplayName,
        HeroClass HeroClass,
        bool IsNpc = false,
        HeroClothingColors ClothingColors = default);

    public static byte[] WriteClientInput(ReadOnlySpan<SequencedPlayerInput> recentInputs)
    {
        int count = Math.Clamp(recentInputs.Length, 0, MaxRedundantInputsPerPacket);
        NetPacketWriter w = new(8 + count * 22);
        w.WriteByte((byte)NetMessageType.ClientInput);
        w.WriteByte((byte)count);
        for (int i = 0; i < count; i++)
        {
            SequencedPlayerInput entry = recentInputs[i];
            PlayerInput sanitized = entry.Input.Sanitize();
            w.WriteUInt32(entry.Sequence);
            w.WriteVector2(sanitized.Move);
            w.WriteVector2(sanitized.Aim);
            w.WriteByte((byte)sanitized.Buttons);
            w.WriteByte((byte)sanitized.DropTarget);
        }

        return w.ToArray();
    }

    public static bool TryReadClientInput(
        ReadOnlySpan<byte> payload,
        Span<SequencedPlayerInput> outputBuffer,
        out int count)
    {
        count = 0;
        NetPacketReader r = new(payload);
        if (!r.TryReadByte(out byte type) || type != (byte)NetMessageType.ClientInput)
        {
            return false;
        }

        if (!r.TryReadByte(out byte rawCount) || rawCount == 0 || rawCount > MaxRedundantInputsPerPacket)
        {
            return false;
        }

        int writable = Math.Min(rawCount, outputBuffer.Length);
        for (int i = 0; i < rawCount; i++)
        {
            if (!r.TryReadUInt32(out uint seq)
                || !r.TryReadVector2(out Vector2 move)
                || !r.TryReadVector2(out Vector2 aim)
                || !r.TryReadByte(out byte buttons)
                || !r.TryReadByte(out byte dropTarget))
            {
                return false;
            }

            if (i < writable)
            {
                outputBuffer[i] = new SequencedPlayerInput(
                    seq,
                    new PlayerInput(move, aim, (InputButtons)buttons, (DropTargetKind)dropTarget).Sanitize());
            }
        }

        count = writable;
        return count > 0;
    }

    public static byte[] WriteSimEventsBatch(IReadOnlyList<SimEvent> events)
    {
        int count = Math.Min(events.Count, MaxEventsPerBatch);
        NetPacketWriter w = new(8 + count * 30);
        w.WriteByte((byte)NetMessageType.SimEventsBatch);
        w.WriteByte((byte)count);

        for (int i = 0; i < count; i++)
        {
            SimEvent ev = events[i];
            w.WriteByte((byte)ev.Kind);
            w.WriteSByte((sbyte)Math.Clamp(ev.SourceSlot, sbyte.MinValue, sbyte.MaxValue));
            w.WriteInt32(ev.TargetSlot);
            w.WriteVector2(ev.Position);
            w.WriteVector2(ev.Direction);
            w.WriteInt32(ev.Value);
            w.WriteByte((byte)ev.HeroClass);
            w.WriteByte((byte)ev.ProjectileKind);
            w.WriteByte((byte)ev.ImpactReason);
            w.WriteByte((byte)ev.EnemyKind);
            w.WriteByte((byte)ev.GeneratorKind);
        }

        return w.ToArray();
    }

    public static bool TryReadSimEventsBatch(ReadOnlySpan<byte> payload, List<SimEvent> outputEvents)
    {
        outputEvents.Clear();
        NetPacketReader r = new(payload);
        if (!r.TryReadByte(out byte type) || type != (byte)NetMessageType.SimEventsBatch)
        {
            return false;
        }

        if (!r.TryReadByte(out byte count) || count > MaxEventsPerBatch)
        {
            return false;
        }

        for (int i = 0; i < count; i++)
        {
            if (!r.TryReadByte(out byte kindByte)
                || !r.TryReadSByte(out sbyte sourceSlot)
                || !r.TryReadInt32(out int targetSlot)
                || !r.TryReadVector2(out Vector2 pos)
                || !r.TryReadVector2(out Vector2 dir)
                || !r.TryReadInt32(out int val)
                || !r.TryReadByte(out byte heroClassByte)
                || !r.TryReadByte(out byte projKindByte)
                || !r.TryReadByte(out byte impactReasonByte)
                || !r.TryReadByte(out byte enemyKindByte)
                || !r.TryReadByte(out byte genKindByte))
            {
                return false;
            }

            if (kindByte > (byte)SimEventKind.EndlessLoopStarted)
            {
                continue;
            }

            outputEvents.Add(new SimEvent(
                Kind: (SimEventKind)kindByte,
                SourceSlot: sourceSlot,
                TargetSlot: targetSlot,
                Position: pos,
                Direction: dir,
                Value: val,
                HeroClass: SanitizeHeroClass(heroClassByte),
                ProjectileKind: projKindByte <= (byte)ProjectileKind.StarlightBolt ? (ProjectileKind)projKindByte : ProjectileKind.TuskSpear,
                ImpactReason: impactReasonByte <= (byte)ProjectileImpactReason.GroundImpact ? (ProjectileImpactReason)impactReasonByte : ProjectileImpactReason.None,
                EnemyKind: enemyKindByte <= (byte)EnemyKind.BoneDragon ? (EnemyKind)enemyKindByte : EnemyKind.Ghoul,
                GeneratorKind: genKindByte <= (byte)GeneratorKind.BlackObelisk ? (GeneratorKind)genKindByte : GeneratorKind.BonePile));
        }

        return true;
    }

    public static byte[] WriteFloorTransition(
        int floorNumber,
        ulong runSeed,
        bool isTreasureRoom,
        int treasureReturnFloor,
        float treasureTimer,
        uint snapshotSeqWatermark,
        DungeonMutationState mutations)
    {
        NetPacketWriter w = new(100);
        w.WriteByte((byte)NetMessageType.FloorTransition);
        w.WriteInt32(Math.Max(1, floorNumber));
        w.WriteUInt64(runSeed);
        w.WriteBool(isTreasureRoom);
        w.WriteInt32(Math.Max(0, treasureReturnFloor));
        w.WriteSingle(MathF.Max(0.0f, treasureTimer));
        w.WriteUInt32(snapshotSeqWatermark);
        WorldSnapshot.WriteDungeonMutations(w, mutations);
        return w.ToArray();
    }

    public static bool TryReadFloorTransition(
        ReadOnlySpan<byte> payload,
        out int floorNumber,
        out ulong runSeed,
        out bool isTreasureRoom,
        out int treasureReturnFloor,
        out float treasureTimer,
        out uint snapshotSeqWatermark,
        DungeonMutationState mutations)
    {
        floorNumber = 1;
        runSeed = 0;
        isTreasureRoom = false;
        treasureReturnFloor = 0;
        treasureTimer = 0.0f;
        snapshotSeqWatermark = 0;
        mutations.Clear();

        NetPacketReader r = new(payload);
        if (!r.TryReadByte(out byte type) || type != (byte)NetMessageType.FloorTransition)
        {
            return false;
        }

        if (!r.TryReadInt32(out int floor)
            || !r.TryReadUInt64(out runSeed)
            || !r.TryReadBool(out isTreasureRoom)
            || !r.TryReadInt32(out int returnFloor)
            || !r.TryReadSingle(out float timer)
            || !r.TryReadUInt32(out snapshotSeqWatermark)
            || !WorldSnapshot.TryReadDungeonMutations(ref r, mutations))
        {
            return false;
        }

        floorNumber = Math.Max(1, floor);
        treasureReturnFloor = Math.Max(0, returnFloor);
        treasureTimer = float.IsFinite(timer) ? MathF.Max(0.0f, timer) : 0.0f;
        return true;
    }

    public static byte[] WriteRosterSync(ReadOnlySpan<RosterSlotInfo> slots)
    {
        NetPacketWriter w = new(224);
        w.WriteByte((byte)NetMessageType.RosterSync);
        w.WriteByte((byte)GameSimulation.MaxPlayers);

        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            RosterSlotInfo info = i < slots.Length
                ? slots[i]
                : new RosterSlotInfo(i, false, false, 0.0f, string.Empty, (HeroClass)i);

            w.WriteBool(info.Occupied);
            w.WriteBool(info.Connected);
            w.WriteSingle(MathF.Max(0.0f, info.DisconnectHoldSeconds));
            w.WriteString(info.Occupied ? MatchConfig.SanitizeDisplayName(info.DisplayName) : string.Empty, MaxDisplayNameBytes);
            w.WriteByte((byte)info.HeroClass);
            w.WriteBool(info.Occupied && info.IsNpc);
            w.WriteUInt32(info.Occupied ? info.ClothingColors.ToPackedPrimaryRgba() : 0u);
            w.WriteUInt32(info.Occupied ? info.ClothingColors.ToPackedSecondaryRgba() : 0u);
        }

        return w.ToArray();
    }

    public static bool TryReadRosterSync(ReadOnlySpan<byte> payload, RosterSlotInfo[] outputSlots)
    {
        if (outputSlots.Length < GameSimulation.MaxPlayers)
        {
            return false;
        }

        NetPacketReader r = new(payload);
        if (!r.TryReadByte(out byte type) || type != (byte)NetMessageType.RosterSync)
        {
            return false;
        }

        if (!r.TryReadByte(out byte count) || count != GameSimulation.MaxPlayers)
        {
            return false;
        }

        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            if (!r.TryReadBool(out bool occupied)
                || !r.TryReadBool(out bool connected)
                || !r.TryReadSingle(out float holdSec)
                || !r.TryReadString(MaxDisplayNameBytes, out string rawName)
                || !r.TryReadByte(out byte heroByte)
                || !r.TryReadBool(out bool isNpc)
                || !r.TryReadUInt32(out uint packedPrimary)
                || !r.TryReadUInt32(out uint packedSecondary))
            {
                return false;
            }

            outputSlots[i] = new RosterSlotInfo(
                SlotIndex: i,
                Occupied: occupied,
                Connected: occupied && connected,
                DisconnectHoldSeconds: float.IsFinite(holdSec) ? MathF.Max(0.0f, holdSec) : 0.0f,
                DisplayName: occupied ? MatchConfig.SanitizeDisplayName(rawName) : string.Empty,
                HeroClass: SanitizeHeroClass(heroByte),
                IsNpc: occupied && isNpc,
                ClothingColors: occupied ? HeroClothingColors.FromPacked(packedPrimary, packedSecondary) : HeroClothingColors.Default);
        }

        return true;
    }

    public static byte[] WriteDropInRequest(
        string displayName,
        HeroClass preferredHero,
        ulong clientSessionToken = 0,
        StatBoostLoadout? statBoosts = null,
        HeroClothingColors? clothingColors = null)
    {
        HeroClothingColors colors = clothingColors ?? HeroClothingColors.Default;
        NetPacketWriter w = new(120);
        w.WriteByte((byte)NetMessageType.DropInRequest);
        w.WriteByte(ProtocolVersion);
        w.WriteString(MatchConfig.SanitizeDisplayName(displayName), MaxDisplayNameBytes);
        w.WriteByte((byte)preferredHero);
        w.WriteUInt64(clientSessionToken);
        WriteStatBoostLoadout(w, statBoosts);
        w.WriteUInt32(colors.ToPackedPrimaryRgba());
        w.WriteUInt32(colors.ToPackedSecondaryRgba());
        return w.ToArray();
    }

    public static bool TryReadDropInRequest(
        ReadOnlySpan<byte> payload,
        out byte protocolVersion,
        out string displayName,
        out HeroClass preferredHero,
        out ulong clientSessionToken,
        out StatBoostLoadout statBoosts)
    {
        return TryReadDropInRequest(
            payload,
            out protocolVersion,
            out displayName,
            out preferredHero,
            out clientSessionToken,
            out statBoosts,
            out _);
    }

    public static bool TryReadDropInRequest(
        ReadOnlySpan<byte> payload,
        out byte protocolVersion,
        out string displayName,
        out HeroClass preferredHero,
        out ulong clientSessionToken,
        out StatBoostLoadout statBoosts,
        out HeroClothingColors clothingColors)
    {
        protocolVersion = 0;
        displayName = MatchConfig.DefaultPlayerName;
        preferredHero = HeroClass.Grokk;
        clientSessionToken = 0;
        statBoosts = new StatBoostLoadout();
        clothingColors = HeroClothingColors.Default;

        NetPacketReader r = new(payload);
        if (!r.TryReadByte(out byte type) || type != (byte)NetMessageType.DropInRequest)
        {
            return false;
        }

        if (!r.TryReadByte(out protocolVersion)
            || !r.TryReadString(MaxDisplayNameBytes, out string rawName)
            || !r.TryReadByte(out byte heroByte))
        {
            return false;
        }

        if (r.Remaining >= 8)
        {
            if (!r.TryReadUInt64(out clientSessionToken))
            {
                return false;
            }
        }

        if (r.Remaining > 0)
        {
            TryReadStatBoostLoadout(ref r, statBoosts);
        }

        if (r.Remaining >= 8
            && r.TryReadUInt32(out uint packedPrimary)
            && r.TryReadUInt32(out uint packedSecondary))
        {
            clothingColors = HeroClothingColors.FromPacked(packedPrimary, packedSecondary);
        }

        displayName = MatchConfig.SanitizeDisplayName(rawName);
        preferredHero = SanitizeHeroClass(heroByte);
        return true;
    }

    public static byte[] WriteDropInAccepted(
        ulong runSeed,
        bool friendlyFireEnabled,
        GameDifficulty difficulty,
        int assignedLocalSlot,
        bool isReconnect,
        int floorNumber,
        bool isTreasureRoom,
        int treasureReturnFloor,
        float treasureTimer,
        PlayerSlotConfig[] slots,
        DungeonMutationState mutations,
        float customSpawnRate = 1.0f)
    {
        NetPacketWriter w = new(320);
        w.WriteByte((byte)NetMessageType.DropInAccepted);
        w.WriteUInt64(runSeed);
        w.WriteBool(friendlyFireEnabled);
        w.WriteByte((byte)difficulty);
        w.WriteSingle(customSpawnRate);
        w.WriteByte((byte)Math.Clamp(assignedLocalSlot, 0, GameSimulation.MaxPlayers - 1));
        w.WriteBool(isReconnect);
        w.WriteInt32(Math.Max(1, floorNumber));
        w.WriteBool(isTreasureRoom);
        w.WriteInt32(Math.Max(0, treasureReturnFloor));
        w.WriteSingle(MathF.Max(0.0f, treasureTimer));
        WriteSlots(w, slots);
        WorldSnapshot.WriteDungeonMutations(w, mutations);
        return w.ToArray();
    }

    public static bool TryReadDropInAccepted(
        ReadOnlySpan<byte> payload,
        out ulong runSeed,
        out bool friendlyFireEnabled,
        out GameDifficulty difficulty,
        out float customSpawnRate,
        out int assignedLocalSlot,
        out bool isReconnect,
        out int floorNumber,
        out bool isTreasureRoom,
        out int treasureReturnFloor,
        out float treasureTimer,
        out PlayerSlotConfig[] slots,
        DungeonMutationState mutations)
    {
        runSeed = 0;
        friendlyFireEnabled = false;
        difficulty = GameplaySettingsStore.DefaultDifficulty;
        customSpawnRate = GameplaySettingsStore.DefaultCustomSpawnRate;
        assignedLocalSlot = 0;
        isReconnect = false;
        floorNumber = 1;
        isTreasureRoom = false;
        treasureReturnFloor = 0;
        treasureTimer = 0.0f;
        slots = CreateEmptySlots();
        mutations.Clear();

        NetPacketReader r = new(payload);
        if (!r.TryReadByte(out byte type) || type != (byte)NetMessageType.DropInAccepted)
        {
            return false;
        }

        if (!r.TryReadUInt64(out runSeed)
            || !r.TryReadBool(out friendlyFireEnabled)
            || !r.TryReadByte(out byte difficultyByte)
            || !r.TryReadSingle(out float rawCustomRate)
            || !r.TryReadByte(out byte slotByte)
            || slotByte >= GameSimulation.MaxPlayers
            || !r.TryReadBool(out isReconnect)
            || !r.TryReadInt32(out int floor)
            || !r.TryReadBool(out isTreasureRoom)
            || !r.TryReadInt32(out int returnFloor)
            || !r.TryReadSingle(out float timer)
            || !TryReadSlots(ref r, slots)
            || !WorldSnapshot.TryReadDungeonMutations(ref r, mutations))
        {
            return false;
        }

        difficulty = GameplaySettingsStore.SanitizeDifficulty(difficultyByte);
        customSpawnRate = GameplaySettingsStore.SanitizeCustomSpawnRate(rawCustomRate);
        assignedLocalSlot = slotByte;
        floorNumber = Math.Max(1, floor);
        treasureReturnFloor = Math.Max(0, returnFloor);
        treasureTimer = float.IsFinite(timer) ? MathF.Max(0.0f, timer) : 0.0f;
        return true;
    }

    public static byte[] WriteDropInRejected(string reason)
    {
        NetPacketWriter w = new(96);
        w.WriteByte((byte)NetMessageType.DropInRejected);
        w.WriteString(reason, MaxRejectReasonBytes);
        return w.ToArray();
    }

    public static bool TryReadDropInRejected(ReadOnlySpan<byte> payload, out string reason)
    {
        reason = "Could not join match.";
        NetPacketReader r = new(payload);
        if (!r.TryReadByte(out byte type) || type != (byte)NetMessageType.DropInRejected)
        {
            return false;
        }

        if (!r.TryReadString(MaxRejectReasonBytes, out string rawReason))
        {
            return false;
        }

        reason = string.IsNullOrWhiteSpace(rawReason) ? "Could not join match." : rawReason;
        return true;
    }

    public static byte[] WriteMatchLeave()
    {
        return [(byte)NetMessageType.MatchLeave];
    }

    public static byte[] WritePauseBetweenFloors(bool paused)
    {
        NetPacketWriter w = new(4);
        w.WriteByte((byte)NetMessageType.PauseBetweenFloors);
        w.WriteBool(paused);
        return w.ToArray();
    }

    public static bool TryReadPauseBetweenFloors(ReadOnlySpan<byte> payload, out bool paused)
    {
        paused = false;
        NetPacketReader r = new(payload);
        return r.TryReadByte(out byte type)
            && type == (byte)NetMessageType.PauseBetweenFloors
            && r.TryReadBool(out paused);
    }

    public static byte[] WriteMatchOver(
        bool isVictory,
        bool canContinueEndless,
        int floorReached,
        ReadOnlySpan<int> finalScores)
    {
        NetPacketWriter w = new(32);
        w.WriteByte((byte)NetMessageType.MatchOver);
        w.WriteBool(isVictory);
        w.WriteBool(canContinueEndless);
        w.WriteInt32(Math.Max(1, floorReached));
        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            w.WriteInt32(i < finalScores.Length ? Math.Max(0, finalScores[i]) : 0);
        }

        return w.ToArray();
    }

    public static bool TryReadMatchOver(
        ReadOnlySpan<byte> payload,
        out bool isVictory,
        out bool canContinueEndless,
        out int floorReached,
        Span<int> finalScores)
    {
        isVictory = false;
        canContinueEndless = false;
        floorReached = 1;

        NetPacketReader r = new(payload);
        if (!r.TryReadByte(out byte type) || type != (byte)NetMessageType.MatchOver)
        {
            return false;
        }

        if (!r.TryReadBool(out isVictory)
            || !r.TryReadBool(out canContinueEndless)
            || !r.TryReadInt32(out int floor))
        {
            return false;
        }

        floorReached = Math.Max(1, floor);
        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            if (!r.TryReadInt32(out int score))
            {
                return false;
            }

            if (i < finalScores.Length)
            {
                finalScores[i] = Math.Max(0, score);
            }
        }

        return true;
    }

    public static byte[] WriteStatBoostShopState(
        bool isOpen,
        StatBoostMilestoneTier tiers,
        int floorNumber,
        byte readySlotMask,
        byte activeHumanMask)
    {
        NetPacketWriter w = new(16);
        w.WriteByte((byte)NetMessageType.StatBoostShopState);
        w.WriteBool(isOpen);
        w.WriteByte((byte)tiers);
        w.WriteInt32(Math.Max(1, floorNumber));
        w.WriteByte(readySlotMask);
        w.WriteByte(activeHumanMask);
        return w.ToArray();
    }

    public static bool TryReadStatBoostShopState(
        ReadOnlySpan<byte> payload,
        out bool isOpen,
        out StatBoostMilestoneTier tiers,
        out int floorNumber,
        out byte readySlotMask,
        out byte activeHumanMask)
    {
        isOpen = false;
        tiers = StatBoostMilestoneTier.None;
        floorNumber = 1;
        readySlotMask = 0;
        activeHumanMask = 0;

        NetPacketReader r = new(payload);
        if (!r.TryReadByte(out byte type) || type != (byte)NetMessageType.StatBoostShopState)
        {
            return false;
        }

        if (!r.TryReadBool(out isOpen)
            || !r.TryReadByte(out byte tierByte)
            || !r.TryReadInt32(out floorNumber)
            || !r.TryReadByte(out readySlotMask)
            || !r.TryReadByte(out activeHumanMask))
        {
            return false;
        }

        tiers = (StatBoostMilestoneTier)tierByte;
        floorNumber = Math.Max(1, floorNumber);
        return true;
    }

    public static byte[] WriteStatBoostPurchaseRequest(StatBoostId boostId)
    {
        NetPacketWriter w = new(8);
        w.WriteByte((byte)NetMessageType.StatBoostPurchaseRequest);
        w.WriteByte((byte)boostId);
        return w.ToArray();
    }

    public static bool TryReadStatBoostPurchaseRequest(ReadOnlySpan<byte> payload, out StatBoostId boostId)
    {
        boostId = StatBoostId.MaxMagicAndStamina;
        NetPacketReader r = new(payload);
        if (!r.TryReadByte(out byte type) || type != (byte)NetMessageType.StatBoostPurchaseRequest)
        {
            return false;
        }

        if (!r.TryReadByte(out byte rawId))
        {
            return false;
        }

        boostId = (StatBoostId)rawId;
        return StatBoostCatalog.IsValidId(boostId);
    }

    public static byte[] WriteStatBoostPurchaseResult(
        int slot,
        StatBoostId boostId,
        int newRank,
        int newScore,
        bool success,
        string? message = null)
    {
        NetPacketWriter w = new(64);
        w.WriteByte((byte)NetMessageType.StatBoostPurchaseResult);
        w.WriteByte((byte)Math.Clamp(slot, 0, GameSimulation.MaxPlayers - 1));
        w.WriteByte((byte)boostId);
        w.WriteByte((byte)Math.Clamp(newRank, 0, 255));
        w.WriteInt32(Math.Max(0, newScore));
        w.WriteBool(success);
        w.WriteString(message ?? string.Empty, 128);
        return w.ToArray();
    }

    public static bool TryReadStatBoostPurchaseResult(
        ReadOnlySpan<byte> payload,
        out int slot,
        out StatBoostId boostId,
        out int newRank,
        out int newScore,
        out bool success,
        out string message)
    {
        slot = 0;
        boostId = StatBoostId.MaxMagicAndStamina;
        newRank = 0;
        newScore = 0;
        success = false;
        message = string.Empty;

        NetPacketReader r = new(payload);
        if (!r.TryReadByte(out byte type) || type != (byte)NetMessageType.StatBoostPurchaseResult)
        {
            return false;
        }

        if (!r.TryReadByte(out byte rawSlot)
            || !r.TryReadByte(out byte rawId)
            || !r.TryReadByte(out byte rawRank)
            || !r.TryReadInt32(out newScore)
            || !r.TryReadBool(out success)
            || !r.TryReadString(128, out message))
        {
            return false;
        }

        slot = Math.Clamp((int)rawSlot, 0, GameSimulation.MaxPlayers - 1);
        boostId = (StatBoostId)rawId;
        newRank = rawRank;
        newScore = Math.Max(0, newScore);
        return StatBoostCatalog.IsValidId(boostId);
    }

    public static byte[] WriteStatBoostShopReady(bool ready)
    {
        NetPacketWriter w = new(8);
        w.WriteByte((byte)NetMessageType.StatBoostShopReady);
        w.WriteBool(ready);
        return w.ToArray();
    }

    public static bool TryReadStatBoostShopReady(ReadOnlySpan<byte> payload, out bool ready)
    {
        ready = false;
        NetPacketReader r = new(payload);
        return r.TryReadByte(out byte type)
            && type == (byte)NetMessageType.StatBoostShopReady
            && r.TryReadBool(out ready);
    }

    private static void WriteStatBoostLoadout(NetPacketWriter w, StatBoostLoadout? loadout)
    {
        w.WriteByte((byte)StatBoostCatalog.Count);
        ReadOnlySpan<byte> ranks = loadout != null ? loadout.RawRanks : ReadOnlySpan<byte>.Empty;
        for (int i = 0; i < StatBoostCatalog.Count; i++)
        {
            w.WriteByte(i < ranks.Length ? ranks[i] : (byte)0);
        }
    }

    private static bool TryReadStatBoostLoadout(ref NetPacketReader r, StatBoostLoadout destination)
    {
        destination.Clear();
        if (!r.TryReadByte(out byte count))
        {
            return false;
        }

        if (r.Remaining < count)
        {
            return false;
        }

        Span<byte> buffer = stackalloc byte[StatBoostCatalog.Count];
        for (int i = 0; i < count; i++)
        {
            if (!r.TryReadByte(out byte rank))
            {
                return false;
            }

            if (i < buffer.Length)
            {
                buffer[i] = rank;
            }
        }

        destination.CopyFromRawBytes(buffer);
        return true;
    }

    private static void WriteSlots(NetPacketWriter w, PlayerSlotConfig[] slots)
    {
        w.WriteByte((byte)GameSimulation.MaxPlayers);
        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            PlayerSlotConfig slot = i < slots.Length
                ? slots[i]
                : new PlayerSlotConfig(i, false, string.Empty, (HeroClass)i, false);

            w.WriteBool(slot.Occupied);
            w.WriteString(slot.Occupied ? MatchConfig.SanitizeDisplayName(slot.DisplayName) : string.Empty, MaxDisplayNameBytes);
            w.WriteByte((byte)slot.HeroClass);
            w.WriteBool(slot.Occupied && slot.Ready);
            w.WriteBool(slot.Occupied && slot.IsNpc);
            WriteStatBoostLoadout(w, slot.Occupied ? slot.StatBoosts : null);
            w.WriteUInt32(slot.Occupied ? slot.ClothingColors.ToPackedPrimaryRgba() : 0u);
            w.WriteUInt32(slot.Occupied ? slot.ClothingColors.ToPackedSecondaryRgba() : 0u);
        }
    }

    private static bool TryReadSlots(ref NetPacketReader r, PlayerSlotConfig[] slots)
    {
        if (!r.TryReadByte(out byte count) || count != GameSimulation.MaxPlayers)
        {
            return false;
        }

        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            if (!r.TryReadBool(out bool occupied)
                || !r.TryReadString(MaxDisplayNameBytes, out string rawName)
                || !r.TryReadByte(out byte heroByte)
                || !r.TryReadBool(out bool ready)
                || !r.TryReadBool(out bool isNpc))
            {
                return false;
            }

            StatBoostLoadout boosts = new();
            if (!TryReadStatBoostLoadout(ref r, boosts))
            {
                return false;
            }

            if (!r.TryReadUInt32(out uint packedPrimary)
                || !r.TryReadUInt32(out uint packedSecondary))
            {
                return false;
            }

            slots[i] = new PlayerSlotConfig(
                slotIndex: i,
                occupied: occupied,
                displayName: occupied ? MatchConfig.SanitizeDisplayName(rawName) : string.Empty,
                heroClass: SanitizeHeroClass(heroByte),
                ready: occupied && ready,
                isNpc: occupied && isNpc,
                statBoosts: occupied ? boosts : null,
                clothingColors: occupied ? HeroClothingColors.FromPacked(packedPrimary, packedSecondary) : HeroClothingColors.Default);
        }

        return true;
    }

    private static PlayerSlotConfig[] CreateEmptySlots()
    {
        PlayerSlotConfig[] slots = new PlayerSlotConfig[GameSimulation.MaxPlayers];
        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            slots[i] = new PlayerSlotConfig(i, false, string.Empty, (HeroClass)i, false);
        }

        return slots;
    }

    internal static HeroClass SanitizeHeroClass(byte heroByte)
    {
        return heroByte <= (byte)HeroClass.Mythic ? (HeroClass)heroByte : HeroClass.Grokk;
    }
}
