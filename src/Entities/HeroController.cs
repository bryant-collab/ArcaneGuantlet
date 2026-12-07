using System;
using System.Collections.Generic;
using ArcaneGuantlet.Combat;
using ArcaneGuantlet.Core;
using Godot;

namespace ArcaneGuantlet.Entities;

/// <summary>
/// Godot 3D presentation controller for a single playable hero slot.
/// Wraps a <see cref="BillboardActor"/>, manages idle/attack/stone-form sprite swaps,
/// Malachar's floating shoulder imp familiar, and procedural 3D melee slash arc VFX.
/// Contains no gameplay simulation state.
/// </summary>
public partial class HeroController : Node3D
{
    private const int MeleeArcSegments = 14;
    private const float MeleeArcHeightY = 0.90f;
    private const float ImpHoverBaseY = 1.62f;

    public int SlotIndex { get; private set; }
    public HeroClass HeroClass { get; private set; } = HeroClass.Grokk;
    public BillboardActor? BodyActor { get; private set; }
    public BillboardActor? ImpActor { get; private set; }
    public CardinalDirection Facing => _facing;

    private MeshInstance3D? _meleeArcMesh;
    private StandardMaterial3D? _meleeArcMaterial;

    private Texture2D? _idleTexture;
    private Texture2D? _idleBackTexture;
    private Texture2D? _idleSideTexture;
    private Texture2D? _walk1Texture;
    private Texture2D? _walk2Texture;
    private Texture2D? _walkBack1Texture;
    private Texture2D? _walkBack2Texture;
    private Texture2D? _walkSide1Texture;
    private Texture2D? _walkSide2Texture;
    private Texture2D? _attackTexture;
    private Texture2D? _attackBackTexture;
    private Texture2D? _attackSideTexture;
    private Texture2D? _stoneFormTexture;
    private Texture2D? _stoneFormBackTexture;
    private Texture2D? _stoneFormSideTexture;
    private Texture2D? _impTexture;
    private Texture2D? _activeTexture;

    private HeroProfile _profile = HeroData.Grokk;
    private bool _initialized;
    private CardinalDirection _facing = CardinalDirection.East;
    private Vector2 _lastAimDirection = Vector2.Right;
    private float _impBobTime;
    private float _statusPulseTime;

    private readonly List<StonePebbleParticle> _pebbles = new(16);
    private BoxMesh? _pebbleMesh;
    private StandardMaterial3D? _pebbleMaterial;

    private sealed class StonePebbleParticle
    {
        public required MeshInstance3D Mesh { get; init; }
        public Vector3 Velocity { get; set; }
        public Vector3 AngularVelocity { get; init; }
        public float Elapsed { get; set; }
        public float Duration { get; init; }
        public float BaseScale { get; init; }
    }

