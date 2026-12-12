using System;
using ArcaneGuantlet.Core;
using ArcaneGuantlet.Entities;
using Godot;

namespace ArcaneGuantlet.UI;

/// <summary>
/// Local-only aim clarity presentation: high-contrast combat reticle (replaces the OS cursor during
/// active gameplay), a 360° ground aim chevron on the local hero, and a faint dotted hero→cursor tether.
/// Purely visual; touches no simulation or netcode. Each feature is toggled via <see cref="DisplaySettingsStore"/>.
/// </summary>
public partial class AimAssistOverlay : Node
{
    private const float ChevronDistance = 1.0f;
    private const float ChevronTurnSpeed = 18.0f;
    private const float TetherMinPixels = 70.0f;
    private const float TetherDashPixels = 9.0f;
    private const float TetherGapPixels = 9.0f;
    private const float TetherFadePixels = 60.0f;

    private GameRoot? _game;
    private DisplaySettingsStore? _settings;

    private CanvasLayer? _layer;
    private AimCanvas? _canvas;
    private Node3D? _chevronRoot;
    private MeshInstance3D? _chevronMesh;
    private StandardMaterial3D? _chevronMaterial;
    private float _chevronAngle;
    private bool _chevronInitialized;
    private bool _cursorHidden;

    public void Initialize(GameRoot game, DisplaySettingsStore settings)
    {
        _game = game;
        _settings = settings;
    }

    public override void _Ready()
    {
        _layer = new CanvasLayer { Name = "AimAssistLayer", Layer = 15 };
        AddChild(_layer);

        _canvas = new AimCanvas { Name = "AimCanvas", MouseFilter = Control.MouseFilterEnum.Ignore };
        _canvas.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _layer.AddChild(_canvas);

        _chevronRoot = new Node3D { Name = "AimChevronRoot", Visible = false, TopLevel = true };
        AddChild(_chevronRoot);

        _chevronMaterial = new StandardMaterial3D
        {
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            NoDepthTest = true,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            VertexColorUseAsAlbedo = false,
            RenderPriority = 10,
        };
        _chevronMesh = new MeshInstance3D
        {
            Name = "AimChevron",
            Mesh = BuildChevronMesh(),
            MaterialOverride = _chevronMaterial,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Position = new Vector3(0f, 0.05f, 0f),
        };
        _chevronRoot.AddChild(_chevronMesh);
    }

    public override void _ExitTree()
    {
        SetOsCursorHidden(false);
    }

    public override void _Process(double delta)
    {
        if (_game == null || _settings == null || _canvas == null || _chevronRoot == null)
        {
            return;
        }

        SharedCamera? camera = _game.Camera;
        GameSimulation? sim = _game.Simulation;
        InputGatherer? input = _game.InputGatherer;
        HeroController? hero = _game.LocalHeroController;

        bool active = _game.FlowState == AppFlowState.Playing
            && camera != null && sim != null && input != null && hero != null
            && IsGameplayInteractive(sim, _game.ActiveLocalSlot);

        if (!active)
        {
            _chevronRoot.Visible = false;
            _canvas.Clear();
            SetOsCursorHidden(false);
            _chevronInitialized = false;
            return;
        }

        SimHeroState localState = sim!.Heroes[_game.ActiveLocalSlot];
        HeroProfile profile = HeroData.GetProfile(localState.HeroClass);
        Color heroColor = profile.PlayerColor;

        Viewport viewport = GetViewport();
        Vector2 mousePos = viewport.GetMousePosition();
        bool mouseAiming = input!.ActiveAimMode == AimInputMode.Mouse;

        Vector3 heroPos = hero!.Position;
        Vector2 aimDir = input.LastValidAim;
        if (mouseAiming && camera!.TryProjectScreenToGround(mousePos, out Vector3 ground))
        {
            Vector2 toCursor = new(ground.X - heroPos.X, ground.Z - heroPos.Z);
            if (toCursor.LengthSquared() > 0.0001f)
            {
                aimDir = toCursor.Normalized();
            }
        }

        if (aimDir.LengthSquared() < 0.0001f)
        {
            aimDir = Vector2.Right;
        }

        // Combat reticle
        bool showReticle = _settings.ShowCombatReticle && mouseAiming;
        SetOsCursorHidden(showReticle);

        // Tether
        Vector2? tetherStart = null;
        if (_settings.ShowAimTether && mouseAiming && !camera!.IsPositionBehind(heroPos))
        {
            tetherStart = camera.UnprojectPosition(heroPos + new Vector3(0f, 0.05f, 0f));
        }

        bool fireDown = Input.IsMouseButtonPressed(MouseButton.Left);
        _canvas.Update(showReticle, mousePos, heroColor, fireDown, tetherStart, delta);

        // Chevron
        if (_settings.ShowAimChevron)
        {
            float target = -MathF.Atan2(aimDir.Y, aimDir.X);
            if (!_chevronInitialized)
            {
                _chevronAngle = target;
                _chevronInitialized = true;
            }
            else
            {
                float diff = Mathf.AngleDifference(_chevronAngle, target);
                float t = 1.0f - MathF.Exp(-ChevronTurnSpeed * (float)delta);
                _chevronAngle += diff * t;
            }

            _chevronRoot.Visible = true;
            _chevronRoot.GlobalPosition = heroPos;
            _chevronRoot.Rotation = new Vector3(0f, _chevronAngle, 0f);
            if (_chevronMaterial != null)
            {
                _chevronMaterial.AlbedoColor = heroColor.Lerp(Colors.White, 0.35f) with { A = 0.92f };
            }
        }
        else
        {
            _chevronRoot.Visible = false;
            _chevronInitialized = false;
        }
    }

