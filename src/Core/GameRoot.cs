using System;
using System.Collections.Generic;
using Godot;

namespace ArcaneGuantlet.Core;

/// <summary>
/// Root scene controller for Arcane Gauntlet.
/// Hosts the 2.5D dungeon arena, shared camera, hero billboard actor,
/// local input gatherer, and fixed-timestep 60 Hz deterministic simulation.
/// </summary>
public partial class GameRoot : Node3D
{
    public const string GrokkSpritePath = "res://assets/sprites/heroes/grokk.png";
    public static readonly Color PlayerOneRingColor = new(0.92f, 0.18f, 0.16f, 0.72f);

    public const ulong DefaultSimulationSeed = 1337UL;
    public const int LocalPlayerSlot = 0;
    public const double MaxFrameDelta = 0.25;
    public const int MaxTicksPerFrame = 8;

    private const double FixedDeltaDouble = 1.0 / GameSimulation.TickRate;

    public BaseArena? Arena { get; private set; }
    public SharedCamera? Camera { get; private set; }
    public BillboardActor? HeroActor { get; private set; }
    public GameSimulation? Simulation { get; private set; }
    public InputGatherer? InputGatherer { get; private set; }

    private readonly PlayerInput[] _tickInputs = new PlayerInput[GameSimulation.MaxPlayers];
    private readonly List<Vector3> _livingHeroPositions = new(GameSimulation.MaxPlayers);
    private double _simAccumulator;

    public override void _Ready()
    {
        Arena = new BaseArena { Name = "BaseArena" };
        AddChild(Arena);

        Simulation = new GameSimulation(DefaultSimulationSeed, Arena.PlayableBounds);
        SimHeroState grokkState = Simulation.SpawnHero(
            LocalPlayerSlot,
            new Vector2(-4.2f, 0.8f));

        InputGatherer = new InputGatherer();

        Texture2D? grokkTex = ResourceLoader.Load<Texture2D>(GrokkSpritePath);
        if (grokkTex == null)
        {
            GD.PushWarning($"GameRoot: Could not load hero sprite at '{GrokkSpritePath}'.");
        }

        Vector3 initialHeroPos = new(grokkState.Position.X, 0.0f, grokkState.Position.Y);
        HeroActor = new BillboardActor
        {
            Name = "Grokk",
            Position = initialHeroPos,
        };
        AddChild(HeroActor);
        HeroActor.Initialize(
            texture: grokkTex,
            heightUnits: 2.25f,
            shadowRadius: 0.75f,
            playerRingColor: PlayerOneRingColor);

        Camera = new SharedCamera
        {
            Name = "SharedCamera",
            RoomBounds = Arena.PlayableBounds,
            Current = true,
        };
        AddChild(Camera);

        _livingHeroPositions.Clear();
        _livingHeroPositions.Add(initialHeroPos);
        Camera.SetFollowTargets(_livingHeroPositions);
        Camera.SnapToTarget();
    }

    public override void _Process(double delta)
    {
        if (Simulation == null || InputGatherer == null || HeroActor == null || Camera == null)
        {
            return;
        }

        InputGatherer.PollFrameInputs(GetViewport());

        double clampedDelta = Math.Clamp(delta, 0.0, MaxFrameDelta);
        _simAccumulator += clampedDelta;

        int ticksRun = 0;
        while (_simAccumulator >= FixedDeltaDouble && ticksRun < MaxTicksPerFrame)
        {
            Array.Clear(_tickInputs, 0, _tickInputs.Length);

            SimHeroState localHero = Simulation.Heroes[LocalPlayerSlot];
            Vector3 heroWorldPos = new(localHero.Position.X, 0.0f, localHero.Position.Y);
            _tickInputs[LocalPlayerSlot] = InputGatherer.SampleForTick(
                Camera,
                heroWorldPos,
                consumeLatchedEdges: true);

            Simulation.Step(_tickInputs);
            _simAccumulator -= FixedDeltaDouble;
            ticksRun++;
        }

        if (ticksRun == MaxTicksPerFrame && _simAccumulator >= FixedDeltaDouble)
        {
            _simAccumulator %= FixedDeltaDouble;
        }

        float alpha = Mathf.Clamp((float)(_simAccumulator / FixedDeltaDouble), 0.0f, 1.0f);

        SimHeroState hero = Simulation.Heroes[LocalPlayerSlot];
        Vector2 interpolatedLocalPos = hero.PrevPosition.Lerp(hero.Position, alpha);
        HeroActor.Position = new Vector3(interpolatedLocalPos.X, 0.0f, interpolatedLocalPos.Y);
        HeroActor.SetFacingFromX(hero.AimDirection.X);
        HeroActor.UpdateWalkAnimation(hero.WalkTime, hero.IsMoving, (float)clampedDelta);

        _livingHeroPositions.Clear();
        for (int i = 0; i < Simulation.Heroes.Count; i++)
        {
            SimHeroState slotHero = Simulation.Heroes[i];
            if (slotHero.IsActive && slotHero.IsAlive)
            {
                Vector2 interpPos = slotHero.PrevPosition.Lerp(slotHero.Position, alpha);
                _livingHeroPositions.Add(new Vector3(interpPos.X, 0.0f, interpPos.Y));
            }
        }

        Camera.SetFollowTargets(_livingHeroPositions);
    }
}
