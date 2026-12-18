using System;
using System.Diagnostics;
using System.IO;
using Reorg.Cli;
using Reorg.Content;
using Reorg.Sim;

namespace Reorg.Tools.Commands;

/// <summary>Replay verification and comparison (M0 spec section 8). Exit criterion 3 rests on the replay check.</summary>
internal static class ReplayCommands
{
    /// <summary>"day 3, 07:12": the day counts from 1 for people, 24 hours of 60 minutes.</summary>
    internal static string GameTime(uint tick)
        => $"day {GameClock.DayOf(tick) + 1}, {GameClock.HourOf(tick):D2}:{GameClock.MinuteOf(tick):D2}";

    public static int Replay(Args a)
    {
        if (a.Positional.Count != 1) throw new ArgException("usage: replay <file> [--stop TICK] [--content FILE]");
        string path = a.Positional[0];
        uint? stop = a.Has("stop") ? (uint)a.GetInt("stop", 0, 0, int.MaxValue) : null;
        ContentData content = Common.LoadContent(a);
        a.RejectUnused();

        ReplayData replay = ReplayWriter.Read(File.ReadAllBytes(path));
        ReplayHeader h = replay.Header;
        string ending = replay.Complete ? "" : replay.Truncated ? ", CUT OFF in the middle of a record (the server stopped uncleanly)" : ", no end marker (the server stopped uncleanly)";
        Console.WriteLine($"{path}: {replay.Batches.Count} ticks from tick {h.StartTick}, {replay.Hashes.Count} recorded hashes, world {h.ChunksX}x{h.ChunksY} chunks, seed {h.Seed}"
            + (h.Snapshot != null ? ", starts from a snapshot" : "") + ending);
        if (h.ContentHash != content.Hash)
            Console.WriteLine($"WARNING: recorded with different game data (replay {h.ContentHash:X16}, loaded {content.Hash:X16}); the result is not meaningful.");

        var clock = Stopwatch.StartNew();
        ReplayResult r = ReplayRunner.Run(replay, content.Buildings, content.Recipes, out World _, stop, content.Unlocks);
        clock.Stop();

        uint ran = r.EndTick - r.StartTick;
        double seconds = Math.Max(clock.Elapsed.TotalSeconds, 0.001);
        Console.WriteLine($"ran ticks {r.StartTick} to {r.EndTick} in {seconds:F2} s ({ran / seconds:F0} ticks/s), compared {r.HashesChecked} recorded hashes");
        Console.WriteLine($"state hash at tick {r.EndTick}: {r.FinalHash}  (tiles {r.FinalHash.Tiles:X16}, entities {r.FinalHash.Entities:X16}, avatars {r.FinalHash.Avatars:X16}, belts {r.FinalHash.Belts:X16}, economy {r.FinalHash.Economy:X16}, rng {r.FinalHash.Rng:X16}, meta {r.FinalHash.Meta:X16})");

        Console.WriteLine($"game time at tick {r.EndTick}: {GameTime(r.EndTick)}  ({GameClock.TicksPerDay} ticks to a game day)");

        if (r.Ok)
        {
            if (stop.HasValue && r.EndTick < replay.EndTick) Console.WriteLine($"stopped at tick {r.EndTick} as asked; the replay continues to tick {replay.EndTick}.");
            Console.WriteLine("OK: every recorded hash matched.");
            return 0;
        }
        Console.WriteLine($"MISMATCH at tick {r.MismatchTick}: first difference is in '{r.MismatchArea}'.");
        Console.WriteLine($"  recorded {r.Expected}");
        Console.WriteLine($"  replayed {r.Actual}");
        Console.WriteLine("Bisect with --stop to run to a tick before the mismatch.");
        return 2;
    }

