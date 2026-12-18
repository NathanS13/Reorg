using System;
using System.IO;
using Reorg.Sim;
using Xunit;

namespace Reorg.Determinism.Tests;

/// <summary>
/// Cross-platform determinism: a session recorded once is replayed on every machine and operating system that runs the tests,
/// and must reproduce every recorded hash. CI runs this on Windows and Linux.
///
/// The recording lives at tests/golden/golden.replay. Record it with:
///   dotnet run -c Release --project src/Sim.Tools -- soak --minutes 12 --players 3 --join-at-minute 8 --farm-bots 3 --replay tests/golden/golden.replay
/// It must be recorded again whenever simulation rules or data/content.json change on purpose.
/// While the file does not exist these tests pass without checking anything.
/// </summary>
public class GoldenReplayTests
{
    private static readonly string GoldenPath = Path.Combine(AppContext.BaseDirectory, "golden", "golden.replay");

    private static ReplayData? Load()
        => File.Exists(GoldenPath) ? ReplayWriter.Read(File.ReadAllBytes(GoldenPath)) : null;

    [Fact]
    public void GoldenReplayReproducesEveryRecordedHash()
    {
        ReplayData? replay = Load();
        if (replay == null) return; // nothing recorded yet

        Assert.True(replay.Complete, "golden.replay is incomplete: record it again");
        Assert.True(replay.Hashes.Count > 10, "golden.replay holds too few hashes to be a useful check");
        Assert.True(Helpers.Content.Hash == replay.Header.ContentHash,
            "golden.replay was recorded with different content: if data/content.json changed on purpose, record it again");

        ReplayResult result = ReplayRunner.Run(replay, Helpers.Content.Buildings, Helpers.Content.Recipes, out _, null, Helpers.Content.Unlocks);
        Assert.True(result.Ok,
            "golden.replay diverges at tick " + result.MismatchTick + " in " + result.MismatchArea
            + ": expected " + result.Expected + ", got " + result.Actual
            + ". If simulation rules changed on purpose, record it again.");
        Assert.Equal(replay.Hashes.Count, result.HashesChecked);
        Assert.Equal(replay.EndTick, result.EndTick);
    }

    [Fact]
    public void GoldenReplayStopsAndResumesFromASnapshotWithTheSameHashes()
    {
        ReplayData? replay = Load();
        if (replay == null || !replay.Complete || replay.Header.ContentHash != Helpers.Content.Hash) return;

        // Run to the middle, save, load, and continue: the rest of the recorded hashes must still match.
        uint mid = replay.EndTick / 2;
        ReplayRunner.Run(replay, Helpers.Content.Buildings, Helpers.Content.Recipes, out World world, mid, Helpers.Content.Unlocks);
        Assert.Equal(mid, world.Tick);

        World resumed = World.ReadSnapshot(world.SnapshotBytes(), Helpers.Content.Buildings, Helpers.Content.Recipes, Helpers.Content.Unlocks);
        Assert.Equal(world.ComputeHash(), resumed.ComputeHash());

        int next = 0;
        while (next < replay.Hashes.Count && replay.Hashes[next].Tick <= resumed.Tick) next++;
        for (int i = (int)(resumed.Tick - replay.Header.StartTick); i < replay.Batches.Count; i++)
        {
            resumed.Step(replay.Batches[i]);
            while (next < replay.Hashes.Count && replay.Hashes[next].Tick == resumed.Tick)
            {
                Assert.True(replay.Hashes[next].Hash.Equals(resumed.ComputeHash()), "diverged after resume at tick " + resumed.Tick);
                next++;
            }
        }
        Assert.Equal(replay.Hashes.Count, next);
    }
}
