using Godot;

namespace ArcaneGuantlet.Core;

public enum AimInputMode
{
    Mouse,
    Gamepad,
}

/// <summary>
/// Gathers local player input from WASD + Mouse or Twin-Stick Gamepad (1 player per PC).
/// Latches rising-edge presses for discrete actions (Potion, Drop) per render frame
/// so quick taps between 60 Hz simulation ticks are never missed or double-fired.
/// </summary>
public sealed class InputGatherer
{
    public const float MoveDeadzone = 0.20f;
    public const float AimDeadzone = 0.22f;
    public const float TriggerThreshold = 0.35f;
    public const float MouseMoveThresholdPx = 2.0f;

    /// <summary>
    /// Optional explicit gamepad device ID. When &lt; 0 (default), automatically discovers
    /// connected joypads and prefers whichever connected pad has active input.
    /// </summary>
    public int GamepadDeviceId { get; set; } = -1;

    /// <summary>
    /// Active keybind configuration used for keyboard and mouse button actions.
    /// </summary>
    public KeybindStore Keybinds { get; set; }

    public AimInputMode ActiveAimMode { get; private set; } = AimInputMode.Mouse;
    public Vector2 LastValidAim => _lastValidAim;

    public InputGatherer(KeybindStore? keybinds = null)
    {
        Keybinds = keybinds ?? new KeybindStore();
    }

    private Vector2 _lastValidAim = Vector2.Right;
    private Vector2 _lastMousePos;
    private bool _hasLastMousePos;
    private int _lastAutoGamepadId = -1;

    private bool _prevPotionDown;
    private bool _prevDropDown;
    private bool _latchedPotion;
    private bool _latchedDrop;
    private DropTargetKind _latchedDropTarget = DropTargetKind.Auto;

    /// <summary>
    /// Polls per-frame edge-triggered buttons and tracks active aim mode (Mouse vs Gamepad).
    /// Call once per render frame in _Process before stepping the fixed-rate simulation.
    /// </summary>
    public void PollFrameInputs(Viewport? viewport, DropTargetKind hoveredDropTarget = DropTargetKind.Auto)
    {
        int activePad = ResolveActiveGamepadId();

        bool potionDown = IsPotionDown(activePad);
        if (potionDown && !_prevPotionDown)
        {
            _latchedPotion = true;
        }
        _prevPotionDown = potionDown;

        bool dropDown = IsDropDown(activePad);
        if (dropDown && !_prevDropDown)
        {
            _latchedDrop = true;
            _latchedDropTarget = hoveredDropTarget;
        }
        _prevDropDown = dropDown;

        Vector2 rawRightStick = ReadRightStick(activePad);
        bool rightStickActive = rawRightStick.Length() > AimDeadzone;

        bool mouseMoved = false;
        if (viewport != null)
        {
            Vector2 mousePos = viewport.GetMousePosition();
            if (_hasLastMousePos)
            {
                if (mousePos.DistanceSquaredTo(_lastMousePos) >= MouseMoveThresholdPx * MouseMoveThresholdPx)
                {
                    mouseMoved = true;
                }
            }
            else
            {
                _hasLastMousePos = true;
            }

            _lastMousePos = mousePos;
        }

        bool mouseButtonsDown = Keybinds.IsAnyBoundMouseButtonPressed()
            || Input.IsMouseButtonPressed(MouseButton.Left)
            || Input.IsMouseButtonPressed(MouseButton.Right);

        if (rightStickActive)
        {
            ActiveAimMode = AimInputMode.Gamepad;
        }
        else if (mouseMoved || mouseButtonsDown)
        {
            ActiveAimMode = AimInputMode.Mouse;
        }
    }

