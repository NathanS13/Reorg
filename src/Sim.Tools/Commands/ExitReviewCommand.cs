using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Reorg.Cli;
using Reorg.Content;
using Reorg.Sim;

namespace Reorg.Tools.Commands;

/// <summary>
/// Measures the six M0 exit criteria (M0 spec section 1) in one run and prints PASS or FAIL for each. The two soaks run on a
/// virtual clock, so a 60-minute session takes minutes. Criterion 3 also needs a second machine: the review prints the hash to compare.
/// </summary>
internal static class ExitReviewCommand
{
    private sealed class Check
    {
        public readonly int Number;
        public readonly string Name;
        public bool Passed;
        public string Detail = "not run";
        public Check(int number, string name) { Number = number; Name = name; }
    }

    public static int Run(Args a)
    {
        bool quick = a.Has("quick");
        int minutes = a.GetInt("minutes", quick ? 5 : 60, 2, 10_000);
        ulong seed = a.GetUlong("seed", 1);
        string? reportPath = a.Get("report");
        string replayPath = a.GetString("replay", Path.Combine("sessions", "exit-review.replay"));
        ContentData content = Common.LoadContent(a);
        a.RejectUnused();

        int joinAt = quick ? 1 : 10;
        if (joinAt >= minutes) joinAt = Math.Max(1, minutes / 2);

        var checks = new[]
        {
            new Check(1, $"Two clients and a headless server run {minutes} minutes with zero hash mismatches"),
            new Check(2, $"A third client joins at minute {joinAt} and matches every hash afterwards"),
            new Check(3, "A recorded session replays to the identical final state hash"),
            new Check(4, "Save, then load, then continue gives the same hashes as an uninterrupted run"),
            new Check(5, "20,000 belt items and 1,000 machines simulate within 8 ms per tick"),
            new Check(6, "Placing machines and belts with four players at once never desyncs"),
        };

        var total = Stopwatch.StartNew();
        Console.WriteLine($"M0 exit review, {minutes} simulated minutes per soak{(quick ? " (quick mode)" : "")}, content hash {content.Hash:X16}");
        Console.WriteLine();

        // ---- criteria 1 and 2: two bots plus a joiner, recorded ----
        Console.WriteLine("[1, 2] soak with two bots and a late joiner");
        var recording = new MemoryStream();
        SoakResult soakA = SoakRunner.Run(content, new SoakSettings { Minutes = minutes, Players = 2, JoinAtMinute = joinAt, Seed = seed, ReplayStream = recording, DiagDir = "diag", FarmBots = 1 });
        checks[0].Passed = soakA.Passed;
        checks[0].Detail = soakA.Passed ? $"{soakA.Ticks} ticks, {soakA.HashesChecked} hashes compared, no mismatch" : string.Join("; ", soakA.Failures);
        checks[1].Passed = soakA.Passed && soakA.JoinerHashes > 0;
        checks[1].Detail = soakA.Passed ? $"the joiner reported {soakA.JoinerHashes} hashes, all equal to the others" : "the soak failed, see criterion 1";
        Console.WriteLine();

        // ---- criteria 3 and 4: use the recorded session ----
        Console.WriteLine("[3, 4] replay and save/load checks on the recorded session");
        ReplayData? replay = null;
        try { replay = ReplayWriter.Read(recording.ToArray()); }
        catch (InvalidDataException e) { checks[2].Detail = checks[3].Detail = "the recording is unreadable: " + e.Message; }

        if (replay != null)
        {
            CheckReplay(checks[2], replay, content, soakA, replayPath, recording.ToArray());
            CheckSaveLoad(checks[3], replay, content);
        }
        Console.WriteLine();

        // ---- criterion 5: benchmark ----
        Console.WriteLine("[5] large-factory benchmark");
        BenchResult bench = BenchRunner.Run(content, new BenchSettings());
        checks[4].Passed = bench.Passed;
        checks[4].Detail = bench.Passed
            ? $"worst tick {bench.WorstMs:F3} ms (average {bench.AvgMs:F3}, 99th percentile {bench.P99Ms:F3}) with {bench.BeltItems} belt items and {bench.Machines} machines"
            : string.Join("; ", bench.Failures);
        Console.WriteLine();

        // ---- criterion 6: four bots ----
        Console.WriteLine("[6] soak with four bots");
        SoakResult soakB = SoakRunner.Run(content, new SoakSettings { Minutes = minutes, Players = 4, JoinAtMinute = 0, Seed = seed + 1000, DiagDir = "diag", FarmBots = 2 });
        checks[5].Passed = soakB.Passed;
        checks[5].Detail = soakB.Passed ? $"{soakB.Ticks} ticks, {soakB.HashesChecked} hashes compared, {soakB.Entities} buildings placed, no mismatch" : string.Join("; ", soakB.Failures);
        Console.WriteLine();

        // ---- summary ----
        Console.WriteLine("Exit criteria");
        Console.WriteLine("-------------");
        bool all = true;
        foreach (Check c in checks)
        {
            Console.WriteLine($"{c.Number}. {(c.Passed ? "PASS" : "FAIL")}  {c.Name}");
            Console.WriteLine("          " + c.Detail);
            all &= c.Passed;
        }
        Console.WriteLine();
        Console.WriteLine($"Finished in {total.Elapsed.TotalMinutes:F1} minutes. " + (all ? "All six criteria pass on this machine." : "Not all criteria pass."));
        Console.WriteLine("Still manual: run the replay on a second machine or operating system and compare the final hash (criterion 3), and do the mutation check described in docs/M0-EXIT-REVIEW.md.");

        if (reportPath != null)
        {
            string? dir = Path.GetDirectoryName(Path.GetFullPath(reportPath));
            if (dir != null) Directory.CreateDirectory(dir);
            File.WriteAllText(reportPath, BuildReport(checks, minutes, quick, content, total.Elapsed));
            Console.WriteLine("Report written to " + Path.GetFullPath(reportPath));
        }
        return all ? 0 : 2;
    }

