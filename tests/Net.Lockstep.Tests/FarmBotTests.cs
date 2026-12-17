using System;
using Reorg.Net;
using Reorg.Sim;
using Xunit;

namespace Reorg.Net.Tests;

/// <summary>M1 step 9: bots that play the economy, over the lockstep network, on the shipped content.</summary>
public class FarmBotTests
{
    private const int Minute = 3600;

    private static SimulatedSession Session(int cash)
        => new(NetKit.Options(o => o.StartingCash = cash), latencyTicks: 2, jitterTicks: 2, netSeed: 5);

    private static World WorldOf(SimulatedSession s) => s.Server.World;

    [Fact]
    public void ContentSaysHowMuchCashAPlayerStartsWith()
    {
        Assert.Equal(25_000, NetKit.Content.StartingCash);
        // and the first line costs less than that, with the seed money for the first planting left over
        int line = 0;
        foreach (string name in new[] { "cannabis_plot", "well", "sprinkler", "planter", "harvester", "corner_dealer" })
        {
            line += NetKit.Content.Buildings[NetKit.Content.BuildingId(name)].Cost;
        }
        Assert.True(line + 16 * 200 <= NetKit.Content.StartingCash, "the starting cash must pay for the first line and one planting");
    }

    [Fact]
    public void ABotNeedsAContentFileThatHasFarmBuildings()
    {
        Assert.Throws<ArgumentException>(() => new FarmBot(1, NetKit.Kit()));
        Assert.False(NetKit.Kit().CanFarm);
        Assert.True(NetKit.FarmKit().CanFarm);
        Assert.True(NetKit.FarmKit().CanProcess);
    }

    [Fact]
    public void TwoFarmersBuildTheirFarmsAndTheMarketPaysThem()
    {
        using var s = Session(NetKit.Content.StartingCash);
        var a = new FarmBot(11, NetKit.FarmKit());
        var b = new FarmBot(12, NetKit.FarmKit());
        s.AddClient("a", a);
        s.AddClient("b", b);

        s.Run(12 * Minute);   // a crop needs 36 game hours, which is exactly 5 minutes, then the harvest and the walk down the belt

        Assert.False(s.Server.Halted, s.Server.HaltReason);
        Assert.Null(s.FindHashDisagreement());
        World w = WorldOf(s);
        Assert.True(a.Stage >= FarmStage.Saving, "a ended in stage " + a.Stage);
        Assert.True(b.Stage >= FarmStage.Saving, "b ended in stage " + b.Stage);
        Assert.True(w.DroppedCommands <= 20, "the bots only issue commands that are valid when they issue them, but " + w.DroppedCommands + " were dropped");

        int fresh = NetKit.Item("fresh_flower");
        Assert.True(w.MarketSold(0, fresh) > 20, "the corner dealers took " + w.MarketSold(0, fresh) + " flowers");
        Assert.True(w.MarketRevenue() > 0);
        Assert.Equal(w.MarketPaid(0, fresh), w.MarketRevenue());

        // nothing was printed: what the wallets hold plus what the buildings cost cannot exceed what players started with plus what they sold for
        long spentOnBuildings = 0;
        for (int e = 0; e < w.Entities.HighWater; e++)
        {
            if (!w.Entities.IsAlive(e)) continue;
            Assert.True(w.TryGetDef(w.Entities.TypeOf(e), out var def));
            spentOnBuildings += def.Cost;
        }
        long wallets = w.Balance(0) + w.Balance(1);
        Assert.True(wallets >= 0);
        Assert.True(wallets + spentOnBuildings <= 2L * NetKit.Content.StartingCash + w.MarketRevenue(), "money appeared: wallets " + wallets + " buildings " + spentOnBuildings + " revenue " + w.MarketRevenue());
    }

    [Fact]
    public void WithEnoughCashTheBotUpgradesToTheWholeChainAndSellsBags()
    {
        using var s = Session(150_000);
        var bot = new FarmBot(21, NetKit.FarmKit());
        s.AddClient("rich", bot);

        s.Run(15 * Minute);

        Assert.False(s.Server.Halted, s.Server.HaltReason);
        Assert.Null(s.FindHashDisagreement());
        Assert.Equal(FarmStage.Done, bot.Stage);
        World w = WorldOf(s);

        // every machine of the chain stands where the layout puts it, owned by the bot's wallet
        foreach (string name in new[] { "dryer", "trimmer", "packager", "flower_dealer" })
        {
            ushort type = NetKit.Content.BuildingId(name);
            int found = 0;
            for (int e = 0; e < w.Entities.HighWater; e++)
                if (w.Entities.IsAlive(e) && w.Entities.TypeOf(e) == type) found++;
            Assert.True(found == 1, name + " built " + found + " times");
        }
        Assert.Equal(0, CountOf(w, "corner_dealer"));         // swapped out

        int bag = NetKit.Item("flower_bag");
        Assert.True(w.MarketSold(0, bag) >= 3, "bags sold: " + w.MarketSold(0, bag));
        Assert.True(w.MarketPaid(0, bag) > 0);
    }

