using System.Collections.Generic;
using Godot;
using Reorg.Net;
using Reorg.Sim;

namespace Reorg.Client;

// Test scenes (offline only), so a playtest does not have to build everything by hand or wait five minutes for a crop.
// Everything is set up through ordinary commands; nothing is written into the world from the client.
//
// M1 scenes
//   Mechanics:   the demo belts, an empty watered plot under the avatar (F to plant, G to harvest, H to sell), a flower line
//                (plot, well, sprinkler, planter, harvester, belts, dryer, trimmer, packager, flower dealer) and a gummy line
//                (the same start, then dryer, grinder, mixer with two suppliers, mold line, packager, gummy dealer).
//   Grown:       the same, but the plot under the avatar is already planted, and the world is run forward until every crop is
//                a few game hours from ripe. The fast-forward runs the real server and client ticks, so it is the same world a
//                player would reach by waiting.
//
// M2 scenes (each prints what to try in the hint line at the bottom for the first minute and a half)
//   Progression: $700, a flower line, nothing unlocked. Pick a locked building, press U, open the K panel for the unlock list.
//   Blueprints:  $4,000, gummy line unlocked, a flower line and a gummy line built, empty ground to the right. Copy and paste.
//   Fronts:      $3,000, gummy line unlocked, three lines side by side: flower to a dealer, flower to a front, gummies to a front.
//   Extras:      $4,000, every unlock bought, a pre-roll line and a wax line. Crops nearly ripe in the last three.
//   Limits:      $3,000, three flower lines merging into one flower front. A real line makes only a few bags a day, so the scene is for
//                the F1 cheat 'Carry 40 flower bags' (walk up, press H over the front): the hourly cap of 3 fills at once. Crops nearly ripe.
public partial class Main
{
    private enum Scene { None, Mechanics, Grown, Progression, Blueprints, Fronts, Extras, Limits }

    private Scene _scene = Scene.None;
    private int _sceneStage;
    private long _sceneTick;
    private long _ffTarget;
    private long _ffFrom;
    private bool _sceneCashNext;
    private int _sceneCash = SceneCash;
    private string _sceneNote = "";
    private double _sceneNoteUntil;

    private const int SceneCash = 300_000;          // $3,000
    private const int HandX = 30, HandY = 30;       // the 4x4 plot the avatar stands on
    private const int GummyPackagerX = 25, GummyPackagerY = 35;
    private const long RipenTicks = 36L * 500;      // GrowHours * ticks per game hour
    private const long GrownLeadTicks = 3L * 500;   // stop this far short of ripe

    // what each scene needs
    private sealed class SceneSpec
    {
        public int Cash = SceneCash;
        public bool Demo;                           // the M0 demo belts
        public bool HandPlot;                       // the watered plot under the avatar
        public bool PlantHand;                      // ... already planted
        public bool FastForward;                    // run the world to just before the crops ripen
        public string[] Unlocks = System.Array.Empty<string>();
        public (int X, int Y)[] Probes = System.Array.Empty<(int, int)>();   // tiles that must hold a building before the scene counts as built
        public (int X, int Y)[] GummyPackagers = System.Array.Empty<(int, int)>();   // packagers to switch to the gummy recipe
        public Vector2 Camera = new(24 * Tile, 28 * Tile);
        public string Note = "";
        public string Ready = "";
    }

    private SceneSpec _spec = new();

