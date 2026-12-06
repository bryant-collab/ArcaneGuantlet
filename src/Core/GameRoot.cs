using System;
using System.Collections.Generic;
using ArcaneGuantlet.Combat;
using ArcaneGuantlet.Entities;
using Godot;

namespace ArcaneGuantlet.Core;

/// <summary>
/// Root scene controller for Arcane Gauntlet.
/// Hosts the 2.5D dungeon arena, shared camera, hero controllers (slots 0..3),
/// projectile &amp; impact VFX presentation, local input gatherer,
/// and fixed-timestep 60 Hz deterministic simulation.
/// </summary>
public partial class GameRoot : Node3D
{
    public const ulong DefaultSimulationSeed = 1337UL;
    public const int LocalPlayerSlot = 0;
    public const double MaxFrameDelta = 0.25;
    public const int MaxTicksPerFrame = 8;

    private const double FixedDeltaDouble = 1.0 / GameSimulation.TickRate;
    private const float ProjectileBaseHeightY = 0.96f;

    public BaseArena? Arena { get; private set; }
    public SharedCamera? Camera { get; private set; }
    public GameSimulation? Simulation { get; private set; }
    public InputGatherer? InputGatherer { get; private set; }
    public EnemyVisualController? EnemyVisuals { get; private set; }
    public IReadOnlyList<HeroController?> HeroControllers => _heroControllers;
    public HeroController? LocalHeroController => _heroControllers[LocalPlayerSlot];

    private readonly HeroController?[] _heroControllers = new HeroController?[GameSimulation.MaxPlayers];
    private readonly PlayerInput[] _tickInputs = new PlayerInput[GameSimulation.MaxPlayers];
    private readonly List<Vector3> _livingHeroPositions = new(GameSimulation.MaxPlayers);

    private Node3D? _projectileContainer;
    private Node3D? _turretContainer;
    private Node3D? _pickupContainer;
    private Node3D? _vfxContainer;
    private readonly Dictionary<uint, ProjectileVisualEntry> _projectileVisuals = new(64);
    private readonly Dictionary<ProjectileKind, ProjectileVisualPart[]> _projectilePartCache = new();
    private readonly HashSet<uint> _activeProjectileIds = new(64);
    private readonly List<uint> _staleProjectileIds = new(32);

    private readonly Dictionary<uint, TurretVisualEntry> _turretVisuals = new(8);
    private readonly HashSet<uint> _activeTurretIds = new(8);
    private readonly List<uint> _staleTurretIds = new(8);

    private readonly Dictionary<uint, PickupVisualEntry> _pickupVisuals = new(32);
    private readonly HashSet<uint> _activePickupIds = new(32);
    private readonly List<uint> _stalePickupIds = new(16);

    private readonly List<ImpactPuff> _activeImpactPuffs = new(32);
    private readonly List<PotionBurstRing> _activePotionRings = new(8);
    private SphereMesh? _impactPuffMesh;
    private TorusMesh? _potionRingMesh;
    private CylinderMesh? _turretPedestalMesh;
    private StandardMaterial3D? _turretPedestalMaterial;

    private Texture2D? _impTurretTexture;
    private Texture2D? _soulVialTexture;
    private Texture2D? _goldHoardTexture;
    private Texture2D? _foodTexture;

    private double _simAccumulator;
    private bool _allHeroesDebugActive;
    private bool _prevKey1;
    private bool _prevKey2;
    private bool _prevKey3;
    private bool _prevKey4;
    private bool _prevKeyF5;
    private bool _prevKeyF6;
    private bool _prevKeyF7;
    private bool _prevKeyF8;
    private bool _prevKeyF9;
    private bool _prevKeyF10;

    private readonly record struct ProjectileVisualPart(
        Mesh Mesh,
        StandardMaterial3D Material,
        Vector3 Position,
        Vector3 Rotation,
        Vector3 Scale);

    private sealed class ProjectileVisualEntry
    {
        public required Node3D Root { get; init; }
        public required ProjectileKind Kind { get; init; }
        public float SpinPhase { get; set; }
    }

    private sealed class ImpactPuff
    {
        public required MeshInstance3D Mesh { get; init; }
        public required StandardMaterial3D Material { get; init; }
        public Color BaseColor { get; init; }
        public float Elapsed { get; set; }
        public float Duration { get; init; }
        public float StartScale { get; init; }
        public float EndScale { get; init; }
    }

    private sealed class TurretVisualEntry
    {
        public required Node3D Root { get; init; }
        public required BillboardActor Actor { get; init; }
        public float BobTime { get; set; }
    }

    private sealed class PickupVisualEntry
    {
        public required BillboardActor Actor { get; init; }
        public float BobTime { get; set; }
    }

    private sealed class PotionBurstRing
    {
        public required MeshInstance3D Mesh { get; init; }
        public required StandardMaterial3D Material { get; init; }
        public Color BaseColor { get; init; }
        public float Elapsed { get; set; }
        public float Duration { get; init; }
        public float StartScale { get; init; }
        public float EndScale { get; init; }
    }