    /// <summary>
    /// Samples a sanitized <see cref="PlayerInput"/> for a single 60 Hz simulation tick.
    /// By default consumes latched edge buttons so multi-tick frames fire edges only on the first tick.
    /// </summary>
    public PlayerInput SampleForTick(
        SharedCamera? camera,
        Vector3 heroWorldPosition,
        bool consumeLatchedEdges = true)
    {
        int activePad = ResolveActiveGamepadId();
        Vector2 move = ReadMoveVector(activePad);
        Vector2 aim = ReadAimVector(camera, heroWorldPosition, activePad);

        InputButtons buttons = InputButtons.None;
        if (IsFireDown(activePad))
        {
            buttons |= InputButtons.Fire;
        }

        if (IsMeleeDown(activePad))
        {
            buttons |= InputButtons.Melee;
        }

        if (_latchedPotion)
        {
            buttons |= InputButtons.Potion;
        }

        DropTargetKind dropTarget = DropTargetKind.Auto;
        if (_latchedDrop)
        {
            buttons |= InputButtons.Drop;
            dropTarget = _latchedDropTarget;
        }

        if (consumeLatchedEdges)
        {
            ConsumeLatchedEdges();
        }

        return new PlayerInput(move, aim, buttons, dropTarget).Sanitize();
    }

    /// <summary>
    /// Clears latched rising-edge triggers after they have been consumed by a simulation tick.
    /// </summary>
    public void ConsumeLatchedEdges()
    {
        _latchedPotion = false;
        _latchedDrop = false;
        _latchedDropTarget = DropTargetKind.Auto;
    }

    private int ResolveActiveGamepadId()
    {
        Godot.Collections.Array<int> connected = Input.GetConnectedJoypads();
        if (connected.Count == 0)
        {
            _lastAutoGamepadId = -1;
            return -1;
        }

        if (GamepadDeviceId >= 0)
        {
            for (int i = 0; i < connected.Count; i++)
            {
                if (connected[i] == GamepadDeviceId)
                {
                    return GamepadDeviceId;
                }
            }

            return -1;
        }

        bool lastAutoStillConnected = false;
        for (int i = 0; i < connected.Count; i++)
        {
            int padId = connected[i];
            if (padId == _lastAutoGamepadId)
            {
                lastAutoStillConnected = true;
            }

            if (HasGamepadActivity(padId))
            {
                _lastAutoGamepadId = padId;
                return padId;
            }
        }

        if (lastAutoStillConnected)
        {
            return _lastAutoGamepadId;
        }

        _lastAutoGamepadId = connected[0];
        return _lastAutoGamepadId;
    }

    private static bool HasGamepadActivity(int deviceId)
    {
        Vector2 leftStick = new(
            Input.GetJoyAxis(deviceId, JoyAxis.LeftX),
            Input.GetJoyAxis(deviceId, JoyAxis.LeftY));
        if (leftStick.Length() > MoveDeadzone)
        {
            return true;
        }

        Vector2 rightStick = new(
            Input.GetJoyAxis(deviceId, JoyAxis.RightX),
            Input.GetJoyAxis(deviceId, JoyAxis.RightY));
        if (rightStick.Length() > AimDeadzone)
        {
            return true;
        }

        return Input.GetJoyAxis(deviceId, JoyAxis.TriggerRight) > TriggerThreshold
            || Input.GetJoyAxis(deviceId, JoyAxis.TriggerLeft) > TriggerThreshold
            || Input.IsJoyButtonPressed(deviceId, JoyButton.A)
            || Input.IsJoyButtonPressed(deviceId, JoyButton.B)
            || Input.IsJoyButtonPressed(deviceId, JoyButton.X)
            || Input.IsJoyButtonPressed(deviceId, JoyButton.Y)
            || Input.IsJoyButtonPressed(deviceId, JoyButton.LeftShoulder)
            || Input.IsJoyButtonPressed(deviceId, JoyButton.RightShoulder);
    }

