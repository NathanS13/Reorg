using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Godot;
using Reorg.Content;
using Reorg.Net;
using Reorg.Sim;

namespace Reorg.Client;

/// <summary>
/// The M0 client: a viewer and a build tool on top of the lockstep libraries. It contains no game rules. Every way of playing
/// uses the same <see cref="LockstepClient"/>, so what you test offline is what runs online:
///   Offline - a private server runs inside this process and you are its only player.
///   Host    - the same, plus a TCP listener so other clients can join.
///   Join    - connect to a server (the headless Server, or another player's Host).
/// Mouse and keyboard become commands sent to the server; the world on screen only ever changes by ticks the server ordered.
///
/// Controls: the build menu along the bottom (keys 1 to 0 pick the first ten buildings, X the eraser). R rotates the ghost. T rotates the
/// building under the cursor. C changes the recipe of the machine under the cursor. Left click or drag places. Right click removes.
/// F plants, G harvests and H sells what you carry (all three act on the tile under the cursor and need your avatar within 3 tiles).
/// O shows what the sprinklers water, K shows or hides the market and unlocks panel. WASD or the arrow keys walk your avatar and the camera follows it.
/// M switches to map mode: the camera is free and WASD pans it (arrows still walk). Middle drag pans too and also enters map mode. Mouse wheel zooms. Space pauses (offline only). Esc returns to the menu.
/// Command line (after --): --offline, --host [port], --join host:port skip the menu; --demo adds the M0 demo factory to an offline game.
/// </summary>
public partial class Main : Node2D
{
    private const int Tile = 32;

    private enum Mode { Menu, Offline, Host, Join }

    // game data, loaded once from the copy embedded in this assembly
    private ContentData _content;
    private ushort _belt, _source, _sink, _splitter, _processor;

    // the session
    private Mode _mode = Mode.Menu;
    private LockstepServer _server;       // Offline and Host only
    private FixedStep _serverStep;
    private LockstepClient _client;
    private readonly ClientPacer _pacer = new();
    private string _desyncReportPath;
    private double _flushTimer, _pingTimer;
    private bool _paused;
    private readonly List<(CommandType Type, int P0, int P1, int P2, int P3)> _demo = new();
    private bool _demoSent;
    private int _sentDx, _sentDy;
    private uint _lastStallCount;
    private ulong _stallShownUntil;

    // what the player is doing
    private bool _wantDemo;
    private int _rot;
    private int _lastDragX = int.MinValue, _lastDragY = int.MinValue;

    // UI
    private Camera2D _cam;
    private Label _hud;
    private Control _menu;
    private LineEdit _hostPort, _joinAddress;
    private Label _menuMessage;

    private World _world => _client?.World;

