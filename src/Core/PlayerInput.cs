using System;
using Godot;

namespace ArcaneGuantlet.Core;

/// <summary>
/// Bitmask of discrete player action inputs for a single simulation tick.
/// Fits in a single byte for compact network serialization.
/// </summary>
[Flags]
public enum InputButtons : byte
{
    None = 0,
    Fire = 1 << 0,
    Melee = 1 << 1,
    Potion = 1 << 2,
    Drop = 1 << 3,
}

/// <summary>
/// Specific toolbar item targeted when pressing the Drop action, or <see cref="Auto"/>
/// when not hovering over a toolbar slot.
/// </summary>
public enum DropTargetKind : byte
{
    Auto = 0,
    SoulVial = 1,
    BoneKey = 2,
    IronbarkDraught = 3,
    ArcaneDraught = 4,
    OgresDraught = 5,
    QuicksilverDraught = 6,
    BerserkersDraught = 7,
    MulesSatchel = 8,
    SoulAnkh = 9,
}

/// <summary>
/// Pure value-type input snapshot for one player on one deterministic simulation tick.
/// Zero Godot Node dependencies; safe for host-authoritative network serialization.
/// </summary>
public readonly record struct PlayerInput(
    Vector2 Move,
    Vector2 Aim,
    InputButtons Buttons,
    DropTargetKind DropTarget = DropTargetKind.Auto)
{
    private const InputButtons ValidButtonMask =
        InputButtons.Fire | InputButtons.Melee | InputButtons.Potion | InputButtons.Drop;

    private const double MinAimLengthSquared = 0.0001;

    public static readonly PlayerInput Empty = new(Vector2.Zero, Vector2.Zero, InputButtons.None, DropTargetKind.Auto);

    public bool IsFiring => (Buttons & InputButtons.Fire) != 0;
    public bool IsMelee => (Buttons & InputButtons.Melee) != 0;
    public bool UsePotion => (Buttons & InputButtons.Potion) != 0;
    public bool DropItem => (Buttons & InputButtons.Drop) != 0;

    /// <summary>
    /// Returns a sanitized copy with non-finite components zeroed,
    /// Move clamped to length &lt;= 1.0, Aim normalized (or zero if below threshold),
    /// Buttons masked to valid flags, and DropTarget validated.
    /// </summary>
    public PlayerInput Sanitize()
    {
        float mx = float.IsFinite(Move.X) ? Move.X : 0.0f;
        float my = float.IsFinite(Move.Y) ? Move.Y : 0.0f;
        double moveLenSq = (double)mx * mx + (double)my * my;
        Vector2 move;
        if (moveLenSq > 1.0)
        {
            double invLen = 1.0 / Math.Sqrt(moveLenSq);
            move = new Vector2((float)(mx * invLen), (float)(my * invLen));
        }
        else
        {
            move = new Vector2(mx, my);
        }

        float ax = float.IsFinite(Aim.X) ? Aim.X : 0.0f;
        float ay = float.IsFinite(Aim.Y) ? Aim.Y : 0.0f;
        double aimLenSq = (double)ax * ax + (double)ay * ay;
        Vector2 aim;
        if (aimLenSq > MinAimLengthSquared)
        {
            double invLen = 1.0 / Math.Sqrt(aimLenSq);
            aim = new Vector2((float)(ax * invLen), (float)(ay * invLen));
        }
        else
        {
            aim = Vector2.Zero;
        }

        InputButtons sanitizedButtons = Buttons & ValidButtonMask;
        DropTargetKind sanitizedDropTarget = (sanitizedButtons & InputButtons.Drop) != 0
            && DropTarget <= DropTargetKind.SoulAnkh
            ? DropTarget
            : DropTargetKind.Auto;

        return new PlayerInput(move, aim, sanitizedButtons, sanitizedDropTarget);
    }
}
