using System.Collections.Generic;
using System.IO;
using Reorg.Sim;
using Xunit;

namespace Reorg.Determinism.Tests;

/// <summary>Exit criterion 4: save, load, continue gives the same hashes as an uninterrupted run.</summary>
public class SnapshotTests
{
    private static World Load(byte[] data) => World.ReadSnapshot(data, Helpers.Content.Buildings, Helpers.Content.Recipes, Helpers.Content.Unlocks);

    private static World RunTo(List<Command[]> script, int ticks)
    {
        var w = Helpers.NewWorld();
        Helpers.Run(w, script, 0, ticks);
        return w;
    }

    [Fact]
    public void RoundTripGivesAnIdenticalWorld()
    {
        var script = Helpers.MakeScript(11, 1500);
        var a = RunTo(script, 1500);
        Assert.True(a.Entities.AliveCount > 10);
        Assert.True(a.CountItems() > 0, "the script should have put items on belts");

        var b = Load(a.SnapshotBytes());
        Assert.Equal(a.ComputeHash(), b.ComputeHash());
        Assert.Equal(a.Tick, b.Tick);
        Assert.Equal(a.CountItems(), b.CountItems());
        Assert.Equal(a.TotalEmitted, b.TotalEmitted);
        Assert.Equal(a.Entities.AliveCount, b.Entities.AliveCount);
    }

    [Fact]
    public void SnapshotBytesAreStableAcrossSaveLoadSave()
    {
        var a = RunTo(Helpers.MakeScript(12, 1200), 1200);
        byte[] first = a.SnapshotBytes();
        Assert.Equal(first, a.SnapshotBytes());
        Assert.Equal(first, Load(first).SnapshotBytes());
    }

    [Fact]
    public void SaveLoadContinueMatchesAnUninterruptedRun()
    {
        const int total = 3000, saveAt = 1700;
        var script = Helpers.MakeScript(13, total);

        var straight = Helpers.NewWorld();
        var checkpoints = new Dictionary<uint, WorldHash>();
        for (int t = 0; t < total; t++)
        {
            straight.Step(script[t]);
            if (straight.Tick % 100 == 0) checkpoints[straight.Tick] = straight.ComputeHash();
        }

        var first = RunTo(script, saveAt);
        var resumed = Load(first.SnapshotBytes());
        int compared = 0;
        for (int t = saveAt; t < total; t++)
        {
            resumed.Step(script[t]);
            if (resumed.Tick % 100 == 0)
            {
                Assert.Equal(checkpoints[resumed.Tick], resumed.ComputeHash());
                compared++;
            }
        }
        Assert.True(compared >= 12);
        Assert.Equal(straight.ComputeHash(), resumed.ComputeHash());
    }

    [Fact]
    public void LoadedWorldKeepsAllocatingEntityIdsLikeTheOriginal()
    {
        var script = Helpers.MakeScript(14, 1600);
        var a = RunTo(script, 1000);
        var b = Load(a.SnapshotBytes());
        uint appliedBefore = b.AppliedCommands;
        // keep placing and removing: both worlds must hand out the same indices and generations
        for (int t = 1000; t < 1600; t++) { a.Step(script[t]); b.Step(script[t]); }
        Assert.True(b.AppliedCommands > appliedBefore + 100);
        Assert.Equal(a.ComputeHash(), b.ComputeHash());
    }

    [Fact]
    public void CorruptOrIncompleteSnapshotsAreRejected()
    {
        byte[] good = RunTo(Helpers.MakeScript(16, 900), 900).SnapshotBytes();

        Assert.ThrowsAny<InvalidDataException>(() => Load(new byte[0]));
        Assert.ThrowsAny<InvalidDataException>(() => Load(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }));
        Assert.ThrowsAny<InvalidDataException>(() => Load(good[..(good.Length / 2)]));   // cut off
        Assert.ThrowsAny<InvalidDataException>(() => Load(good[..(good.Length - 1)]));

        var extra = new byte[good.Length + 1];
        good.CopyTo(extra, 0);
        Assert.ThrowsAny<InvalidDataException>(() => Load(extra));

        for (int pos = 0; pos < good.Length; pos += 211)
        {
            byte[] bad = (byte[])good.Clone();
            bad[pos] ^= 0x5A;
            Assert.ThrowsAny<InvalidDataException>(() => Load(bad));
        }
    }

    [Fact]
    public void AnEmptyWorldRoundTrips()
    {
        var a = Helpers.NewWorld(99);
        var b = Load(a.SnapshotBytes());
        Assert.Equal(a.ComputeHash(), b.ComputeHash());
        Assert.Equal(0, b.Entities.AliveCount);
    }
}
