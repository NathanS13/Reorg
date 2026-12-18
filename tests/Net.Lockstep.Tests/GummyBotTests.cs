using System;
using Reorg.Net;
using Reorg.Sim;
using Xunit;

namespace Reorg.Net.Tests;

/// <summary>M2 step 7: a farm bot told to play the gummy line buys the unlock and converts its chain, through a real session.</summary>
public class GummyBotTests
{
    private const int Minute = 3600;

    private static BotKit GummyKit()
    {
        BotKit k = NetKit.FarmKit();
        k.GummyUnlock = NetKit.Content.UnlockId("gummy_line");
        k.Grinder = NetKit.Content.BuildingId("grinder"); k.Mixer = NetKit.Content.BuildingId("mixer"); k.MoldLine = NetKit.Content.BuildingId("mold_line");
        k.SweetSupplier = NetKit.Content.BuildingId("sweet_supplier"); k.GelSupplier = NetKit.Content.BuildingId("gel_supplier");
        k.GummyDealer = NetKit.Content.BuildingId("gummy_dealer");
        k.PackGummies = (ushort)NetKit.Content.RecipeId("pack_gummies");
        return k;
    }

    [Fact]
    public void ABotThatPlaysGummiesBuysTheUnlockAndBuildsTheGummyLine()
    {
        BotKit kit = GummyKit();
        Assert.True(kit.CanGummy);
        var options = NetKit.Options(o => o.StartingCash = 150_000);
        var bot = new FarmBot(31, kit, gummies: true);
        using var s = new SimulatedSession(options, latencyTicks: 2, jitterTicks: 2, netSeed: 3);
        SimClient client = s.AddClient("gummy", bot);
        s.Run(6 * Minute);

        Assert.False(s.Server.Halted, s.Server.HaltReason);
        Assert.Null(s.FindHashDisagreement());
        Assert.Equal(FarmStage.Done, bot.Stage);

        World w = s.Server.World;
        int me = client.Client.Slot;
        Assert.True(w.IsUnlocked(me, kit.GummyUnlock));

        int row = bot.SiteY + 1;
        Assert.Equal(kit.GummyDealer, w.Entities.TypeOf(w.EntityAt(bot.SiteX + 17, row)));
        int packager = w.EntityAt(bot.SiteX + 15, row);
        Assert.Equal(kit.Packager, w.Entities.TypeOf(packager));
        Assert.Equal(kit.PackGummies, w.MachineRecipe(packager));
        Assert.Equal(kit.Mixer, w.Entities.TypeOf(w.EntityAt(bot.SiteX + 11, row)));
        Assert.Equal(-1, w.EntityAt(bot.SiteX + 9, row) is int g && w.Entities.TypeOf(g) == kit.Trimmer ? g : -1);   // the trimmer is gone
    }

    [Fact]
    public void ABotThatDoesNotPlayGummiesNeverBuysTheUnlock()
    {
        BotKit kit = GummyKit();
        var options = NetKit.Options(o => o.StartingCash = 150_000);
        var bot = new FarmBot(31, kit);
        using var s = new SimulatedSession(options, latencyTicks: 2, jitterTicks: 2, netSeed: 3);
        SimClient client = s.AddClient("flower", bot);
        s.Run(6 * Minute);

        Assert.Equal(FarmStage.Done, bot.Stage);
        Assert.False(s.Server.World.IsUnlocked(client.Client.Slot, kit.GummyUnlock));
    }

    [Fact]
    public void AGummyBotWithTooLittleMoneyWaitsAndThenPlaysOn()
    {
        BotKit kit = GummyKit();
        var bot = new FarmBot(31, kit, gummies: true);
        using var s = new SimulatedSession(NetKit.Options(o => o.StartingCash = NetKit.Content.StartingCash), latencyTicks: 2, jitterTicks: 2, netSeed: 3);
        SimClient client = s.AddClient("poor", bot);
        s.Run(10 * Minute);
        Assert.False(s.Server.World.IsUnlocked(client.Client.Slot, kit.GummyUnlock));   // $250 never covers $150 plus the whole line while the chain is still being built
        Assert.NotEqual(FarmStage.ConvertingGummy, bot.Stage);
        Assert.Null(s.FindHashDisagreement());
    }
}