    public override void _Ready()
    {
        Arena = new BaseArena { Name = "BaseArena" };
        AddChild(Arena);

        _projectileContainer = new Node3D { Name = "Projectiles" };
        AddChild(_projectileContainer);

        _turretContainer = new Node3D { Name = "ImpTurrets" };
        AddChild(_turretContainer);

        _pickupContainer = new Node3D { Name = "FloorPickups" };
        AddChild(_pickupContainer);

        EnemyVisuals = new EnemyVisualController { Name = "EnemyVisuals" };
        AddChild(EnemyVisuals);

        _vfxContainer = new Node3D { Name = "CombatVfx" };
        AddChild(_vfxContainer);

        _impTurretTexture = ResourceLoader.Load<Texture2D>("res://assets/sprites/heroes/malachar_imp.png");
        _soulVialTexture = ResourceLoader.Load<Texture2D>("res://assets/sprites/items/soul_vial.png");
        _goldHoardTexture = ResourceLoader.Load<Texture2D>("res://assets/sprites/items/gold_hoard.png");
        _foodTexture = ResourceLoader.Load<Texture2D>("res://assets/sprites/items/roast_haunch.png");

        Simulation = new GameSimulation(DefaultSimulationSeed, Arena.PlayableBounds);
        SimHeroState p1State = Simulation.SpawnHero(
            LocalPlayerSlot,
            new Vector2(-4.2f, 0.8f),
            HeroClass.Grokk);

        for (int slot = 0; slot < GameSimulation.MaxPlayers; slot++)
        {
            HeroClass initialClass = slot == LocalPlayerSlot ? p1State.HeroClass : (HeroClass)slot;
            var controller = new HeroController();
            AddChild(controller);
            controller.Initialize(slot, initialClass);
            controller.Visible = Simulation.Heroes[slot].IsActive;
            _heroControllers[slot] = controller;
        }

        _heroControllers[LocalPlayerSlot]?.SyncFromSimulation(p1State, alpha: 1.0f, delta: 0.0f);

        InputGatherer = new InputGatherer();

        Camera = new SharedCamera
        {
            Name = "SharedCamera",
            RoomBounds = Arena.PlayableBounds,
            Current = true,
        };
        AddChild(Camera);

        _livingHeroPositions.Clear();
        _livingHeroPositions.Add(new Vector3(p1State.Position.X, 0.0f, p1State.Position.Y));
        Camera.SetFollowTargets(_livingHeroPositions);
        Camera.SnapToTarget();
    }

    public override void _Process(double delta)
    {
        if (Simulation == null || InputGatherer == null || Camera == null)
        {
            return;
        }

        HandleDebugHotkeys();
        InputGatherer.PollFrameInputs(GetViewport());

        double clampedDelta = Math.Clamp(delta, 0.0, MaxFrameDelta);
        _simAccumulator += clampedDelta;

        int ticksRun = 0;
        while (_simAccumulator >= FixedDeltaDouble && ticksRun < MaxTicksPerFrame)
        {
            Array.Clear(_tickInputs, 0, _tickInputs.Length);

            SimHeroState localHero = Simulation.Heroes[LocalPlayerSlot];
            if (localHero.IsActive && localHero.IsAlive)
            {
                Vector3 heroWorldPos = new(localHero.Position.X, 0.0f, localHero.Position.Y);
                _tickInputs[LocalPlayerSlot] = InputGatherer.SampleForTick(
                    Camera,
                    heroWorldPos,
                    consumeLatchedEdges: true);
            }

            Simulation.Step(_tickInputs);
            ConsumeSimulationEvents();

            _simAccumulator -= FixedDeltaDouble;
            ticksRun++;
        }

        if (ticksRun == MaxTicksPerFrame && _simAccumulator >= FixedDeltaDouble)
        {
            _simAccumulator %= FixedDeltaDouble;
        }

        float alpha = Mathf.Clamp((float)(_simAccumulator / FixedDeltaDouble), 0.0f, 1.0f);
        float dt = (float)clampedDelta;

        _livingHeroPositions.Clear();
        for (int i = 0; i < Simulation.Heroes.Count; i++)
        {
            SimHeroState slotHero = Simulation.Heroes[i];
            HeroController? controller = _heroControllers[i];
            controller?.SyncFromSimulation(slotHero, alpha, dt);

            if (slotHero.IsActive && slotHero.IsAlive)
            {
                Vector2 interpPos = slotHero.PrevPosition.Lerp(slotHero.Position, alpha);
                _livingHeroPositions.Add(new Vector3(interpPos.X, 0.0f, interpPos.Y));
            }
        }

        EnemyVisuals?.SyncFromSimulation(Simulation, alpha, dt);
        SyncProjectileVisuals(alpha, dt);
        SyncImpTurretVisuals(dt);
        SyncFloorPickupVisuals(dt);
        UpdateImpactPuffs(dt);
        UpdatePotionBurstRings(dt);

        if (_livingHeroPositions.Count > 0)
        {
            Camera.SetFollowTargets(_livingHeroPositions);
        }
    }

    private void HandleDebugHotkeys()
    {
        if (Simulation == null)
        {
            return;
        }

        bool key1 = Input.IsKeyPressed(Key.Key1);
        bool key2 = Input.IsKeyPressed(Key.Key2);
        bool key3 = Input.IsKeyPressed(Key.Key3);
        bool key4 = Input.IsKeyPressed(Key.Key4);
        bool keyF5 = Input.IsKeyPressed(Key.F5);
        bool keyF6 = Input.IsKeyPressed(Key.F6);
        bool keyF7 = Input.IsKeyPressed(Key.F7);
        bool keyF8 = Input.IsKeyPressed(Key.F8);
        bool keyF9 = Input.IsKeyPressed(Key.F9);
        bool keyF10 = Input.IsKeyPressed(Key.F10);

        if (key1 && !_prevKey1)
        {
            Simulation.SetHeroClass(LocalPlayerSlot, HeroClass.Grokk);
        }
        else if (key2 && !_prevKey2)
        {
            Simulation.SetHeroClass(LocalPlayerSlot, HeroClass.Vesper);
        }
        else if (key3 && !_prevKey3)
        {
            Simulation.SetHeroClass(LocalPlayerSlot, HeroClass.Malachar);
        }
        else if (key4 && !_prevKey4)
        {
            Simulation.SetHeroClass(LocalPlayerSlot, HeroClass.Nyx);
        }

        if (keyF5 && !_prevKeyF5)
        {
            ToggleAllHeroesDebug();
        }

        if (keyF6 && !_prevKeyF6)
        {
            SpawnDebugPickupCluster();
        }

        if (keyF7 && !_prevKeyF7)
        {
            Simulation.GrantPotion(LocalPlayerSlot, 1);
        }

        if (keyF8 && !_prevKeyF8)
        {
            SpawnDebugGeneratorWave();
        }

        if (keyF9 && !_prevKeyF9)
        {
            SpawnDebugExtraEnemiesWave();
        }

        if (keyF10 && !_prevKeyF10)
        {
            SpawnDebugBoneDragonBoss();
        }

        _prevKey1 = key1;
        _prevKey2 = key2;
        _prevKey3 = key3;
        _prevKey4 = key4;
        _prevKeyF5 = keyF5;
        _prevKeyF6 = keyF6;
        _prevKeyF7 = keyF7;
        _prevKeyF8 = keyF8;
        _prevKeyF9 = keyF9;
        _prevKeyF10 = keyF10;
    }

