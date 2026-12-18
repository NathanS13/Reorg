using System;
using System.IO;
using Reorg.Net;
using Reorg.Sim;
using Xunit;

namespace Reorg.Net.Tests;

/// <summary>
/// M1 step 10: the M0 checks that matter most (a late joiner, replay, and save then load then continue) run again with the economy
/// in the game: farms that have been paid for, planted, harvested and sold from, wallets, and markets with their demand pushed down.
/// One 12 minute session is played once and every test looks at it from its own side.
/// </summary>
public class EconomySessionTests
{
    private const int Minute = 3600;

    private sealed class Played
    {
        public byte[] Recording = Array.Empty<byte>();
        public WorldHash FinalHash;
        public uint EndTick;
        public long RevenueWhenTheJoinerArrived, FinalRevenue;
        public int JoinerHashes;
        public int FreshFlowerDemandWhenTheJoinerArrived;
        public string Timeline = "";
    }

    private static readonly Lazy<Played> Session = new(Play);

    private static Played Play()
    {
        var recording = new MemoryStream();
        var played = new Played();
        var options = NetKit.Options(o => { o.StartingCash = NetKit.Content.StartingCash; o.ReplayStream = recording; });
        using (var s = new SimulatedSession(options, latencyTicks: 2, jitterTicks: 2, netSeed: 9))
        {
            // No random bot here: it rotates and removes buildings at random and soon wrecks every farm in the world, which
            // is good noise for the desync soak but leaves nothing to sell. The soak tests cover that mix.
            s.AddClient("farm1", new FarmBot(101, NetKit.FarmKit()));
            s.AddClient("farm2", new FarmBot(103, NetKit.FarmKit()));
            s.AddClient("farm3", new FarmBot(105, NetKit.FarmKit()));

            int fresh = NetKit.Item("fresh_flower");
            for (int m = 1; m <= 7; m++)    // the first harvests are sold around minute 5.5
            {
                s.Run(Minute);
                World now = s.Server.World;
                played.Timeline += $" [min {m}: sold {now.MarketSold(0, fresh)}, paid {now.MarketPaid(0, fresh)}, demand {now.MarketDemand(0, fresh)}, buildings {now.Entities.AliveCount}]";
            }
            played.RevenueWhenTheJoinerArrived = s.Server.World.MarketRevenue();
            played.FreshFlowerDemandWhenTheJoinerArrived = s.Server.World.MarketDemand(0, NetKit.Item("fresh_flower"));
            SimClient joiner = s.AddClient("joiner", new FarmBot(104, NetKit.FarmKit()));
            s.Run(5 * Minute);

            Assert.False(s.Server.Halted, s.Server.HaltReason);
            Assert.Null(s.FindHashDisagreement());
            foreach (var c in s.Clients) Assert.Equal(ClientPhase.Live, c.Client.Phase);
            played.JoinerHashes = joiner.Client.HashLog.Count;
            played.FinalHash = s.Server.World.ComputeHash();
            played.EndTick = s.Server.World.Tick;
            played.FinalRevenue = s.Server.World.MarketRevenue();
        }
        played.Recording = recording.ToArray();   // the server closed the stream; the bytes are still there
        return played;
    }

    [Fact]
    public void ALateJoinerGetsTheEconomyInItsSnapshotAndStaysInStep()
    {
        Played p = Session.Value;
        Assert.True(p.RevenueWhenTheJoinerArrived > 0, "nothing had been sold when the joiner arrived, so the snapshot carried no market history");
        Assert.True(p.FreshFlowerDemandWhenTheJoinerArrived < 10_000, "the flower market should still be recovering from the sales:" + p.Timeline);
        Assert.True(p.JoinerHashes >= 5 * 60 - 10, "the joiner reported only " + p.JoinerHashes + " hashes");
        Assert.True(p.FinalRevenue > p.RevenueWhenTheJoinerArrived, "the markets kept paying after the join");
    }

    [Fact]
    public void TheRecordingReplaysToTheSameFinalStateWithAllTheMoney()
    {
        Played p = Session.Value;
        ReplayData replay = ReplayWriter.Read(p.Recording);
        Assert.True(replay.Complete);

        ReplayResult r = ReplayRunner.Run(replay, NetKit.Content.Buildings, NetKit.Content.Recipes, out World world, null, NetKit.Content.Unlocks);
        Assert.True(r.Ok, "diverged at tick " + r.MismatchTick + " in " + r.MismatchArea + ": expected " + r.Expected + ", got " + r.Actual);
        Assert.Equal(p.EndTick, r.EndTick);
        Assert.Equal(p.FinalHash, r.FinalHash);
        Assert.Equal(p.FinalRevenue, world.MarketRevenue());
        Assert.True(r.HashesChecked > 600, "too few recorded hashes to prove anything: " + r.HashesChecked);
    }

    [Fact]
    public void SavingMidSessionThenLoadingAndContinuingGivesTheSameHashes()
    {
        Played p = Session.Value;
        ReplayData replay = ReplayWriter.Read(p.Recording);

        uint mid = 9 * Minute;   // after sales, with plants of several ages in the ground and machines in the middle of batches
        ReplayRunner.Run(replay, NetKit.Content.Buildings, NetKit.Content.Recipes, out World world, mid, NetKit.Content.Unlocks);
        Assert.Equal(mid, world.Tick);
        Assert.True(world.MarketRevenue() > 0);

        World resumed = World.ReadSnapshot(world.SnapshotBytes(), NetKit.Content.Buildings, NetKit.Content.Recipes, NetKit.Content.Unlocks);
        Assert.Equal(world.ComputeHash(), resumed.ComputeHash());
        Assert.Equal(world.MarketRevenue(), resumed.MarketRevenue());
        for (int pl = 0; pl < Avatars.MaxPlayers; pl++) Assert.Equal(world.Balance(pl), resumed.Balance(pl));

        int next = 0;
        while (next < replay.Hashes.Count && replay.Hashes[next].Tick <= resumed.Tick) next++;
        int checkedAfter = 0;
        for (int i = (int)(resumed.Tick - replay.Header.StartTick); i < replay.Batches.Count; i++)
        {
            resumed.Step(replay.Batches[i]);
            while (next < replay.Hashes.Count && replay.Hashes[next].Tick == resumed.Tick)
            {
                Assert.True(replay.Hashes[next].Hash.Equals(resumed.ComputeHash()), "diverged after loading at tick " + resumed.Tick);
                next++; checkedAfter++;
            }
        }
        Assert.Equal(replay.Hashes.Count, next);
        Assert.True(checkedAfter >= 150, "only " + checkedAfter + " hashes were checked after the load");
        Assert.Equal(p.FinalHash, resumed.ComputeHash());
    }
}
