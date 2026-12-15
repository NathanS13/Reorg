using System;
using Syndicate.Cli;
using Syndicate.Content;
using Syndicate.Sim;

namespace Syndicate.Tools.Commands;

/// <summary>The smallest working factory: a source feeds a processor, a belt carries the product to a sink.</summary>
internal static class FactoryCommand
{
    public static int Run(Args a)
    {
        int ticks = a.GetInt("ticks", 1800, 1, 10_000_000);
        ContentData content = Common.LoadContent(a);
        a.RejectUnused();

        Console.WriteLine($"content hash {content.Hash:X16}  buildings={content.Buildings.Length - 1} recipes={content.Recipes.Length - 1}");

        World w = content.CreateWorld(1, 1, 42);
        ushort belt = content.BuildingId("belt"), source = content.BuildingId("source"), sink = content.BuildingId("sink"), proc = content.BuildingId("processor");
        uint seq = 0;
        w.Step(new[] { new Command(w.Tick, World.ServerPlayer, ++seq, CommandType.PlayerJoin, 0) });
        void Put(ushort type, int x, int y) => w.Step(new[] { Command.Place(w.Tick, 0, ++seq, type, x, y, 0) });
        Put(source, 2, 5);
        Put(proc, 3, 5);                       // 2x2 at (3..4, 5..6); output tile is (5, 5)
        for (int x = 5; x <= 9; x++) Put(belt, x, 5);
        Put(sink, 10, 5);

        int machine = w.EntityAt(3, 5), sinkEntity = w.EntityAt(10, 5);
        for (int t = 0; t < ticks; t++)
        {
            w.Step(default);
            if (w.Tick % 300 == 0)
                Console.WriteLine($"tick {w.Tick,5}  raw emitted={w.TotalEmitted,3}  machine {w.GetMachineStatus(machine),-13} in={w.MachineInput(machine)} out={w.MachineOutput(machine)} progress={w.MachineProgress(machine),3}  product delivered={w.Entities.GetA(sinkEntity)}  hash={w.ComputeHash()}");
        }
        return 0;
    }
}