    public override void _Ready()
    {
        _cam = new Camera2D { Position = new Vector2(12 * Tile, 9 * Tile) };
        AddChild(_cam);
        _cam.MakeCurrent();

        var layer = new CanvasLayer();
        AddChild(layer);
        _hud = new Label { Position = new Vector2(10, 8), AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _hud.AddThemeColorOverride("font_color", Colors.White);
        _hud.AddThemeColorOverride("font_outline_color", Colors.Black);
        _hud.AddThemeConstantOverride("outline_size", 4);
        layer.AddChild(_hud);
        BuildMenu(layer);

        try
        {
            _content = LoadContent();
            _belt = _content.BuildingId("belt"); _source = _content.BuildingId("source"); _sink = _content.BuildingId("sink");
            _splitter = _content.BuildingId("splitter"); _processor = _content.BuildingId("processor");
            BuildPalette();
            BuildEconomyUi(layer);
        }
        catch (ContentException e)
        {
            ShowMenuError("The game data could not be loaded: " + e.Message);
            _content = null;
            return;
        }

        ApplyCommandLine();
    }

    public override void _ExitTree() => StopSession();

    private static ContentData LoadContent()
    {
        using Stream stream = typeof(Main).Assembly.GetManifestResourceStream("content.json");
        if (stream == null) throw new ContentException("content.json is not embedded in the client assembly");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return ContentLoader.Parse(reader.ReadToEnd());
    }

    // ---- menu and starting a session ----------------------------------------------------------------------

    private void BuildMenu(CanvasLayer layer)
    {
        var panel = new PanelContainer();
        _menu = panel;
        layer.AddChild(panel);
        panel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.Center);
        panel.GrowHorizontal = Control.GrowDirection.Both;
        panel.GrowVertical = Control.GrowDirection.Both;

        var margin = new MarginContainer();
        foreach (string side in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" }) margin.AddThemeConstantOverride(side, 16);
        panel.AddChild(margin);

        var box = new VBoxContainer { CustomMinimumSize = new Vector2(380, 0) };
        box.AddThemeConstantOverride("separation", 8);
        margin.AddChild(box);

        box.AddChild(new Label { Text = "Reorg  -  M2", HorizontalAlignment = HorizontalAlignment.Center });

        var offline = new Button { Text = "Play offline (you are the only player)" };
        offline.Pressed += () => StartLocal(Mode.Offline, 0);
        box.AddChild(offline);

        var mech = new Button { Text = "Test scene: every mechanic built (offline)" };
        mech.Pressed += () => StartScene(Scene.Mechanics);
        box.AddChild(mech);
        var grown = new Button { Text = "Test scene: same, crops nearly ripe (offline)" };
        grown.Pressed += () => StartScene(Scene.Grown);
        box.AddChild(grown);

        box.AddChild(new Label { Text = "M2 test scenes (offline)" });
        var m2Scenes = new (string Text, Scene Scene)[]
        {
            ("Progression: nothing unlocked, buy unlocks with U", Scene.Progression),
            ("Blueprints: two lines built, copy and paste", Scene.Blueprints),
            ("Fronts: dealer against fronts, hourly capacity", Scene.Fronts),
            ("Extras: pre-roll line and wax line", Scene.Extras),
            ("Limits: three lines into one front, hourly cap", Scene.Limits),
        };
        foreach (var (text, which) in m2Scenes)
        {
            var b = new Button { Text = text };
            Scene target = which;
            b.Pressed += () => StartScene(target);
            box.AddChild(b);
        }

        var hostRow = new HBoxContainer();
        box.AddChild(hostRow);
        var host = new Button { Text = "Host a game on port" };
        _hostPort = new LineEdit { Text = "7777", CustomMinimumSize = new Vector2(80, 0) };
        host.Pressed += () => StartLocal(Mode.Host, ParsePort(_hostPort.Text));
        hostRow.AddChild(host);
        hostRow.AddChild(_hostPort);

        var joinRow = new HBoxContainer();
        box.AddChild(joinRow);
        var join = new Button { Text = "Join" };
        _joinAddress = new LineEdit { Text = "127.0.0.1:7777", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        join.Pressed += () => StartJoin(_joinAddress.Text);
        joinRow.AddChild(join);
        joinRow.AddChild(_joinAddress);

        _menuMessage = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(380, 0) };
        _menuMessage.AddThemeColorOverride("font_color", new Color(1f, 0.55f, 0.5f));
        box.AddChild(_menuMessage);
    }

    private void ShowMenuError(string text)
    {
        _menuMessage.Text = text;
        _menu.Visible = true;
    }

    private void ApplyCommandLine()
    {
        string[] args = OS.GetCmdlineUserArgs();
        foreach (string arg in args) if (arg == "--demo") _wantDemo = true;
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            if (a == "--offline") { StartLocal(Mode.Offline, 0); return; }
            if (a == "--scene-mechanics") { StartScene(Scene.Mechanics); return; }
            if (a == "--scene-grown") { StartScene(Scene.Grown); return; }
            if (a == "--scene-progression") { StartScene(Scene.Progression); return; }
            if (a == "--scene-blueprints") { StartScene(Scene.Blueprints); return; }
            if (a == "--scene-fronts") { StartScene(Scene.Fronts); return; }
            if (a == "--scene-extras") { StartScene(Scene.Extras); return; }
            if (a == "--scene-limits") { StartScene(Scene.Limits); return; }
            if (a == "--host") { StartLocal(Mode.Host, i + 1 < args.Length ? ParsePort(args[i + 1]) : 7777); return; }
            if (a == "--join" && i + 1 < args.Length) { _joinAddress.Text = args[i + 1]; StartJoin(args[i + 1]); return; }
        }
    }

    private static int ParsePort(string text) => int.TryParse(text, out int p) && p >= 1 && p <= 65535 ? p : 7777;

