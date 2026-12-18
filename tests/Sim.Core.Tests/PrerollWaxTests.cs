using System;
using System.IO;
using Reorg.Content;
using Reorg.Sim;
using Xunit;

namespace Reorg.Sim.Tests;

/// <summary>M2 step 5: the shipped pre-roll and wax lines give the expected count and grade, worked out by hand, and sit behind their own unlocks.</summary>
public class PrerollWaxTests
{
    private static string ShippedPath => Path.Combine(AppContext.BaseDirectory, "data", "content.json");

    private readonly ContentData _c = ContentLoader.LoadFile(ShippedPath);
    private uint _seq;

    private int ItemId(string name) => Array.IndexOf(_c.ItemNames, name);

    private World NewWorld(int cash, params string[] unlocks)
    {
        var w = _c.CreateWorld(1, 1, 11);
        w.Step(new[] { new Command(w.Tick, World.ServerPlayer, ++_seq, CommandType.PlayerJoin, 0, cash) });
        foreach (string u in unlocks) w.Step(new[] { Command.UnlockIt(w.Tick, 0, ++_seq, _c.UnlockId(u)) });
        return w;
    }

    private bool TryPlace(World w, string building, int x, int y, int rot = 0)
    {
        uint dropped = w.DroppedCommands;
        w.Step(new[] { Command.Place(w.Tick, 0, ++_seq, _c.BuildingId(building), x, y, rot) });
        return w.DroppedCommands == dropped;
    }

    private void Place(World w, string building, int x, int y, int rot = 0) => Assert.True(TryPlace(w, building, x, y, rot), "could not place " + building);

    private static void Feed(World w, int x, int y, int item, int count)
    {
        for (int i = 0; i < count; i++)
            for (int guard = 0; !w.PutItem(x, y, 0, 0, item); guard++)
            {
                Assert.True(guard < 5000, "the machine never took the item");
                w.Step(default);
            }
    }

    [Fact]
    public void BothLinesAreLockedUntilTheirOwnUnlockIsBought()
    {
        var w = NewWorld(500_000);
        foreach (string b in new[] { "roller", "paper_supplier", "preroll_dealer", "extractor", "jarrer", "solvent_supplier", "wax_dealer" })
            Assert.False(TryPlace(w, b, 3, 5, 0), b + " should be locked");

        var rolls = NewWorld(500_000, "roll_line");
        Place(rolls, "roller", 3, 5);
        Assert.False(TryPlace(rolls, "extractor", 8, 5, 0));          // the other line is still locked
        var wax = NewWorld(500_000, "extracts");
        Place(wax, "extractor", 3, 5);
        Assert.False(TryPlace(wax, "roller", 8, 5, 0));
    }

    [Fact]
    public void TheyDoNotNeedTheGummyLine()
    {
        var w = NewWorld(500_000, "roll_line", "extracts");
        Assert.False(TryPlace(w, "grinder", 20, 20, 0));              // still locked: the gummy line was not bought
        Place(w, "wax_dealer", 20, 20);
    }

    [Fact]
    public void TheRollerTurnsTrimmedFlowerAndPaperIntoPrerolls()
    {
        var w = NewWorld(200_000, "roll_line");
        Place(w, "roller", 3, 5);                 // 1 trimmed + 2 paper -> 2 pre-rolls
        Place(w, "sink", 5, 5);
        Place(w, "paper_supplier", 3, 7, 3);      // faces -y: its front tile (3, 6) is the roller's
        Feed(w, 3, 5, Item.Make(ItemId("trimmed_flower"), 3), 4);
        long before = w.Balance(0);
        for (int t = 0; t < 6000; t++) w.Step(default);

        int sink = w.EntityAt(5, 5);
        Assert.Equal(8, w.SinkCount(sink));                           // 4 trimmed -> 8 pre-rolls, all grade 3
        Assert.Equal(8 * 3, w.SinkQualitySum(sink));
        Assert.True(w.Balance(0) <= before - 8 * 15, "the owner should have paid for the paper the rolls used");
    }

    [Fact]
    public void TheExtractorAndJarrerTurnGroundFlowerAndSolventIntoJars()
    {
        var w = NewWorld(200_000, "extracts");
        Place(w, "extractor", 3, 5);              // 2 ground + 1 solvent -> 1 wax
        Place(w, "jarrer", 5, 5);                 // 2 wax -> 1 jar
        Place(w, "sink", 7, 5);
        Place(w, "solvent_supplier", 3, 7, 3);
        Feed(w, 3, 5, Item.Make(ItemId("ground_flower"), 3), 8);
        long before = w.Balance(0);
        for (int t = 0; t < 12_000; t++) w.Step(default);

        int sink = w.EntityAt(7, 5);
        Assert.Equal(2, w.SinkCount(sink));                           // 8 ground -> 4 wax -> 2 jars, grade 3
        Assert.Equal(2 * 3, w.SinkQualitySum(sink));
        Assert.True(w.Balance(0) <= before - 4 * 100, "the owner should have paid for the solvent");
    }

    [Fact]
    public void TheNewDealersPayTheirOwnPrices()
    {
        var w = NewWorld(200_000, "roll_line", "extracts");
        Place(w, "preroll_dealer", 3, 5);
        Place(w, "wax_dealer", 8, 5);
        long before = w.Balance(0);
        Assert.True(w.PutItem(3, 5, 0, 0, Item.Make(ItemId("pre_roll"), 3)));
        Assert.Equal(before + 900, w.Balance(0));
        before = w.Balance(0);
        Assert.True(w.PutItem(8, 5, 0, 0, Item.Make(ItemId("wax_jar"), 5)));
        Assert.Equal(before + 3500, w.Balance(0));
        Assert.False(w.PutItem(8, 5, 0, 0, Item.Make(ItemId("pre_roll"), 3)));   // each dealer buys its own product only
    }
}
