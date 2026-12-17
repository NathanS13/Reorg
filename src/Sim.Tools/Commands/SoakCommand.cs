using System;
using System.IO;
using Reorg.Cli;
using Reorg.Content;

namespace Reorg.Tools.Commands;

internal static class SoakCommand
{
    public static int Run(Args a)
    {
        var cfg = new SoakSettings
        {
            Minutes = a.GetInt("minutes", 60, 1, 10_000),
            Players = a.GetInt("players", 4, 1, 5),
            JoinAtMinute = a.GetInt("join-at-minute", 10, 0, 10_000),
            Latency = a.GetInt("latency", 2, 0, 600),
            Jitter = a.GetInt("jitter", 2, 0, 600),
            InputDelay = a.GetInt("delay", 4, 0, 600),
            ReportEveryMinutes = a.GetInt("report-every", 5, 1, 10_000),
            Seed = a.GetUlong("seed", 1),
            DiagDir = a.Get("diag-dir") ?? "diag",
        };
        // by default about half the bots play the economy and the rest keep throwing random commands
        cfg.FarmBots = a.GetInt("farm-bots", (cfg.Players + 1) / 2, 0, 5);
        if (a.Get("cash") != null) cfg.StartingCash = a.GetInt("cash", 0, 0, 100_000_000);
        var (cx, cy) = a.GetSize("chunks", 2, 2, 32);
        cfg.ChunksX = cx; cfg.ChunksY = cy;
        string? replayPath = a.Get("replay");
        ContentData content = Common.LoadContent(a);
        a.RejectUnused();

        if (cfg.JoinAtMinute >= cfg.Minutes) cfg.JoinAtMinute = 0; // a join after the end would never happen
        if (cfg.Players + (cfg.JoinAtMinute > 0 ? 1 : 0) > 5) throw new ArgException("a server holds 5 players: --players plus the late joiner must be at most 5");

        FileStream? replayFile = null;
        if (replayPath != null)
        {
            string? dir = Path.GetDirectoryName(Path.GetFullPath(replayPath));
            if (dir != null) Directory.CreateDirectory(dir);
            replayFile = new FileStream(replayPath, FileMode.Create, FileAccess.Write, FileShare.Read);
            cfg.ReplayStream = replayFile; // the server closes it
        }

        SoakResult r = SoakRunner.Run(content, cfg);

        Console.WriteLine();
        Console.WriteLine($"{r.Ticks} ticks ({Common.SimTime(r.Ticks)} simulated) in {r.Seconds:F1} s real time, {r.HashesChecked} hashes compared by the server, {r.Entities} buildings at the end");
        Console.WriteLine($"final state hash {r.FinalHash}");
        Console.WriteLine($"markets paid out {Common.Money(r.Revenue)} in all; wallets hold {Common.Money(r.Wallets)} at the end");
        foreach (string f in r.FarmReports) Console.WriteLine("  " + f);
        if (replayPath != null) Console.WriteLine("replay written to " + Path.GetFullPath(replayPath) + "  (check it with: Sim.Tools replay " + replayPath + ")");
        if (r.Passed)
        {
            Console.WriteLine("PASS: zero hash mismatches" + (cfg.JoinAtMinute > 0 ? $"; the late joiner matched {r.JoinerHashes} hashes" : "") + ".");
            return 0;
        }
        foreach (string f in r.Failures) Console.WriteLine("FAIL: " + f);
        return 2;
    }
}
