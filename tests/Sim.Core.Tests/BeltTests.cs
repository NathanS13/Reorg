using System;
using Syndicate.Sim;
using Xunit;

namespace Syndicate.Sim.Tests;

public class BeltTests
{
    private const ushort Belt = 1, Source = 2, Sink = 3, Splitter = 4;

    private static readonly BuildingDef[] Defs =
    {
        default,
        new BuildingDef(Belt, 1, 1, true, BuildingKind.Belt),
        new BuildingDef(Source, 1, 1, true, BuildingKind.Source, 8),
        new BuildingDef(Sink, 1, 1, true, BuildingKind.Sink),
        new BuildingDef(Splitter, 1, 2, true, BuildingKind.Splitter),
    };

    private static uint seq = 5000;

    private static World NewWorld()
    {
        seq = 5000; // every world starts from the same sequence numbers, so identical scripts give identical hashes
        var w = new World(1, 1, 77, Defs); // 32 x 32 tiles
        w.Step(new[] { new Command(w.Tick, World.ServerPlayer, w.Tick + 1, CommandType.PlayerJoin, 0) });
        return w;
    }

    private static void Put(World w, ushort type, int x, int y, int rot = 0)
    {
        uint dropped = w.DroppedCommands;
        w.Step(new[] { Command.Place(w.Tick, 0, ++seq, type, x, y, rot) });
        Assert.Equal(dropped, w.DroppedCommands);
    }

    private static void BeltLine(World w, int x1, int x2, int y, int rot = 0)
    {
        for (int x = x1; x <= x2; x++) Put(w, Belt, x, y, rot);
    }

    private static void Run(World w, int ticks)
    {
        for (int i = 0; i < ticks; i++) w.Step(default);
    }

    private static int Delivered(World w, int x, int y) => w.Entities.GetA(w.EntityAt(x, y));

    [Fact]
    public void SourceFeedsBeltFeedsSinkAndNothingIsLost()
    {
        var w = NewWorld();
        Put(w, Source, 2, 5);
        BeltLine(w, 3, 8, 5);
        Put(w, Sink, 9, 5);
        Run(w, 3000);
        int delivered = Delivered(w, 9, 5);
        Assert.True(delivered > 300, "delivered " + delivered);
        Assert.Equal((int)w.TotalEmitted, delivered + w.CountItems());
    }

    [Fact]
    public void BlockedBeltFillsCompletelyAndSourceStopsEmitting()
    {
        var w = NewWorld();
        Put(w, Source, 2, 5);
        BeltLine(w, 3, 8, 5);        // no sink at the end
        Run(w, 4000);
        Assert.Equal(6 * World.Lanes * World.SlotsPerLane, w.CountItems());
        Assert.Equal((uint)w.CountItems(), w.TotalEmitted);
    }

    [Fact]
    public void ItemsGoRoundATurnAndKeepFlowing()
    {
        var w = NewWorld();
        Put(w, Source, 2, 5);
        Put(w, Belt, 3, 5, 0);
        Put(w, Belt, 4, 5, 1);       // turns south
        Put(w, Belt, 4, 6, 1);
        Put(w, Sink, 4, 7);
        Run(w, 2000);
        Assert.True(Delivered(w, 4, 7) > 100);
        Assert.Equal((int)w.TotalEmitted, Delivered(w, 4, 7) + w.CountItems());
    }

    [Fact]
    public void HeadOnBeltsDoNotExchangeItems()
    {
        var w = NewWorld();
        Put(w, Source, 2, 5);
        Put(w, Belt, 3, 5, 0);
        Put(w, Belt, 4, 5, 2);       // faces back at the first belt
        Run(w, 2000);
        Assert.Equal(0, w.TileItemCount(4, 5));
        Assert.Equal(World.Lanes * World.SlotsPerLane, w.TileItemCount(3, 5));
    }

    [Fact]
    public void SplitterAlternatesBetweenItsTwoOutputs()
    {
        var w = NewWorld();
        Put(w, Source, 2, 5);
        Put(w, Belt, 3, 5, 0);
        Put(w, Splitter, 4, 5, 0);   // covers (4,5) and (4,6)
        Put(w, Belt, 5, 5, 0);
        Put(w, Belt, 5, 6, 0);
        Put(w, Sink, 6, 5);
        Put(w, Sink, 6, 6);
        Run(w, 3000);
        int a = Delivered(w, 6, 5), b = Delivered(w, 6, 6);
        Assert.True(a > 100 && b > 100, $"a={a} b={b}");
        Assert.True(Math.Abs(a - b) <= 1, $"a={a} b={b}");
        Assert.Equal((int)w.TotalEmitted, a + b + w.CountItems());
    }

