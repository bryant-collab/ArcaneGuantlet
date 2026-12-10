using System.Collections.Generic;
using Godot;

namespace ArcaneGuantlet.Core;

/// <summary>
/// Shared-screen angled top-down 2.5D dungeon camera.
/// Smoothly tracks the centroid of living players, clamps focus within room bounds,
/// provides purely visual micro-shake, and projects screen positions onto the ground plane.
/// </summary>
public partial class SharedCamera : Camera3D
{
    [Export]
    public Vector3 CameraOffset { get; set; } = GameSimulation.DefaultCameraOffset;

    [Export]
    public Vector3 LookAtOffset { get; set; } = GameSimulation.DefaultCameraLookAtOffset;

    /// <summary>
    /// Static southward (+Z) focus bias that compensates for perspective foreshortening
    /// and the bottom HUD bar so the playable view above the bar feels vertically balanced.
    /// </summary>
    [Export]
    public float FocusOffsetZ { get; set; } = GameSimulation.DefaultCameraFocusOffsetZ;

    /// <summary>
    /// Extra southward (+Z) look-ahead distance when moving down on screen.
    /// </summary>
    [Export]
    public float SouthLookAheadDistance { get; set; } = 1.6f;

    /// <summary>
    /// Extra northward (-Z) look-ahead distance when moving up on screen.
    /// </summary>
    [Export]
    public float NorthLookAheadDistance { get; set; } = 1.6f;

    /// <summary>
    /// Vertical target speed (world units/sec) that maps to full look-ahead distance.
    /// </summary>
    [Export]
    public float LookAheadReferenceSpeed { get; set; } = 4.0f;

    /// <summary>
    /// Exponential smoothing speed when engaging or shifting look-ahead during movement.
    /// </summary>
    [Export]
    public float LookAheadEngageSpeed { get; set; } = 2.6f;

    /// <summary>
    /// Exponential smoothing speed when relaxing look-ahead back to neutral while idle.
    /// </summary>
    [Export]
    public float LookAheadReturnSpeed { get; set; } = 1.6f;

    [Export]
    public float FollowSpeed { get; set; } = 6.0f;

    [Export]
    public Rect2 RoomBounds { get; set; } = new(-9.0f, -6.5f, 18.0f, 13.0f);

    [Export]
    public float BoundsMargin { get; set; } = GameSimulation.CameraBoundsMargin;

    [Export]
    public bool ClampToRoomBounds { get; set; } = true;

    [Export]
    public float ShakeDecay { get; set; } = 1.6f;

    [Export]
    public float MaxShakeIntensity { get; set; } = 0.65f;

    private const float LookAheadVelocitySmoothing = 8.0f;
    private const float LookAheadVelocityDeadzone = 0.35f;
    private const float TeleportJumpThresholdSq = 9.0f;

    private readonly RandomNumberGenerator _visualRng = new();
    private Vector3 _desiredTarget = Vector3.Zero;
    private Vector3 _previousRawTarget = Vector3.Zero;
    private bool _hasPreviousRawTarget;
    private float _smoothedVelZ;
    private float _currentLookAheadZ;
    private Vector3 _currentFocus = Vector3.Zero;
    private float _shakeIntensity;

    public Vector3 CurrentFocus => _currentFocus;

    public SharedCamera()
    {
        Fov = GameSimulation.CameraFovDegrees;
    }

    public override void _Ready()
    {
        _visualRng.Randomize();
        SnapToTarget();
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        UpdateVerticalLookAhead(dt);

        Vector3 effectiveTarget = new(
            _desiredTarget.X,
            0.0f,
            _desiredTarget.Z + FocusOffsetZ + _currentLookAheadZ);
        Vector3 clampedTarget = ClampTarget(effectiveTarget);

        float alpha = 1.0f - Mathf.Exp(-Mathf.Max(0.01f, FollowSpeed) * dt);
        _currentFocus = _currentFocus.Lerp(clampedTarget, alpha);

        Vector3 shakeOffset = Vector3.Zero;
        if (_shakeIntensity > 0.0001f)
        {
            shakeOffset = new Vector3(
                _visualRng.RandfRange(-_shakeIntensity, _shakeIntensity),
                0.0f,
                _visualRng.RandfRange(-_shakeIntensity, _shakeIntensity));
            _shakeIntensity = Mathf.Max(0.0f, _shakeIntensity - ShakeDecay * dt);
        }

        ApplyCameraTransform(_currentFocus, shakeOffset);
    }

    /// <summary>
    /// Sets the follow target to the centroid of all living players.
    /// If the list is null or empty, holds the last target smoothly.
    /// </summary>
    public void SetFollowTargets(IReadOnlyList<Vector3>? livingPositions)
    {
        if (livingPositions == null || livingPositions.Count == 0)
        {
            return;
        }

        Vector3 sum = Vector3.Zero;
        for (int i = 0; i < livingPositions.Count; i++)
        {
            sum += livingPositions[i];
        }

        Vector3 centroid = sum / livingPositions.Count;
        _desiredTarget = new Vector3(centroid.X, 0.0f, centroid.Z);
    }

    /// <summary>
    /// Convenience method for single-target tracking.
    /// </summary>
    public void SetSingleTarget(Vector3 position)
    {
        _desiredTarget = new Vector3(position.X, 0.0f, position.Z);
    }

