using System;
using System.Collections.Generic;

namespace Reorg.Sim;

public sealed class ReplayResult
{
    public bool Ok;                    // every recorded hash that was reached matched
    public uint StartTick, EndTick;    // world tick before the first and after the last step
    public int HashesChecked;
    public uint? MismatchTick;
    public string? MismatchArea;       // first sub-hash that differs ("tiles", "entities", ...), or "full" if only the combined hash differs
    public WorldHash Expected, Actual; // valid when MismatchTick is set
    public WorldHash FinalHash;
    public bool Truncated;             // the replay file was cut off; the part that exists was still verified
}

public static class ReplayRunner
{
    /// <summary>
    /// Run a replay headless as fast as possible and compare against every recorded hash.
    /// <paramref name="stopAtTick"/> stops after that tick, so a failure can be bisected: run to a tick, inspect the world, run again.
    /// </summary>
    public static ReplayResult Run(ReplayData replay, BuildingDef[] defs, RecipeDef[]? recipes, out World world, uint? stopAtTick = null, UnlockDef[]? unlocks = null)
    {
        ReplayHeader h = replay.Header;
        world = h.Snapshot != null
            ? World.ReadSnapshot(h.Snapshot, defs, recipes, unlocks)
            : new World(h.ChunksX, h.ChunksY, h.Seed, defs, recipes, unlocks);

        var result = new ReplayResult { StartTick = world.Tick, Truncated = replay.Truncated, Ok = true };
        int next = 0; // index of the next recorded hash to compare
        while (next < replay.Hashes.Count && replay.Hashes[next].Tick < world.Tick) next++;

        if (!Compare(replay, ref next, world, result)) { Finish(result, world); return result; }

        for (int i = 0; i < replay.Batches.Count; i++)
        {
            if (stopAtTick.HasValue && world.Tick >= stopAtTick.Value) break;
            world.Step(replay.Batches[i]);
            if (!Compare(replay, ref next, world, result)) break;
        }
        Finish(result, world);
        return result;
    }

    private static void Finish(ReplayResult result, World world)
    {
        result.EndTick = world.Tick;
        result.FinalHash = world.ComputeHash();
    }

    // Compares every recorded hash whose tick equals the world's current tick. Returns false at the first mismatch.
    private static bool Compare(ReplayData replay, ref int next, World world, ReplayResult result)
    {
        while (next < replay.Hashes.Count && replay.Hashes[next].Tick == world.Tick)
        {
            WorldHash expected = replay.Hashes[next].Hash;
            WorldHash actual = world.ComputeHash();
            next++;
            result.HashesChecked++;
            if (!expected.Equals(actual))
            {
                result.Ok = false;
                result.MismatchTick = world.Tick;
                result.MismatchArea = actual.FirstDifference(expected) ?? "full";
                result.Expected = expected;
                result.Actual = actual;
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// Compare the recorded hashes of two replays (for example the same session recorded by two machines).
    /// Returns the first tick both recorded where they disagree, or null if they agree everywhere they overlap.
    /// </summary>
    public static ReplayHash? FirstDivergence(ReplayData a, ReplayData b, out WorldHash other, out string? area)
    {
        other = default; area = null;
        int j = 0;
        for (int i = 0; i < a.Hashes.Count; i++)
        {
            while (j < b.Hashes.Count && b.Hashes[j].Tick < a.Hashes[i].Tick) j++;
            if (j >= b.Hashes.Count) break;
            if (b.Hashes[j].Tick != a.Hashes[i].Tick) continue;
            if (!a.Hashes[i].Hash.Equals(b.Hashes[j].Hash))
            {
                other = b.Hashes[j].Hash;
                area = a.Hashes[i].Hash.FirstDifference(other) ?? "full";
                return a.Hashes[i];
            }
        }
        return null;
    }
}
