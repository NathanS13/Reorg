using System;
using System.IO;
using Reorg.Content;
using Reorg.Sim;
using Xunit;

namespace Reorg.Sim.Tests;

/// <summary>M1 step 7 check: the shipped flower and gummy lines give the expected tier and count, worked out by hand.</summary>
public class GummyChainTests
{
    private static string ShippedPath => Path.Combine(AppContext.BaseDirectory, "data", "content.json");

    private readonly ContentData _c = ContentLoader.LoadFile(ShippedPath);
    private uint _seq;

    private int ItemId(string name) => Array.IndexOf(_c.ItemNames, name);

    private World NewWorld(int cash)
    {
        var w = _c.CreateWorld(1, 1, 11);
        w.Step(new[] { new Command(w.Tick, World.ServerPlayer, ++_seq, CommandType.PlayerJoin, 0, cash) });
        w.Step(new[] { Command.UnlockIt(w.Tick, 0, ++_seq, _c.UnlockId("gummy_line")) });   // the gummy line has to be bought first
        return w;
    }

    private void Place(World w, string building, int x, int y, int rot = 0)
    {
        uint dropped = w.DroppedCommands;
        w.Step(new[] { Command.Place(w.Tick, 0, ++_seq, _c.BuildingId(building), x, y, rot) });
        Assert.Equal(dropped, w.DroppedCommands);
    }

    private void Configure(World w, int x, int y, string recipe)
    {
        var id = w.Entities.IdOf(w.EntityAt(x, y));
        uint dropped = w.DroppedCommands;
        w.Step(new[] { new Command(w.Tick, 0, ++_seq, CommandType.ConfigureMachine, id.Index, id.Generation, _c.RecipeId(recipe)) });
        Assert.Equal(dropped, w.DroppedCommands);
    }

    /// <summary>Hands items to the machine at (x, y), stepping the world whenever its buffer is full.</summary>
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
    public void TheFlowerLineTurnsEighteenGrade3FlowersIntoTwoGrade4Bags()
    {
        var w = NewWorld(200_000);
        Place(w, "dryer", 3, 5);          // 3 fresh -> 2 dried, grade kept
        Place(w, "trimmer", 5, 5);        // 2 dried -> 1 trimmed, grade +1
        Place(w, "packager", 7, 5);       // 3 trimmed -> 1 bag, grade kept
        Place(w, "sink", 9, 5);

        Feed(w, 3, 5, Item.Make(ItemId("fresh_flower"), 3), 18);
        for (int t = 0; t < 8000; t++) w.Step(default);

        // 18 fresh = 6 batches = 12 dried = 6 trimmed (grade 4) = 2 bags
        int sink = w.EntityAt(9, 5);
        Assert.Equal(2, w.SinkCount(sink));
        Assert.Equal(2 * 4, w.SinkQualitySum(sink));
    }

    [Fact]
    public void TheGummyLineTurnsSixGrade3FlowersIntoEightGrade3Packs()
    {
        var w = NewWorld(500_000);
        Place(w, "dryer", 3, 5);          // 3 fresh -> 2 dried (grade 3)
        Place(w, "grinder", 5, 5);        // 1 dried -> 2 ground, grade -1 (cutting: more, and worse)
        Place(w, "mixer", 7, 5);          // 1 ground + 2 sweet + 1 gel -> 4 mix
        Place(w, "mold_line", 9, 5);      // 4 mix -> 4 gummies
        Place(w, "packager", 11, 5);      // 4 gummies -> 1 pack (once switched to that recipe)
        Place(w, "sink", 13, 5);
        Place(w, "sweet_supplier", 7, 7, 3);   // faces -y: its front tile (7, 6) is the mixer's
        Place(w, "gel_supplier", 8, 7, 3);     // (8, 6) is the mixer's too
        Configure(w, 11, 5, "pack_gummies");

        Feed(w, 3, 5, Item.Make(ItemId("fresh_flower"), 3), 6);
        long before = w.Balance(0);
        for (int t = 0; t < 14_000; t++) w.Step(default);

        // 6 fresh = 2 batches = 4 dried (grade 3) = 8 ground (grade 2); each mix is 1 ground + 2 sweet + 1 gel = grades 2+3+3+3 = 11
        // over 4 items = 2.75, which rounds to 3, so 8 mixes = 32 gummies of grade 3 = 8 packs of grade 3
        int sink = w.EntityAt(13, 5);
        Assert.Equal(8, w.SinkCount(sink));
        Assert.Equal(8 * 3, w.SinkQualitySum(sink));
        Assert.True(w.Balance(0) <= before - 16 * 40 - 8 * 60, "the owner should have paid for at least the sweet and gel the mixes used");
    }
}
