using System.Collections.Generic;
using Godot;
using Reorg.Net;
using Reorg.Sim;

namespace Reorg.Client;

// Test scenes (offline only), so a playtest does not have to build everything by hand or wait five minutes for a crop.
//
//   Mechanics: the demo belts, an empty watered plot under the avatar (F to plant, G to harvest, H to sell), a flower line
//              (plot, well, sprinkler, planter, harvester, belts, dryer, trimmer, packager, flower dealer) and a gummy line
//              (the same start, then dryer, grinder, mixer with two suppliers, mold line, packager, gummy dealer).
//   Grown:     the same, but the plot under the avatar is already planted, and the world is run forward until every crop is
//              a few game hours from ripe. The fast-forward runs the real server and client ticks, so it is the same world a
//              player would reach by waiting.
//
// Everything is set up through ordinary commands; nothing is written into the world from the client.
public partial class Main
{
    private enum Scene { None, Mechanics, Grown }

    private Scene _scene = Scene.None;
    private int _sceneStage;
    private long _sceneTick;
    private long _ffTarget;
    private long _ffFrom;
    private bool _sceneCashNext;

    private const int SceneCash = 300_000;          // $3,000
    private const int HandX = 30, HandY = 30;       // the 4x4 plot the avatar stands on
    private const int GummyPackagerX = 25, GummyPackagerY = 35;
    private const long RipenTicks = 36L * 500;      // GrowHours * ticks per game hour
    private const long GrownLeadTicks = 3L * 500;   // stop this far short of ripe

    private void StartScene(Scene scene)
    {
        bool demo = _wantDemo;
        _wantDemo = true;
        _sceneCashNext = true;
        StartLocal(Mode.Offline, 0);   // (this resets the scene state, so set it afterwards)
        _wantDemo = demo;
        _sceneCashNext = false;
        if (_client == null) return;
        _scene = scene;
        _sceneStage = 0;
        _ffTarget = 0;
        _cam.Position = new Vector2(24 * Tile, 28 * Tile);
        _cam.Zoom = new Vector2(0.6f, 0.6f);
    }

    private void SceneLayout()
    {
        void Put(string name, int x, int y, int rot = 0) =>
            _client.Submit(CommandType.PlaceBuilding, _content.BuildingId(name), x, y, rot);

        _client.Submit(CommandType.Unlock, _content.UnlockId("gummy_line"));   // the gummy line has to be bought before it can be built

        // the plot under the avatar
        Put("cannabis_plot", HandX, HandY);
        Put("well", HandX - 2, HandY);
        Put("sprinkler", HandX - 1, HandY + 1);

        // flower line: plot at (10,24), belt row 25
        FarmStart(10, 24);
        Put("dryer", 17, 25);
        Put("trimmer", 19, 25);
        Put("packager", 21, 25);
        Put("flower_dealer", 23, 25);

        // gummy line: plot at (10,34), belt row 35
        FarmStart(10, 34);
        Put("dryer", 17, 35);
        Put("grinder", 19, 35);
        Put("mixer", 21, 35);
        Put("sweet_supplier", 21, 34, 1);   // faces up into the mixer
        Put("gel_supplier", 22, 37, 3);     // faces down into the mixer
        Put("mold_line", 23, 35);
        Put("packager", GummyPackagerX, GummyPackagerY);
        Put("gummy_dealer", 27, 35);

        void FarmStart(int x, int y)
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
                int packager = w.EntityAt(GummyPackagerX, GummyPackagerY);
                int plot = w.EntityAt(HandX, HandY);
                int dealer = w.EntityAt(27, 35);
                if (packager < 0 || plot < 0 || dealer < 0) break;

                ushort type = w.Entities.TypeOf(packager);
                int last = -1;
                for (int r = 1; r < _content.Recipes.Length; r++)
                    if (_content.Recipes[r].Machine == type) last = r;   // the gummy recipe is declared after the flower one
                if (last > 0)
                {
                    EntityId id = w.Entities.IdOf(packager);
                    _client.Submit(CommandType.ConfigureMachine, id.Index, id.Generation, last);
                }

                if (_scene == Scene.Grown)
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
                if (_scene == Scene.Grown)
                {
                    _ffFrom = w.Tick;
                    _ffTarget = w.Tick + RipenTicks - GrownLeadTicks;
                }
                _sceneStage = 3;
                break;
        }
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
            Flash("Crops are nearly ripe. Harvest the plot under you with G, then sell with H.");
            return false;
        }
        long done = w.Tick - _ffFrom, total = _ffTarget - _ffFrom;
        Flash($"Growing the crops... {100 * done / total}%");
        return true;
    }
}
