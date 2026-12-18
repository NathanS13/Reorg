using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Reorg.Content;
using Reorg.Sim;

namespace Reorg.Tools.Commands;

internal sealed class BenchSettings
{
    public int Ticks = 1200;
    /// <summary>Ticks to run before measuring. A belt loop needs about 4,500 ticks for its first item to travel the whole way round.</summary>
    public int Warmup = 5000;
    public int Cells = 1000;
    public int Loops = 24;
    /// <summary>Plots of 16 plants each, with a well and a sprinkler: 125 of them is the 2,000 plants of the M1 speed criterion.</summary>
    public int Plots = 125;
    public double BudgetMs = 8;
    public int ChunksX = 10, ChunksY = 10;
    public TextWriter Out = Console.Out;
}

internal sealed class BenchResult
{
    public readonly List<string> Failures = new();
    public bool Passed => Failures.Count == 0;
    public int Entities, Machines, BeltItems, Plants;
    public long Delivered;
    public double BuildSeconds;
    public double AvgMs, P50Ms, P99Ms, WorstMs;
    public int OverBudget;
}

/// <summary>
/// The large-factory benchmark (M0 spec section 8, exit criterion 5). It builds <c>Cells</c> small processor chains plus
/// <c>Loops</c> belt rings of 36 by 36 tiles, each fed by a source that emits every tick and drained by a sink, so belts stay
/// full and moving. Below them go <c>Plots</c> watered plots, every cell planted (M1: 2,000 plants). Then it times <see cref="World.Step"/> tick by tick. The worst tick is the belt-step tick, so that is the number to watch.
/// </summary>
internal static class BenchRunner
{
    private const int LoopSize = 36;
    private const int LoopPitch = LoopSize + 2;
    private const int CellWidth = 8, CellHeight = 3;
    private const int BatchSize = 500; // placement commands per tick while building
    private const int FarmPitchX = 6, FarmPitchY = 5; // well, sprinkler and a 4x4 plot take 6 by 4 tiles
    private const int BenchCash = 2_000_000_000;     // cents; enough to buy the whole benchmark