    [Fact]
    public void SplitterUsesTheOpenOutputWhenOneIsBlocked()
    {
        var w = NewWorld();
        Put(w, Source, 2, 5);
        Put(w, Belt, 3, 5, 0);
        Put(w, Splitter, 4, 5, 0);
        Put(w, Belt, 5, 5, 0);       // top output has a belt but no sink: it fills and blocks
        Put(w, Belt, 5, 6, 0);
        Put(w, Sink, 6, 6);          // bottom output drains
        Run(w, 4000);
        Assert.True(Delivered(w, 6, 6) > 300);
    }

    [Fact]
    public void SourceVariantsComeFromTheRngStream()
    {
        var w = NewWorld();
        var before = w.Rng(SystemId.Sources).State;
        Put(w, Source, 2, 5);
        BeltLine(w, 3, 8, 5);
        Run(w, 4000);
        Assert.NotEqual(before, w.Rng(SystemId.Sources).State);
        var seen = new bool[4];
        for (int x = 3; x <= 8; x++)
            for (int lane = 0; lane < World.Lanes; lane++)
                for (int slot = 0; slot < World.SlotsPerLane; slot++)
                {
                    int item = w.ItemAt(x, 5, lane, slot);
                    Assert.Equal(Item.Raw, Item.TypeOf(item));
                    Assert.True(Item.VariantOf(item) < 4);
                    seen[Item.VariantOf(item)] = true;
                }
        int kinds = 0;
        foreach (var s in seen) if (s) kinds++;
        Assert.True(kinds >= 2, "48 random items should show more than one variant");
    }

    [Fact]
    public void RemovingABeltDropsItsItemsAndALaterBeltStartsEmpty()
    {
        var w = NewWorld();
        Put(w, Source, 2, 5);
        BeltLine(w, 3, 8, 5);
        Run(w, 500);
        Assert.True(w.TileItemCount(5, 5) > 0);
        uint dropped = w.DroppedCommands;
        w.Step(new[] { Command.Remove(w.Tick, 0, ++seq, w.Entities.IdOf(w.EntityAt(5, 5))) });
        Assert.Equal(dropped, w.DroppedCommands);
        Assert.Equal(0, w.TileItemCount(5, 5));
        Put(w, Belt, 5, 5);
        Assert.Equal(0, w.TileItemCount(5, 5));
    }

    [Fact]
    public void BeltsAreDeterministicAndTheirSubHashMoves()
    {
        WorldHash Build(int ticks)
        {
            var w = NewWorld();
            Put(w, Source, 2, 5);
            BeltLine(w, 3, 8, 5);
            Put(w, Sink, 9, 5);
            Run(w, ticks);
            return w.ComputeHash();
        }
        Assert.Equal(Build(1000), Build(1000));
        Assert.NotEqual(Build(1000).Belts, Build(1008).Belts);
    }

    [Fact]
    public void CanPlaceAgreesWithThePlaceCommand()
    {
        var w = NewWorld();
        Put(w, Belt, 5, 5);
        Assert.False(w.CanPlace(Belt, 5, 5, 0));        // occupied
        Assert.False(w.CanPlace(Splitter, 5, 4, 0));    // covers (5,4) and (5,5)
        Assert.True(w.CanPlace(Splitter, 6, 4, 0));
        Assert.False(w.CanPlace(Belt, 32, 0, 0));       // out of bounds
        Assert.False(w.CanPlace(Belt, 1, 1, 4));        // bad rotation
        Assert.False(w.CanPlace(99, 1, 1, 0));          // unknown type
    }

    [Fact]
    public void ItemMovedFlagsOnlyItemsThatAdvancedOnTheLastBeltStep()
    {
        var w = NewWorld();
        Put(w, Source, 2, 5);
        BeltLine(w, 3, 8, 5);                           // no sink: belt eventually jams
        Run(w, 4000);
        for (int x = 3; x <= 8; x++)
            for (int lane = 0; lane < World.Lanes; lane++)
                for (int slot = 0; slot < World.SlotsPerLane; slot++)
                    Assert.False(w.ItemMoved(x, 5, lane, slot), "a full, jammed belt has no moving items");
    }
}