    public static int HashDiff(Args a)
    {
        if (a.Positional.Count != 2) throw new ArgException("usage: hashdiff <replayA> <replayB>");
        a.RejectUnused();
        string pathA = a.Positional[0], pathB = a.Positional[1];
        ReplayData ra = ReplayWriter.Read(File.ReadAllBytes(pathA));
        ReplayData rb = ReplayWriter.Read(File.ReadAllBytes(pathB));

        if (ra.Header.ContentHash != rb.Header.ContentHash) Console.WriteLine("note: the two replays used different game data.");
        if (ra.Header.Seed != rb.Header.Seed) Console.WriteLine("note: the two replays used different world seeds.");

        ReplayHash? d = ReplayRunner.FirstDivergence(ra, rb, out WorldHash other, out string? area);
        uint? firstCommandDifference = FirstBatchDifference(ra, rb);

        if (d == null)
        {
            Console.WriteLine($"The recorded hashes agree at every tick both replays have ({SharedHashes(ra, rb)} shared).");
            if (firstCommandDifference.HasValue) Console.WriteLine($"But the commands differ first at tick {firstCommandDifference.Value}.");
            return firstCommandDifference.HasValue ? 2 : 0;
        }

        uint tick = d.Value.Tick;
        Console.WriteLine($"First disagreement at tick {tick}, in '{area}':");
        Console.WriteLine($"  A {d.Value.Hash}");
        Console.WriteLine($"  B {other}");
        if (firstCommandDifference.HasValue) Console.WriteLine($"The commands first differ at tick {firstCommandDifference.Value}.");
        else Console.WriteLine("The commands are identical up to that tick, so the difference is in how the simulation ran, not in its input.");

        uint from = tick > 8 ? tick - 8 : 0;
        PrintCommands("A", ra, from, tick);
        PrintCommands("B", rb, from, tick);
        return 2;
    }

    private static int SharedHashes(ReplayData a, ReplayData b)
    {
        int n = 0, j = 0;
        for (int i = 0; i < a.Hashes.Count; i++)
        {
            while (j < b.Hashes.Count && b.Hashes[j].Tick < a.Hashes[i].Tick) j++;
            if (j < b.Hashes.Count && b.Hashes[j].Tick == a.Hashes[i].Tick) n++;
        }
        return n;
    }

    // Tick at which the first differing batch was applied, or null if every batch both replays have is identical.
    private static uint? FirstBatchDifference(ReplayData a, ReplayData b)
    {
        if (a.Header.StartTick != b.Header.StartTick) return null;
        int n = Math.Min(a.Batches.Count, b.Batches.Count);
        for (int i = 0; i < n; i++)
            if (!SameBatch(a.Batches[i], b.Batches[i])) return a.Header.StartTick + (uint)i;
        return null;
    }

    private static bool SameBatch(Command[] x, Command[] y)
    {
        if (x.Length != y.Length) return false;
        for (int i = 0; i < x.Length; i++)
        {
            Command p = x[i], q = y[i];
            if (p.Tick != q.Tick || p.Player != q.Player || p.Seq != q.Seq || p.Type != q.Type || p.P0 != q.P0 || p.P1 != q.P1 || p.P2 != q.P2 || p.P3 != q.P3) return false;
        }
        return true;
    }

    // Commands applied on ticks [from, to): the ones that produced the state recorded at tick `to`.
    private static void PrintCommands(string label, ReplayData r, uint from, uint to)
    {
        Console.WriteLine($"commands in {label} for ticks {from} to {(to > 0 ? to - 1 : 0)} (tick: player/seq type p0 p1 p2 p3):");
        int printed = 0;
        for (uint t = from; t < to; t++)
        {
            long index = (long)t - r.Header.StartTick;
            if (index < 0 || index >= r.Batches.Count) continue;
            foreach (Command c in r.Batches[(int)index])
            {
                Console.WriteLine($"  {t}: {c.Player}/{c.Seq} {c.Type} {c.P0} {c.P1} {c.P2} {c.P3}");
                printed++;
            }
        }
        if (printed == 0) Console.WriteLine("  (none)");
    }
}