    private Vector2 ReadMoveVector(int deviceId)
    {
        float keyX = 0.0f;
        float keyY = 0.0f;

        if (Keybinds.IsActionPressed(BindableAction.MoveLeft))
        {
            keyX -= 1.0f;
        }

        if (Keybinds.IsActionPressed(BindableAction.MoveRight))
        {
            keyX += 1.0f;
        }

        if (Keybinds.IsActionPressed(BindableAction.MoveUp))
        {
            keyY -= 1.0f;
        }

        if (Keybinds.IsActionPressed(BindableAction.MoveDown))
        {
            keyY += 1.0f;
        }

        Vector2 keyMove = new(keyX, keyY);
        if (keyMove.LengthSquared() > 1.0f)
        {
            keyMove = keyMove.Normalized();
        }

        Vector2 stickMove = Vector2.Zero;
        if (deviceId >= 0)
        {
            Vector2 rawLeftStick = new(
                Input.GetJoyAxis(deviceId, JoyAxis.LeftX),
                Input.GetJoyAxis(deviceId, JoyAxis.LeftY));
            stickMove = ApplyRadialDeadzone(rawLeftStick, MoveDeadzone);
        }

        Vector2 combined = keyMove + stickMove;
        if (combined.LengthSquared() > 1.0f)
        {
            combined = combined.Normalized();
        }

        return combined;
    }

    private Vector2 ReadAimVector(SharedCamera? camera, Vector3 heroWorldPosition, int deviceId)
    {
        if (ActiveAimMode == AimInputMode.Gamepad)
        {
            Vector2 stickAim = ApplyRadialDeadzone(ReadRightStick(deviceId), AimDeadzone);
            if (stickAim.LengthSquared() > 0.0001f)
            {
                _lastValidAim = stickAim.Normalized();
            }

            return _lastValidAim;
        }

        if (camera != null)
        {
            Vector2 mousePos = _lastMousePos;
            if (!_hasLastMousePos)
            {
                Viewport? viewport = camera.GetViewport();
                if (viewport != null)
                {
                    mousePos = viewport.GetMousePosition();
                    _lastMousePos = mousePos;
                    _hasLastMousePos = true;
                }
            }

            if (_hasLastMousePos && camera.TryProjectScreenToGround(mousePos, out Vector3 groundPoint))
            {
                Vector2 toCursor = new(
                    groundPoint.X - heroWorldPosition.X,
                    groundPoint.Z - heroWorldPosition.Z);
                if (toCursor.LengthSquared() > 0.0001f)
                {
                    _lastValidAim = toCursor.Normalized();
                }
            }
        }

        return _lastValidAim;
    }

    private static Vector2 ReadRightStick(int deviceId)
    {
        if (deviceId < 0)
        {
            return Vector2.Zero;
        }

        return new Vector2(
            Input.GetJoyAxis(deviceId, JoyAxis.RightX),
            Input.GetJoyAxis(deviceId, JoyAxis.RightY));
    }

    private bool IsFireDown(int deviceId)
    {
        return Keybinds.IsActionPressed(BindableAction.Fire)
            || (deviceId >= 0 && Input.GetJoyAxis(deviceId, JoyAxis.TriggerRight) > TriggerThreshold);
    }

    private bool IsMeleeDown(int deviceId)
    {
        return Keybinds.IsActionPressed(BindableAction.Melee)
            || (deviceId >= 0
                && (Input.GetJoyAxis(deviceId, JoyAxis.TriggerLeft) > TriggerThreshold
                    || Input.IsJoyButtonPressed(deviceId, JoyButton.A)
                    || Input.IsJoyButtonPressed(deviceId, JoyButton.RightShoulder)));
    }

    private bool IsPotionDown(int deviceId)
    {
        return Keybinds.IsActionPressed(BindableAction.Potion)
            || (deviceId >= 0
                && (Input.IsJoyButtonPressed(deviceId, JoyButton.Y)
                    || Input.IsJoyButtonPressed(deviceId, JoyButton.LeftShoulder)));
    }

    private bool IsDropDown(int deviceId)
    {
        return Keybinds.IsActionPressed(BindableAction.Drop)
            || (deviceId >= 0
                && (Input.IsJoyButtonPressed(deviceId, JoyButton.B)
                    || Input.IsJoyButtonPressed(deviceId, JoyButton.X)));
    }

    private static Vector2 ApplyRadialDeadzone(Vector2 raw, float deadzone)
    {
        float len = raw.Length();
        if (len <= deadzone)
        {
            return Vector2.Zero;
        }

        float rescaled = Mathf.Clamp((len - deadzone) / (1.0f - deadzone), 0.0f, 1.0f);
        return (raw / len) * rescaled;
    }
}
