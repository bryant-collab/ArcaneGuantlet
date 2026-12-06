using System;
using System.Collections.Generic;
using ArcaneGuantlet.Core;
using ArcaneGuantlet.Entities;
using ArcaneGuantlet.Levels;
using Godot;

namespace ArcaneGuantlet.Net;

/// <summary>
/// Client-side movement prediction and host-authoritative reconciliation for the local hero.
/// Buffers up to <see cref="MaxBufferedInputs"/> unacknowledged 60 Hz inputs, replays them against
/// the client's deterministic <see cref="DungeonMap"/> when a host <see cref="WorldSnapshot"/> arrives,
/// smoothly corrects small/medium discrepancies (0.05m..2.5m), and snaps immediately on large jumps (&gt; 2.5m).
/// </summary>
public sealed class ClientPredictor
{
    public const int MaxBufferedInputs = 128;
    public const float MinSmoothErrorMeters = 0.05f;
    public const float SnapErrorThresholdMeters = 2.50f;
    public const float ErrorDecayRate = 18.0f;

    private const float MotionEpsilonSq = 0.0001f;

    private readonly struct BufferedEntry
    {
        public readonly uint Sequence;
        public readonly PlayerInput Input;
        public readonly Vector2 PredictedPosition;

        public BufferedEntry(uint sequence, PlayerInput input, Vector2 predictedPosition)
        {
            Sequence = sequence;
            Input = input;
            PredictedPosition = predictedPosition;
        }
    }

    private readonly List<BufferedEntry> _pendingInputs = new(MaxBufferedInputs);
    private readonly List<NetProtocol.SequencedPlayerInput> _recentSentInputs = new(NetProtocol.MaxRedundantInputsPerPacket);

    public uint NextSequence { get; private set; } = 1;
    public uint LastReconciledSequence { get; private set; }
    public Vector2 PredictedPosition { get; private set; }
    public Vector2 PrevPredictedPosition { get; private set; }
    public Vector2 VisualErrorOffset { get; private set; }
    public Vector2 PredictedAimDirection { get; private set; } = Vector2.Right;
    public float PredictedWalkTime { get; private set; }
    public bool PredictedIsMoving { get; private set; }
    public bool IsInitialized { get; private set; }
    public int PendingInputCount => _pendingInputs.Count;

    /// <summary>
    /// Full session reset when starting or ending an online match.
    /// Resets sequence counters and clears all buffered inputs.
    /// </summary>
    public void ResetSession()
    {
        NextSequence = 1;
        LastReconciledSequence = 0;
        PredictedPosition = Vector2.Zero;
        PrevPredictedPosition = Vector2.Zero;
        VisualErrorOffset = Vector2.Zero;
        PredictedAimDirection = Vector2.Right;
        PredictedWalkTime = 0.0f;
        PredictedIsMoving = false;
        IsInitialized = false;
        _pendingInputs.Clear();
        _recentSentInputs.Clear();
    }

    /// <summary>
    /// Resets prediction state to a known authoritative position (e.g. match start, floor transition, or revive).
    /// </summary>
    public void Reset(Vector2 authoritativePosition, Vector2? aimDirection = null)
    {
        Vector2 safePos = SanitizeVec(authoritativePosition);
        PredictedPosition = safePos;
        PrevPredictedPosition = safePos;
        VisualErrorOffset = Vector2.Zero;
        if (aimDirection.HasValue && aimDirection.Value.LengthSquared() > MotionEpsilonSq)
        {
            PredictedAimDirection = aimDirection.Value.Normalized();
        }

        PredictedIsMoving = false;
        _pendingInputs.Clear();
        _recentSentInputs.Clear();
        IsInitialized = true;
    }