    private void SpawnDebugPickupCluster()
    {
        if (Simulation == null)
        {
            return;
        }

        SimHeroState localHero = Simulation.Heroes[LocalPlayerSlot];
        Vector2 anchor = localHero.IsActive ? localHero.Position : Vector2.Zero;
        Vector2 forward = localHero.AimDirection.LengthSquared() > 0.001f
            ? localHero.AimDirection.Normalized()
            : Vector2.Right;
        Vector2 side = new(-forward.Y, forward.X);

        Vector2 clusterCenter = anchor + forward * 3.4f;
        Simulation.SpawnFloorPickup(FloorPickupKind.SoulVial, clusterCenter, value: 1);
        Simulation.SpawnFloorPickup(FloorPickupKind.GoldHoard, clusterCenter + side * 2.2f, value: 100);
        Simulation.SpawnFloorPickup(FloorPickupKind.Food, clusterCenter - side * 2.2f, value: PotionConstants.BaseFoodHeal);
    }

    private void SpawnDebugGeneratorWave()
    {
        if (Simulation == null)
        {
            return;
        }

        // Spawn all 6 core generators with a Tier 3/2/1 mix around the arena for immediate testing.
        Simulation.SpawnGenerator(GeneratorKind.BonePile, tier: 1, new Vector2(4.6f, -4.0f));
        Simulation.SpawnGenerator(GeneratorKind.HauntedCrypt, tier: 2, new Vector2(6.2f, -0.8f));
        Simulation.SpawnGenerator(GeneratorKind.HellPortal, tier: 3, new Vector2(5.0f, 3.6f));
        Simulation.SpawnGenerator(GeneratorKind.GoblinHut, tier: 2, new Vector2(-5.4f, -4.2f));
        Simulation.SpawnGenerator(GeneratorKind.RitualCircle, tier: 1, new Vector2(0.0f, -4.6f));
        Simulation.SpawnGenerator(GeneratorKind.BlackObelisk, tier: 3, new Vector2(0.2f, 4.4f));
    }

    private void SpawnDebugExtraEnemiesWave()
    {
        if (Simulation == null)
        {
            return;
        }

        // Spawn all 5 generator-less extra enemies around the arena for immediate testing.
        Simulation.SpawnEnemy(EnemyKind.KoboldPickpocket, tier: 1, new Vector2(5.2f, -3.4f));
        Simulation.SpawnEnemy(EnemyKind.BloodLeech, tier: 1, new Vector2(4.6f, 2.8f));
        Simulation.SpawnEnemy(EnemyKind.CursedHex, tier: 1, new Vector2(0.6f, -3.8f));
        Simulation.SpawnEnemy(EnemyKind.CultArchmage, tier: 1, new Vector2(6.0f, 0.0f));
        Simulation.SpawnEnemy(EnemyKind.CorrosiveSlime, tier: 1, new Vector2(0.0f, 3.6f));
    }

    private void SpawnDebugBoneDragonBoss()
    {
        if (Simulation == null)
        {
            return;
        }

        Simulation.SpawnEnemy(EnemyKind.BoneDragon, tier: 1, new Vector2(5.2f, 0.0f));
    }

    private void ToggleAllHeroesDebug()
    {
        if (Simulation == null)
        {
            return;
        }

        _allHeroesDebugActive = !_allHeroesDebugActive;
        if (_allHeroesDebugActive)
        {
            Vector2[] spawnPositions =
            [
                new Vector2(-4.2f, 0.8f),
                new Vector2(-1.6f, -1.6f),
                new Vector2(1.6f, -1.6f),
                new Vector2(4.2f, 0.8f),
            ];

            if (!Simulation.Heroes[LocalPlayerSlot].IsActive)
            {
                Simulation.SpawnHero(LocalPlayerSlot, spawnPositions[LocalPlayerSlot], HeroClass.Grokk);
            }

            HeroClass localClass = Simulation.Heroes[LocalPlayerSlot].HeroClass;
            int nextSlot = 1;
            for (int c = 0; c < GameSimulation.MaxPlayers && nextSlot < GameSimulation.MaxPlayers; c++)
            {
                HeroClass candidate = (HeroClass)c;
                if (candidate == localClass)
                {
                    continue;
                }

                Simulation.SpawnHero(nextSlot, spawnPositions[nextSlot], candidate);
                nextSlot++;
            }
        }
        else
        {
            for (int slot = 1; slot < GameSimulation.MaxPlayers; slot++)
            {
                Simulation.DespawnHero(slot);
            }
        }
    }

