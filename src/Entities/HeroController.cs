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
    private const float ImpHoverBaseY = 1.62f;
    private const float ImpFetchHoverBaseY = 1.05f;
    private const float NameplateHeightOffset = 0.34f;
    private const string FaeAuraShaderPath = "res://assets/shaders/fae_aura_ring.gdshader";
    private const float FaeAuraHeightY = 0.036f;

    private static readonly StringName ParamSanctuaryBoost = new("sanctuary_boost");
    private static Shader? _cachedFaeAuraShader;
    private static PlaneMesh? _sharedFaeAuraQuadMesh;

    public int SlotIndex { get; private set; }
    public HeroClass HeroClass { get; private set; } = HeroClass.Grokk;
    public BillboardActor? BodyActor { get; private set; }
    public BillboardActor? ImpActor { get; private set; }
    public CardinalDirection Facing => _facing;

    private HeroMeleeVisual? _meleeVisual;
    private Label3D? _nameplateLabel;
    private string _nameplateDisplayName = string.Empty;
    private bool _nameplateVisible;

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
    private float _impCurrentY = ImpHoverBaseY;
    private float _statusPulseTime;

    private readonly List<StonePebbleParticle> _pebbles = new(16);
    private BoxMesh? _pebbleMesh;
    private StandardMaterial3D? _pebbleMaterial;

    private readonly List<FairyDustMote> _fairyDust = new(48);
    private SphereMesh? _fairyDustMesh;
    private float _fairyDustSpawnTimer;
    private uint _fairyDustSeed = 1337u;

    private MeshInstance3D? _faeAuraRing;
    private ShaderMaterial? _faeAuraMaterial;
    private float _lastFaeAuraRadius = -1.0f;
    private float _lastFaeAuraBoost = -1.0f;

    private sealed class FairyDustMote
    {
        public required MeshInstance3D Mesh { get; init; }
        public required StandardMaterial3D Material { get; init; }
        public Vector3 WorldPosition { get; set; }
        public Vector3 Velocity { get; init; }
        public float Elapsed { get; set; }
        public float Duration { get; init; }
        public float BaseScale { get; init; }
        public float MaxAlpha { get; init; }
    }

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

            _meleeVisual = new HeroMeleeVisual
            {
                Name = "HeroMeleeVisual",
            };
            AddChild(_meleeVisual);

            _nameplateLabel = CreateNameplateLabel(slotIndex);
            AddChild(_nameplateLabel);

            _initialized = true;
        }

        ConfigureHeroClass(heroClass);
        RefreshNameplate();
    }

    /// <summary>
    /// Sets the overhead multiplayer nameplate text and visibility for this hero slot.
    /// </summary>
    public void SetNameplate(string? displayName, bool visible)
    {
        _nameplateDisplayName = displayName?.Trim() ?? string.Empty;
        _nameplateVisible = visible;
        RefreshNameplate();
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
            playerRingColor: HeroData.GetSlotRingColor(SlotIndex));
        BodyActor?.SetSquashStretch(Vector3.One);

        if (_nameplateLabel != null)
        {
            _nameplateLabel.Position = new Vector3(0.0f, _profile.VisualHeightUnits + _profile.HoverHeightUnits + NameplateHeightOffset, 0.0f);
        }

        ConfigureImpFamiliar();
        ConfigureFaeAura();
        _meleeVisual?.ConfigureForHero(_profile);
        ClearStonePebbles();
        ClearFairyDust();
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

        bool isVisible = state.IsInPlay;
        Visible = isVisible;
        if (!isVisible)
        {
            ClearStonePebbles();
            ClearFairyDust();
            _meleeVisual?.ClearSparks();
            return;
        }

        if (state.HeroClass != HeroClass)
        {
            ConfigureHeroClass(state.HeroClass);
        }

        Vector2 interpPos = state.PrevPosition.Lerp(state.Position, alpha);
        Position = new Vector3(interpPos.X, 0.0f, interpPos.Y);

        UpdateCardinalFacing(state);

        if (_profile.IsAlwaysFlying)
        {
            BodyActor.UpdateFlightAnimation(state.WalkTime, state.IsMoving, _profile.HoverHeightUnits, delta);
        }
        else
        {
            bool hasWalkFrames = !state.IsStoneForm && HasWalkFramesForFacing(_facing);
            BodyActor.UpdateWalkAnimation(state.WalkTime, state.IsMoving, delta, hasWalkFrames);
        }

        UpdateStatusShaders(state, delta);
        UpdatePoseAndSquash(state);
        UpdateImpFamiliar(state, interpPos, alpha, delta);
        _meleeVisual?.SyncFromSimulation(state, delta);
        UpdateStonePebbles(delta);
        UpdateFairyDust(state, delta);
        UpdateFaeAura(state);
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

        if (state.IsConfused)
        {
            float confusePulse = 0.5f + 0.5f * MathF.Sin(_statusPulseTime * 1.8f);
            Color confuseColor = new Color(0.24f, 0.98f, 0.82f, 1.0f).Lerp(new Color(0.86f, 0.36f, 1.0f, 1.0f), confusePulse);
            BodyActor.SetTierVisuals(new Color(0.82f, 1.0f, 0.94f, 1.0f), 1.0f, confuseColor, 0.85f);
        }
        else if (state.IsAegisWardActive)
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
        else if (state.IsSanctuaryDrainPaused)
        {
            float bloomPulse = 0.55f + 0.25f * MathF.Sin(_statusPulseTime * 1.4f);
            BodyActor.SetTierVisuals(Colors.White, 1.0f, new Color(0.32f, 0.98f, 0.94f, 1.0f), bloomPulse);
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
            Vector2 faceDir = state.MeleeSwingTimer > 0.0f && state.MeleeSwingDirection.LengthSquared() > 0.0001f
                ? state.MeleeSwingDirection
                : state.AimDirection;
            _facing = BillboardActor.ResolveCardinalDirection(faceDir, _facing);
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
        else if (_profile.IsAlwaysFlying || state.IsMoving)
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

    private void UpdateImpFamiliar(SimHeroState state, Vector2 interpHeroPos, float alpha, float delta)
    {
        if (ImpActor == null || !ImpActor.Visible || BodyActor == null)
        {
            return;
        }

        float safeDelta = MathF.Max(0.0f, delta);
        float bobRate = state.IsShoulderImpDetached ? 8.5f : 4.5f;
        _impBobTime = (_impBobTime + safeDelta * bobRate) % Mathf.Tau;
        float bobY = Mathf.Sin(_impBobTime) * 0.12f;

        float targetY = state.IsShoulderImpDetached ? ImpFetchHoverBaseY : ImpHoverBaseY;
        float lerpWeight = safeDelta > 0.0f ? 1.0f - MathF.Exp(-12.0f * safeDelta) : 1.0f;
        _impCurrentY = Mathf.Lerp(_impCurrentY, targetY, lerpWeight);

        if (state.IsShoulderImpDetached)
        {
            Vector2 interpImpWorld = state.PrevShoulderImpPosition.Lerp(state.ShoulderImpPosition, alpha);
            Vector2 localOffset = interpImpWorld - interpHeroPos;

            ImpActor.Position = new Vector3(
                localOffset.X,
                _impCurrentY + bobY,
                localOffset.Y);

            Vector2 moveDelta = state.ShoulderImpPosition - state.PrevShoulderImpPosition;
            if (MathF.Abs(moveDelta.X) > 0.005f)
            {
                ImpActor.SetFacingFromX(moveDelta.X);
            }
            else
            {
                ImpActor.SetFacingFromX(state.AimDirection.X);
            }

            return;
        }

        (float sideX, float offsetZ) = _facing switch
        {
            CardinalDirection.West => (0.58f, -0.08f),
            CardinalDirection.North => (-0.56f, 0.12f),
            CardinalDirection.South => (-0.56f, -0.14f),
            _ => (-0.58f, -0.08f),
        };

        Vector2 lungeOffset = Vector2.Zero;
        if (state.AttackPoseTimer > 0.0f)
        {
            float lunge = Mathf.Clamp(state.AttackPoseTimer / 0.16f, 0.0f, 1.0f);
            lungeOffset = state.AimDirection * (0.28f * lunge);
        }

        ImpActor.Position = new Vector3(
            sideX + lungeOffset.X,
            _impCurrentY + bobY,
            offsetZ + lungeOffset.Y);
        ImpActor.SetFacingFromX(state.AimDirection.X);
    }

    private static Label3D CreateNameplateLabel(int slotIndex)
    {
        Color slotColor = HeroData.GetSlotRingColor(slotIndex) with { A = 1.0f };
        return new Label3D
        {
            Name = "OverheadNameplate",
            Text = $"P{slotIndex + 1}",
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            NoDepthTest = true,
            RenderPriority = 10,
            OutlineRenderPriority = 9,
            FontSize = 36,
            OutlineSize = 10,
            PixelSize = 0.0085f,
            Modulate = slotColor,
            OutlineModulate = new Color(0.03f, 0.02f, 0.04f, 0.96f),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Visible = false,
        };
    }

    private void RefreshNameplate()
    {
        if (_nameplateLabel == null)
        {
            return;
        }

        string slotTag = $"P{SlotIndex + 1}";
        _nameplateLabel.Text = string.IsNullOrEmpty(_nameplateDisplayName)
            ? slotTag
            : $"{slotTag} · {_nameplateDisplayName}";
        _nameplateLabel.Modulate = HeroData.GetSlotRingColor(SlotIndex) with { A = 1.0f };
        _nameplateLabel.Position = new Vector3(0.0f, _profile.VisualHeightUnits + _profile.HoverHeightUnits + NameplateHeightOffset, 0.0f);
        _nameplateLabel.Visible = _nameplateVisible;
    }

    private void ClearFairyDust()
    {
        for (int i = 0; i < _fairyDust.Count; i++)
        {
            _fairyDust[i].Mesh.QueueFree();
        }

        _fairyDust.Clear();
        _fairyDustSpawnTimer = 0.0f;
    }

    private void UpdateFairyDust(SimHeroState state, float delta)
    {
        float dt = MathF.Max(0.0f, delta);

        // Spawn faint moonlight-cyan fairy dust trail while Mythic flies.
        if (_profile.IsAlwaysFlying && state.IsInPlay)
        {
            _fairyDustSpawnTimer -= dt;
            float interval = state.IsMoving ? 0.045f : 0.14f;
            if (_fairyDustSpawnTimer <= 0.0f && _fairyDust.Count < 44)
            {
                _fairyDustSpawnTimer = interval;
                SpawnFairyDustMote(state.IsMoving);
            }
        }

        for (int i = _fairyDust.Count - 1; i >= 0; i--)
        {
            FairyDustMote mote = _fairyDust[i];
            mote.Elapsed += dt;
            if (mote.Elapsed >= mote.Duration)
            {
                mote.Mesh.QueueFree();
                _fairyDust.RemoveAt(i);
                continue;
            }

            mote.WorldPosition += mote.Velocity * dt;
            mote.Mesh.Position = mote.WorldPosition - GlobalPosition;

            float t = mote.Elapsed / mote.Duration;
            float fade = (1.0f - t) * (1.0f - t);
            float scale = mote.BaseScale * (1.0f - t * 0.65f);
            mote.Mesh.Scale = Vector3.One * MathF.Max(0.01f, scale);
            Color c = mote.Material.AlbedoColor;
            c.A = mote.MaxAlpha * fade;
            mote.Material.AlbedoColor = c;
        }
    }

    private void SpawnFairyDustMote(bool isMoving)
    {
        _fairyDustMesh ??= new SphereMesh
        {
            Radius = 0.045f,
            Height = 0.09f,
            RadialSegments = 6,
            Rings = 3,
        };

        _fairyDustSeed = _fairyDustSeed * 1664525u + 1013904223u;
        float r1 = ((_fairyDustSeed >> 8) & 0xFF) / 255.0f;
        float r2 = ((_fairyDustSeed >> 16) & 0xFF) / 255.0f;
        float r3 = ((_fairyDustSeed >> 24) & 0xFF) / 255.0f;

        float angle = r1 * Mathf.Tau;
        float spread = isMoving ? 0.28f : 0.34f;
        Vector3 worldPos = GlobalPosition + new Vector3(
            MathF.Cos(angle) * spread * r2,
            0.62f + r3 * 0.72f,
            MathF.Sin(angle) * spread * r2);

        Color tint = r1 > 0.45f
            ? new Color(0.46f, 0.99f, 0.96f, 0.42f)
            : new Color(0.84f, 1.00f, 0.99f, 0.38f);

        var mat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = tint,
            NoDepthTest = false,
            BillboardMode = BaseMaterial3D.BillboardModeEnum.Disabled,
        };

        float baseScale = 0.65f + r2 * 0.60f;
        var mesh = new MeshInstance3D
        {
            Name = "FairyDustMote",
            Mesh = _fairyDustMesh,
            MaterialOverride = mat,
            Position = worldPos - GlobalPosition,
            Scale = Vector3.One * baseScale,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(mesh);

        _fairyDust.Add(new FairyDustMote
        {
            Mesh = mesh,
            Material = mat,
            WorldPosition = worldPos,
            Velocity = new Vector3((r1 - 0.5f) * 0.25f, -0.22f - r3 * 0.18f, (r2 - 0.5f) * 0.25f),
            Elapsed = 0.0f,
            Duration = isMoving ? 0.76f : 0.50f,
            BaseScale = baseScale,
            MaxAlpha = isMoving ? 0.42f : 0.30f,
        });
    }

    private void ConfigureFaeAura()
    {
        if (HeroClass != HeroClass.Mythic)
        {
            if (_faeAuraRing != null)
            {
                _faeAuraRing.Visible = false;
            }

            return;
        }

        if (_faeAuraRing == null)
        {
            _sharedFaeAuraQuadMesh ??= new PlaneMesh
            {
                Size = Vector2.One,
            };

            _cachedFaeAuraShader ??= ResourceLoader.Load<Shader>(FaeAuraShaderPath);
            if (_cachedFaeAuraShader == null)
            {
                GD.PushWarning($"HeroController: Could not load Fae Aura shader at '{FaeAuraShaderPath}'.");
                return;
            }

            _faeAuraMaterial = new ShaderMaterial
            {
                Shader = _cachedFaeAuraShader,
            };

            _faeAuraRing = new MeshInstance3D
            {
                Name = "FaeAuraRing",
                Mesh = _sharedFaeAuraQuadMesh,
                MaterialOverride = _faeAuraMaterial,
                Position = new Vector3(0.0f, FaeAuraHeightY, 0.0f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            AddChild(_faeAuraRing);
        }

        float baseDiameter = GameSimulation.MythicFaeAuraBaseRadius * 2.0f;
        _faeAuraRing.Scale = new Vector3(baseDiameter, 1.0f, baseDiameter);
        _faeAuraRing.Visible = true;
        _lastFaeAuraRadius = GameSimulation.MythicFaeAuraBaseRadius;
        _lastFaeAuraBoost = -1.0f;
    }

    private void UpdateFaeAura(SimHeroState state)
    {
        if (_faeAuraRing == null || _faeAuraMaterial == null)
        {
            return;
        }

        bool shouldShow = HeroClass == HeroClass.Mythic && state.IsInPlay;
        _faeAuraRing.Visible = shouldShow;
        if (!shouldShow)
        {
            return;
        }

        float radius = GameSimulation.GetMythicFaeAuraRadius(state);
        if (MathF.Abs(radius - _lastFaeAuraRadius) > 0.001f)
        {
            _lastFaeAuraRadius = radius;
            float diameter = radius * 2.0f;
            _faeAuraRing.Scale = new Vector3(diameter, 1.0f, diameter);
        }

        float boost = state.IsSanctuaryDrainPaused ? 1.0f : 0.0f;
        if (MathF.Abs(boost - _lastFaeAuraBoost) > 0.001f)
        {
            _lastFaeAuraBoost = boost;
            _faeAuraMaterial.SetShaderParameter(ParamSanctuaryBoost, boost);
        }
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
        Texture2D? tex = LoadOptionalTextureIfExists(path);
        if (tex == null)
        {
            GD.PushWarning($"HeroController: Could not load {label} sprite at '{path}'.");
        }

        return tex;
    }
}