    private SceneSpec SpecFor(Scene scene)
    {
        switch (scene)
        {
            case Scene.Mechanics:
            case Scene.Grown:
                return new SceneSpec
                {
                    Cash = SceneCash, Demo = true, HandPlot = true, PlantHand = scene == Scene.Grown, FastForward = scene == Scene.Grown,
                    Unlocks = new[] { "gummy_line" },
                    Probes = new[] { (GummyPackagerX, GummyPackagerY), (HandX, HandY), (27, 35) },
                    GummyPackagers = new[] { (GummyPackagerX, GummyPackagerY) },
                    Ready = "Crops are nearly ripe. Harvest the plot under you with G, then sell with H.",
                };
            case Scene.Progression:
                return new SceneSpec
                {
                    Cash = 70_000, FastForward = true,
                    Probes = new[] { (23, 25) },
                    Note = "PROGRESSION: nothing is unlocked. Pick a greyed building (it says what it costs), press U to buy, and K lists all three unlocks. Gummy $150, Pre-roll $100, Extracts $300 (needs gummy). The flower line pays for them.",
                    Ready = "Crops are nearly ripe. Wait for the flower line to sell, then buy unlocks with U.",
                    Camera = new Vector2(18 * Tile, 26 * Tile),
                };
            case Scene.Blueprints:
                return new SceneSpec
                {
                    Cash = 400_000,
                    Unlocks = new[] { "gummy_line" },
                    Probes = new[] { (23, 25), (27, 35), (GummyPackagerX, GummyPackagerY) },
                    GummyPackagers = new[] { (GummyPackagerX, GummyPackagerY) },
                    Note = "BLUEPRINTS: Ctrl+C, then hold left click and drag a box around a whole line; letting go copies it and starts paste mode (Ctrl+X cuts instead). Move the mouse (blue = places, red = skipped), R turns it, left click builds it. Ctrl+S saves, Ctrl+O loads the next saved file.",
                    Camera = new Vector2(30 * Tile, 29 * Tile),
                };
            case Scene.Fronts:
                return new SceneSpec
                {
                    Cash = SceneCash, FastForward = true,
                    Unlocks = new[] { "gummy_line" },
                    Probes = new[] { (23, 15), (23, 25), (27, 35), (GummyPackagerX, GummyPackagerY) },
                    GummyPackagers = new[] { (GummyPackagerX, GummyPackagerY) },
                    Note = "FRONTS: top line sells bags to a dealer, the middle to a front (1.5x price, 3 bags an hour, label shows used/capacity), the bottom sells gummy packs to a front (6 an hour). Press K to watch the shared price fall.",
                    Ready = "Crops are nearly ripe. Watch the three ends: the fronts show used/capacity and refuse more until the next hour.",
                    Camera = new Vector2(20 * Tile, 26 * Tile),
                };
            case Scene.Limits:
                return new SceneSpec
                {
                    Cash = SceneCash, FastForward = true,
                    Probes = new[] { (LimitFrontX, LimitFrontY), (LimitCollectX, 11), (LimitCollectX, 31), (22, 21) },
                    Note = "LIMITS: a real line only makes a few bags a day, so use the cheats (F1): 'Carry 40 flower bags', walk up to the flower front in the middle and press H with the mouse over it. It takes 3 and refuses the rest until the next game hour (label shows used/capacity). Press H again each hour, or put a flower dealer next to it to see the overflow sell at the normal price. K shows the shared price.",
                    Ready = "Crops are nearly ripe. Once the lines start bagging, the front takes 3 an hour and the rest waits on the belts.",
                    Camera = new Vector2(20 * Tile, 21 * Tile),
                };
            default:
                return new SceneSpec
                {
                    Cash = 400_000, FastForward = true,
                    Unlocks = new[] { "gummy_line", "roll_line", "extracts" },
                    Probes = new[] { (23, 15), (25, 25) },
                    Note = "EXTRAS: top line makes pre-rolls (roller + paper supplier), bottom line makes wax then jars (grinder, extractor + solvent supplier, jarrer). Each ends in its own dealer; K shows their prices.",
                    Ready = "Crops are nearly ripe. Pre-rolls sell at the top dealer, wax jars at the bottom one.",
                    Camera = new Vector2(18 * Tile, 21 * Tile),
                };
        }
    }

    private void StartScene(Scene scene)
    {
        SceneSpec spec = SpecFor(scene);
        bool demo = _wantDemo;
        _wantDemo = spec.Demo;
        _sceneCashNext = true;
        _sceneCash = spec.Cash;
        StartLocal(Mode.Offline, 0);   // (this resets the scene state, so set it afterwards)
        _wantDemo = demo;
        _sceneCashNext = false;
        if (_client == null) return;
        _scene = scene;
        _spec = spec;
        _sceneStage = 0;
        _ffTarget = 0;
        _sceneNote = "";
        _mapMode = false;   // WASD walks you; the camera stays on the layout until you first move, and M frees it
        _followHold = true;
        _cam.Position = spec.Camera;
        _cam.Zoom = new Vector2(0.6f, 0.6f);
    }

    private void Put(string name, int x, int y, int rot = 0) =>
        _client.Submit(CommandType.PlaceBuilding, _content.BuildingId(name), x, y, rot);

    /// <summary>Plot at (x, y), well, sprinkler, planter, harvester and two belts on the row below the plot's top row.</summary>
    private void FarmStart(int x, int y)
    {
        int row = y + 1;
        Put("cannabis_plot", x, y);
        Put("well", x - 2, y);
        Put("sprinkler", x - 1, y + 1);
        Put("planter", x - 1, y + 2);
        Put("harvester", x + 4, row);
        Put("belt", x + 5, row);
        Put("belt", x + 6, row);
    }