    /// <summary>
    /// Immediately snaps the camera to the clamped target without smoothing lag.
    /// </summary>
    public void SnapToTarget()
    {
        _previousRawTarget = _desiredTarget;
        _hasPreviousRawTarget = true;
        _smoothedVelZ = 0.0f;
        _currentLookAheadZ = 0.0f;
        Vector3 effectiveTarget = new(_desiredTarget.X, 0.0f, _desiredTarget.Z + FocusOffsetZ);
        _currentFocus = ClampTarget(effectiveTarget);
        ApplyCameraTransform(_currentFocus, Vector3.Zero);
    }

    /// <summary>
    /// Adds purely visual camera micro-shake that decays smoothly over time.
    /// </summary>
    public void AddShake(float intensity)
    {
        if (intensity <= 0.0f)
        {
            return;
        }

        _shakeIntensity = Mathf.Min(MaxShakeIntensity, _shakeIntensity + intensity);
    }

    /// <summary>
    /// Intersects a screen-space cursor ray with a horizontal ground plane at Y = planeY.
    /// </summary>
    public bool TryProjectScreenToGround(Vector2 screenPos, out Vector3 worldPoint, float planeY = 0.0f)
    {
        if (!IsInsideTree())
        {
            worldPoint = Vector3.Zero;
            return false;
        }

        Vector3 rayOrigin = ProjectRayOrigin(screenPos);
        Vector3 rayDir = ProjectRayNormal(screenPos);

        if (Mathf.Abs(rayDir.Y) > 0.0001f)
        {
            float t = (planeY - rayOrigin.Y) / rayDir.Y;
            if (t >= 0.0f)
            {
                worldPoint = rayOrigin + rayDir * t;
                return true;
            }
        }

        worldPoint = Vector3.Zero;
        return false;
    }

    private void UpdateVerticalLookAhead(float dt)
    {
        if (!_hasPreviousRawTarget)
        {
            _previousRawTarget = _desiredTarget;
            _hasPreviousRawTarget = true;
            return;
        }

        if (dt <= 0.0001f)
        {
            return;
        }

        Vector3 rawDelta = _desiredTarget - _previousRawTarget;
        _previousRawTarget = _desiredTarget;

        // Ignore large one-frame teleports (e.g. teleporter pads or floor transitions).
        if (rawDelta.LengthSquared() <= TeleportJumpThresholdSq)
        {
            float instantVelZ = rawDelta.Z / dt;
            float velAlpha = 1.0f - Mathf.Exp(-LookAheadVelocitySmoothing * dt);
            _smoothedVelZ = Mathf.Lerp(_smoothedVelZ, instantVelZ, velAlpha);
        }

        float targetLookAheadZ = 0.0f;
        if (Mathf.Abs(_smoothedVelZ) > LookAheadVelocityDeadzone)
        {
            float normalized = Mathf.Clamp(_smoothedVelZ / Mathf.Max(0.1f, LookAheadReferenceSpeed), -1.0f, 1.0f);
            targetLookAheadZ = normalized >= 0.0f
                ? normalized * Mathf.Max(0.0f, SouthLookAheadDistance)
                : normalized * Mathf.Max(0.0f, NorthLookAheadDistance);
        }

        bool isReturningToNeutral = Mathf.Abs(targetLookAheadZ) < Mathf.Abs(_currentLookAheadZ)
            && Mathf.Sign(targetLookAheadZ) == Mathf.Sign(_currentLookAheadZ);
        float rate = isReturningToNeutral || Mathf.IsZeroApprox(targetLookAheadZ)
            ? Mathf.Max(0.01f, LookAheadReturnSpeed)
            : Mathf.Max(0.01f, LookAheadEngageSpeed);

        float lookAlpha = 1.0f - Mathf.Exp(-rate * dt);
        _currentLookAheadZ = Mathf.Lerp(_currentLookAheadZ, targetLookAheadZ, lookAlpha);
    }

    private Vector3 ClampTarget(Vector3 target)
    {
        if (!ClampToRoomBounds)
        {
            return new Vector3(target.X, 0.0f, target.Z);
        }

        float minX = RoomBounds.Position.X + BoundsMargin;
        float maxX = RoomBounds.End.X - BoundsMargin;
        float clampedX = minX > maxX
            ? RoomBounds.Position.X + RoomBounds.Size.X * 0.5f
            : Mathf.Clamp(target.X, minX, maxX);

        float minZ = RoomBounds.Position.Y + BoundsMargin;
        float maxZ = RoomBounds.End.Y - BoundsMargin;
        float clampedZ = minZ > maxZ
            ? RoomBounds.Position.Y + RoomBounds.Size.Y * 0.5f
            : Mathf.Clamp(target.Z, minZ, maxZ);

        return new Vector3(clampedX, 0.0f, clampedZ);
    }

    private void ApplyCameraTransform(Vector3 focus, Vector3 shakeOffset)
    {
        Vector3 desiredPos = focus + CameraOffset + shakeOffset;
        if (IsInsideTree())
        {
            GlobalPosition = desiredPos;
            LookAt(focus + LookAtOffset + shakeOffset * 0.25f, Vector3.Up);
        }
        else
        {
            Position = desiredPos;
        }
    }
}
