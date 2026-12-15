using System.Collections.Generic;
using Godot;
using Syndicate.Sim;

namespace Syndicate.Client;

/// <summary>
/// M0 step 5: offline viewer. No network. Mouse and keyboard become commands in a local queue; a fixed 60 Hz accumulator
/// steps the simulation; drawing only reads world state. Placeholder art: coloured squares and arrows.
///
/// Controls: 1 belt, 2 source, 3 sink, 4 splitter, 5 processor, 6 eraser. R rotates the ghost. T rotates the building under the cursor.
/// Left click or drag places. Right click removes. Middle drag or WASD pans. Mouse wheel zooms. Space pauses.
/// </summary>
public partial class Main : Node2D
{
    private const int Tile = 32;
    private const double TickSeconds = 1.0 / 60.0;
    private const int MaxStepsPerFrame = 5;

    private enum BuildTool { Belt, Source, Sink, Splitter, Processor, Erase }

    private World _world;
    private readonly List<Command> _pending = new();
    private uint _seq;
    private double _acc;
    private bool _paused;

    private BuildTool _tool = BuildTool.Belt;
    private int _rot;
    private int _lastDragX = int.MinValue, _lastDragY = int.MinValue;

    private Camera2D _cam;
    private Label _hud;
    private string _hashText = "";

    public override void _Ready()
    {
        _world = new World(2, 2, 2024, Defs.All(), Defs.Recipes());
        _world.Step(new[] { new Command(_world.Tick, World.ServerPlayer, ++_seq, CommandType.PlayerJoin, 0) });

        _cam = new Camera2D { Position = new Vector2(12 * Tile, 9 * Tile) };
        AddChild(_cam);
        _cam.MakeCurrent();

        var layer = new CanvasLayer();
        AddChild(layer);
        _hud = new Label { Position = new Vector2(10, 8) };
        _hud.AddThemeColorOverride("font_color", Colors.White);
        _hud.AddThemeColorOverride("font_outline_color", Colors.Black);
        _hud.AddThemeConstantOverride("outline_size", 4);
        layer.AddChild(_hud);

        BuildDemoFactory();
    }

    // ---- demo layout: a source, belts with a turn, and a sink; and a splitter feeding two sinks ------------

    private void BuildDemoFactory()
    {
        PlaceLater(Defs.Source, 2, 4, 0);
        for (int x = 3; x <= 14; x++) PlaceLater(Defs.Belt, x, 4, 0);
        for (int y = 4; y <= 8; y++) PlaceLater(Defs.Belt, 15, y, 1);
        PlaceLater(Defs.Sink, 15, 9, 0);

        PlaceLater(Defs.Source, 2, 13, 0);
        for (int x = 3; x <= 5; x++) PlaceLater(Defs.Belt, x, 13, 0);
        PlaceLater(Defs.Splitter, 6, 13, 0);
        for (int x = 7; x <= 10; x++) { PlaceLater(Defs.Belt, x, 13, 0); PlaceLater(Defs.Belt, x, 14, 0); }
        PlaceLater(Defs.Sink, 11, 13, 0);
        PlaceLater(Defs.Sink, 11, 14, 0);

        // source -> processor (2x2) -> belts -> sink. Output leaves from the processor's facing edge.
        PlaceLater(Defs.Source, 2, 20, 0);
        PlaceLater(Defs.Processor, 3, 20, 0);
        for (int x = 5; x <= 10; x++) PlaceLater(Defs.Belt, x, 20, 0);
        PlaceLater(Defs.Sink, 11, 20, 0);
    }

    private void PlaceLater(ushort type, int x, int y, int rot) => _pending.Add(Command.Place(_world.Tick, 0, ++_seq, type, x, y, rot));

    // ---- the fixed-rate loop ------------------------------------------------------------------------------

    public override void _Process(double delta)
    {
        Pan(delta);

        if (!_paused)
        {
            _acc += delta;
            int steps = 0;
            while (_acc >= TickSeconds && steps < MaxStepsPerFrame)
            {
                _world.Step(_pending.ToArray());
                _pending.Clear();
                _acc -= TickSeconds;
                steps++;
                if (_world.Tick % 60 == 0) _hashText = _world.ComputeHash().ToString();
            }
            if (steps == MaxStepsPerFrame) _acc = 0; // fell behind: drop the backlog instead of spiralling
        }
        // While paused, edits stay queued and are applied when time resumes.

        UpdateHud();
        QueueRedraw();
    }

    private void Pan(double delta)
    {
        Vector2 d = Vector2.Zero;
        if (Input.IsKeyPressed(Key.W)) d.Y -= 1;
        if (Input.IsKeyPressed(Key.S)) d.Y += 1;
        if (Input.IsKeyPressed(Key.A)) d.X -= 1;
        if (Input.IsKeyPressed(Key.D)) d.X += 1;
        if (d != Vector2.Zero) _cam.Position += d.Normalized() * (float)(600.0 * delta) / _cam.Zoom.X;
    }