    /// <summary>Dryer, trimmer, packager, then the given end building (a flower dealer or a flower front). Ends at x + 15.</summary>
    private void FlowerLine(int x, int y, string end)
    {
        int row = y + 1;
        FarmStart(x, y);
        Put("dryer", x + 7, row);
        Put("trimmer", x + 9, row);
        Put("packager", x + 11, row);
        if (end.Length > 0) Put(end, x + 13, row);
    }

    private const int LimitCollectX = 26, LimitFrontX = 26, LimitFrontY = 21;

    /// <summary>Three flower lines (belt rows 11, 21, 31) with no end building; belts carry the bags to one front at (26, 21).</summary>
    private void LimitsLayout()
    {
        foreach (int y in new[] { 10, 20, 30 })
        {
            FlowerLine(10, y, "");
            int row = y + 1;
            for (int x = 23; x <= 25; x++) Put("belt", x, row, 0);     // the packager's bags run east to the collector
        }
        for (int y = 11; y <= 20; y++) Put("belt", LimitCollectX, y, 1);   // the top line turns down into the front
        for (int y = 31; y >= 23; y--) Put("belt", LimitCollectX, y, 3);   // the bottom line turns up into it
        Put("flower_front", LimitFrontX, LimitFrontY);                     // the middle line runs straight in from the west
    }

    /// <summary>Dryer, grinder, mixer with two suppliers, mold line, packager (switched to gummy packs later), then the end building. Ends at x + 19.</summary>
    private void GummyLine(int x, int y, string end)
    {
        int row = y + 1;
        FarmStart(x, y);
        Put("dryer", x + 7, row);
        Put("grinder", x + 9, row);
        Put("mixer", x + 11, row);
        Put("sweet_supplier", x + 11, row - 1, 1);   // faces down into the mixer
        Put("gel_supplier", x + 12, row + 2, 3);     // faces up into the mixer
        Put("mold_line", x + 13, row);
        Put("packager", x + 15, row);
        Put(end, x + 17, row);
    }

    /// <summary>Dryer, trimmer, roller with a paper supplier under it, pre-roll dealer.</summary>
    private void PrerollLine(int x, int y)
    {
        int row = y + 1;
        FarmStart(x, y);
        Put("dryer", x + 7, row);
        Put("trimmer", x + 9, row);
        Put("roller", x + 11, row);
        Put("paper_supplier", x + 11, row + 2, 3);
        Put("preroll_dealer", x + 13, row);
    }

    /// <summary>Dryer, grinder, extractor with a solvent supplier under it, jarrer, wax dealer.</summary>
    private void WaxLine(int x, int y)
    {
        int row = y + 1;
        FarmStart(x, y);
        Put("dryer", x + 7, row);
        Put("grinder", x + 9, row);
        Put("extractor", x + 11, row);
        Put("solvent_supplier", x + 11, row + 2, 3);
        Put("jarrer", x + 13, row);
        Put("wax_dealer", x + 15, row);
    }

    private void SceneLayout()
    {
        foreach (string unlock in _spec.Unlocks) _client.Submit(CommandType.Unlock, _content.UnlockId(unlock));   // each has to be bought before its buildings can be placed

        if (_spec.HandPlot)
        {
            Put("cannabis_plot", HandX, HandY);
            Put("well", HandX - 2, HandY);
            Put("sprinkler", HandX - 1, HandY + 1);
        }

        switch (_scene)
        {
            case Scene.Mechanics:
            case Scene.Grown:
            case Scene.Blueprints:
                FlowerLine(10, 24, "flower_dealer");      // belt row 25, dealer at (23, 25)
                GummyLine(10, 34, "gummy_dealer");        // belt row 35, packager at (25, 35), dealer at (27, 35)
                break;
            case Scene.Progression:
                FlowerLine(10, 24, "flower_dealer");
                break;
            case Scene.Fronts:
                FlowerLine(10, 14, "flower_dealer");      // dealer at (23, 15)
                FlowerLine(10, 24, "flower_front");       // front at (23, 25)
                GummyLine(10, 34, "gummy_front");         // front at (27, 35)
                break;
            case Scene.Limits:
                LimitsLayout();
                break;
            default:
                PrerollLine(10, 14);                      // dealer at (23, 15)
                WaxLine(10, 24);                          // dealer at (25, 25)
                break;
        }
    }

