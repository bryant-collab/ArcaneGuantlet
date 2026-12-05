using System;
using System.Numerics;

namespace ArcaneGuantlet.Core;

/// <summary>
/// Serializable state snapshot for <see cref="DeterministicRng"/>,
/// enabling deterministic rollback, prediction, and reconciliation.
/// </summary>
public readonly record struct RngState(ulong S0, ulong S1, ulong S2, ulong S3);

/// <summary>
/// Pure C# SplitMix64-seeded Xoshiro256** pseudo-random number generator.
/// 100% deterministic across platforms and architectures (Windows/macOS, x64/ARM64).
/// </summary>
public sealed class DeterministicRng
{
    private ulong _s0;
    private ulong _s1;
    private ulong _s2;
    private ulong _s3;

    public DeterministicRng(ulong seed)
    {
        ulong state = seed;
        _s0 = SplitMix64(ref state);
        _s1 = SplitMix64(ref state);
        _s2 = SplitMix64(ref state);
        _s3 = SplitMix64(ref state);
    }

    public DeterministicRng(uint seed)
        : this((ulong)seed)
    {
    }

    public DeterministicRng(RngState state)
    {
        RestoreState(state);
    }

    public RngState CaptureState() => new(_s0, _s1, _s2, _s3);

    public void RestoreState(RngState state)
    {
        if ((state.S0 | state.S1 | state.S2 | state.S3) == 0UL)
        {
            throw new ArgumentException("RngState cannot be all zeros.", nameof(state));
        }

        _s0 = state.S0;
        _s1 = state.S1;
        _s2 = state.S2;
        _s3 = state.S3;
    }

    public ulong NextULong()
    {
        ulong result = BitOperations.RotateLeft(_s1 * 5UL, 7) * 9UL;
        ulong t = _s1 << 17;

        _s2 ^= _s0;
        _s3 ^= _s1;
        _s1 ^= _s2;
        _s0 ^= _s3;

        _s2 ^= t;
        _s3 = BitOperations.RotateLeft(_s3, 45);

        return result;
    }

    public uint NextUInt()
    {
        return (uint)(NextULong() >> 32);
    }

    public int NextInt(int maxExclusive)
    {
        if (maxExclusive <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxExclusive),
                maxExclusive,
                "maxExclusive must be greater than zero.");
        }

        uint range = (uint)maxExclusive;
        uint threshold = unchecked(0U - range) % range;

        while (true)
        {
            uint sample = NextUInt();
            if (sample >= threshold)
            {
                return (int)(sample % range);
            }
        }
    }

    public int NextInt(int minInclusive, int maxExclusive)
    {
        if (minInclusive >= maxExclusive)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxExclusive),
                maxExclusive,
                "maxExclusive must be greater than minInclusive.");
        }

        ulong range = (ulong)((long)maxExclusive - minInclusive);
        ulong threshold = unchecked(0UL - range) % range;

        while (true)
        {
            ulong sample = NextULong();
            if (sample >= threshold)
            {
                return (int)(minInclusive + (long)(sample % range));
            }
        }
    }

    /// <summary>
    /// Returns a uniformly distributed float in [0.0f, 1.0f).
    /// </summary>
    public float NextFloat()
    {
        return (NextULong() >> 40) * (1.0f / 16777216.0f);
    }

    public float NextFloat(float min, float max)
    {
        if (!float.IsFinite(min))
        {
            throw new ArgumentOutOfRangeException(nameof(min), min, "min must be finite.");
        }

        if (!float.IsFinite(max))
        {
            throw new ArgumentOutOfRangeException(nameof(max), max, "max must be finite.");
        }

        if (min > max)
        {
            throw new ArgumentOutOfRangeException(
                nameof(max),
                max,
                "max must be greater than or equal to min.");
        }

        if (min == max)
        {
            return min;
        }

        return min + (max - min) * NextFloat();
    }

    private static ulong SplitMix64(ref ulong state)
    {
        ulong z = state += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}