    private void UpdateHud()
    {
        int delivered = 0, working = 0, starved = 0, blocked = 0;
        for (int e = 0; e < _world.Entities.HighWater; e++)
        {
            if (!_world.Entities.IsAlive(e)) continue;
            _world.TryGetDef(_world.Entities.TypeOf(e), out var def);
            if (def.Kind == BuildingKind.Sink) delivered += _world.Entities.GetA(e);
            else if (def.Kind == BuildingKind.Processor)
            {
                var st = _world.GetMachineStatus(e);
                if (st == MachineStatus.Working) working++;
                else if (st == MachineStatus.StarvedInput) starved++;
                else if (st == MachineStatus.BlockedOutput) blocked++;
            }
        }
        _hud.Text =
            $"tick {_world.Tick}{(_paused ? "  (paused)" : "")}   hash {_hashText}\n" +
            $"emitted {_world.TotalEmitted}   on belts {_world.CountItems()}   delivered {delivered}   dropped cmds {_world.DroppedCommands}\n" +
            $"machines: working {working}  starved {starved}  blocked {blocked}\n" +
            $"tool: {_tool}  rot: {_rot}     [1 belt  2 source  3 sink  4 splitter  5 processor  6 erase]  [R rotate ghost  T rotate under cursor  space pause]\n" +
            "[left click/drag place  right click remove  middle drag or WASD pan  wheel zoom]";
    }

    // ---- input -> commands --------------------------------------------------------------------------------