    /// <summary>
    /// Initializes this controller for a player slot and hero class.
    /// </summary>
    public void Initialize(int slotIndex, HeroClass heroClass)
    {
        SlotIndex = slotIndex;

        if (!_initialized)
        {
            BodyActor = new BillboardActor
            {
                Name = "HeroBillboard",
            };
            AddChild(BodyActor);

            _meleeArcMaterial = new StandardMaterial3D
            {
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                VertexColorUseAsAlbedo = true,
                NoDepthTest = false,
                RenderPriority = 3,
            };

            _meleeArcMesh = new MeshInstance3D
            {
                Name = "MeleeSlashArc",
                MaterialOverride = _meleeArcMaterial,
                Position = new Vector3(0.0f, MeleeArcHeightY, 0.0f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Visible = false,
            };
            AddChild(_meleeArcMesh);

            _initialized = true;
        }

        ConfigureHeroClass(heroClass);
    }

    /// <summary>
    /// Applies a hero class's sprites, scale, ring color, companion imp, and slash arc visuals.
    /// </summary>
    public void ConfigureHeroClass(HeroClass heroClass)
    {
        HeroClass = heroClass;
        _profile = HeroData.GetProfile(heroClass);
        Name = $"HeroSlot{SlotIndex}_{_profile.DisplayName}";

        _idleTexture = LoadTextureOrWarn(_profile.IdleSpritePath, "idle");
        _idleBackTexture = LoadOptionalTexture(_profile.IdleBackSpritePath, "idle-back");
        _idleSideTexture = LoadOptionalTexture(_profile.IdleSideSpritePath, "idle-side");
        _walk1Texture = LoadOptionalTextureIfExists(_profile.Walk1SpritePath);
        _walk2Texture = LoadOptionalTextureIfExists(_profile.Walk2SpritePath);
        _walkBack1Texture = LoadOptionalTextureIfExists(_profile.WalkBack1SpritePath);
        _walkBack2Texture = LoadOptionalTextureIfExists(_profile.WalkBack2SpritePath);
        _walkSide1Texture = LoadOptionalTextureIfExists(_profile.WalkSide1SpritePath);
        _walkSide2Texture = LoadOptionalTextureIfExists(_profile.WalkSide2SpritePath);
        _attackTexture = LoadTextureOrWarn(_profile.AttackSpritePath, "attack");
        _attackBackTexture = LoadOptionalTexture(_profile.AttackBackSpritePath, "attack-back");
        _attackSideTexture = LoadOptionalTexture(_profile.AttackSideSpritePath, "attack-side");
        _stoneFormTexture = LoadOptionalTexture(_profile.StoneFormSpritePath, "stone-form");
        _stoneFormBackTexture = LoadOptionalTexture(_profile.StoneFormBackSpritePath, "stone-form-back");
        _stoneFormSideTexture = LoadOptionalTexture(_profile.StoneFormSideSpritePath, "stone-form-side");
        _impTexture = LoadOptionalTexture(_profile.CompanionSpritePath, "companion");

        _facing = CardinalDirection.East;
        _lastAimDirection = Vector2.Right;
        _activeTexture = _idleSideTexture ?? _idleTexture;

        BodyActor?.Initialize(
            texture: _activeTexture,
            heightUnits: _profile.VisualHeightUnits,
            shadowRadius: _profile.ShadowRadius,
            playerRingColor: _profile.PlayerColor);
        BodyActor?.SetSquashStretch(Vector3.One);

        ConfigureImpFamiliar();

        if (_meleeArcMesh != null)
        {
            _meleeArcMesh.Mesh = BuildMeleeArcMesh(_profile.MeleeArcHalfAngleRadians);
            _meleeArcMesh.Visible = false;
        }

        if (_meleeArcMaterial != null)
        {
            _meleeArcMaterial.AlbedoColor = _profile.MeleeSlashColor;
        }

        ClearStonePebbles();
    }

    /// <summary>
    /// Syncs visual position, facing, walk animation, attack pose, shoulder imp,
    /// and melee slash arc from the deterministic simulation state.
    /// </summary>
    public void SyncFromSimulation(SimHeroState state, float alpha, float delta)
    {
        if (!_initialized || BodyActor == null)
        {
            return;
        }

        bool isVisible = state.IsActive && state.IsAlive;
        Visible = isVisible;
        if (!isVisible)
        {
            ClearStonePebbles();
            return;
        }

        if (state.HeroClass != HeroClass)
        {
            ConfigureHeroClass(state.HeroClass);
        }

        Vector2 interpPos = state.PrevPosition.Lerp(state.Position, alpha);
        Position = new Vector3(interpPos.X, 0.0f, interpPos.Y);

        UpdateCardinalFacing(state);

        bool hasWalkFrames = !state.IsStoneForm && HasWalkFramesForFacing(_facing);
        BodyActor.UpdateWalkAnimation(state.WalkTime, state.IsMoving, delta, hasWalkFrames);

        UpdateStatusShaders(state, delta);
        UpdatePoseAndSquash(state);
        UpdateImpFamiliar(state, delta);
        UpdateMeleeArc(state);
        UpdateStonePebbles(delta);
    }

    /// <summary>
    /// Triggers the bright warm-white impact flash on the hero's cutout sprite.
    /// </summary>
    public void TriggerHitFlash(float duration = 0.14f)
    {
        BodyActor?.TriggerHitFlash(duration);
    }

    /// <summary>
    /// Spawns a burst of small grey 3D stone pebbles when Vesper blocks damage in Stone Form (no gore).
    /// </summary>
    public void TriggerStoneFormHitEffect()
    {
        _pebbleMesh ??= new BoxMesh
        {
            Size = new Vector3(0.14f, 0.11f, 0.12f),
        };

        _pebbleMaterial ??= new StandardMaterial3D
        {
            AlbedoColor = new Color(0.56f, 0.60f, 0.66f),
            Roughness = 0.88f,
            Metallic = 0.05f,
        };

        const int pebbleCount = 7;
        for (int i = 0; i < pebbleCount; i++)
        {
            float angle = (Mathf.Tau / pebbleCount) * i + 0.35f;
            float speed = 2.1f + (i % 3) * 0.55f;
            float upSpeed = 2.8f + (i % 2) * 1.0f;
            float baseScale = 0.72f + (i % 3) * 0.22f;

            var mesh = new MeshInstance3D
            {
                Name = "StonePebble",
                Mesh = _pebbleMesh,
                MaterialOverride = _pebbleMaterial,
                Position = new Vector3(
                    Mathf.Cos(angle) * 0.22f,
                    0.95f + (i % 3) * 0.14f,
                    Mathf.Sin(angle) * 0.22f),
                Scale = Vector3.One * baseScale,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            AddChild(mesh);

            _pebbles.Add(new StonePebbleParticle
            {
                Mesh = mesh,
                Velocity = new Vector3(Mathf.Cos(angle) * speed, upSpeed, Mathf.Sin(angle) * speed),
                AngularVelocity = new Vector3(5.5f + i, 4.2f, 6.1f - i * 0.4f),
                Elapsed = 0.0f,
                Duration = 0.44f,
                BaseScale = baseScale,
            });
        }
    }

    private void UpdateStatusShaders(SimHeroState state, float delta)
    {
        if (BodyActor == null)
        {
            return;
        }

        _statusPulseTime = (_statusPulseTime + MathF.Max(0.0f, delta) * 7.5f) % Mathf.Tau;

        BodyActor.SetBloodrage(state.IsBloodrageActive ? 1.0f : 0.0f);
        BodyActor.SetShadowstep(state.IsInvisibleToEnemies ? 1.0f : 0.0f);
        BodyActor.SetInvisShimmer(state.IsBlinkStoneActive ? 0.65f : 0.0f);

        if (state.IsAegisWardActive)
        {
            BodyActor.SetTierVisuals(Colors.White, 1.0f, new Color(1.00f, 0.84f, 0.24f, 1.0f), 0.78f);
        }
        else if (state.IsInfernoSigilActive)
        {
            BodyActor.SetTierVisuals(Colors.White, 1.0f, new Color(1.00f, 0.44f, 0.12f, 1.0f), 0.72f);
        }
        else if (state.IsMirrorRuneActive)
        {
            BodyActor.SetTierVisuals(Colors.White, 1.0f, new Color(0.58f, 0.92f, 1.00f, 1.0f), 0.68f);
        }
        else if (state.IsStenchCharmActive)
        {
            BodyActor.SetTierVisuals(Colors.White, 1.0f, new Color(0.56f, 0.92f, 0.22f, 1.0f), 0.68f);
        }
        else
        {
            BodyActor.SetTierVisuals(Colors.White, 1.0f, Colors.White, 0.0f);
        }

        if (state.RegenShimmerTimer > 0.0f)
        {
            float fade = Mathf.Clamp(state.RegenShimmerTimer / PotionConstants.RegenShimmerDuration, 0.0f, 1.0f);
            float pulse = 0.45f + 0.40f * (0.5f + 0.5f * Mathf.Sin(state.RegenShimmerTimer * 18.0f));
            BodyActor.SetVenom(fade * pulse);
        }
        else
        {
            BodyActor.SetVenom(0.0f);
        }
    }

    private void ClearStonePebbles()
    {
        if (_pebbles.Count == 0)
        {
            return;
        }

        for (int i = 0; i < _pebbles.Count; i++)
        {
            _pebbles[i].Mesh.QueueFree();
        }

        _pebbles.Clear();
    }

    private void UpdateStonePebbles(float delta)
    {
        if (_pebbles.Count == 0)
        {
            return;
        }

        float dt = MathF.Max(0.0f, delta);
        for (int i = _pebbles.Count - 1; i >= 0; i--)
        {
            StonePebbleParticle p = _pebbles[i];
            p.Elapsed += dt;
            float t = Mathf.Clamp(p.Elapsed / p.Duration, 0.0f, 1.0f);
            if (t >= 1.0f)
            {
                p.Mesh.QueueFree();
                _pebbles.RemoveAt(i);
                continue;
            }

            Vector3 vel = p.Velocity;
            vel.Y -= 12.5f * dt;
            p.Velocity = vel;

            Vector3 pos = p.Mesh.Position + vel * dt;
            if (pos.Y < 0.06f)
            {
                pos.Y = 0.06f;
                p.Velocity = new Vector3(vel.X * 0.45f, -vel.Y * 0.25f, vel.Z * 0.45f);
            }

            p.Mesh.Position = pos;
            p.Mesh.Rotation += p.AngularVelocity * dt;
            p.Mesh.Scale = Vector3.One * (p.BaseScale * (1.0f - t * 0.75f));
        }
    }

    private void UpdateCardinalFacing(SimHeroState state)
    {
        bool isAttacking = state.AttackPoseTimer > 0.0f || state.MeleeSwingTimer > 0.0f;
        if (isAttacking)
        {
            _facing = BillboardActor.ResolveCardinalDirection(state.AimDirection, _facing);
            _lastAimDirection = state.AimDirection;
            return;
        }

        if (state.IsMoving)
        {
            Vector2 moveDir = state.MoveDirection.LengthSquared() > 0.0001f
                ? state.MoveDirection
                : (state.Position - state.PrevPosition);
            if (moveDir.LengthSquared() > 0.000001f)
            {
                _facing = BillboardActor.ResolveCardinalDirection(moveDir, _facing);
            }

            // Track latest aim so releasing WASD doesn't snap back to a stationary mouse cursor.
            _lastAimDirection = state.AimDirection;
            return;
        }

        // Standing still and not attacking: only turn to aim when the player actively moves the mouse/stick.
        if (state.AimDirection.LengthSquared() > 0.0001f && _lastAimDirection.LengthSquared() > 0.0001f)
        {
            float dot = state.AimDirection.Normalized().Dot(_lastAimDirection.Normalized());
            if (dot < 0.996f)
            {
                _facing = BillboardActor.ResolveCardinalDirection(state.AimDirection, _facing);
                _lastAimDirection = state.AimDirection;
            }
        }
    }

    private void UpdatePoseAndSquash(SimHeroState state)
    {
        if (BodyActor == null)
        {
            return;
        }

        Texture2D? desiredTexture;
        bool effectiveFlip = false;
        Vector3 squash = Vector3.One;

        if (state.IsStoneForm && _stoneFormTexture != null)
        {
            desiredTexture = ResolveStoneFormPose(out effectiveFlip);
            if (state.AttackPoseTimer > 0.0f)
            {
                float recoil = Mathf.Clamp(state.AttackPoseTimer / 0.18f, 0.0f, 1.0f);
                squash = new Vector3(1.06f + recoil * 0.06f, 0.92f - recoil * 0.03f, 1.0f);
            }
            else
            {
                squash = new Vector3(1.06f, 0.92f, 1.0f);
            }
        }
        else if (state.AttackPoseTimer > 0.0f && _attackTexture != null)
        {
            desiredTexture = ResolveAttackPose(out effectiveFlip);
            float lunge = Mathf.Clamp(state.AttackPoseTimer / 0.18f, 0.0f, 1.0f);
            squash = new Vector3(
                1.0f + lunge * 0.12f,
                1.0f - lunge * 0.07f,
                1.0f);
        }
        else if (state.IsMoving)
        {
            desiredTexture = ResolveWalkPose(state.WalkTime, out effectiveFlip);
        }
        else
        {
            desiredTexture = ResolveIdlePose(out effectiveFlip);
        }

        if (state.IsBloodrageActive)
        {
            float ragePulse = 1.0f + 0.045f * (0.5f + 0.5f * Mathf.Sin(_statusPulseTime * 1.4f));
            squash *= new Vector3(ragePulse, ragePulse, 1.0f);
        }

        if (!ReferenceEquals(desiredTexture, _activeTexture))
        {
            _activeTexture = desiredTexture;
            BodyActor.SetTexture(desiredTexture);
        }

        BodyActor.SetFlipH(effectiveFlip);
        BodyActor.SetSquashStretch(squash);
    }

    private bool HasWalkFramesForFacing(CardinalDirection facing)
    {
        return facing switch
        {
            CardinalDirection.North => _walkBack1Texture != null || _walkBack2Texture != null,
            CardinalDirection.East or CardinalDirection.West => _walkSide1Texture != null || _walkSide2Texture != null,
            _ => _walk1Texture != null || _walk2Texture != null,
        };
    }

    private Texture2D? ResolveWalkPose(float walkTime, out bool flipH)
    {
        Texture2D? idleTex;
        Texture2D? walk1Tex;
        Texture2D? walk2Tex;

        switch (_facing)
        {
            case CardinalDirection.North:
                flipH = false;
                idleTex = _idleBackTexture ?? _idleTexture;
                walk1Tex = _walkBack1Texture;
                walk2Tex = _walkBack2Texture;
                break;

            case CardinalDirection.East:
                flipH = false;
                idleTex = _idleSideTexture ?? _idleTexture;
                walk1Tex = _walkSide1Texture;
                walk2Tex = _walkSide2Texture;
                break;

            case CardinalDirection.West:
                flipH = true;
                idleTex = _idleSideTexture ?? _idleTexture;
                walk1Tex = _walkSide1Texture;
                walk2Tex = _walkSide2Texture;
                break;

            case CardinalDirection.South:
            default:
                flipH = false;
                idleTex = _idleTexture;
                walk1Tex = _walk1Texture;
                walk2Tex = _walk2Texture;
                break;
        }

        if (walk1Tex == null && walk2Tex == null)
        {
            return idleTex;
        }

        // 4-phase stride cycle synced with hop = |sin(walkTime)| over [0, 2pi):
        //   [0.15pi, 0.85pi) -> Walk1 (first stride, 35% of cycle)
        //   [0.85pi, 1.15pi) -> Idle  (passing / ground contact, 15%)
        //   [1.15pi, 1.85pi) -> Walk2 (second stride, 35% of cycle)
        //   otherwise        -> Idle  (passing / ground contact, 15%)
        float phase = ((walkTime % Mathf.Tau) + Mathf.Tau) % Mathf.Tau;
        if (phase >= Mathf.Pi * 0.15f && phase < Mathf.Pi * 0.85f)
        {
            return walk1Tex ?? walk2Tex ?? idleTex;
        }

        if (phase >= Mathf.Pi * 1.15f && phase < Mathf.Pi * 1.85f)
        {
            return walk2Tex ?? walk1Tex ?? idleTex;
        }

        return idleTex;
    }

    private Texture2D? ResolveIdlePose(out bool flipH)
    {
        switch (_facing)
        {
            case CardinalDirection.North:
                flipH = false;
                return _idleBackTexture ?? _idleTexture;

            case CardinalDirection.East:
                flipH = false;
                return _idleSideTexture ?? _idleTexture;

            case CardinalDirection.West:
                flipH = true;
                return _idleSideTexture ?? _idleTexture;

            case CardinalDirection.South:
            default:
                flipH = false;
                return _idleTexture;
        }
    }

    private Texture2D? ResolveAttackPose(out bool flipH)
    {
        switch (_facing)
        {
            case CardinalDirection.North:
                flipH = false;
                // Keep hero facing North even if a class lacks a dedicated back-attack sprite.
                return _attackBackTexture ?? _idleBackTexture ?? _attackTexture;

            case CardinalDirection.East:
                if (_attackSideTexture != null)
                {
                    flipH = false;
                    return _attackSideTexture;
                }

                flipH = _profile.AttackSpriteFacesLeft;
                return _attackTexture;

            case CardinalDirection.West:
                if (_attackSideTexture != null)
                {
                    flipH = true;
                    return _attackSideTexture;
                }

                flipH = !_profile.AttackSpriteFacesLeft;
                return _attackTexture;

            case CardinalDirection.South:
            default:
                flipH = false;
                return _attackTexture;
        }
    }

    private Texture2D? ResolveStoneFormPose(out bool flipH)
    {
        switch (_facing)
        {
            case CardinalDirection.North:
                flipH = false;
                return _stoneFormBackTexture ?? _stoneFormTexture;

            case CardinalDirection.East:
                flipH = false;
                return _stoneFormSideTexture ?? _stoneFormTexture;

            case CardinalDirection.West:
                flipH = true;
                return _stoneFormSideTexture ?? _stoneFormTexture;

            case CardinalDirection.South:
            default:
                flipH = false;
                return _stoneFormTexture;
        }
    }

    private void ConfigureImpFamiliar()
    {
        if (_impTexture == null)
        {
            if (ImpActor != null)
            {
                ImpActor.Visible = false;
            }

            return;
        }

        if (ImpActor == null)
        {
            ImpActor = new BillboardActor
            {
                Name = "ShoulderImp",
            };
            AddChild(ImpActor);
        }

        ImpActor.Visible = true;
        ImpActor.Initialize(
            texture: _impTexture,
            heightUnits: 0.88f,
            shadowRadius: 0.0f,
            playerRingColor: null);
    }

    private void UpdateImpFamiliar(SimHeroState state, float delta)
    {
        if (ImpActor == null || !ImpActor.Visible || BodyActor == null)
        {
            return;
        }

        _impBobTime = (_impBobTime + MathF.Max(0.0f, delta) * 4.5f) % Mathf.Tau;
        (float sideX, float offsetZ) = _facing switch
        {
            CardinalDirection.West => (0.58f, -0.08f),
            CardinalDirection.North => (-0.56f, 0.12f),
            CardinalDirection.South => (-0.56f, -0.14f),
            _ => (-0.58f, -0.08f),
        };
        float bobY = Mathf.Sin(_impBobTime) * 0.12f;

        Vector2 lungeOffset = Vector2.Zero;
        if (state.AttackPoseTimer > 0.0f)
        {
            float lunge = Mathf.Clamp(state.AttackPoseTimer / 0.16f, 0.0f, 1.0f);
            lungeOffset = state.AimDirection * (0.28f * lunge);
        }

        ImpActor.Position = new Vector3(
            sideX + lungeOffset.X,
            ImpHoverBaseY + bobY,
            offsetZ + lungeOffset.Y);
        ImpActor.SetFacingFromX(state.AimDirection.X);
    }

    private void UpdateMeleeArc(SimHeroState state)
    {
        if (_meleeArcMesh == null || _meleeArcMaterial == null)
        {
            return;
        }

        if (state.MeleeSwingTimer <= 0.0f || state.MeleeSwingDuration <= 0.0001f)
        {
            _meleeArcMesh.Visible = false;
            return;
        }

        float progress = 1.0f - Mathf.Clamp(state.MeleeSwingTimer / state.MeleeSwingDuration, 0.0f, 1.0f);
        Vector2 dir = state.MeleeSwingDirection.LengthSquared() > 0.0001f
            ? state.MeleeSwingDirection.Normalized()
            : Vector2.Right;

        // Local +X points along (dir.X, dir.Y) in world XZ when Rotation.Y = Atan2(-dir.Y, dir.X).
        float baseYaw = Mathf.Atan2(-dir.Y, dir.X);
        float sweepOffset = Mathf.Lerp(-HeroData.MeleeArcSweepHalfRadians, HeroData.MeleeArcSweepHalfRadians, progress);

        float scale = _profile.MeleeRange * Mathf.Lerp(HeroData.MeleeArcStartScale, HeroData.MeleeArcEndScale, progress);
        float fade = (1.0f - progress) * (1.0f - progress * 0.30f);

        _meleeArcMesh.Visible = true;
        _meleeArcMesh.Rotation = new Vector3(0.0f, baseYaw + sweepOffset, 0.0f);
        _meleeArcMesh.Scale = new Vector3(scale, 1.0f, scale);

        Color tint = _profile.MeleeSlashColor;
        _meleeArcMaterial.AlbedoColor = new Color(tint.R, tint.G, tint.B, tint.A * fade);
    }

    private static ArrayMesh BuildMeleeArcMesh(float halfAngleRadians)
    {
        float clampedHalfAngle = Mathf.Clamp(halfAngleRadians, 0.25f, Mathf.Pi * 0.65f);
        int vertCount = (MeleeArcSegments + 1) * 2;
        var vertices = new Vector3[vertCount];
        var colors = new Color[vertCount];
        var indices = new int[MeleeArcSegments * 6];

        for (int i = 0; i <= MeleeArcSegments; i++)
        {
            float u = (float)i / MeleeArcSegments;
            float angle = Mathf.Lerp(-clampedHalfAngle, clampedHalfAngle, u);
            float taper = Mathf.Sin(u * Mathf.Pi);

            float outerR = 1.0f;
            float innerR = Mathf.Lerp(0.95f, 0.44f, taper);

            float cos = Mathf.Cos(angle);
            float sin = Mathf.Sin(angle);

            int baseIdx = i * 2;
            vertices[baseIdx] = new Vector3(cos * innerR, 0.0f, -sin * innerR);
            vertices[baseIdx + 1] = new Vector3(cos * outerR, 0.0f, -sin * outerR);

            colors[baseIdx] = new Color(1.0f, 1.0f, 1.0f, 0.12f * taper);
            colors[baseIdx + 1] = new Color(1.0f, 1.0f, 1.0f, 0.95f * taper);
        }

        int idx = 0;
        for (int i = 0; i < MeleeArcSegments; i++)
        {
            int v0 = i * 2;
            int v1 = v0 + 1;
            int v2 = v0 + 2;
            int v3 = v0 + 3;

            indices[idx++] = v0;
            indices[idx++] = v1;
            indices[idx++] = v3;

            indices[idx++] = v0;
            indices[idx++] = v3;
            indices[idx++] = v2;
        }

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Mesh.ArrayType.Color] = colors;
        arrays[(int)Mesh.ArrayType.Index] = indices;

        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    private static Texture2D? LoadOptionalTexture(string? path, string label)
    {
        return !string.IsNullOrEmpty(path) ? LoadTextureOrWarn(path, label) : null;
    }

    private static Texture2D? LoadOptionalTextureIfExists(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        if (ResourceLoader.Exists(path))
        {
            Texture2D? loaded = ResourceLoader.Load<Texture2D>(path);
            if (loaded != null)
            {
                return loaded;
            }
        }

        // Fallback for newly added PNGs that have not yet been imported by the Godot editor.
        string globalPath = ProjectSettings.GlobalizePath(path);
        if (System.IO.File.Exists(globalPath))
        {
            var image = new Image();
            if (image.Load(globalPath) == Error.Ok)
            {
                image.GenerateMipmaps();
                return ImageTexture.CreateFromImage(image);
            }
        }

        return null;
    }

    private static Texture2D? LoadTextureOrWarn(string path, string label)
    {
        Texture2D? tex = ResourceLoader.Load<Texture2D>(path);
        if (tex == null)
        {
            GD.PushWarning($"HeroController: Could not load {label} sprite at '{path}'.");
        }

        return tex;
    }
}