    private static bool IsGameplayInteractive(GameSimulation sim, int slot)
    {
        return sim.Heroes[slot].IsInPlay
            && !sim.IsAwaitingSoloContinue
            && !sim.IsRunOver
            && !sim.IsCampaignVictoryPromptActive
            && !sim.IsRunVictoryComplete;
    }

    private void SetOsCursorHidden(bool hide)
    {
        if (hide == _cursorHidden)
        {
            return;
        }

        _cursorHidden = hide;
        if (string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        bool fullscreen = _settings?.WindowMode == DisplayWindowMode.Fullscreen;
        if (hide)
        {
            Input.MouseMode = fullscreen ? Input.MouseModeEnum.ConfinedHidden : Input.MouseModeEnum.Hidden;
        }
        else
        {
            Input.MouseMode = fullscreen ? Input.MouseModeEnum.Confined : Input.MouseModeEnum.Visible;
        }
    }

    /// <summary>
    /// Flat chevron wedge lying on the XZ plane pointing toward +X, centered at the ring edge.
    /// </summary>
    private static ArrayMesh BuildChevronMesh()
    {
        // Arrowhead with a notch: tip, left wing, notch, right wing.
        Vector3[] verts =
        {
            new(ChevronDistance + 0.30f, 0f, 0f),
            new(ChevronDistance - 0.12f, 0f, -0.30f),
            new(ChevronDistance + 0.02f, 0f, 0f),
            new(ChevronDistance - 0.12f, 0f, 0.30f),
        };

        int[] indices =
        {
            0, 1, 2,
            0, 2, 3,
        };
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts;
        arrays[(int)Mesh.ArrayType.Index] = indices;

        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    /// <summary>
    /// 2D HUD control that draws the reticle and tether.
    /// </summary>
    private partial class AimCanvas : Control
    {
        private bool _showReticle;
        private Vector2 _mouse;
        private Color _heroColor = Colors.White;
        private bool _fireDown;
        private Vector2? _tetherStart;
        private float _recoil;
        private bool _wasFireDown;

        public void Clear()
        {
            if (_showReticle || _tetherStart.HasValue)
            {
                _showReticle = false;
                _tetherStart = null;
                QueueRedraw();
            }
        }

        public void Update(bool showReticle, Vector2 mouse, Color heroColor, bool fireDown, Vector2? tetherStart, double delta)
        {
            _showReticle = showReticle;
            _mouse = mouse;
            _heroColor = heroColor;
            _fireDown = fireDown;
            _tetherStart = tetherStart;

            if (fireDown && !_wasFireDown)
            {
                _recoil = 1.0f;
            }

            _wasFireDown = fireDown;
            _recoil = Mathf.MoveToward(_recoil, 0.0f, (float)delta * 7.0f);
            QueueRedraw();
        }

        public override void _Draw()
        {
            if (_tetherStart.HasValue)
            {
                DrawTether(_tetherStart.Value, _mouse);
            }

            if (_showReticle)
            {
                DrawReticle(_mouse);
            }
        }

        private void DrawTether(Vector2 from, Vector2 to)
        {
            Vector2 delta = to - from;
            float length = delta.Length();
            if (length < TetherMinPixels)
            {
                return;
            }

            Vector2 dir = delta / length;
            float period = TetherDashPixels + TetherGapPixels;
            for (float d = TetherFadePixels * 0.5f; d < length - TetherFadePixels * 0.5f; d += period)
            {
                float start = d;
                float end = MathF.Min(d + TetherDashPixels, length - TetherFadePixels * 0.5f);
                float mid = (start + end) * 0.5f;
                float fade = MathF.Min(
                    Mathf.Clamp(mid / TetherFadePixels, 0f, 1f),
                    Mathf.Clamp((length - mid) / TetherFadePixels, 0f, 1f));
                float alpha = 0.38f * fade;
                if (alpha <= 0.01f)
                {
                    continue;
                }

                Vector2 a = from + dir * start;
                Vector2 b = from + dir * end;
                DrawLine(a, b, new Color(0f, 0f, 0f, alpha * 0.8f), 4.0f, true);
                DrawLine(a, b, new Color(1f, 1f, 1f, alpha) , 2.0f, true);
            }
        }

        private void DrawReticle(Vector2 c)
        {
            float expand = 1.0f + 0.35f * _recoil;
            float ringRadius = 15.0f * expand;
            float gapIn = 7.0f * expand;
            float gapOut = 22.0f * expand;

            Color outline = new(0.02f, 0.02f, 0.04f, 0.95f);
            Color core = Colors.White;
            Color ring = _heroColor.Lerp(Colors.White, 0.25f);

            // Outline pass
            DrawArc(c, ringRadius, 0f, Mathf.Tau, 40, outline, 6.0f, true);
            DrawCross(c, gapIn, gapOut, outline, 6.0f);
            DrawCircle(c, 3.6f, outline);

            // Bright pass
            DrawArc(c, ringRadius, 0f, Mathf.Tau, 40, ring, 2.5f, true);
            DrawCross(c, gapIn, gapOut, core, 2.5f);
            DrawCircle(c, 2.0f, core);
        }

        private void DrawCross(Vector2 c, float inner, float outer, Color color, float width)
        {
            DrawLine(c + new Vector2(inner, 0), c + new Vector2(outer, 0), color, width, true);
            DrawLine(c - new Vector2(inner, 0), c - new Vector2(outer, 0), color, width, true);
            DrawLine(c + new Vector2(0, inner), c + new Vector2(0, outer), color, width, true);
            DrawLine(c - new Vector2(0, inner), c - new Vector2(0, outer), color, width, true);
        }
    }
}
