using System;
using Reorg.Cli;
using Reorg.Content;

namespace Reorg.Tools.Commands;

/// <summary>
/// <c>economy</c>: farm bots build and run the whole chain on a virtual clock, with one table row per game day. This is the tool for tuning
/// costs, prices and growth times (M1 step 12): change data/content.json, run it, read the timeline.
/// </summary>
internal static class EconomyCommand
{
    public static int Run(Args a)
    {
        var cfg = new EconomySettings
        {
            Minutes = a.GetInt("minutes", 50, 5, 10_000),
            Bots = a.GetInt("bots", 1, 1, 4),
            Seed = a.GetUlong("seed", 1),
            Latency = a.GetInt("latency", 2, 0, 100),
            Jitter = a.GetInt("jitter", 2, 0, 100),
            Gummies = a.Has("gummies"),
        };
        if (a.Has("cash")) cfg.StartingCash = a.GetInt("cash", 0, 0, 100_000_000);
        ContentData content = Common.LoadContent(a);
        a.RejectUnused();

        EconomyResult r = EconomyRunner.Run(content, cfg);
        Console.WriteLine();
        if (r.Passed) { Console.WriteLine("PASS: the farm earned its keep, with no hand-carrying."); return 0; }
        foreach (string f in r.Failures) Console.WriteLine("FAIL: " + f);
        return 2;
    }
}
