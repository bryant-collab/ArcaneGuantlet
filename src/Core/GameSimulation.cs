using System;
using System.Collections.Generic;
using Godot;

namespace ArcaneGuantlet.Core;

/// <summary>
/// Deterministic simulation state for a single hero slot (0..3).
/// Pure data container with no Godot scene-tree dependencies.
/// </summary>
public sealed class SimHeroState
{
    public int SlotIndex { get; }
    public bool IsActive { get; internal set; }
    public bool IsAlive { get; internal set; }

    /// <summary>Current world-space XZ position.</summary>
    public Vector2 Position { get; internal set; }

    /// <summary>Previous tick's world-space XZ position for render interpolation.</summary>
    public Vector2 PrevPosition { get; internal set; }

    /// <summary>Normalized XZ aim direction.</summary>
    public Vector2 AimDirection { get; internal set; } = Vector2.Right;

    public float MoveSpeed { get; internal set; } = GameSimulation.DefaultMoveSpeed;
    public float CollisionRadius { get; internal set; } = GameSimulation.DefaultCollisionRadius;

    /// <summary>Deterministic walk-hop / idle-breathing cycle phase in [0, Tau).</summary>
    public float WalkTime { get; internal set; }

    public bool IsMoving { get; internal set; }
    public InputButtons LastButtons { get; internal set; }

    internal SimHeroState(int slotIndex)
    {
        SlotIndex = slotIndex;
    }
}

/// <summary>
/// Pure C# fixed-timestep (60 Hz) deterministic game simulation.
/// Contains no Godot Node inheritance or scene-tree access, keeping it ready
/// for host-authoritative networking and client-side prediction.
/// </summary>
public sealed class GameSimulation
{
    public const int TickRate = 60;
    public const float FixedDelta = 1.0f / TickRate;
    public const int MaxPlayers = 4;
    public const float DefaultMoveSpeed = 5.5f;
    public const float DefaultCollisionRadius = 0.55f;

    private const float MotionEpsilonSq = 0.0001f;

    private readonly SimHeroState[] _heroes;

    public uint CurrentTick { get; private set; }
    public DeterministicRng Rng { get; }
    public Rect2 PlayableBounds { get; private set; }
    public IReadOnlyList<SimHeroState> Heroes => _heroes;

    public GameSimulation(ulong seed, Rect2 playableBounds)
    {
        Rng = new DeterministicRng(seed);
        PlayableBounds = playableBounds.Abs();

        _heroes = new SimHeroState[MaxPlayers];
        for (int i = 0; i < MaxPlayers; i++)
        {
            _heroes[i] = new SimHeroState(i);
        }
    }

    public void SetPlayableBounds(Rect2 playableBounds)
    {
        PlayableBounds = playableBounds.Abs();
    }

    /// <summary>
    /// Activates and positions a hero in the specified slot (0..3),
    /// clamping the start position inside PlayableBounds inset by collisionRadius.
    /// </summary>
    public SimHeroState SpawnHero(
        int slot,
        Vector2 startPosition,
        float moveSpeed = DefaultMoveSpeed,
        float collisionRadius = DefaultCollisionRadius)
    {
        if (slot < 0 || slot >= MaxPlayers)
        {
            throw new ArgumentOutOfRangeException(
                nameof(slot),
                slot,
                $"Hero slot must be in [0, {MaxPlayers - 1}].");
        }

        float safeSpeed = float.IsFinite(moveSpeed) ? Mathf.Max(0.0f, moveSpeed) : DefaultMoveSpeed;
        float safeRadius = float.IsFinite(collisionRadius) ? Mathf.Max(0.0f, collisionRadius) : DefaultCollisionRadius;
        Vector2 clampedPos = ClampToPlayableBounds(startPosition, safeRadius);

        SimHeroState hero = _heroes[slot];
        hero.IsActive = true;
        hero.IsAlive = true;
        hero.MoveSpeed = safeSpeed;
        hero.CollisionRadius = safeRadius;
        hero.Position = clampedPos;
        hero.PrevPosition = clampedPos;
        hero.AimDirection = Vector2.Right;
        hero.WalkTime = 0.0f;
        hero.IsMoving = false;
        hero.LastButtons = InputButtons.None;

        return hero;
    }

    /// <summary>
    /// Advances the simulation by exactly one deterministic 60 Hz tick.
    /// </summary>
    public void Step(ReadOnlySpan<PlayerInput> inputs)
    {
        for (int i = 0; i < MaxPlayers; i++)
        {
            SimHeroState hero = _heroes[i];
            if (!hero.IsActive)
            {
                continue;
            }

            hero.PrevPosition = hero.Position;

            if (!hero.IsAlive)
            {
                hero.IsMoving = false;
                hero.LastButtons = InputButtons.None;
                continue;
            }

            PlayerInput rawInput = i < inputs.Length ? inputs[i] : PlayerInput.Empty;
            PlayerInput input = rawInput.Sanitize();

            float moveLenSq = input.Move.LengthSquared();
            hero.IsMoving = moveLenSq > MotionEpsilonSq;
            if (hero.IsMoving)
            {
                Vector2 nextPosition = hero.Position + input.Move * (hero.MoveSpeed * FixedDelta);
                hero.Position = ClampToPlayableBounds(nextPosition, hero.CollisionRadius);
                hero.WalkTime = (hero.WalkTime + FixedDelta * 12.0f * Mathf.Sqrt(moveLenSq)) % Mathf.Tau;
            }
            else
            {
                hero.WalkTime = (hero.WalkTime + FixedDelta * 3.0f) % Mathf.Tau;
            }

            if (input.Aim.LengthSquared() > MotionEpsilonSq)
            {
                hero.AimDirection = input.Aim;
            }

            hero.LastButtons = input.Buttons;
        }

        CurrentTick++;
    }

    private Vector2 ClampToPlayableBounds(Vector2 position, float radius)
    {
        float x = float.IsFinite(position.X) ? position.X : 0.0f;
        float z = float.IsFinite(position.Y) ? position.Y : 0.0f;

        float minX = PlayableBounds.Position.X + radius;
        float maxX = PlayableBounds.End.X - radius;
        float clampedX = minX > maxX
            ? PlayableBounds.Position.X + PlayableBounds.Size.X * 0.5f
            : Mathf.Clamp(x, minX, maxX);

        float minZ = PlayableBounds.Position.Y + radius;
        float maxZ = PlayableBounds.End.Y - radius;
        float clampedZ = minZ > maxZ
            ? PlayableBounds.Position.Y + PlayableBounds.Size.Y * 0.5f
            : Mathf.Clamp(z, minZ, maxZ);

        return new Vector2(clampedX, clampedZ);
    }
}