    private static int CountOf(World w, string building)
    {
        ushort type = NetKit.Content.BuildingId(building);
        int n = 0;
        for (int e = 0; e < w.Entities.HighWater; e++)
            if (w.Entities.IsAlive(e) && w.Entities.TypeOf(e) == type) n++;
        return n;
    }

    [Fact]
    public void TwoBotsWithTheSameSeedStillEndUpWithTwoFarms()
    {
        using var s = Session(NetKit.Content.StartingCash);
        var a = new FarmBot(7, NetKit.FarmKit());
        var b = new FarmBot(7, NetKit.FarmKit());   // the same seed: the same first choice of site, at about the same moment
        s.AddClient("a", a);
        s.AddClient("b", b);

        s.Run(8 * Minute);

        Assert.False(s.Server.Halted, s.Server.HaltReason);
        Assert.Null(s.FindHashDisagreement());
        Assert.True(a.Stage >= FarmStage.Saving && b.Stage >= FarmStage.Saving, "stages " + a.Stage + " and " + b.Stage);
        Assert.False(a.SiteX == b.SiteX && a.SiteY == b.SiteY);
        Assert.True(CountOf(WorldOf(s), "cannabis_plot") >= 2);
    }

    /// <summary>Puts a belt on one tile of a farm that is still being built, once the bot has started, so the bot's ground is taken.</summary>
    private sealed class Squatter : IBot
    {
        private readonly FarmBot _target;
        private readonly ushort _belt;
        public bool Done;
        public int TakenX, TakenY;
        public Squatter(FarmBot target, ushort belt) { _target = target; _belt = belt; }
        public ulong Seed => 0;
        public int Submitted => Done ? 1 : 0;
        public void Think(LockstepClient client)
        {
            if (Done || !client.IsJoined || _target.Stage != FarmStage.Building || _target.Submitted < 2) return;
            TakenX = _target.SiteX + 4; TakenY = _target.SiteY + 1;   // where the harvester goes
            if (client.Submit(CommandType.PlaceBuilding, _belt, TakenX, TakenY, 0)) Done = true;
        }
    }

    [Fact]
    public void ABotWhoseGroundIsTakenGivesUpTheSiteAndStartsAgain()
    {
        using var s = Session(80_000);   // enough for a wasted half farm and a whole one
        var bot = new FarmBot(51, NetKit.FarmKit());
        var squatter = new Squatter(bot, NetKit.Kit().Belt);
        s.AddClient("farmer", bot);
        s.AddClient("squatter", squatter);

        s.Run(300);
        Assert.True(squatter.Done, "the squatter never got its chance");
        int firstX = squatter.TakenX - 4, firstY = squatter.TakenY - 1;   // the site the squatter spoiled (by now the bot may already have moved on)
        s.Run(8 * Minute);

        Assert.False(s.Server.Halted, s.Server.HaltReason);
        Assert.Null(s.FindHashDisagreement());
        Assert.Equal(1, bot.Abandoned);
        Assert.False(bot.SiteX == firstX && bot.SiteY == firstY, "it should have moved to a new site");
        Assert.True(bot.Stage >= FarmStage.Saving, "stage " + bot.Stage);
        Assert.True(CountOf(WorldOf(s), "cannabis_plot") >= 2, "the half-built first farm stays where it was");
        Assert.True(WorldOf(s).MarketRevenue() > 0, "the second farm should sell flowers");
    }

    [Fact]
    public void TheSameSeedsPlayTheSameGame()
    {
        WorldHash Play()
        {
            using var s = Session(NetKit.Content.StartingCash);
            s.AddClient("a", new FarmBot(31, NetKit.FarmKit()));
            s.AddClient("noise", NetKit.Bot(32));
            s.Run(8 * Minute);
            Assert.Null(s.FindHashDisagreement());
            return WorldOf(s).ComputeHash();
        }
        Assert.Equal(Play(), Play());
    }

    [Fact]
    public void FarmersAndRandomBotsShareOneWorldWithoutADesync()
    {
        using var s = Session(NetKit.Content.StartingCash);
        s.AddClient("farm1", new FarmBot(41, NetKit.FarmKit()));
        s.AddClient("chaos", NetKit.Bot(42));
        s.AddClient("farm2", new FarmBot(43, NetKit.FarmKit()));
        s.Run(7 * Minute);
        Assert.False(s.Server.Halted, s.Server.HaltReason);
        Assert.Null(s.FindHashDisagreement());
        Assert.True(WorldOf(s).Entities.AliveCount > 20);
    }
}
