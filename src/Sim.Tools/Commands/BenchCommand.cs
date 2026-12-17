using System;
using Reorg.Cli;
using Reorg.Content;

namespace Reorg.Tools.Commands;

internal static class BenchCommand
{
    public static int Run(Args a)
    {
        var cfg = new BenchSettings
        {
            Ticks = a.GetInt("ticks", 1200, 10, 10_000_000),
            Warmup = a.GetInt("warmup", 5000, 0, 10_000_000),
            Cells = a.GetInt("cells", 1000, 0, 100_000),
            Loops = a.GetInt("loops", 24, 0, 1_000),
            Plots = a.GetInt("plots", 125, 0, 1_000),
            BudgetMs = a.GetDouble("budget-ms", 8, 0.001, 100_000),
        };
        var (cx, cy) = a.GetSize("chunks", 10, 10, 64);
        cfg.ChunksX = cx; cfg.ChunksY = cy;
        ContentData content = Common.LoadContent(a);
        a.RejectUnused();

        BenchResult r = BenchRunner.Run(content, cfg);
        Console.WriteLine();
        if (r.Passed) { Console.WriteLine($"PASS: worst tick {r.WorstMs:F3} ms with {r.BeltItems} belt items, {r.Machines} machines and {r.Plants} plants."); return 0; }
        foreach (string f in r.Failures) Console.WriteLine("FAIL: " + f);
        return 2;
    }
}