    // Criterion 3: the server's own recording, replayed from scratch, must end on the hash the live session ended on.
    private static void CheckReplay(Check check, ReplayData replay, ContentData content, SoakResult soak, string path, byte[] bytes)
    {
        ReplayResult r = ReplayRunner.Run(replay, content.Buildings, content.Recipes, out World _);
        var problems = new List<string>();
        if (!replay.Complete) problems.Add("the recording has no end marker");
        if (!r.Ok) problems.Add($"a recorded hash did not match at tick {r.MismatchTick} ('{r.MismatchArea}')");
        if (r.EndTick != soak.ServerTick && soak.Passed) problems.Add($"the replay ends at tick {r.EndTick}, the live server at {soak.ServerTick}");
        if (soak.Passed && !r.FinalHash.Equals(soak.FinalHash)) problems.Add($"final hash {r.FinalHash} differs from the live session's {soak.FinalHash}");

        string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (dir != null) Directory.CreateDirectory(dir);
        File.WriteAllBytes(path, bytes);

        check.Passed = problems.Count == 0;
        check.Detail = check.Passed
            ? $"{r.HashesChecked} recorded hashes matched; final hash {r.FinalHash} at tick {r.EndTick}. Second machine: copy {path} there and run 'Sim.Tools replay {path}'; it must print the same final hash."
            : string.Join("; ", problems);
    }

    // Criterion 4: stop at a tick, save, load the save, carry on, and compare with a world that never stopped.
    private static void CheckSaveLoad(Check check, ReplayData replay, ContentData content)
    {
        ReplayHeader h = replay.Header;
        var expected = new Dictionary<uint, WorldHash>();
        var straight = new World(h.ChunksX, h.ChunksY, h.Seed, content.Buildings, content.Recipes);
        foreach (Command[] batch in replay.Batches)
        {
            straight.Step(batch);
            if (straight.Tick % 60 == 0) expected[straight.Tick] = straight.ComputeHash();
        }

        var details = new List<string>();
        var problems = new List<string>();
        uint end = (uint)replay.Batches.Count;
        // Two save points, deliberately not on a hash tick.
        foreach (uint split in new[] { end / 3 + 7, end * 2 / 3 + 13 })
        {
            if (split >= end) continue;
            var world = new World(h.ChunksX, h.ChunksY, h.Seed, content.Buildings, content.Recipes);
            int i = 0;
            for (; i < replay.Batches.Count && world.Tick < split; i++) world.Step(replay.Batches[i]);
            byte[] saved = world.SnapshotBytes();
            world = World.ReadSnapshot(saved, content.Buildings, content.Recipes);

            int compared = 0;
            for (; i < replay.Batches.Count; i++)
            {
                world.Step(replay.Batches[i]);
                if (world.Tick % 60 != 0) continue;
                compared++;
                if (!expected.TryGetValue(world.Tick, out WorldHash want) || !want.Equals(world.ComputeHash()))
                {
                    problems.Add($"after loading a save from tick {split}, the hash at tick {world.Tick} differs from the uninterrupted run");
                    break;
                }
            }
            if (problems.Count == 0 && !world.ComputeHash().Equals(straight.ComputeHash())) problems.Add($"the final hash after loading a save from tick {split} differs");
            details.Add($"save at tick {split} ({saved.Length} bytes): {compared} later hashes matched");
        }

        check.Passed = problems.Count == 0 && details.Count > 0;
        check.Detail = check.Passed ? string.Join("; ", details) : (problems.Count > 0 ? string.Join("; ", problems) : "the recording was too short to test");
    }

    private static string BuildReport(Check[] checks, int minutes, bool quick, ContentData content, TimeSpan elapsed)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# M0 exit review results");
        sb.AppendLine();
        sb.AppendLine($"- Date (UTC): {DateTime.UtcNow:yyyy-MM-dd HH:mm}");
        sb.AppendLine($"- Machine: {RuntimeInformation.OSDescription}, {Environment.ProcessorCount} logical processors, {RuntimeInformation.FrameworkDescription}");
        sb.AppendLine($"- Settings: {minutes} simulated minutes per soak{(quick ? " (quick mode)" : "")}, content hash {content.Hash:X16}");
        sb.AppendLine($"- Run time: {elapsed.TotalMinutes:F1} minutes");
        sb.AppendLine();
        sb.AppendLine("| # | Criterion | Result | Detail |");
        sb.AppendLine("| --- | --- | --- | --- |");
        foreach (Check c in checks)
            sb.AppendLine($"| {c.Number} | {c.Name} | {(c.Passed ? "PASS" : "FAIL")} | {c.Detail.Replace("|", "/")} |");
        sb.AppendLine();
        return sb.ToString();
    }
}