    /// <summary>
    /// Runs one deterministic 60 Hz client prediction step for the local hero and returns the
    /// assigned <see cref="NetProtocol.SequencedPlayerInput"/> sequence number.
    /// </summary>
    public uint PredictStep(
        PlayerInput rawInput,
        DungeonMap? map,
        Rect2 playableBounds,
        float moveSpeed,
        float collisionRadius,
        bool ignoresInteriorWalls,
        IReadOnlyList<GeneratorSnapshot>? generators,
        Span<NetProtocol.SequencedPlayerInput> recentPacketOutputs,
        out int recentCount,
        Rect2? sharedScreenBounds = null)
    {
        PlayerInput input = rawInput.Sanitize();
        uint seq = NextSequence++;

        PrevPredictedPosition = PredictedPosition;

        float moveLenSq = input.Move.LengthSquared();
        PredictedIsMoving = moveLenSq > MotionEpsilonSq;
        if (PredictedIsMoving)
        {
            PredictedPosition = SimulateMoveStep(
                PredictedPosition,
                input.Move,
                map,
                playableBounds,
                moveSpeed,
                collisionRadius,
                ignoresInteriorWalls,
                generators,
                sharedScreenBounds);
            PredictedWalkTime = (PredictedWalkTime + GameSimulation.FixedDelta * 12.0f * MathF.Sqrt(moveLenSq)) % Mathf.Tau;
        }
        else
        {
            PredictedWalkTime = (PredictedWalkTime + GameSimulation.FixedDelta * 3.0f) % Mathf.Tau;
        }

        if (input.Aim.LengthSquared() > MotionEpsilonSq)
        {
            PredictedAimDirection = input.Aim;
        }

        // Maintain bounded unacked buffer.
        if (_pendingInputs.Count >= MaxBufferedInputs)
        {
            _pendingInputs.RemoveAt(0);
        }

        _pendingInputs.Add(new BufferedEntry(seq, input, PredictedPosition));

        // Maintain rolling window of last 3 inputs for UDP packet-loss redundancy.
        if (_recentSentInputs.Count >= NetProtocol.MaxRedundantInputsPerPacket)
        {
            _recentSentInputs.RemoveAt(0);
        }

        _recentSentInputs.Add(new NetProtocol.SequencedPlayerInput(seq, input));

        recentCount = Math.Min(_recentSentInputs.Count, recentPacketOutputs.Length);
        for (int i = 0; i < recentCount; i++)
        {
            recentPacketOutputs[i] = _recentSentInputs[i];
        }

        IsInitialized = true;
        return seq;
    }

    /// <summary>
    /// Reconciles local predicted state against the host's authoritative hero position and
    /// <paramref name="lastAckedInputSeq"/>, replaying any remaining unacknowledged inputs.
    /// </summary>
    public void Reconcile(
        Vector2 authoritativePosition,
        uint lastAckedInputSeq,
        DungeonMap? map,
        Rect2 playableBounds,
        float moveSpeed,
        float collisionRadius,
        bool ignoresInteriorWalls,
        IReadOnlyList<GeneratorSnapshot>? generators,
        Rect2? sharedScreenBounds = null)
    {
        Vector2 safeAuthPos = SanitizeVec(authoritativePosition);
        if (!IsInitialized)
        {
            Reset(safeAuthPos);
            LastReconciledSequence = lastAckedInputSeq;
            return;
        }

        if (LastReconciledSequence != 0 && NetProtocol.IsSeqNewer(LastReconciledSequence, lastAckedInputSeq))
        {
            return;
        }

        LastReconciledSequence = lastAckedInputSeq;

        // Discard all inputs already processed by the host (wrap-safe).
        int removeCount = 0;
        while (removeCount < _pendingInputs.Count
            && lastAckedInputSeq != 0
            && NetProtocol.IsSeqNewerOrEqual(lastAckedInputSeq, _pendingInputs[removeCount].Sequence))
        {
            removeCount++;
        }

        if (removeCount > 0)
        {
            _pendingInputs.RemoveRange(0, removeCount);
        }

        Vector2 oldRenderPos = PredictedPosition + VisualErrorOffset;

        // Replay unacknowledged inputs deterministically from authoritative host position.
        Vector2 replayedPos = safeAuthPos;
        for (int i = 0; i < _pendingInputs.Count; i++)
        {
            BufferedEntry entry = _pendingInputs[i];
            if (entry.Input.Move.LengthSquared() > MotionEpsilonSq)
            {
                replayedPos = SimulateMoveStep(
                    replayedPos,
                    entry.Input.Move,
                    map,
                    playableBounds,
                    moveSpeed,
                    collisionRadius,
                    ignoresInteriorWalls,
                    generators,
                    sharedScreenBounds);
            }

            _pendingInputs[i] = new BufferedEntry(entry.Sequence, entry.Input, replayedPos);
        }

        Vector2 delta = replayedPos - PredictedPosition;
        float errorDist = delta.Length();

        PredictedPosition = replayedPos;

        if (errorDist > SnapErrorThresholdMeters)
        {
            // Large discrepancy (teleporter, floor transition, revive): snap immediately.
            PrevPredictedPosition = replayedPos;
            VisualErrorOffset = Vector2.Zero;
        }
        else if (errorDist > MinSmoothErrorMeters)
        {
            // Smoothly absorb the correction into VisualErrorOffset so the hero blends instead of popping.
            VisualErrorOffset = oldRenderPos - replayedPos;
            if (VisualErrorOffset.Length() > SnapErrorThresholdMeters)
            {
                VisualErrorOffset = Vector2.Zero;
            }
        }
    }