    private (int x, int y) MouseTile()
    {
        Vector2 m = GetGlobalMousePosition();
        return (Mathf.FloorToInt(m.X / Tile), Mathf.FloorToInt(m.Y / Tile));
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is InputEventKey key && key.Pressed && !key.Echo)
        {
            switch (key.Keycode)
            {
                case Key.Key1: _tool = BuildTool.Belt; break;
                case Key.Key2: _tool = BuildTool.Source; break;
                case Key.Key3: _tool = BuildTool.Sink; break;
                case Key.Key4: _tool = BuildTool.Splitter; break;
                case Key.Key5: _tool = BuildTool.Processor; break;
                case Key.Key6: _tool = BuildTool.Erase; break;
                case Key.R: _rot = (_rot + 1) & 3; break;
                case Key.Space: _paused = !_paused; break;
                case Key.T:
                {
                    var (tx, ty) = MouseTile();
                    int e = _world.EntityAt(tx, ty);
                    if (e >= 0) _pending.Add(Command.Rotate(_world.Tick, 0, ++_seq, _world.Entities.IdOf(e), (_world.Entities.RotOf(e) + 1) & 3));
                    break;
                }
            }
        }
        else if (@event is InputEventMouseButton mb)
        {
            if (mb.ButtonIndex == MouseButton.WheelUp && mb.Pressed) Zoom(1.1f);
            else if (mb.ButtonIndex == MouseButton.WheelDown && mb.Pressed) Zoom(1f / 1.1f);
            else if (mb.ButtonIndex == MouseButton.Left)
            {
                if (mb.Pressed) { _lastDragX = int.MinValue; ActAtMouse(); }
                else _lastDragX = int.MinValue;
            }
            else if (mb.ButtonIndex == MouseButton.Right && mb.Pressed) RemoveAtMouse();
        }
        else if (@event is InputEventMouseMotion mm)
        {
            if (mm.ButtonMask.HasFlag(MouseButtonMask.Middle)) _cam.Position -= mm.Relative / _cam.Zoom;
            else if (mm.ButtonMask.HasFlag(MouseButtonMask.Left)) ActAtMouse();
        }
    }

    private void Zoom(float f)
    {
        float z = Mathf.Clamp(_cam.Zoom.X * f, 0.3f, 4f);
        _cam.Zoom = new Vector2(z, z);
    }

    private void ActAtMouse()
    {
        var (tx, ty) = MouseTile();
        if (tx == _lastDragX && ty == _lastDragY) return;
        _lastDragX = tx; _lastDragY = ty;
        if (_tool == BuildTool.Erase) { RemoveAtMouse(); return; }
        ushort type = ToolType();
        _pending.Add(Command.Place(_world.Tick, 0, ++_seq, type, tx, ty, _rot));
    }

    private ushort ToolType() => _tool switch
    {
        BuildTool.Belt => Defs.Belt, BuildTool.Source => Defs.Source, BuildTool.Sink => Defs.Sink,
        BuildTool.Processor => Defs.Processor, _ => Defs.Splitter,
    };

    private void RemoveAtMouse()
    {
        var (tx, ty) = MouseTile();
        int e = _world.EntityAt(tx, ty);
        if (e >= 0) _pending.Add(Command.Remove(_world.Tick, 0, ++_seq, _world.Entities.IdOf(e)));
    }

    // ---- drawing (reads the world, never writes) ----------------------------------------------------------

    private static readonly Vector2[] Dir = { new(1, 0), new(0, 1), new(-1, 0), new(0, -1) };
    private static readonly Color[] Variant =
    {
        new(1.0f, 0.62f, 0.2f), new(0.3f, 0.85f, 0.95f), new(0.9f, 0.4f, 0.85f), new(0.6f, 0.9f, 0.3f),
    };

    public override void _Draw()
    {
        Transform2D inv = GetCanvasTransform().AffineInverse();
        Rect2 view = inv * GetViewportRect();
        int x0 = Mathf.Max(0, Mathf.FloorToInt(view.Position.X / Tile)), y0 = Mathf.Max(0, Mathf.FloorToInt(view.Position.Y / Tile));
        int x1 = Mathf.Min(_world.Width - 1, Mathf.FloorToInt(view.End.X / Tile)), y1 = Mathf.Min(_world.Height - 1, Mathf.FloorToInt(view.End.Y / Tile));

        // ground
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                Color c = ((x + y) & 1) == 0 ? new Color(0.15f, 0.17f, 0.16f) : new Color(0.17f, 0.19f, 0.18f);
                DrawRect(new Rect2(x * Tile, y * Tile, Tile, Tile), c);
            }
        for (int cx = 0; cx <= _world.ChunksX; cx++)
            DrawLine(new Vector2(cx * World.ChunkSize * Tile, 0), new Vector2(cx * World.ChunkSize * Tile, _world.Height * Tile), new Color(0.4f, 0.45f, 0.5f), 2);
        for (int cy = 0; cy <= _world.ChunksY; cy++)
            DrawLine(new Vector2(0, cy * World.ChunkSize * Tile), new Vector2(_world.Width * Tile, cy * World.ChunkSize * Tile), new Color(0.4f, 0.45f, 0.5f), 2);

        // buildings
        float t = (_world.TicksSinceBeltStep + (float)(_acc / TickSeconds)) / World.BeltStepTicks;
        if (t > 1f) t = 1f;
        for (int e = 0; e < _world.Entities.HighWater; e++)
        {
            if (!_world.Entities.IsAlive(e)) continue;
            _world.TryGetDef(_world.Entities.TypeOf(e), out var def);
            int x = _world.Entities.XOf(e), y = _world.Entities.YOf(e), rot = _world.Entities.RotOf(e);
            if (x > x1 + 2 || y > y1 + 2 || x < x0 - 2 || y < y0 - 2) continue;

            switch (def.Kind)
            {
                case BuildingKind.Belt:
                    DrawBeltTile(x, y, rot, new Color(0.24f, 0.25f, 0.29f), t);
                    break;
                case BuildingKind.Splitter:
                {
                    World.Footprint(def, rot, out int w, out int h);
                    for (int j = 0; j < h; j++) for (int i = 0; i < w; i++) DrawBeltTile(x + i, y + j, rot, new Color(0.2f, 0.32f, 0.5f), t);
                    DrawRect(new Rect2(x * Tile, y * Tile, w * Tile, h * Tile), new Color(0.5f, 0.7f, 1f), false, 2);
                    break;
                }
                case BuildingKind.Source:
                    DrawRect(new Rect2(x * Tile + 2, y * Tile + 2, Tile - 4, Tile - 4), new Color(0.2f, 0.6f, 0.3f));
                    DrawArrow(new Vector2(x * Tile + Tile / 2f, y * Tile + Tile / 2f), rot, new Color(0.9f, 1f, 0.9f));
                    break;
                case BuildingKind.Sink:
                    DrawRect(new Rect2(x * Tile + 2, y * Tile + 2, Tile - 4, Tile - 4), new Color(0.65f, 0.22f, 0.22f));
                    DrawString(ThemeDB.FallbackFont, new Vector2(x * Tile + 3, y * Tile + 21), _world.Entities.GetA(e).ToString(), HorizontalAlignment.Left, Tile - 4, 11, Colors.White);
                    break;
                case BuildingKind.Processor:
                    DrawProcessor(e, def, x, y, rot);
                    break;
            }
        }

        // items, drawn above all belts
        for (int e = 0; e < _world.Entities.HighWater; e++)
        {
            if (!_world.Entities.IsAlive(e)) continue;
            _world.TryGetDef(_world.Entities.TypeOf(e), out var def);
            if (def.Kind != BuildingKind.Belt && def.Kind != BuildingKind.Splitter) continue;
            int x = _world.Entities.XOf(e), y = _world.Entities.YOf(e), rot = _world.Entities.RotOf(e);
            World.Footprint(def, rot, out int w, out int h);
            for (int j = 0; j < h; j++) for (int i = 0; i < w; i++) DrawItems(x + i, y + j, rot, t);
        }

        // ghost
        var (mx, my) = MouseTile();
        if (_tool != BuildTool.Erase && _world.InBounds(mx, my))
        {
            ushort type = ToolType();
            _world.TryGetDef(type, out var gdef);
            World.Footprint(gdef, _rot, out int gw, out int gh);
            bool ok = _world.CanPlace(type, mx, my, _rot);
            Color gc = ok ? new Color(0.4f, 0.8f, 1f, 0.45f) : new Color(1f, 0.3f, 0.3f, 0.45f);
            DrawRect(new Rect2(mx * Tile, my * Tile, gw * Tile, gh * Tile), gc);
            DrawArrow(new Vector2(mx * Tile + gw * Tile / 2f, my * Tile + gh * Tile / 2f), _rot, Colors.White);
        }
    }

    private void DrawProcessor(int e, BuildingDef def, int x, int y, int rot)
    {
        World.Footprint(def, rot, out int w, out int h);
        Color body = _world.GetMachineStatus(e) switch
        {
            MachineStatus.Working => new Color(0.25f, 0.55f, 0.3f),
            MachineStatus.StarvedInput => new Color(0.55f, 0.5f, 0.2f),
            MachineStatus.BlockedOutput => new Color(0.6f, 0.25f, 0.2f),
            _ => new Color(0.3f, 0.3f, 0.35f),
        };
        DrawRect(new Rect2(x * Tile + 2, y * Tile + 2, w * Tile - 4, h * Tile - 4), body);
        DrawRect(new Rect2(x * Tile + 2, y * Tile + 2, w * Tile - 4, h * Tile - 4), new Color(0.85f, 0.9f, 0.85f), false, 2);

        _world.TryGetRecipe(_world.MachineRecipe(e), out var rec);
        float frac = rec.Ticks > 0 ? (float)_world.MachineProgress(e) / rec.Ticks : 0f;
        DrawRect(new Rect2(x * Tile + 6, (y + h) * Tile - 12, (w * Tile - 12) * frac, 5), new Color(0.9f, 0.95f, 0.7f));
        DrawString(ThemeDB.FallbackFont, new Vector2(x * Tile + 6, y * Tile + 18), $"{_world.MachineInput(e)} > {_world.MachineOutput(e)}",
            HorizontalAlignment.Left, w * Tile - 8, 12, Colors.White);

        // output marker on the seam where product leaves (first tile along the facing edge)
        int ox, oy;
        switch (rot)
        {
            case 0: ox = x + w; oy = y; break;
            case 1: ox = x; oy = y + h; break;
            case 2: ox = x - 1; oy = y; break;
            default: ox = x; oy = y - 1; break;
        }
        DrawArrow(new Vector2(ox * Tile + Tile / 2f, oy * Tile + Tile / 2f) - Dir[rot] * (Tile / 2f), rot, new Color(1f, 0.9f, 0.5f));
    }

    private void DrawBeltTile(int x, int y, int rot, Color body, float t)
    {
        DrawRect(new Rect2(x * Tile + 1, y * Tile + 1, Tile - 2, Tile - 2), body);
        DrawArrow(new Vector2(x * Tile + Tile / 2f, y * Tile + Tile / 2f), rot, new Color(0.55f, 0.58f, 0.65f));
    }

    private void DrawArrow(Vector2 c, int rot, Color col)
    {
        Vector2 d = Dir[rot], p = new(-d.Y, d.X);
        DrawLine(c - d * 6 + p * 6, c + d * 6, col, 2);
        DrawLine(c + d * 6, c - d * 6 - p * 6, col, 2);
    }

    private void DrawItems(int x, int y, int rot, float t)
    {
        Vector2 d = Dir[rot], p = new(-d.Y, d.X);
        Vector2 center = new(x * Tile + Tile / 2f, y * Tile + Tile / 2f);
        for (int lane = 0; lane < World.Lanes; lane++)
            for (int slot = 0; slot < World.SlotsPerLane; slot++)
            {
                int item = _world.ItemAt(x, y, lane, slot);
                if (item == 0) continue;
                float s = slot;
                if (_world.ItemMoved(x, y, lane, slot)) s -= 1f - t;      // slide in from the previous slot
                Vector2 pos = center + d * (((s + 0.5f) / World.SlotsPerLane - 0.5f) * Tile) + p * ((lane == 0 ? -0.22f : 0.22f) * Tile);
                DrawRect(new Rect2(pos - new Vector2(4, 4), new Vector2(8, 8)),
                    Item.TypeOf(item) == Item.Product ? new Color(1f, 0.92f, 0.45f) : Variant[Item.VariantOf(item) & 3]);
            }
    }
}