    public static BenchResult Run(ContentData content, BenchSettings cfg)
    {
        var result = new BenchResult();
        TextWriter output = cfg.Out;

        // A source that emits every tick, so a belt ring fills as fast as the belt can carry. Added to the shipped content, not part of it.
        var defs = new BuildingDef[content.Buildings.Length + 1];
        Array.Copy(content.Buildings, defs, content.Buildings.Length);
        ushort fastSource = (ushort)content.Buildings.Length;
        defs[fastSource] = new BuildingDef(fastSource, 1, 1, true, BuildingKind.Source, 1);

        ushort belt = content.BuildingId("belt"), source = content.BuildingId("source"), sink = content.BuildingId("sink"), processor = content.BuildingId("processor");
        var world = new World(cfg.ChunksX, cfg.ChunksY, 7, defs, content.Recipes, content.Unlocks);

        int perRow = Math.Max(1, (world.Width - 2) / LoopPitch);
        int loopRows = (cfg.Loops + perRow - 1) / perRow;
        int cellsTop = 2 + loopRows * LoopPitch + 2;
        int cellColumns = Math.Max(1, (world.Width - 2) / CellWidth);
        int cellRows = (cfg.Cells + cellColumns - 1) / cellColumns;
        if (cfg.Loops > 0 && world.Width < LoopPitch + 2) { result.Failures.Add("the world is too narrow for a belt ring; use a larger --chunks"); return result; }
        ushort plot = 0, well = 0, sprinkler = 0;
        if (cfg.Plots > 0)
        {
            plot = content.BuildingId("cannabis_plot"); well = content.BuildingId("well"); sprinkler = content.BuildingId("sprinkler");
        }
        int farmTop = cellsTop + cellRows * CellHeight + 2;
        int farmColumns = Math.Max(1, (world.Width - 2) / FarmPitchX);
        int farmRows = (cfg.Plots + farmColumns - 1) / farmColumns;
        if (cfg.Plots > 0 && farmTop + farmRows * FarmPitchY > world.Height) { result.Failures.Add("the plots do not fit in a " + world.Width + "x" + world.Height + " world; use a larger --chunks or fewer plots"); return result; }
        if (cellsTop + cellRows * CellHeight > world.Height) { result.Failures.Add("the factory does not fit in a " + world.Width + "x" + world.Height + " world; use a larger --chunks or fewer cells and loops"); return result; }

        // ---- commands, in the order they will be applied ----
        var commands = new List<(ushort Type, int X, int Y, int Rot)>();
        var cellSinks = new List<(int X, int Y)>();
        var loopSinks = new List<(int X, int Y)>();

        for (int n = 0; n < cfg.Loops; n++)
        {
            int x0 = 2 + (n % perRow) * LoopPitch, y0 = 2 + (n / perRow) * LoopPitch;
            var path = new List<(ushort Type, int X, int Y, int Rot)> { (fastSource, x0, y0, 0) };
            for (int i = 1; i <= LoopSize - 2; i++) path.Add((belt, x0 + i, y0, 0));                // east along the top
            path.Add((belt, x0 + LoopSize - 1, y0, 1));                                             // corner, turning south
            for (int j = 1; j <= LoopSize - 2; j++) path.Add((belt, x0 + LoopSize - 1, y0 + j, 1));
            path.Add((belt, x0 + LoopSize - 1, y0 + LoopSize - 1, 2));                              // corner, turning west
            for (int i = LoopSize - 2; i >= 1; i--) path.Add((belt, x0 + i, y0 + LoopSize - 1, 2));
            path.Add((belt, x0, y0 + LoopSize - 1, 3));                                             // corner, turning north
            for (int j = LoopSize - 2; j >= 2; j--) path.Add((belt, x0, y0 + j, 3));
            path.Add((sink, x0, y0 + 1, 0));                                                        // the sink is where the source's neighbour would be
            loopSinks.Add((x0, y0 + 1));
            // Belts are updated in entity order, so place the ring downstream-first: a full queue then moves as one.
            for (int i = path.Count - 1; i >= 0; i--) commands.Add(path[i]);
        }

        for (int n = 0; n < cfg.Cells; n++)
        {
            int x = 2 + (n % cellColumns) * CellWidth, y = cellsTop + (n / cellColumns) * CellHeight;
            commands.Add((source, x, y, 0));
            commands.Add((processor, x + 1, y, 0));
            for (int i = 3; i <= 5; i++) commands.Add((belt, x + i, y, 0));
            commands.Add((sink, x + 6, y, 0));
            cellSinks.Add((x + 6, y));
        }

        for (int n = 0; n < cfg.Plots; n++)
        {
            int gx = 2 + (n % farmColumns) * FarmPitchX, gy = farmTop + (n / farmColumns) * FarmPitchY;
            commands.Add((well, gx, gy, 0));
            commands.Add((sprinkler, gx + 1, gy + 1, 0));
            commands.Add((plot, gx + 2, gy, 0));
        }

        // ---- build ----
        var build = Stopwatch.StartNew();
        uint seq = 0;
        world.Step(new[] { new Command(world.Tick, World.ServerPlayer, ++seq, CommandType.PlayerJoin, 0, BenchCash) });
        for (int at = 0; at < commands.Count; at += BatchSize)
        {
            int n = Math.Min(BatchSize, commands.Count - at);
            var batch = new Command[n];
            for (int i = 0; i < n; i++)
            {
                var c = commands[at + i];
                batch[i] = Command.Place(world.Tick, 0, ++seq, c.Type, c.X, c.Y, c.Rot);
            }
            world.Step(batch);
        }
        result.BuildSeconds = build.Elapsed.TotalSeconds;

        int expectedEntities = cfg.Loops * (LoopSize * 4 - 4) + cfg.Cells * 6 + cfg.Plots * 3;
        result.Entities = world.Entities.AliveCount;
        result.Machines = cfg.Cells;
        if (result.Entities != expectedEntities)
            result.Failures.Add("only " + result.Entities + " of " + expectedEntities + " buildings were placed; some commands were rejected");

        output.WriteLine($"bench: {cfg.Loops} belt rings of {LoopSize}x{LoopSize}, {cfg.Cells} processor chains and {cfg.Plots} watered plots, {result.Entities} buildings in a {world.Width}x{world.Height} world (built in {result.BuildSeconds:F1} s)");

        // ---- warm up, then measure ----
        result.Plants = world.PlantEverything();
        output.WriteLine($"plants in the ground: {result.Plants}");
        output.WriteLine($"warming up for {cfg.Warmup} ticks so the belts fill...");
        for (int t = 0; t < cfg.Warmup; t++) world.Step(default);
        result.BeltItems = world.CountItems();
        output.WriteLine($"belt items on the belts: {result.BeltItems}");

        GC.Collect();
        GC.WaitForPendingFinalizers();
        var ms = new double[cfg.Ticks];
        double toMs = 1000.0 / Stopwatch.Frequency;
        for (int t = 0; t < cfg.Ticks; t++)
        {
            long start = Stopwatch.GetTimestamp();
            world.Step(default);
            ms[t] = (Stopwatch.GetTimestamp() - start) * toMs;
        }

        double sum = 0, worst = 0;
        foreach (double v in ms)
        {
            sum += v;
            if (v > worst) worst = v;
            if (v > cfg.BudgetMs) result.OverBudget++;
        }
        var sorted = (double[])ms.Clone();
        Array.Sort(sorted);
        result.AvgMs = sum / ms.Length;
        result.P50Ms = sorted[(sorted.Length - 1) / 2];
        result.P99Ms = sorted[Math.Min(sorted.Length - 1, (int)Math.Ceiling(sorted.Length * 0.99) - 1)];
        result.WorstMs = worst;

        foreach (var s in cellSinks) result.Delivered += world.Entities.GetA(world.EntityAt(s.X, s.Y));
        long ringDelivered = 0;
        foreach (var s in loopSinks) ringDelivered += world.Entities.GetA(world.EntityAt(s.X, s.Y));

        output.WriteLine($"{cfg.Ticks} timed ticks: average {result.AvgMs:F3} ms, median {result.P50Ms:F3} ms, 99th percentile {result.P99Ms:F3} ms, worst {result.WorstMs:F3} ms  (budget {cfg.BudgetMs:F1} ms, a tick at 60 per second is 16.7 ms)");
        output.WriteLine($"{result.OverBudget} ticks went over budget. Machines delivered {result.Delivered} products and the belt rings delivered {ringDelivered} items so far, so the factory was really running.");
        output.WriteLine($"state hash {world.ComputeHash()}");
#if DEBUG
        output.WriteLine("NOTE: this is a Debug build. Run with -c Release for numbers that mean anything.");
#endif

        if (cfg.Plots >= 125 && result.Plants < 2_000) result.Failures.Add("only " + result.Plants + " plants (the target is 2,000)");
        if (result.BeltItems < 20_000 && cfg.Loops >= 24) result.Failures.Add("only " + result.BeltItems + " belt items (the target is 20,000)");
        if (result.WorstMs > cfg.BudgetMs) result.Failures.Add("the worst tick took " + result.WorstMs.ToString("F3") + " ms, over the " + cfg.BudgetMs.ToString("F1") + " ms budget");
        if (cfg.Cells > 0 && result.Delivered == 0) result.Failures.Add("no machine delivered anything, so the machines were not running");
        return result;
    }
}