    private void ConsumeSimulationEvents()
    {
        if (Simulation == null)
        {
            return;
        }

        IReadOnlyList<SimEvent> events = Simulation.Events;
        for (int i = 0; i < events.Count; i++)
        {
            SimEvent ev = events[i];
            switch (ev.Kind)
            {
                case SimEventKind.HeroDamaged:
                    if (ev.TargetSlot >= 0 && ev.TargetSlot < _heroControllers.Length)
                    {
                        _heroControllers[ev.TargetSlot]?.TriggerHitFlash();
                    }

                    SpawnImpactPuff(ev.Position, GetHeroImpactColor(ev.HeroClass), 0.24f, 0.80f);
                    break;

                case SimEventKind.ProjectileImpacted:
                    if (ev.ImpactReason == ProjectileImpactReason.Wall
                        || ev.ImpactReason == ProjectileImpactReason.TargetHit
                        || ev.ImpactReason == ProjectileImpactReason.GroundImpact)
                    {
                        SpawnImpactPuff(ev.Position, GetProjectileImpactColor(ev.ProjectileKind), 0.18f, 0.65f);
                    }

                    break;

                case SimEventKind.PotionTriggered:
                {
                    bool isShotVial = ev.TargetSlot != 0;
                    SpawnPotionBurstRing(ev.Position, GetPotionBurstColor(ev.HeroClass), isShotVial);
                    Camera?.AddShake(isShotVial ? 0.16f : 0.28f);
                    break;
                }

                case SimEventKind.StoneFormHit:
                    if (ev.TargetSlot >= 0 && ev.TargetSlot < _heroControllers.Length)
                    {
                        _heroControllers[ev.TargetSlot]?.TriggerStoneFormHitEffect();
                    }

                    break;

                case SimEventKind.PickupCollected:
                    SpawnImpactPuff(ev.Position, GetPickupCollectColor((FloorPickupKind)ev.SourceSlot), 0.20f, 0.72f);
                    break;

                case SimEventKind.EnemyDamaged:
                case SimEventKind.EnemyKilled:
                case SimEventKind.EnemyVanished:
                case SimEventKind.GeneratorDamaged:
                case SimEventKind.GeneratorTierDown:
                case SimEventKind.GeneratorDestroyed:
                case SimEventKind.BombExploded:
                    EnemyVisuals?.HandleSimulationEvent(ev);
                    if (ev.Kind == SimEventKind.BombExploded || ev.Kind == SimEventKind.GeneratorTierDown)
                    {
                        Camera?.AddShake(0.14f);
                    }
                    else if (ev.Kind == SimEventKind.GeneratorDestroyed
                        || (ev.Kind == SimEventKind.EnemyKilled
                            && (ev.EnemyKind == EnemyKind.Reaper || ev.EnemyKind == EnemyKind.BoneDragon)))
                    {
                        Camera?.AddShake(ev.EnemyKind == EnemyKind.BoneDragon ? 0.36f : 0.24f);
                    }

                    break;
            }
        }
    }

    private void SyncProjectileVisuals(float alpha, float delta)
    {
        if (Simulation == null || _projectileContainer == null)
        {
            return;
        }

        _activeProjectileIds.Clear();
        IReadOnlyList<SimProjectile> projectiles = Simulation.Projectiles.Projectiles;

        for (int i = 0; i < projectiles.Count; i++)
        {
            SimProjectile proj = projectiles[i];
            if (!proj.IsActive)
            {
                continue;
            }

            _activeProjectileIds.Add(proj.Id);

            if (!_projectileVisuals.TryGetValue(proj.Id, out ProjectileVisualEntry? entry))
            {
                Node3D visualRoot = CreateProjectileVisual(proj.Kind);
                _projectileContainer.AddChild(visualRoot);
                entry = new ProjectileVisualEntry
                {
                    Root = visualRoot,
                    Kind = proj.Kind,
                };
                _projectileVisuals[proj.Id] = entry;
            }

            Vector2 interpPos = proj.PrevPosition.Lerp(proj.Position, alpha);
            float interpHeight = Mathf.Lerp(proj.PrevHeight, proj.Height, alpha);
            float baseY = proj.IsLobbed ? 0.26f : ProjectileBaseHeightY;
            entry.Root.Position = new Vector3(interpPos.X, baseY + interpHeight, interpPos.Y);

            if (proj.Velocity.LengthSquared() > 0.0001f)
            {
                float yaw = Mathf.Atan2(-proj.Velocity.Y, proj.Velocity.X);
                if (proj.Kind == ProjectileKind.StoneShard || proj.Kind == ProjectileKind.GoblinBomb)
                {
                    entry.SpinPhase = (entry.SpinPhase + delta * 14.0f) % Mathf.Tau;
                    entry.Root.Rotation = new Vector3(entry.SpinPhase * 0.6f, yaw, entry.SpinPhase);
                }
                else if (proj.Kind == ProjectileKind.EnemyHexBolt)
                {
                    entry.SpinPhase = (entry.SpinPhase + delta * 10.0f) % Mathf.Tau;
                    float pulse = 1.0f + 0.14f * MathF.Sin(entry.SpinPhase);
                    entry.Root.Scale = Vector3.One * pulse;
                    entry.Root.Rotation = new Vector3(0.0f, yaw, entry.SpinPhase);
                }
                else
                {
                    entry.Root.Rotation = new Vector3(0.0f, yaw, 0.0f);
                }
            }
        }

        _staleProjectileIds.Clear();
        foreach (uint id in _projectileVisuals.Keys)
        {
            if (!_activeProjectileIds.Contains(id))
            {
                _staleProjectileIds.Add(id);
            }
        }

        for (int i = 0; i < _staleProjectileIds.Count; i++)
        {
            uint staleId = _staleProjectileIds[i];
            if (_projectileVisuals.TryGetValue(staleId, out ProjectileVisualEntry? entry))
            {
                entry.Root.QueueFree();
                _projectileVisuals.Remove(staleId);
            }
        }
    }