    private static bool TryParseAddress(string text, out string host, out int port)
    {
        host = "";
        port = 7777;
        text = text.Trim();
        if (text.Length == 0) return false;
        int colon = text.LastIndexOf(':');
        if (colon < 0) { host = text; return true; }
        host = text.Substring(0, colon);
        return host.Length > 0 && int.TryParse(text.Substring(colon + 1), out port) && port >= 1 && port <= 65535;
    }

    private ServerOptions NewServerOptions(int inputDelay)
    {
        string root = OS.GetUserDataDir();
        string sessions = System.IO.Path.Combine(root, "sessions");
        Directory.CreateDirectory(sessions);
        string replayPath = System.IO.Path.Combine(sessions, "session-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + ".replay");
        GD.Print("recording this session to " + replayPath);

        return new ServerOptions
        {
            ChunksX = 2, ChunksY = 2, Seed = 2024,
            Defs = _content.Buildings, Recipes = _content.Recipes, Unlocks = _content.Unlocks, ContentHash = _content.Hash,
            AllowCheats = true,   // testing build: the cheat panel (F1) works
            InputDelay = inputDelay, StartingCash = _sceneCashNext ? _sceneCash : _content.StartingCash,
            ReplayStream = new FileStream(replayPath, FileMode.Create, System.IO.FileAccess.Write, FileShare.Read),
            Log = text => GD.Print("server: " + text),
            DiagnosticSink = (name, body) =>
            {
                string dir = System.IO.Path.Combine(root, "diag");
                Directory.CreateDirectory(dir);
                _desyncReportPath = System.IO.Path.Combine(dir, name);
                File.WriteAllText(_desyncReportPath, body);
                GD.PushError("DESYNC. Report written to " + _desyncReportPath);
            },
        };
    }

    private void StartLocal(Mode mode, int port)
    {
        if (_content == null) return;
        StopSession();
        try
        {
            ServerOptions options = NewServerOptions(mode == Mode.Offline ? 2 : 4);
            _server = new LockstepServer(options);
            _serverStep = new FixedStep(options.TickRate);
            if (mode == Mode.Host) _server.AddListener(new TcpListenerTransport(port));
            var local = new MemoryListener();
            _server.AddListener(local);
            _client = new LockstepClient(local.Connect(), _content.Buildings, _content.Recipes, _content.Hash, "host", _content.Unlocks);
            _mode = mode;
            if (mode == Mode.Offline && _wantDemo) BuildDemoFactory();
            BeginPlaying();
        }
        catch (Exception e)
        {
            GD.PushError(e.ToString());
            StopSession();
            ShowMenuError(e.Message);
        }
    }

    private void StartJoin(string address)
    {
        if (_content == null) return;
        StopSession();
        if (!TryParseAddress(address, out string host, out int port))
        {
            ShowMenuError("Type the address as host:port, for example 192.168.1.20:7777");
            return;
        }
        try
        {
            IConnection connection = TcpConnection.Connect(host, port, 4000);
            _client = new LockstepClient(connection, _content.Buildings, _content.Recipes, _content.Hash, System.Environment.UserName, _content.Unlocks);
            _mode = Mode.Join;
            BeginPlaying();
        }
        catch (IOException e)
        {
            StopSession();
            ShowMenuError(e.Message);
        }
    }

    private void BeginPlaying()
    {
        _menu.Visible = false;
        _menuMessage.Text = "";
        ShowEconomyUi(true);
        _paused = false;
        _cam.Position = new Vector2(12 * Tile, 9 * Tile);
        _cam.Zoom = Vector2.One;
    }

    private void StopSession()
    {
        _client?.Dispose();
        _client = null;
        _server?.Dispose(); // also closes the replay
        _server = null;
        _mode = Mode.Menu;
        ShowEconomyUi(false);
        _demo.Clear();
        _demoSent = false;
        _scene = Scene.None;
        _mapMode = false;
        _followHold = false;
        _speed = 1;
        if (_speedButton != null) _speedButton.Text = "Speed x1";
        _ffTarget = 0;
        _sceneNote = "";
        _bpMode = BlueprintMode.None;
        _paster = null;
        _pasteReport = null;
        _sentDx = _sentDy = 0;
        _desyncReportPath = null;
        _lastStallCount = 0;
    }

    private void ReturnToMenu(string message)
    {
        StopSession();
        ShowMenuError(message);
    }

    // ---- demo layout (offline only): a source, belts with a turn, and a sink; a splitter; and a processor chain ----

    private void BuildDemoFactory()
    {
        void Put(ushort type, int x, int y, int rot) => _demo.Add((CommandType.PlaceBuilding, type, x, y, rot));

        Put(_source, 2, 4, 0);
        for (int x = 3; x <= 14; x++) Put(_belt, x, 4, 0);
        for (int y = 4; y <= 8; y++) Put(_belt, 15, y, 1);
        Put(_sink, 15, 9, 0);

        Put(_source, 2, 13, 0);
        for (int x = 3; x <= 5; x++) Put(_belt, x, 13, 0);
        Put(_splitter, 6, 13, 0);
        for (int x = 7; x <= 10; x++) { Put(_belt, x, 13, 0); Put(_belt, x, 14, 0); }
        Put(_sink, 11, 13, 0);
        Put(_sink, 11, 14, 0);

        // source -> processor (2x2) -> belts -> sink. Output leaves from the processor's facing edge.
        Put(_source, 2, 20, 0);
        Put(_processor, 3, 20, 0);
        for (int x = 5; x <= 10; x++) Put(_belt, x, 20, 0);
        Put(_sink, 11, 20, 0);
    }

    // ---- the frame loop -----------------------------------------------------------------------------------

    public override void _Process(double delta)
    {
        if (_client == null)
        {
            _hud.Text = "";
            QueueRedraw();
            return;
        }
        // (the economy panels are updated at the end of UpdateHud)

        Pan(delta);
        _hud.CustomMinimumSize = new Vector2(Math.Max(200, GetViewportRect().Size.X - 24), 0);   // so long lines wrap instead of running off the screen
        bool running = !(_paused && _mode == Mode.Offline);
        double simDelta = _mode == Mode.Offline ? delta * _speed : delta;   // the speed cheat only applies to a one-player game

        if (_server != null)
        {
            _server.Poll();
            bool fastForwarding = running && FastForward();
            if (running && !fastForwarding)
            {
                int due = _serverStep.Advance(simDelta, 10);
                for (int i = 0; i < due; i++) _server.Tick();
            }
            _flushTimer += delta;
            if (_flushTimer >= 1) { _flushTimer = 0; _server.FlushReplay(); }
        }

        if (running && !(_server != null && _ffTarget != 0)) _pacer.Advance(_client, simDelta);
        else _client.Poll();

        if (_client.Phase == ClientPhase.Rejected) { ReturnToMenu("The server turned this client away: " + _client.RejectReason); return; }
        if (_client.Phase == ClientPhase.Closed) { ReturnToMenu("Disconnected: " + _client.Error); return; }

        if (_client.IsJoined)
        {
            if (!_demoSent)
            {
                _demoSent = true;
                foreach (var c in _demo) _client.Submit(c.Type, c.P0, c.P1, c.P2, c.P3);
            }
            RunScene();
            SendAvatarDirection();
        }

        _pingTimer += delta;
        if (_pingTimer >= 2) { _pingTimer = 0; _client.SendPing(); }

        UpdateHud();
        QueueRedraw();
    }

    // false: the camera follows your avatar and WASD walks it. true (M, or a middle drag): the camera is free and WASD pans it.
    private bool _mapMode;
    private bool _followHold;   // follow mode, but the camera waits where it is until the avatar first moves

    private static bool CtrlHeld() => Input.IsKeyPressed(Key.Ctrl) || Input.IsKeyPressed(Key.Meta);

    private void ToggleMapMode()
    {
        _mapMode = !_mapMode;
        _followHold = false;
        Flash(_mapMode ? "Map mode: WASD moves the camera, arrows still walk your avatar. M returns to your avatar." : "Following your avatar: WASD walks it. M for map mode.");
    }

    private void Pan(double delta)
    {
        if (!_mapMode)
        {
            if (_followHold) { if (_sentDx != 0 || _sentDy != 0) _followHold = false; else return; }   // scenes: stay on the layout until you first walk
            if (_world != null && _client != null && _client.IsJoined && _client.Slot >= 0)
            {
                int me = _client.Slot;
                var target = new Vector2(_world.Avatars.X[me].Raw / 65536f * Tile, _world.Avatars.Y[me].Raw / 65536f * Tile);
                _cam.Position = _cam.Position.Lerp(target, 1f - Mathf.Exp(-10f * (float)delta));
            }
            return;
        }
        Vector2 d = Vector2.Zero;
        if (Input.IsKeyPressed(Key.W)) d.Y -= 1;
        if (Input.IsKeyPressed(Key.S)) d.Y += 1;
        if (Input.IsKeyPressed(Key.A)) d.X -= 1;
        if (Input.IsKeyPressed(Key.D)) d.X += 1;
        if (d != Vector2.Zero) _cam.Position += d.Normalized() * (float)(600.0 * delta) / _cam.Zoom.X;
    }

    // The avatar keeps moving in the last direction it was given, so only changes are sent.
    private void SendAvatarDirection()
    {
        if (SceneSettling) return;   // a scene builds itself and fast-forwards first: a key held through that would walk you off the map
        bool wasd = !_mapMode && !CtrlHeld();   // Ctrl+S and friends must not walk you
        int dx = (Input.IsKeyPressed(Key.Right) || (wasd && Input.IsKeyPressed(Key.D)) ? 1 : 0) - (Input.IsKeyPressed(Key.Left) || (wasd && Input.IsKeyPressed(Key.A)) ? 1 : 0);
        int dy = (Input.IsKeyPressed(Key.Down) || (wasd && Input.IsKeyPressed(Key.S)) ? 1 : 0) - (Input.IsKeyPressed(Key.Up) || (wasd && Input.IsKeyPressed(Key.W)) ? 1 : 0);
        if (dx == _sentDx && dy == _sentDy) return;
        if (_client.Submit(CommandType.MoveAvatar, dx, dy)) { _sentDx = dx; _sentDy = dy; }
    }

    private void UpdateHud()
    {
        World world = _world;
        var sb = new StringBuilder();
        string where = _mode switch
        {
            Mode.Offline => "OFFLINE",
            Mode.Host => "HOSTING",
            _ => "JOINED",
        };
        sb.Append(where).Append("   slot ").Append(_client.Slot).Append(_client.IsJoined ? "" : "   (joining...)");
        if (_server != null) sb.Append("   players ").Append(_server.LiveClientCount);
        sb.Append('\n');

        if (world == null)
        {
            sb.Append("connecting: ").Append(_client.Phase);
            _hud.Text = sb.ToString();
            return;
        }

        EconomyHudLine(sb, world);

        // M0 spec section 8: tick, server tick, buffered ticks, stall count, last hash and its result.
        if (_client.StallCount != _lastStallCount) { _lastStallCount = _client.StallCount; _stallShownUntil = Time.GetTicksMsec() + 600; }
        bool stalling = Time.GetTicksMsec() < _stallShownUntil;
        string serverTick = _server != null ? _server.World.Tick.ToString() : "~" + Math.Max(0L, (long)_client.LatestBatchTick - _client.InputDelay);
        sb.Append($"tick {_client.Tick}   server tick {serverTick}   buffered {_client.BufferedTicks}   stalls {_client.StallCount}   ping {_client.LastRttMs:F0} ms");
        if (stalling) sb.Append("   [STALLING: waiting for the server]");
        sb.Append('\n');
        sb.Append($"last hash @{_client.LastHashTick}: {_client.LastHash}   ");
        if (_client.Phase == ClientPhase.Desynced) sb.Append($"DESYNC at tick {_client.Mismatch?.Tick}: the session is halted. Press Esc.");
        else if (_server != null && _server.Halted) sb.Append("DESYNC: the session is halted. Press Esc.");
        else sb.Append("no mismatch reported" + (_server != null ? $" ({_server.HashesChecked} checked by the server)" : ""));
        sb.Append('\n');
        if (_desyncReportPath != null) sb.Append("desync report: ").Append(_desyncReportPath).Append('\n');

        int delivered = 0, working = 0, starved = 0, blocked = 0;
        for (int e = 0; e < world.Entities.HighWater; e++)
        {
            if (!world.Entities.IsAlive(e)) continue;
            world.TryGetDef(world.Entities.TypeOf(e), out var def);
            if (def.Kind == BuildingKind.Sink) delivered += world.Entities.GetA(e);
            else if (def.Kind == BuildingKind.Processor)
            {
                var st = world.GetMachineStatus(e);
                if (st == MachineStatus.Working) working++;
                else if (st == MachineStatus.StarvedInput) starved++;
                else if (st == MachineStatus.BlockedOutput) blocked++;
            }
        }
        sb.Append($"emitted {world.TotalEmitted}   on belts {world.CountItems()}   delivered {delivered}   dropped cmds {world.DroppedCommands}   machines: working {working} starved {starved} blocked {blocked}\n");
        sb.Append($"tool: {(CurrentTool != null ? CurrentTool.Name : "-")}  rot: {_rot}{(_paused ? "   (paused)" : "")}\n");
        sb.Append("[1-0 pick a building  X erase  R rotate ghost  T rotate under cursor  C change recipe  Q stop pasting or put the tool away  (a tool's key toggles it on and off)  F plant  G harvest  H sell what you carry  U buy the greyed building you just picked  Ctrl+C copy  Ctrl+X cut  Ctrl+V paste  Ctrl+S save  Ctrl+O load  O water  K market and unlocks  F1 cheats  WASD or arrows walk  M map mode  Esc menu]\n");
        sb.Append("[left click/drag place  right click remove  middle drag pans  in map mode WASD pans  wheel zoom" + (_mode == Mode.Offline ? "  space pause" : "") + "]");
        _hud.Text = sb.ToString();
        UpdateEconomyUi(world);
    }

    // ---- input -> commands --------------------------------------------------------------------------------

    private (int x, int y) MouseTile()
    {
        Vector2 m = GetGlobalMousePosition();
        return (Mathf.FloorToInt(m.X / Tile), Mathf.FloorToInt(m.Y / Tile));
    }

    // Commands only count once this player's avatar exists; before that the server would drop them.
    private bool CanAct => _client != null && _client.Phase == ClientPhase.Live && _client.IsJoined;

    public override void _UnhandledInput(InputEvent @event)
    {
        if (_client == null) return;

        if (@event is InputEventKey key && key.Pressed && !key.Echo)
        {
            if (BlueprintKey(key)) return;
            if (EconomyKey(key.Keycode)) return;
            switch (key.Keycode)
            {
                case Key.R: _rot = (_rot + 1) & 3; break;
                case Key.Space: if (_mode == Mode.Offline) _paused = !_paused; break;
                case Key.Escape: ReturnToMenu(""); break;
                case Key.T:
                {
                    var (tx, ty) = MouseTile();
                    int e = _world == null ? -1 : _world.EntityAt(tx, ty);
                    if (e >= 0 && CanAct)
                    {
                        EntityId id = _world.Entities.IdOf(e);
                        _client.Submit(CommandType.RotateBuilding, id.Index, id.Generation, (_world.Entities.RotOf(e) + 1) & 3);
                    }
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
                if (_bpMode != BlueprintMode.None) { if (mb.Pressed) BlueprintClick(); else BlueprintRelease(); }
                else if (mb.Pressed) { _lastDragX = int.MinValue; ActAtMouse(); }
                else _lastDragX = int.MinValue;
            }
            else if (mb.ButtonIndex == MouseButton.Right && mb.Pressed)
            {
                if (_bpMode != BlueprintMode.None) CancelBlueprintMode("Stopped.");
                else RemoveAtMouse();
            }
        }
        else if (@event is InputEventMouseMotion mm)
        {
            if (mm.ButtonMask.HasFlag(MouseButtonMask.Middle)) { _mapMode = true; _cam.Position -= mm.Relative / _cam.Zoom; }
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
        if (!CanAct || _bpMode != BlueprintMode.None) return;
        if (CurrentTool == null) return;   // no tool selected: a left click or drag does nothing (this will be the 'empty hand' state)
        var (tx, ty) = MouseTile();
        if (tx == _lastDragX && ty == _lastDragY) return;
        _lastDragX = tx; _lastDragY = ty;
        if (Erasing) { RemoveAtMouse(); return; }
        _client.Submit(CommandType.PlaceBuilding, ToolType(), tx, ty, PlaceRot());
    }

    private void RemoveAtMouse()
    {
        if (!CanAct) return;
        var (tx, ty) = MouseTile();
        int e = _world.EntityAt(tx, ty);
        if (e < 0) return;
        EntityId id = _world.Entities.IdOf(e);
        _client.Submit(CommandType.RemoveBuilding, id.Index, id.Generation);
    }

    // ---- drawing (reads the world, never writes) ----------------------------------------------------------

    private static readonly Vector2[] Dir = { new(1, 0), new(0, 1), new(-1, 0), new(0, -1) };
    private static readonly Color[] Variant =
    {
        new(1.0f, 0.62f, 0.2f), new(0.3f, 0.85f, 0.95f), new(0.9f, 0.4f, 0.85f), new(0.6f, 0.9f, 0.3f),
    };
    private static readonly Color[] PlayerColor =
    {
        new(0.95f, 0.45f, 0.4f), new(0.4f, 0.75f, 0.95f), new(0.95f, 0.85f, 0.35f), new(0.55f, 0.9f, 0.5f), new(0.8f, 0.55f, 0.95f),
    };

    public override void _Draw()
    {
        World world = _world;
        if (world == null) return;

        Transform2D inv = GetCanvasTransform().AffineInverse();
        Rect2 view = inv * GetViewportRect();
        int x0 = Mathf.Max(0, Mathf.FloorToInt(view.Position.X / Tile)), y0 = Mathf.Max(0, Mathf.FloorToInt(view.Position.Y / Tile));
        int x1 = Mathf.Min(world.Width - 1, Mathf.FloorToInt(view.End.X / Tile)), y1 = Mathf.Min(world.Height - 1, Mathf.FloorToInt(view.End.Y / Tile));

        // ground
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                Color c = ((x + y) & 1) == 0 ? new Color(0.15f, 0.17f, 0.16f) : new Color(0.17f, 0.19f, 0.18f);
                DrawRect(new Rect2(x * Tile, y * Tile, Tile, Tile), c);
            }
        for (int cx = 0; cx <= world.ChunksX; cx++)
            DrawLine(new Vector2(cx * World.ChunkSize * Tile, 0), new Vector2(cx * World.ChunkSize * Tile, world.Height * Tile), new Color(0.4f, 0.45f, 0.5f), 2);
        for (int cy = 0; cy <= world.ChunksY; cy++)
            DrawLine(new Vector2(0, cy * World.ChunkSize * Tile), new Vector2(world.Width * Tile, cy * World.ChunkSize * Tile), new Color(0.4f, 0.45f, 0.5f), 2);

        if (_showWater) DrawWaterOverlay(world, x0, y0, x1, y1);

        // buildings
        float t = (world.TicksSinceBeltStep + (float)_pacer.Fraction) / World.BeltStepTicks;
        if (t > 1f) t = 1f;
        for (int e = 0; e < world.Entities.HighWater; e++)
        {
            if (!world.Entities.IsAlive(e)) continue;
            world.TryGetDef(world.Entities.TypeOf(e), out var def);
            int x = world.Entities.XOf(e), y = world.Entities.YOf(e), rot = world.Entities.RotOf(e);
            if (x > x1 + 2 || y > y1 + 2 || x < x0 - 2 || y < y0 - 2) continue;

            switch (def.Kind)
            {
                case BuildingKind.Belt:
                    DrawBeltTile(x, y, rot, new Color(0.24f, 0.25f, 0.29f));
                    break;
                case BuildingKind.Splitter:
                {
                    World.Footprint(def, rot, out int w, out int h);
                    for (int j = 0; j < h; j++) for (int i = 0; i < w; i++) DrawBeltTile(x + i, y + j, rot, new Color(0.2f, 0.32f, 0.5f));
                    DrawRect(new Rect2(x * Tile, y * Tile, w * Tile, h * Tile), new Color(0.5f, 0.7f, 1f), false, 2);
                    break;
                }
                case BuildingKind.Source:
                    DrawRect(new Rect2(x * Tile + 2, y * Tile + 2, Tile - 4, Tile - 4), new Color(0.2f, 0.6f, 0.3f));
                    DrawArrow(new Vector2(x * Tile + Tile / 2f, y * Tile + Tile / 2f), rot, new Color(0.9f, 1f, 0.9f));
                    break;
                case BuildingKind.Sink:
                    DrawRect(new Rect2(x * Tile + 2, y * Tile + 2, Tile - 4, Tile - 4), new Color(0.65f, 0.22f, 0.22f));
                    DrawString(ThemeDB.FallbackFont, new Vector2(x * Tile + 3, y * Tile + 21), world.Entities.GetA(e).ToString(), HorizontalAlignment.Left, Tile - 4, 11, Colors.White);
                    break;
                case BuildingKind.Processor:
                    DrawProcessor(world, e, def, x, y, rot);
                    break;
                default:
                    DrawEconomyBuilding(world, e, def, x, y, rot);
                    break;
            }
        }

        // items, drawn above all belts
        for (int e = 0; e < world.Entities.HighWater; e++)
        {
            if (!world.Entities.IsAlive(e)) continue;
            world.TryGetDef(world.Entities.TypeOf(e), out var def);
            if (def.Kind != BuildingKind.Belt && def.Kind != BuildingKind.Splitter) continue;
            int x = world.Entities.XOf(e), y = world.Entities.YOf(e), rot = world.Entities.RotOf(e);
            World.Footprint(def, rot, out int w, out int h);
            for (int j = 0; j < h; j++) for (int i = 0; i < w; i++) DrawItems(world, x + i, y + j, rot, t);
        }

        // players' avatars
        for (int p = 0; p < Avatars.MaxPlayers; p++)
        {
            if (!world.Avatars.Active[p]) continue;
            Vector2 pos = new(world.Avatars.X[p].Raw / 65536f * Tile, world.Avatars.Y[p].Raw / 65536f * Tile);
            DrawCircle(pos, 9, PlayerColor[p]);
            DrawArc(pos, 9, 0, Mathf.Tau, 20, p == _client.Slot ? Colors.White : Colors.Black, 2);
        }

        DrawGhost(world);
    }

    private void DrawProcessor(World world, int e, BuildingDef def, int x, int y, int rot)
    {
        World.Footprint(def, rot, out int w, out int h);
        Color body = world.GetMachineStatus(e) switch
        {
            MachineStatus.Working => new Color(0.25f, 0.55f, 0.3f),
            MachineStatus.StarvedInput => new Color(0.55f, 0.5f, 0.2f),
            MachineStatus.BlockedOutput => new Color(0.6f, 0.25f, 0.2f),
            _ => new Color(0.3f, 0.3f, 0.35f),
        };
        DrawRect(new Rect2(x * Tile + 2, y * Tile + 2, w * Tile - 4, h * Tile - 4), body);
        DrawRect(new Rect2(x * Tile + 2, y * Tile + 2, w * Tile - 4, h * Tile - 4), new Color(0.85f, 0.9f, 0.85f), false, 2);

        world.TryGetRecipe(world.MachineRecipe(e), out var rec);
        float frac = rec.Ticks > 0 ? (float)world.MachineProgress(e) / rec.Ticks : 0f;
        DrawRect(new Rect2(x * Tile + 6, (y + h) * Tile - 12, (w * Tile - 12) * frac, 5), new Color(0.9f, 0.95f, 0.7f));
        DrawString(ThemeDB.FallbackFont, new Vector2(x * Tile + 6, y * Tile + 15), Pretty(_content.BuildingNames[def.Id]), HorizontalAlignment.Left, w * Tile - 8, 10, new Color(0.9f, 0.95f, 0.9f));
        DrawString(ThemeDB.FallbackFont, new Vector2(x * Tile + 6, y * Tile + 31), $"{world.MachineInput(e)} > {world.MachineOutput(e)}",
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

    private void DrawBeltTile(int x, int y, int rot, Color body)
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

    private void DrawItems(World world, int x, int y, int rot, float t)
    {
        Vector2 d = Dir[rot], p = new(-d.Y, d.X);
        Vector2 center = new(x * Tile + Tile / 2f, y * Tile + Tile / 2f);
        for (int lane = 0; lane < World.Lanes; lane++)
            for (int slot = 0; slot < World.SlotsPerLane; slot++)
            {
                int item = world.ItemAt(x, y, lane, slot);
                if (item == 0) continue;
                float s = slot;
                if (world.ItemMoved(x, y, lane, slot)) s -= 1f - t;      // slide in from the previous slot
                Vector2 pos = center + d * (((s + 0.5f) / World.SlotsPerLane - 0.5f) * Tile) + p * ((lane == 0 ? -0.22f : 0.22f) * Tile);
                DrawRect(new Rect2(pos - new Vector2(4, 4), new Vector2(8, 8)), ItemColor(item));
            }
    }
}
