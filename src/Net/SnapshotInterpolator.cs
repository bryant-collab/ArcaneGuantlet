using System;
using System.Collections.Generic;
using ArcaneGuantlet.Core;
using Godot;

namespace ArcaneGuantlet.Net;

/// <summary>
/// Buffers incoming 30 Hz host <see cref="WorldSnapshot"/>s with receipt timestamps and samples
/// smoothly interpolated entity transforms at <c>renderTime = now - 0.100s</c> (~100ms interpolation delay).
/// Clamps cleanly without runaway extrapolation during packet stalls.
/// </summary>
public sealed class SnapshotInterpolator
{
    public const int MaxBufferedSnapshots = 16;
    public const double DefaultInterpolationDelaySeconds = 0.100;
    public const float SnapDistanceThresholdMeters = 3.0f;

    private readonly struct TimestampedSnapshot
    {
        public readonly double ReceiptTime;
        public readonly WorldSnapshot Snapshot;

        public TimestampedSnapshot(double receiptTime, WorldSnapshot snapshot)
        {
            ReceiptTime = receiptTime;
            Snapshot = snapshot;
        }
    }

    private readonly List<TimestampedSnapshot> _buffer = new(MaxBufferedSnapshots);
    private readonly WorldSnapshot _sampled = new();
    private readonly Dictionary<uint, EnemySnapshot> _fromEnemiesById = new(64);
    private readonly Dictionary<uint, ProjectileSnapshot> _fromProjectilesById = new(64);
    private readonly Dictionary<uint, ImpTurretSnapshot> _fromTurretsById = new(8);

    private bool _hasSequenceWatermark;

    public double InterpolationDelaySeconds { get; set; } = DefaultInterpolationDelaySeconds;
    public uint LatestSnapshotSeq { get; private set; }
    public int BufferedCount => _buffer.Count;
    public WorldSnapshot? LatestSnapshot => _buffer.Count > 0 ? _buffer[^1].Snapshot : null;

    public void Clear()
    {
        _buffer.Clear();
        LatestSnapshotSeq = 0;
        _hasSequenceWatermark = false;
    }

    /// <summary>
    /// Clears buffered snapshots (e.g. on reliable <see cref="NetMessageType.FloorTransition"/>)
    /// while preserving/advancing the sequence watermark so delayed old-floor unreliable snapshots
    /// arriving out-of-order are rejected.
    /// </summary>
    public void ClearBufferKeepSequence(uint minAcceptedWatermark = 0)
    {
        _buffer.Clear();
        if (minAcceptedWatermark != 0)
        {
            if (!_hasSequenceWatermark || NetProtocol.IsSeqNewer(minAcceptedWatermark, LatestSnapshotSeq))
            {
                LatestSnapshotSeq = minAcceptedWatermark;
            }

            _hasSequenceWatermark = true;
        }
    }

    /// <summary>
    /// Enqueues a newly received host <see cref="WorldSnapshot"/>.
    /// Out-of-order or stale pre-transition snapshots are discarded (wrap-safe).
    /// </summary>
    public bool PushSnapshot(WorldSnapshot snapshot, double receiptTimeSeconds)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        if (_hasSequenceWatermark && !NetProtocol.IsSeqNewer(snapshot.SnapshotSeq, LatestSnapshotSeq))
        {
            return false;
        }

        if (_buffer.Count > 0)
        {
            WorldSnapshot prevLatest = _buffer[^1].Snapshot;
            bool floorChanged = prevLatest.FloorNumber != snapshot.FloorNumber
                || prevLatest.IsTreasureRoom != snapshot.IsTreasureRoom;
            if (floorChanged)
            {
                _buffer.Clear();
            }
        }

        LatestSnapshotSeq = snapshot.SnapshotSeq;
        _hasSequenceWatermark = true;

        if (_buffer.Count >= MaxBufferedSnapshots)
        {
            _buffer.RemoveAt(0);
        }

