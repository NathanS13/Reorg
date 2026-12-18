using System.Collections.Generic;
using System.IO;
using Reorg.Sim;
using Xunit;

namespace Reorg.Determinism.Tests;

/// <summary>Exit criterion 3: a recorded session replays to the identical state hash.</summary>
public class ReplayTests
{
    private static ReplayResult Verify(ReplayData replay, out World world, uint? stopAt = null)
        => ReplayRunner.Run(replay, Helpers.Content.Buildings, Helpers.Content.Recipes, out world, stopAt, Helpers.Content.Unlocks);

    [Fact]
    public void RecordedSessionReplaysToTheSameHashes()
    {
        var script = Helpers.MakeScript(21, 3000);
        var live = Helpers.NewWorld();
        Helpers.Run(live, script, 0, 3000);

        var replay = ReplayWriter.Read(Helpers.Record(script, 3000));
        Assert.True(replay.Complete);
        Assert.Equal(3000u, replay.EndTick);

        var result = Verify(replay, out var world);
        Assert.True(result.Ok);
        Assert.Equal(51, result.HashesChecked);          // tick 0, 60, ..., 3000
        Assert.Equal(3000u, result.EndTick);
        Assert.Equal(live.ComputeHash(), result.FinalHash);
        Assert.Equal(live.ComputeHash(), world.ComputeHash());
    }

    [Fact]
    public void ReplayHeaderCarriesContentHashAndSeed()
    {
        var replay = ReplayWriter.Read(Helpers.Record(Helpers.MakeScript(22, 200), 200));
        Assert.Equal(Helpers.Content.Hash, replay.Header.ContentHash);
        Assert.Equal(1234UL, replay.Header.Seed);
        Assert.Equal(2, replay.Header.ChunksX);
        Assert.Null(replay.Header.Snapshot);
    }

    [Fact]
    public void MissingCommandsAreCaughtAtTheNextHash()
    {
        var script = Helpers.MakeScript(23, 2000);
        var replay = ReplayWriter.Read(Helpers.Record(script, 2000));
        for (int t = 1000; t < 1100; t++) replay.Batches[t] = new Command[0];   // a stretch of lost input

        var result = Verify(replay, out _);
        Assert.False(result.Ok);
        Assert.True(result.MismatchTick > 1000u);
        Assert.True(result.MismatchTick <= 1200u);
        Assert.False(string.IsNullOrEmpty(result.MismatchArea));
        Assert.NotEqual(result.Expected, result.Actual);
    }

    [Fact]
    public void AReplayCanStartFromASnapshot()
    {
        var script = Helpers.MakeScript(24, 3000);
        var live = Helpers.NewWorld();
        Helpers.Run(live, script, 0, 3000);

        var replay = ReplayWriter.Read(Helpers.Record(script, 3000, snapshotAt: 1234));
        Assert.Equal(1234u, replay.Header.StartTick);
        Assert.NotNull(replay.Header.Snapshot);
        Assert.Equal(3000u, replay.EndTick);

        var result = Verify(replay, out _);
        Assert.True(result.Ok);
        Assert.Equal(1234u, result.StartTick);
        Assert.Equal(live.ComputeHash(), result.FinalHash);
    }

    [Fact]
    public void StopAtTickRunsOnlyThatFar()
    {
        var script = Helpers.MakeScript(25, 2000);
        var replay = ReplayWriter.Read(Helpers.Record(script, 2000));
        var result = Verify(replay, out var world, stopAt: 777);
        Assert.True(result.Ok);
        Assert.Equal(777u, result.EndTick);
        Assert.Equal(777u, world.Tick);

        var reference = Helpers.NewWorld();
        Helpers.Run(reference, script, 0, 777);
        Assert.Equal(reference.ComputeHash(), world.ComputeHash());
    }

    [Fact]
    public void ATruncatedReplayIsStillVerifiedUpToItsLastCompleteRecord()
    {
        byte[] full = Helpers.Record(Helpers.MakeScript(26, 1500), 1500);
        byte[] cut = full[..(full.Length - 40)];
        var replay = ReplayWriter.Read(cut);
        Assert.False(replay.Complete);
        Assert.True(replay.Truncated);
        Assert.True(replay.Batches.Count > 1000);
        var result = Verify(replay, out _);
        Assert.True(result.Ok);
        Assert.True(result.Truncated);
    }

    [Fact]
    public void GarbageIsNotAReplay()
    {
        Assert.ThrowsAny<InvalidDataException>(() => ReplayWriter.Read(new byte[] { 1, 2, 3 }));
        Assert.ThrowsAny<InvalidDataException>(() => ReplayWriter.Read(new byte[100]));
    }

    [Fact]
    public void WriterRefusesOutOfOrderBatches()
    {
        var ms = new MemoryStream();
        using var w = new ReplayWriter(ms, new ReplayHeader { ChunksX = 1, ChunksY = 1 }, leaveOpen: true);
        w.WriteBatch(0, default);
        Assert.Throws<System.ArgumentException>(() => w.WriteBatch(5, default));
    }

    [Fact]
    public void HashDiffFindsTheFirstTickTwoRecordingsDisagree()
    {
        var script = Helpers.MakeScript(27, 2400);
        var a = ReplayWriter.Read(Helpers.Record(script, 2400));

        // "machine B" lost a stretch of input starting at tick 600
        var tampered = new List<Command[]>(script);
        for (int t = 600; t < 700; t++) tampered[t] = new Command[0];
        var b = ReplayWriter.Read(Helpers.Record(tampered, 2400));

        var diff = ReplayRunner.FirstDivergence(a, b, out var otherHash, out var area);
        Assert.NotNull(diff);
        Assert.True(diff!.Value.Tick > 600u);
        Assert.True(diff.Value.Tick <= 780u);
        Assert.False(string.IsNullOrEmpty(area));
        Assert.NotEqual(diff.Value.Hash, otherHash);

        Assert.Null(ReplayRunner.FirstDivergence(a, a, out _, out _));
    }
}