    /// <summary>
    /// Exponentially decays <see cref="VisualErrorOffset"/> toward zero each render frame.
    /// </summary>
    public void DecayVisualError(float delta)
    {
        if (VisualErrorOffset.LengthSquared() <= 0.00001f)
        {
            VisualErrorOffset = Vector2.Zero;
            return;
        }

        float dt = MathF.Max(0.0f, delta);
        float factor = MathF.Exp(-ErrorDecayRate * dt);
        VisualErrorOffset *= factor;
        if (VisualErrorOffset.LengthSquared() <= 0.00001f)
        {
            VisualErrorOffset = Vector2.Zero;
        }
    }

    /// <summary>
    /// Returns the smoothly interpolated and error-corrected render position for the local hero.
    /// </summary>
    public Vector2 GetSmoothedRenderPosition(float alpha)
    {
        float clampedAlpha = Math.Clamp(alpha, 0.0f, 1.0f);
        return PrevPredictedPosition.Lerp(PredictedPosition, clampedAlpha) + VisualErrorOffset;
    }

    private static Vector2 SimulateMoveStep(
        Vector2 startPos,
        Vector2 move,
        DungeonMap? map,
        Rect2 playableBounds,
        float moveSpeed,
        float collisionRadius,
        bool ignoresInteriorWalls,
        IReadOnlyList<GeneratorSnapshot>? generators,
        Rect2? sharedScreenBounds)
    {
        float safeSpeed = float.IsFinite(moveSpeed) ? MathF.Max(0.0f, moveSpeed) : GameSimulation.DefaultMoveSpeed;
        float safeRadius = float.IsFinite(collisionRadius) ? MathF.Max(0.1f, collisionRadius) : GameSimulation.DefaultCollisionRadius;

        Vector2 nextPos = startPos + move * (safeSpeed * GameSimulation.FixedDelta);

        if (!ignoresInteriorWalls && generators != null)
        {
            for (int g = 0; g < generators.Count; g++)
            {
                GeneratorSnapshot gen = generators[g];
                float genRadius = GeneratorData.GetProfile(gen.Kind).CollisionRadius;
                float minDist = safeRadius + genRadius;
                Vector2 diff = nextPos - gen.Position;
                float distSq = diff.LengthSquared();
                if (distSq >= minDist * minDist)
                {
                    continue;
                }

                if (distSq <= MotionEpsilonSq)
                {
                    nextPos = gen.Position + new Vector2(minDist, 0.0f);
                }
                else
                {
                    float dist = MathF.Sqrt(distSq);
                    nextPos = gen.Position + (diff / dist) * minDist;
                }
            }
        }

        if (map != null)
        {
            nextPos = map.ResolveCircleCollision(
                nextPos,
                safeRadius,
                ignoresInteriorWalls,
                out _,
                out _);
        }

        nextPos = ClampToBounds(nextPos, playableBounds, safeRadius);
        if (sharedScreenBounds.HasValue)
        {
            nextPos = ClampToBounds(nextPos, sharedScreenBounds.Value, safeRadius);
        }

        return nextPos;
    }

    private static Vector2 ClampToBounds(Vector2 pos, Rect2 bounds, float radius)
    {
        Rect2 abs = bounds.Abs();
        float minX = abs.Position.X + radius;
        float maxX = abs.End.X - radius;
        float cx = minX > maxX ? abs.Position.X + abs.Size.X * 0.5f : Math.Clamp(pos.X, minX, maxX);

        float minZ = abs.Position.Y + radius;
        float maxZ = abs.End.Y - radius;
        float cz = minZ > maxZ ? abs.Position.Y + abs.Size.Y * 0.5f : Math.Clamp(pos.Y, minZ, maxZ);

        return new Vector2(cx, cz);
    }

    private static Vector2 SanitizeVec(Vector2 v) => new(
        float.IsFinite(v.X) ? v.X : 0.0f,
        float.IsFinite(v.Y) ? v.Y : 0.0f);
}