        _buffer.Add(new TimestampedSnapshot(receiptTimeSeconds, snapshot));
        return true;
    }

    /// <summary>
    /// Samples an interpolated <see cref="WorldSnapshot"/> at <c>nowSeconds - InterpolationDelaySeconds</c>.
    /// Returns false when no snapshots have been received yet.
    /// </summary>
    public bool TrySample(double nowSeconds, out WorldSnapshot sampled)
    {
        sampled = _sampled;
        int count = _buffer.Count;
        if (count == 0)
        {
            return false;
        }

        if (count == 1)
        {
            CopySnapshot(_buffer[0].Snapshot, _sampled);
            return true;
        }

        double renderTime = nowSeconds - Math.Max(0.0, InterpolationDelaySeconds);

        // Clamp to oldest if renderTime is behind buffer start.
        if (renderTime <= _buffer[0].ReceiptTime)
        {
            CopySnapshot(_buffer[0].Snapshot, _sampled);
            return true;
        }

        // Clamp cleanly to latest during packet stalls (never extrapolate past latest).
        if (renderTime >= _buffer[count - 1].ReceiptTime)
        {
            CopySnapshot(_buffer[count - 1].Snapshot, _sampled);
            return true;
        }

        int fromIdx = 0;
        for (int i = 0; i < count - 1; i++)
        {
            if (_buffer[i].ReceiptTime <= renderTime && renderTime <= _buffer[i + 1].ReceiptTime)
            {
                fromIdx = i;
                break;
            }
        }

        TimestampedSnapshot fromEntry = _buffer[fromIdx];
        TimestampedSnapshot toEntry = _buffer[fromIdx + 1];

        double span = toEntry.ReceiptTime - fromEntry.ReceiptTime;
        float t = span > 0.00001
            ? Math.Clamp((float)((renderTime - fromEntry.ReceiptTime) / span), 0.0f, 1.0f)
            : 1.0f;

        InterpolateSnapshots(fromEntry.Snapshot, toEntry.Snapshot, t, _sampled);
        return true;
    }

    private void InterpolateSnapshots(WorldSnapshot from, WorldSnapshot to, float t, WorldSnapshot dst)
    {
        float snapDistSq = SnapDistanceThresholdMeters * SnapDistanceThresholdMeters;

        // Header taken from newer snapshot (with timers lerped).
        dst.SnapshotSeq = to.SnapshotSeq;
        dst.HostTick = to.HostTick;
        dst.FloorNumber = to.FloorNumber;
        dst.IsTreasureRoom = to.IsTreasureRoom;
        dst.TreasureTimer = Mathf.Lerp(from.TreasureTimer, to.TreasureTimer, t);
        dst.FloorElapsed = Mathf.Lerp(from.FloorElapsed, to.FloorElapsed, t);
        dst.Flags = to.Flags;
        dst.DungeonMutationVersion = to.DungeonMutationVersion;
        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            dst.LastProcessedInputSeq[i] = to.LastProcessedInputSeq[i];
        }

        // Heroes
        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            HeroSnapshot hFrom = from.Heroes[i];
            HeroSnapshot hTo = to.Heroes[i];
            HeroSnapshot hOut = hTo;

            if (hFrom.IsOccupied && hTo.IsOccupied && hFrom.IsAlive && hTo.IsAlive && !hFrom.HasReachedExit && !hTo.HasReachedExit)
            {
                if (hFrom.Position.DistanceSquaredTo(hTo.Position) <= snapDistSq)
                {
                    hOut.Position = hFrom.Position.Lerp(hTo.Position, t);
                }

                hOut.AimDirection = LerpDirection(hFrom.AimDirection, hTo.AimDirection, t);
            }

            dst.Heroes[i] = hOut;
        }

        // Enemies (matched by Id)
        _fromEnemiesById.Clear();
        for (int i = 0; i < from.Enemies.Count; i++)
        {
            EnemySnapshot e = from.Enemies[i];
            _fromEnemiesById[e.Id] = e;
        }

        dst.Enemies.Clear();
        for (int i = 0; i < to.Enemies.Count; i++)
        {
            EnemySnapshot eTo = to.Enemies[i];
            EnemySnapshot eOut = eTo;
            if (_fromEnemiesById.TryGetValue(eTo.Id, out EnemySnapshot eFrom)
                && eFrom.Kind == eTo.Kind)
            {
                if (eFrom.Position.DistanceSquaredTo(eTo.Position) <= snapDistSq)
                {
                    eOut.Position = eFrom.Position.Lerp(eTo.Position, t);
                }

                eOut.FacingDirection = LerpDirection(eFrom.FacingDirection, eTo.FacingDirection, t);
                eOut.OrbitAngle = Mathf.Lerp(eFrom.OrbitAngle, eTo.OrbitAngle, t);
            }

            dst.Enemies.Add(eOut);
        }

        // Generators (stationary; copy latest)
        dst.Generators.Clear();
        dst.Generators.AddRange(to.Generators);

        // Projectiles (matched by Id)
        _fromProjectilesById.Clear();
        for (int i = 0; i < from.Projectiles.Count; i++)
        {
            ProjectileSnapshot p = from.Projectiles[i];
            _fromProjectilesById[p.Id] = p;
        }

        dst.Projectiles.Clear();
        for (int i = 0; i < to.Projectiles.Count; i++)
        {
            ProjectileSnapshot pTo = to.Projectiles[i];
            ProjectileSnapshot pOut = pTo;
            if (_fromProjectilesById.TryGetValue(pTo.Id, out ProjectileSnapshot pFrom))
            {
                if (pFrom.Position.DistanceSquaredTo(pTo.Position) <= snapDistSq * 2.0f)
                {
                    pOut.Position = pFrom.Position.Lerp(pTo.Position, t);
                }

                pOut.Height = Mathf.Lerp(pFrom.Height, pTo.Height, t);
            }

            dst.Projectiles.Add(pOut);
        }

        // Imp Turrets (matched by Id)
        _fromTurretsById.Clear();
        for (int i = 0; i < from.ImpTurrets.Count; i++)
        {
            ImpTurretSnapshot tr = from.ImpTurrets[i];
            _fromTurretsById[tr.Id] = tr;
        }

        dst.ImpTurrets.Clear();
        for (int i = 0; i < to.ImpTurrets.Count; i++)
        {
            ImpTurretSnapshot trTo = to.ImpTurrets[i];
            ImpTurretSnapshot trOut = trTo;
            if (_fromTurretsById.TryGetValue(trTo.Id, out ImpTurretSnapshot trFrom))
            {
                trOut.Position = trFrom.Position.Lerp(trTo.Position, t);
                trOut.FacingDirection = LerpDirection(trFrom.FacingDirection, trTo.FacingDirection, t);
            }

            dst.ImpTurrets.Add(trOut);
        }

        // Pickups (stationary; copy latest)
        dst.Pickups.Clear();
        dst.Pickups.AddRange(to.Pickups);

        // Soul Stones (lerp revive progress)
        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            SoulStoneSnapshot sFrom = from.SoulStones[i];
            SoulStoneSnapshot sTo = to.SoulStones[i];
            SoulStoneSnapshot sOut = sTo;
            if (sFrom.IsActive && sTo.IsActive)
            {
                sOut.ReviveProgress = Mathf.Lerp(sFrom.ReviveProgress, sTo.ReviveProgress, t);
            }

            dst.SoulStones[i] = sOut;
        }

        dst.DungeonMutations.CopyFrom(to.DungeonMutations);
    }

    private static void CopySnapshot(WorldSnapshot src, WorldSnapshot dst)
    {
        dst.SnapshotSeq = src.SnapshotSeq;
        dst.HostTick = src.HostTick;
        dst.FloorNumber = src.FloorNumber;
        dst.IsTreasureRoom = src.IsTreasureRoom;
        dst.TreasureTimer = src.TreasureTimer;
        dst.FloorElapsed = src.FloorElapsed;
        dst.Flags = src.Flags;
        dst.DungeonMutationVersion = src.DungeonMutationVersion;
        for (int i = 0; i < GameSimulation.MaxPlayers; i++)
        {
            dst.LastProcessedInputSeq[i] = src.LastProcessedInputSeq[i];
            dst.Heroes[i] = src.Heroes[i];
            dst.SoulStones[i] = src.SoulStones[i];
        }

        dst.Enemies.Clear();
        dst.Enemies.AddRange(src.Enemies);

        dst.Generators.Clear();
        dst.Generators.AddRange(src.Generators);

        dst.Projectiles.Clear();
        dst.Projectiles.AddRange(src.Projectiles);

        dst.ImpTurrets.Clear();
        dst.ImpTurrets.AddRange(src.ImpTurrets);

        dst.Pickups.Clear();
        dst.Pickups.AddRange(src.Pickups);

        dst.DungeonMutations.CopyFrom(src.DungeonMutations);
    }

    private static Vector2 LerpDirection(Vector2 a, Vector2 b, float t)
    {
        Vector2 blended = a.Lerp(b, t);
        if (blended.LengthSquared() > 0.0001f)
        {
            return blended.Normalized();
        }

        return b.LengthSquared() > 0.0001f ? b.Normalized() : Vector2.Right;
    }
}
