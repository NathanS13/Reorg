using System;
using System.Collections.Generic;
using Syndicate.Content;
using Syndicate.Sim;

// M0 step 3 result: a console run that places buildings and prints a hash.
// Usage: dotnet run --project src/Sim.Tools -- demo [ticks] [botSeed]
//
// Runs the same seeded bot script on two independent worlds and prints their hashes side by side.
// They must always match. Replay runner, hash diff, soak and benchmark modes are added in steps 7 and 10.

if (args.Length > 0 && args[0] == "belts") return BeltsDemo();
if (args.Length > 0 && args[0] == "process") return ProcessDemo(args.Length > 1 ? args[1] : "data/content.json");

if (args.Length == 0 || args[0] != "demo")
{
    Console.WriteLine("Usage: Sim.Tools demo [ticks=3600] [botSeed=1]  |  Sim.Tools belts  |  Sim.Tools process [content.json]");
    return 1;
}

int ticks = args.Length > 1 ? int.Parse(args[1]) : 3600;
ulong botSeed = args.Length > 2 ? ulong.Parse(args[2]) : 1;

var defs = new[]
{
    default(BuildingDef),
    new BuildingDef(1, 2, 2, true),   // processor
    new BuildingDef(2, 1, 1, true),   // belt
};

List<Command[]> script = BuildBotScript(botSeed, ticks);
var a = new World(4, 4, 2024, defs);
var b = new World(4, 4, 2024, defs);
bool ok = true;

for (int t = 0; t < script.Count; t++)
{
    a.Step(script[t]);
    b.Step(script[t]);
    if ((t + 1) % 600 == 0 || t == script.Count - 1)
    {
        WorldHash ha = a.ComputeHash(), hb = b.ComputeHash();
        bool same = ha.Equals(hb);
        ok &= same;
        Console.WriteLine($"tick {a.Tick,6}  A={ha}  B={hb}  {(same ? "match" : "MISMATCH in " + ha.FirstDifference(hb))}  buildings={a.Entities.AliveCount} applied={a.AppliedCommands} dropped={a.DroppedCommands}");
    }
}

Console.WriteLine(ok ? "OK: both worlds agree at every checkpoint." : "FAILED: worlds diverged.");
return ok ? 0 : 2;

static List<Command[]> BuildBotScript(ulong seed, int ticks)
{
    var rng = Pcg32.Create(seed, 99); // bot RNG, separate from the world RNG
    var script = new List<Command[]>();
    var seq = new uint[Avatars.MaxPlayers + 1];
    for (uint t = 0; t < ticks; t++)
    {
        var cmds = new List<Command>();
        if (t == 0)
        {
            for (byte p = 0; p < 4; p++) cmds.Add(new Command(0, World.ServerPlayer, ++seq[Avatars.MaxPlayers], CommandType.PlayerJoin, p));
        }
        else
        {
            int n = (int)rng.NextBounded(3);
            for (int i = 0; i < n; i++)
            {
                byte p = (byte)rng.NextBounded(4);
                uint s = ++seq[p];
                switch (rng.NextBounded(4))
                {
                    case 0:
                    case 1: cmds.Add(Command.Place(t, p, s, (ushort)(1 + rng.NextBounded(2)), (int)rng.NextBounded(128), (int)rng.NextBounded(128), (int)rng.NextBounded(4))); break;
                    case 2: cmds.Add(Command.Remove(t, p, s, new EntityId((int)rng.NextBounded(40), 1))); break;
                    default: cmds.Add(Command.Move(t, p, s, (int)rng.NextBounded(3) - 1, (int)rng.NextBounded(3) - 1)); break;
                }
            }
        }
        script.Add(cmds.ToArray());
    }
    return script;
}

// M0 step 4 result: a headless run where a counter climbs.
static int BeltsDemo()
{
    var defs = new[]
    {
        default(BuildingDef),
        new BuildingDef(1, 1, 1, true, BuildingKind.Belt),
        new BuildingDef(2, 1, 1, true, BuildingKind.Source, 8),
        new BuildingDef(3, 1, 1, true, BuildingKind.Sink),
    };
    var w = new World(1, 1, 42, defs);
    uint seq = 0;
    w.Step(new[] { new Command(w.Tick, World.ServerPlayer, ++seq, CommandType.PlayerJoin, 0) });
    void Put(ushort type, int x, int y) => w.Step(new[] { Command.Place(w.Tick, 0, ++seq, type, x, y, 0) });
    Put(2, 2, 5);
    for (int x = 3; x <= 12; x++) Put(1, x, 5);
    Put(3, 13, 5);
    for (int t = 0; t < 3000; t++)
    {
        w.Step(default);
        if (w.Tick % 600 == 0)
            Console.WriteLine($"tick {w.Tick,5}  emitted={w.TotalEmitted,4}  on belts={w.CountItems(),3}  delivered={w.Entities.GetA(w.EntityAt(13, 5)),4}  hash={w.ComputeHash()}");
    }
    return 0;
}

// M0 step 6 result: content loaded from data/content.json, a source feeds a processor, a belt carries product to a sink.
static int ProcessDemo(string contentPath)
{
    ContentData content;
    try { content = ContentLoader.LoadFile(contentPath); }
    catch (ContentException e) { Console.WriteLine("content error: " + e.Message); return 1; }
    Console.WriteLine($"content hash {content.Hash:X16}  buildings={content.Buildings.Length - 1} recipes={content.Recipes.Length - 1}");

    var w = content.CreateWorld(1, 1, 42);
    ushort belt = content.BuildingId("belt"), source = content.BuildingId("source"), sink = content.BuildingId("sink"), proc = content.BuildingId("processor");
    uint seq = 0;
    w.Step(new[] { new Command(w.Tick, World.ServerPlayer, ++seq, CommandType.PlayerJoin, 0) });
    void Put(ushort type, int x, int y) => w.Step(new[] { Command.Place(w.Tick, 0, ++seq, type, x, y, 0) });
    Put(source, 2, 5);
    Put(proc, 3, 5);                       // 2x2 at (3..4, 5..6); output tile is (5, 5)
    for (int x = 5; x <= 9; x++) Put(belt, x, 5);
    Put(sink, 10, 5);
    int pe = w.EntityAt(3, 5), se = w.EntityAt(10, 5);
    for (int t = 0; t < 1800; t++)
    {
        w.Step(default);
        if (w.Tick % 300 == 0)
            Console.WriteLine($"tick {w.Tick,5}  raw emitted={w.TotalEmitted,3}  machine {w.GetMachineStatus(pe),-13} in={w.MachineInput(pe)} out={w.MachineOutput(pe)} progress={w.MachineProgress(pe),3}  product delivered={w.Entities.GetA(se)}  hash={w.ComputeHash()}");
    }
    return 0;
}