    private void SpawnImpactPuff(Vector2 position, Color color, float startScale, float endScale)
    {
        if (_vfxContainer == null)
        {
            return;
        }

        _impactPuffMesh ??= new SphereMesh
        {
            Radius = 0.45f,
            Height = 0.90f,
            RadialSegments = 10,
            Rings = 6,
        };

        var mat = new StandardMaterial3D
        {
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = color,
            RenderPriority = 4,
        };

        var meshInstance = new MeshInstance3D
        {
            Name = "ImpactPuff",
            Mesh = _impactPuffMesh,
            MaterialOverride = mat,
            Position = new Vector3(position.X, ProjectileBaseHeightY, position.Y),
            Scale = Vector3.One * startScale,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _vfxContainer.AddChild(meshInstance);

        _activeImpactPuffs.Add(new ImpactPuff
        {
            Mesh = meshInstance,
            Material = mat,
            BaseColor = color,
            Elapsed = 0.0f,
            Duration = 0.18f,
            StartScale = startScale,
            EndScale = endScale,
        });
    }

    private void SyncImpTurretVisuals(float delta)
    {
        if (Simulation == null || _turretContainer == null)
        {
            return;
        }

        _activeTurretIds.Clear();
        IReadOnlyList<SimImpTurret> turrets = Simulation.Potions.ImpTurrets;

        for (int i = 0; i < turrets.Count; i++)
        {
            SimImpTurret turret = turrets[i];
            if (!turret.IsActive)
            {
                continue;
            }

            _activeTurretIds.Add(turret.Id);

            if (!_turretVisuals.TryGetValue(turret.Id, out TurretVisualEntry? entry))
            {
                entry = CreateImpTurretVisual(turret);
                _turretContainer.AddChild(entry.Root);
                _turretVisuals[turret.Id] = entry;
            }

            entry.Root.Position = new Vector3(turret.Position.X, 0.0f, turret.Position.Y);
            entry.BobTime = (entry.BobTime + MathF.Max(0.0f, delta) * 4.2f) % Mathf.Tau;
            entry.Actor.UpdateWalkAnimation(entry.BobTime, isMoving: false, delta);
            entry.Actor.SetFacingFromX(turret.FacingDirection.X);
        }

        _staleTurretIds.Clear();
        foreach (uint id in _turretVisuals.Keys)
        {
            if (!_activeTurretIds.Contains(id))
            {
                _staleTurretIds.Add(id);
            }
        }

        for (int i = 0; i < _staleTurretIds.Count; i++)
        {
            uint staleId = _staleTurretIds[i];
            if (_turretVisuals.TryGetValue(staleId, out TurretVisualEntry? entry))
            {
                entry.Root.QueueFree();
                _turretVisuals.Remove(staleId);
            }
        }
    }

    private TurretVisualEntry CreateImpTurretVisual(SimImpTurret turret)
    {
        var root = new Node3D
        {
            Name = $"ImpTurret_{turret.Id}",
            Position = new Vector3(turret.Position.X, 0.0f, turret.Position.Y),
        };

        _turretPedestalMesh ??= new CylinderMesh
        {
            TopRadius = 0.56f,
            BottomRadius = 0.64f,
            Height = 0.08f,
            RadialSegments = 16,
        };

        _turretPedestalMaterial ??= new StandardMaterial3D
        {
            AlbedoColor = new Color(0.96f, 0.56f, 0.14f, 0.85f),
            EmissionEnabled = true,
            Emission = new Color(1.00f, 0.52f, 0.10f),
            EmissionEnergyMultiplier = 1.85f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            Roughness = 0.45f,
        };

        root.AddChild(new MeshInstance3D
        {
            Name = "AmberPedestal",
            Mesh = _turretPedestalMesh,
            MaterialOverride = _turretPedestalMaterial,
            Position = new Vector3(0.0f, 0.04f, 0.0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });

        var actor = new BillboardActor
        {
            Name = "ImpTurretBillboard",
            Position = new Vector3(0.0f, 0.08f, 0.0f),
        };
        root.AddChild(actor);
        actor.Initialize(
            texture: _impTurretTexture,
            heightUnits: 1.15f,
            shadowRadius: 0.45f,
            playerRingColor: new Color(1.00f, 0.64f, 0.16f, 0.88f));

        return new TurretVisualEntry
        {
            Root = root,
            Actor = actor,
        };
    }

    private void SyncFloorPickupVisuals(float delta)
    {
        if (Simulation == null || _pickupContainer == null)
        {
            return;
        }

        _activePickupIds.Clear();
        IReadOnlyList<SimFloorPickup> pickups = Simulation.Potions.FloorPickups;

        for (int i = 0; i < pickups.Count; i++)
        {
            SimFloorPickup pickup = pickups[i];
            if (!pickup.IsActive)
            {
                continue;
            }

            _activePickupIds.Add(pickup.Id);

            if (!_pickupVisuals.TryGetValue(pickup.Id, out PickupVisualEntry? entry))
            {
                var actor = new BillboardActor
                {
                    Name = $"Pickup_{pickup.Kind}_{pickup.Id}",
                    Position = new Vector3(pickup.Position.X, 0.0f, pickup.Position.Y),
                };
                _pickupContainer.AddChild(actor);

                (Texture2D? tex, float height, float shadowRadius, Color? ringColor) = pickup.Kind switch
                {
                    FloorPickupKind.SoulVial => (_soulVialTexture, 0.96f, 0.34f, (Color?)new Color(0.66f, 0.34f, 1.00f, 0.68f)),
                    FloorPickupKind.GoldHoard => (_goldHoardTexture, 0.92f, 0.38f, (Color?)new Color(1.00f, 0.84f, 0.22f, 0.68f)),
                    FloorPickupKind.Food => (_foodTexture, 0.94f, 0.36f, null),
                    _ => (_goldHoardTexture, 0.92f, 0.36f, null),
                };

                actor.Initialize(tex, height, shadowRadius, ringColor);
                entry = new PickupVisualEntry
                {
                    Actor = actor,
                    BobTime = (pickup.Id * 0.85f) % Mathf.Tau,
                };
                _pickupVisuals[pickup.Id] = entry;
            }

            entry.Actor.Position = new Vector3(pickup.Position.X, 0.0f, pickup.Position.Y);
            entry.BobTime = (entry.BobTime + MathF.Max(0.0f, delta) * 3.0f) % Mathf.Tau;
            entry.Actor.UpdateWalkAnimation(entry.BobTime, isMoving: false, delta);
        }

        _stalePickupIds.Clear();
        foreach (uint id in _pickupVisuals.Keys)
        {
            if (!_activePickupIds.Contains(id))
            {
                _stalePickupIds.Add(id);
            }
        }

        for (int i = 0; i < _stalePickupIds.Count; i++)
        {
            uint staleId = _stalePickupIds[i];
            if (_pickupVisuals.TryGetValue(staleId, out PickupVisualEntry? entry))
            {
                entry.Actor.QueueFree();
                _pickupVisuals.Remove(staleId);
            }
        }
    }

    private void SpawnPotionBurstRing(Vector2 position, Color color, bool isShotVial)
    {
        if (_vfxContainer == null)
        {
            return;
        }

        _potionRingMesh ??= new TorusMesh
        {
            InnerRadius = 0.82f,
            OuterRadius = 1.0f,
            Rings = 28,
            RingSegments = 8,
        };

        var mat = new StandardMaterial3D
        {
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = color,
            EmissionEnabled = true,
            Emission = new Color(color.R, color.G, color.B),
            EmissionEnergyMultiplier = isShotVial ? 1.6f : 2.3f,
            RenderPriority = 5,
        };

        float startScale = 0.7f;
        float endScale = isShotVial ? 8.5f : 14.0f;

        var meshInstance = new MeshInstance3D
        {
            Name = "PotionBurstRing",
            Mesh = _potionRingMesh,
            MaterialOverride = mat,
            Position = new Vector3(position.X, 0.16f, position.Y),
            Scale = new Vector3(startScale, 0.18f, startScale),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _vfxContainer.AddChild(meshInstance);

        _activePotionRings.Add(new PotionBurstRing
        {
            Mesh = meshInstance,
            Material = mat,
            BaseColor = color,
            Elapsed = 0.0f,
            Duration = isShotVial ? 0.36f : 0.48f,
            StartScale = startScale,
            EndScale = endScale,
        });
    }

    private void UpdatePotionBurstRings(float delta)
    {
        for (int i = _activePotionRings.Count - 1; i >= 0; i--)
        {
            PotionBurstRing ring = _activePotionRings[i];
            ring.Elapsed += delta;
            float t = Mathf.Clamp(ring.Elapsed / ring.Duration, 0.0f, 1.0f);
            if (t >= 1.0f)
            {
                ring.Mesh.QueueFree();
                _activePotionRings.RemoveAt(i);
                continue;
            }

            float easeOut = 1.0f - (1.0f - t) * (1.0f - t);
            float scale = Mathf.Lerp(ring.StartScale, ring.EndScale, easeOut);
            ring.Mesh.Scale = new Vector3(scale, 0.18f, scale);

            Color c = ring.BaseColor;
            ring.Material.AlbedoColor = new Color(c.R, c.G, c.B, c.A * (1.0f - t));
        }
    }

    private void UpdateImpactPuffs(float delta)
    {
        for (int i = _activeImpactPuffs.Count - 1; i >= 0; i--)
        {
            ImpactPuff puff = _activeImpactPuffs[i];
            puff.Elapsed += delta;
            float t = Mathf.Clamp(puff.Elapsed / puff.Duration, 0.0f, 1.0f);
            if (t >= 1.0f)
            {
                puff.Mesh.QueueFree();
                _activeImpactPuffs.RemoveAt(i);
                continue;
            }

            float scale = Mathf.Lerp(puff.StartScale, puff.EndScale, t);
            puff.Mesh.Scale = Vector3.One * scale;
            Color c = puff.BaseColor;
            puff.Material.AlbedoColor = new Color(c.R, c.G, c.B, c.A * (1.0f - t));
        }
    }

    private Node3D CreateProjectileVisual(ProjectileKind kind)
    {
        var root = new Node3D { Name = $"Proj_{kind}" };
        ProjectileVisualPart[] parts = GetOrCreateProjectileParts(kind);
        for (int i = 0; i < parts.Length; i++)
        {
            ProjectileVisualPart part = parts[i];
            root.AddChild(new MeshInstance3D
            {
                Mesh = part.Mesh,
                MaterialOverride = part.Material,
                Position = part.Position,
                Rotation = part.Rotation,
                Scale = part.Scale,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
        }

        return root;
    }

    private ProjectileVisualPart[] GetOrCreateProjectileParts(ProjectileKind kind)
    {
        if (_projectilePartCache.TryGetValue(kind, out ProjectileVisualPart[]? cached))
        {
            return cached;
        }

        ProjectileVisualPart[] parts = kind switch
        {
            ProjectileKind.TuskSpear =>
            [
                // Elongated dark-wood shaft + bright ivory/iron tusk-spear tip.
                new ProjectileVisualPart(
                    new CylinderMesh
                    {
                        TopRadius = 0.055f,
                        BottomRadius = 0.048f,
                        Height = 0.92f,
                        RadialSegments = 8,
                    },
                    CreateProjectileMaterial(
                        new Color(0.42f, 0.25f, 0.14f),
                        new Color(0.24f, 0.10f, 0.05f),
                        0.4f),
                    new Vector3(-0.12f, 0.0f, 0.0f),
                    new Vector3(0.0f, 0.0f, -Mathf.Pi * 0.5f),
                    Vector3.One),
                new ProjectileVisualPart(
                    new CylinderMesh
                    {
                        TopRadius = 0.0f,
                        BottomRadius = 0.11f,
                        Height = 0.42f,
                        RadialSegments = 6,
                    },
                    CreateProjectileMaterial(
                        new Color(0.92f, 0.88f, 0.78f),
                        new Color(0.95f, 0.36f, 0.18f),
                        0.75f),
                    new Vector3(0.48f, 0.0f, 0.0f),
                    new Vector3(0.0f, 0.0f, -Mathf.Pi * 0.5f),
                    Vector3.One),
            ],

            ProjectileKind.StoneShard =>
            [
                // Jagged blue-grey faceted stone chunk with icy arcane edge glow.
                new ProjectileVisualPart(
                    new PrismMesh
                    {
                        Size = new Vector3(0.56f, 0.30f, 0.34f),
                    },
                    CreateProjectileMaterial(
                        new Color(0.54f, 0.62f, 0.72f),
                        new Color(0.32f, 0.64f, 0.98f),
                        0.85f),
                    Vector3.Zero,
                    Vector3.Zero,
                    Vector3.One),
            ],

            ProjectileKind.ImpFireBolt or ProjectileKind.ImpTurretBolt =>
            [
                // Glowing sulfur-orange imp-fire core with trailing flame cone.
                new ProjectileVisualPart(
                    new SphereMesh
                    {
                        Radius = 0.21f,
                        Height = 0.42f,
                        RadialSegments = 10,
                        Rings = 6,
                    },
                    CreateProjectileMaterial(
                        new Color(1.00f, 0.78f, 0.22f),
                        new Color(1.00f, 0.46f, 0.08f),
                        2.1f),
                    Vector3.Zero,
                    Vector3.Zero,
                    Vector3.One),
                new ProjectileVisualPart(
                    new CylinderMesh
                    {
                        TopRadius = 0.16f,
                        BottomRadius = 0.0f,
                        Height = 0.50f,
                        RadialSegments = 8,
                    },
                    CreateProjectileMaterial(
                        new Color(1.00f, 0.38f, 0.08f, 0.82f),
                        new Color(1.00f, 0.32f, 0.05f),
                        1.6f,
                        transparent: true),
                    new Vector3(-0.30f, 0.0f, 0.0f),
                    new Vector3(0.0f, 0.0f, -Mathf.Pi * 0.5f),
                    Vector3.One),
            ],

            ProjectileKind.PoisonedDagger =>
            [
                // Fast sleek shadow-steel blade with bright toxic venom-green tip.
                new ProjectileVisualPart(
                    new BoxMesh
                    {
                        Size = new Vector3(0.20f, 0.07f, 0.22f),
                    },
                    CreateProjectileMaterial(
                        new Color(0.18f, 0.20f, 0.24f),
                        new Color(0.10f, 0.35f, 0.16f),
                        0.5f),
                    new Vector3(-0.18f, 0.0f, 0.0f),
                    Vector3.Zero,
                    Vector3.One),
                new ProjectileVisualPart(
                    new CylinderMesh
                    {
                        TopRadius = 0.0f,
                        BottomRadius = 0.09f,
                        Height = 0.58f,
                        RadialSegments = 4,
                    },
                    CreateProjectileMaterial(
                        new Color(0.32f, 0.96f, 0.42f),
                        new Color(0.22f, 1.00f, 0.34f),
                        1.7f),
                    new Vector3(0.18f, 0.0f, 0.0f),
                    new Vector3(0.0f, 0.0f, -Mathf.Pi * 0.5f),
                    new Vector3(1.0f, 1.0f, 0.45f)),
            ],

            ProjectileKind.EnemyFireball =>
            [
                // Charred magma core with glowing fiery ember tail for Hellhound fireballs.
                new ProjectileVisualPart(
                    new SphereMesh
                    {
                        Radius = 0.25f,
                        Height = 0.50f,
                        RadialSegments = 10,
                        Rings = 6,
                    },
                    CreateProjectileMaterial(
                        new Color(1.00f, 0.44f, 0.10f),
                        new Color(1.00f, 0.30f, 0.04f),
                        2.3f),
                    Vector3.Zero,
                    Vector3.Zero,
                    Vector3.One),
                new ProjectileVisualPart(
                    new CylinderMesh
                    {
                        TopRadius = 0.20f,
                        BottomRadius = 0.0f,
                        Height = 0.58f,
                        RadialSegments = 8,
                    },
                    CreateProjectileMaterial(
                        new Color(1.00f, 0.62f, 0.14f, 0.80f),
                        new Color(1.00f, 0.42f, 0.06f),
                        1.7f,
                        transparent: true),
                    new Vector3(-0.34f, 0.0f, 0.0f),
                    new Vector3(0.0f, 0.0f, -Mathf.Pi * 0.5f),
                    Vector3.One),
            ],

            ProjectileKind.GoblinBomb =>
            [
                // Dark cast-iron bomb sphere with glowing fizzing fuse spark.
                new ProjectileVisualPart(
                    new SphereMesh
                    {
                        Radius = 0.26f,
                        Height = 0.52f,
                        RadialSegments = 10,
                        Rings = 6,
                    },
                    CreateProjectileMaterial(
                        new Color(0.18f, 0.18f, 0.22f),
                        new Color(0.28f, 0.14f, 0.06f),
                        0.4f),
                    Vector3.Zero,
                    Vector3.Zero,
                    Vector3.One),
                new ProjectileVisualPart(
                    new SphereMesh
                    {
                        Radius = 0.11f,
                        Height = 0.22f,
                        RadialSegments = 8,
                        Rings = 5,
                    },
                    CreateProjectileMaterial(
                        new Color(1.00f, 0.86f, 0.32f),
                        new Color(1.00f, 0.58f, 0.10f),
                        2.6f),
                    new Vector3(0.0f, 0.28f, 0.0f),
                    Vector3.Zero,
                    Vector3.One),
            ],

            ProjectileKind.EnemyHexBolt =>
            [
                // Violet pulsing arcane hex orb with translucent arcane tail for Cult Archmage.
                new ProjectileVisualPart(
                    new SphereMesh
                    {
                        Radius = 0.24f,
                        Height = 0.48f,
                        RadialSegments = 10,
                        Rings = 6,
                    },
                    CreateProjectileMaterial(
                        new Color(0.76f, 0.34f, 1.00f),
                        new Color(0.68f, 0.22f, 1.00f),
                        2.4f),
                    Vector3.Zero,
                    Vector3.Zero,
                    Vector3.One),
                new ProjectileVisualPart(
                    new CylinderMesh
                    {
                        TopRadius = 0.19f,
                        BottomRadius = 0.0f,
                        Height = 0.60f,
                        RadialSegments = 6,
                    },
                    CreateProjectileMaterial(
                        new Color(0.88f, 0.54f, 1.00f, 0.78f),
                        new Color(0.72f, 0.28f, 1.00f),
                        1.8f,
                        transparent: true),
                    new Vector3(-0.34f, 0.0f, 0.0f),
                    new Vector3(0.0f, 0.0f, -Mathf.Pi * 0.5f),
                    Vector3.One),
            ],

            ProjectileKind.DragonBreath =>
            [
                // Ghostly spectral-green / bone-amber flame orb & cone for Bone Dragon breath volley.
                new ProjectileVisualPart(
                    new SphereMesh
                    {
                        Radius = 0.32f,
                        Height = 0.64f,
                        RadialSegments = 10,
                        Rings = 6,
                    },
                    CreateProjectileMaterial(
                        new Color(0.46f, 0.98f, 0.72f),
                        new Color(0.30f, 0.95f, 0.62f),
                        2.5f),
                    Vector3.Zero,
                    Vector3.Zero,
                    Vector3.One),
                new ProjectileVisualPart(
                    new CylinderMesh
                    {
                        TopRadius = 0.28f,
                        BottomRadius = 0.0f,
                        Height = 0.78f,
                        RadialSegments = 8,
                    },
                    CreateProjectileMaterial(
                        new Color(0.92f, 0.88f, 0.58f, 0.78f),
                        new Color(0.56f, 0.96f, 0.68f),
                        1.85f,
                        transparent: true),
                    new Vector3(-0.42f, 0.0f, 0.0f),
                    new Vector3(0.0f, 0.0f, -Mathf.Pi * 0.5f),
                    Vector3.One),
            ],

            _ =>
            [
                new ProjectileVisualPart(
                    new SphereMesh { Radius = 0.20f, Height = 0.40f },
                    CreateProjectileMaterial(Colors.White, Colors.Orange, 1.2f),
                    Vector3.Zero,
                    Vector3.Zero,
                    Vector3.One),
            ],
        };

        _projectilePartCache[kind] = parts;
        return parts;
    }

    private static StandardMaterial3D CreateProjectileMaterial(
        Color albedo,
        Color emission,
        float emissionEnergy,
        bool transparent = false)
    {
        return new StandardMaterial3D
        {
            AlbedoColor = albedo,
            EmissionEnabled = true,
            Emission = emission,
            EmissionEnergyMultiplier = emissionEnergy,
            Roughness = 0.45f,
            Transparency = transparent
                ? BaseMaterial3D.TransparencyEnum.Alpha
                : BaseMaterial3D.TransparencyEnum.Disabled,
        };
    }

    private static Color GetProjectileImpactColor(ProjectileKind kind)
    {
        return kind switch
        {
            ProjectileKind.TuskSpear => new Color(1.00f, 0.72f, 0.42f, 0.85f),
            ProjectileKind.StoneShard => new Color(0.68f, 0.82f, 0.96f, 0.85f),
            ProjectileKind.ImpFireBolt or ProjectileKind.ImpTurretBolt => new Color(1.00f, 0.54f, 0.16f, 0.90f),
            ProjectileKind.PoisonedDagger => new Color(0.34f, 0.98f, 0.44f, 0.88f),
            ProjectileKind.EnemyFireball => new Color(1.00f, 0.42f, 0.10f, 0.92f),
            ProjectileKind.GoblinBomb => new Color(1.00f, 0.68f, 0.20f, 0.92f),
            ProjectileKind.EnemyHexBolt => new Color(0.76f, 0.36f, 1.00f, 0.92f),
            ProjectileKind.DragonBreath => new Color(0.48f, 0.98f, 0.72f, 0.94f),
            _ => new Color(0.95f, 0.92f, 0.85f, 0.82f),
        };
    }

    private static Color GetHeroImpactColor(HeroClass heroClass)
    {
        // Strict no-gore feedback: stone dust/pebble flash for Vesper, arcane sparks for others.
        return heroClass switch
        {
            HeroClass.Vesper => new Color(0.72f, 0.78f, 0.86f, 0.85f),
            HeroClass.Grokk => new Color(1.00f, 0.68f, 0.42f, 0.82f),
            HeroClass.Malachar => new Color(1.00f, 0.82f, 0.34f, 0.82f),
            HeroClass.Nyx => new Color(0.55f, 0.96f, 0.62f, 0.82f),
            _ => new Color(0.95f, 0.95f, 0.95f, 0.80f),
        };
    }

    private static Color GetPotionBurstColor(HeroClass heroClass)
    {
        return heroClass switch
        {
            HeroClass.Grokk => new Color(1.00f, 0.24f, 0.14f, 0.88f),    // Bloodrage crimson
            HeroClass.Vesper => new Color(0.52f, 0.78f, 1.00f, 0.88f),   // Petrify stone-ice blue
            HeroClass.Malachar => new Color(1.00f, 0.64f, 0.14f, 0.92f), // Summon Pit hellmouth amber
            HeroClass.Nyx => new Color(0.28f, 0.92f, 0.56f, 0.86f),      // Shadowstep emerald-shadow
            _ => new Color(0.82f, 0.64f, 1.00f, 0.85f),
        };
    }

    private static Color GetPickupCollectColor(FloorPickupKind kind)
    {
        return kind switch
        {
            FloorPickupKind.GoldHoard => new Color(1.00f, 0.86f, 0.24f, 0.88f),
            FloorPickupKind.SoulVial => new Color(0.68f, 0.38f, 1.00f, 0.88f),
            FloorPickupKind.Food => new Color(0.38f, 0.96f, 0.48f, 0.86f),
            _ => new Color(0.95f, 0.95f, 0.95f, 0.82f),
        };
    }
}