    // Called every frame once the client has joined.
    private void RunScene()
    {
        if (_scene == Scene.None || _client?.World == null) return;
        World w = _client.World;

        switch (_sceneStage)
        {
            case 0:
                SceneLayout();
                _sceneStage = 1;
                break;

            case 1:
            {
                // wait until the last things placed exist, then do what needs their ids
                foreach (var (px, py) in _spec.Probes) if (w.EntityAt(px, py) < 0) return;

                ushort type = 0;
                foreach (var (px, py) in _spec.GummyPackagers)
                {
                    int packager = w.EntityAt(px, py);
                    type = w.Entities.TypeOf(packager);
                    int last = -1;
                    for (int r = 1; r < _content.Recipes.Length; r++)
                        if (_content.Recipes[r].Machine == type) last = r;   // the gummy recipe is declared after the flower one
                    if (last > 0)
                    {
                        EntityId id = w.Entities.IdOf(packager);
                        _client.Submit(CommandType.ConfigureMachine, id.Index, id.Generation, last);
                    }
                }

                if (_spec.PlantHand)
                    for (int dy = 0; dy < 4; dy++)
                        for (int dx = 0; dx < 4; dx++)
                            _client.Submit(CommandType.PlantSeed, HandX + dx, HandY + dy);

                _sceneTick = w.Tick;
                _sceneStage = 2;
                break;
            }

            case 2:
                // give the planters and the hand-planted seeds a moment to land, then fast-forward
                if (w.Tick < _sceneTick + 120) break;
                if (_spec.FastForward)
                {
                    _ffFrom = w.Tick;
                    _ffTarget = w.Tick + RipenTicks - GrownLeadTicks;
                }
                else StartNote();
                _sceneStage = 3;
                _sceneLogTick = w.Tick;
                break;

            case 3:
                // a line in the console now and then, so a run without a screen can still tell whether the scene came up right
                if (_ffTarget == 0 && w.Tick >= _sceneLogTick + 1800)
                {
                    _sceneLogTick = w.Tick;
                    GD.Print($"scene {_scene}: tick {w.Tick}, {w.Entities.AliveCount} buildings, {w.DroppedCommands} dropped commands, cash {w.Balance(_client.Slot)}, markets paid {w.MarketRevenue()}{SceneDetail(w)}");
                }
                break;
        }
    }

    private long _sceneLogTick;

    /// <summary>True while a test scene is still building itself or fast-forwarding to ripe crops.</summary>
    private bool SceneSettling => _scene != Scene.None && (_sceneStage < 3 || _ffTarget != 0);

    // for the console log: what each dealer and front has taken so far
    private string SceneDetail(World w)
    {
        var sb = new System.Text.StringBuilder();
        for (int e = 0; e < w.Entities.HighWater; e++)
        {
            if (!w.Entities.IsAlive(e) || !w.TryGetDef(w.Entities.TypeOf(e), out var def)) continue;
            if (def.Kind == BuildingKind.Front) sb.Append($"; {_content.BuildingNames[def.Id]} sold {w.DealerSold(e)} (this hour {w.FrontUsed(e)}/{def.Capacity})");
            else if (def.Kind == BuildingKind.Dealer && w.DealerSold(e) > 0) sb.Append($"; {_content.BuildingNames[def.Id]} sold {w.DealerSold(e)}");
        }
        return sb.ToString();
    }

    private void StartNote()
    {
        _sceneNote = _spec.Note;
        _sceneNoteUntil = Time.GetTicksMsec() / 1000.0 + 90.0;
    }

    // Runs the server and the client as fast as possible for a slice of a frame. Returns true while still fast-forwarding.
    private bool FastForward()
    {
        if (_ffTarget == 0 || _server == null || _client?.World == null) return false;
        World w = _client.World;
        int budget = 1500;
        while (budget-- > 0 && w.Tick < _ffTarget)
        {
            _server.Tick();
            _client.Poll();
            while (w.Tick < _ffTarget && _client.TryStep()) { }
            _server.Poll();   // read the client's hash report for this tick, or the server decides the client fell behind
        }
        if (w.Tick >= _ffTarget)
        {
            _ffTarget = 0;
            Flash(_spec.Ready.Length > 0 ? _spec.Ready : "Crops are nearly ripe.");
            StartNote();
            return false;
        }
        long done = w.Tick - _ffFrom, total = _ffTarget - _ffFrom;
        Flash($"Growing the crops... {100 * done / total}%");
        return true;
    }
}
