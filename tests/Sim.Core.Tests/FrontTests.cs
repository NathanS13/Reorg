using System;
using System.IO;
using Reorg.Sim;
using Reorg.Content;
using Xunit;

namespace Reorg.Sim.Tests;

/// <summary>M2 step 4: a front pays more than a dealer, takes only so many items an hour, and shares the dealer's market.</summary>
public class FrontTests
{
    private const ushort Dealer = 1, Front = 2, FrontNoMarket = 3, FrontBad = 4;
    private const int Item1 = Item.Product;

    private static readonly int[] Prices = { 100, 200, 300, 400, 500 };

    private static BuildingDef FrontDef(ushort id, int item, int retail, int capacity) =>
        new BuildingDef(id, 2, 2, false, BuildingKind.Front, param: item, retailBp: retail, capacity: capacity);

    private static readonly BuildingDef[] Defs =
    {
        default,
        new BuildingDef(Dealer, 2, 2, false, BuildingKind.Dealer, market: new MarketDef(Item1, Prices, 500, 2400)),   // 5% a sale
        FrontDef(Front, Item1, 15_000, 3),                                                                            // 1.5 times, 3 an hour
    };

    private static uint seq = 70000;

    /// <summary>Player 0 owns the front at (3, 3), player 1 owns the dealer at (6, 3).</summary>
    private static World NewWorld()
    {
        seq = 70000;
        var w = new World(1, 1, 5, Defs);
        w.Step(new[] { new Command(w.Tick, World.ServerPlayer, 1, CommandType.PlayerJoin, 0, 10_000) });
        w.Step(new[] { new Command(w.Tick, World.ServerPlayer, 2, CommandType.PlayerJoin, 1, 10_000) });
        Place(w, 0, Front, 3, 3);
        Place(w, 1, Dealer, 6, 3);
        return w;
    }

    private static void Place(World w, byte player, ushort type, int x, int y)
    {
        uint dropped = w.DroppedCommands;
        w.Step(new[] { Command.Place(w.Tick, player, ++seq, type, x, y, 0) });
        Assert.Equal(dropped, w.DroppedCommands);
    }

    private static void Run(World w, int ticks) { for (int i = 0; i < ticks; i++) w.Step(default); }
    private static bool Sell(World w, int x, int y, int grade) => w.PutItem(x, y, 0, 0, Item.Make(Item1, grade));

    [Fact]
    public void AFrontPaysOneAndAHalfTimesTheWholesalePrice()
    {
        var w = NewWorld();
        int front = w.EntityAt(3, 3);
        long before = w.Balance(0);
        Assert.Equal(300, w.MarketPrice(0, Item.Make(Item1, 3)));            // what a dealer pays
        Assert.Equal(450, w.FrontPrice(front, Item.Make(Item1, 3)));         // what the front pays

        Assert.True(Sell(w, 3, 3, 3));
        Assert.Equal(before + 450, w.Balance(0));
        Assert.Equal(9_500, w.MarketDemand(0, Item1));                       // dropped by the dealer's 5%
        Assert.Equal(1, w.DealerSold(front));
        Assert.Equal(450, w.DealerPaid(front));
    }

    [Fact]
    public void AFrontTakesItsCapacityEachHourAndThenRefuses()
    {
        var w = NewWorld();
        Assert.True(Sell(w, 3, 3, 3));
        Assert.True(Sell(w, 3, 3, 3));
        Assert.True(Sell(w, 3, 3, 3));
        int front = w.EntityAt(3, 3);
        Assert.Equal(3, w.FrontUsed(front));

        long before = w.Balance(0);
        uint soldBefore = w.MarketSold(0, Item1);
        Assert.False(Sell(w, 3, 3, 3));                                      // full for this hour: refused, nothing paid
        Assert.Equal(before, w.Balance(0));
        Assert.Equal(soldBefore, w.MarketSold(0, Item1));
    }

    [Fact]
    public void TheCapacityComesBackWhenTheNextHourStarts()
    {
        var w = NewWorld();
        for (int i = 0; i < 3; i++) Assert.True(Sell(w, 3, 3, 3));
        Assert.False(Sell(w, 3, 3, 3));

        // run to the next hour start: GameClock.TicksPerHour ticks later at most
        int guard = 0;
        while (w.FrontUsed(w.EntityAt(3, 3)) != 0 && guard++ < GameClock.TicksPerHour + 2) Run(w, 1);
        Assert.Equal(0, w.FrontUsed(w.EntityAt(3, 3)));
        Assert.True(Sell(w, 3, 3, 3));
    }

    [Fact]
    public void FrontSalesLowerThePriceTheDealerPays()
    {
        var w = NewWorld();
        int dealerPrice = w.MarketPrice(0, Item.Make(Item1, 3));
        for (int i = 0; i < 3; i++) Assert.True(Sell(w, 3, 3, 3));
        Assert.True(w.MarketPrice(0, Item.Make(Item1, 3)) < dealerPrice);    // the market is shared
        Assert.Equal(3u, w.MarketSold(0, Item1));

        // and what a dealer sale did to the demand lowers what the front pays next
        var w2 = NewWorld();
        int front = w2.EntityAt(3, 3);
        int first = w2.FrontPrice(front, Item.Make(Item1, 3));
        Assert.True(Sell(w2, 6, 3, 3));                                      // sold to the dealer
        Assert.True(w2.FrontPrice(front, Item.Make(Item1, 3)) < first);
    }

    [Fact]
    public void AFrontIgnoresOtherItemsAndPaysItsOwner()
    {
        var w = NewWorld();
        Assert.False(w.PutItem(3, 3, 0, 0, Item.Make(Item.Raw, 3)));
        long owner = w.Balance(0), other = w.Balance(1);
        Assert.True(Sell(w, 3, 3, 3));
        Assert.True(w.Balance(0) > owner);
        Assert.Equal(other, w.Balance(1));
    }

    [Fact]
    public void ACarriedStackIsSoldByHandUpToTheCapacity()
    {
        var w = NewWorld();
        Place(w, 0, Front, 18, 16);                                          // a second front, near where the avatar starts
        w.Avatars.CarryItem[0] = Item.Make(Item1, 3);
        w.Avatars.CarryCount[0] = 5;
        uint dropped = w.DroppedCommands;
        w.Step(new[] { Command.DepositCarried(w.Tick, 0, ++seq, 18, 16) });
        Assert.Equal(dropped, w.DroppedCommands);
        Assert.Equal(3, w.FrontUsed(w.EntityAt(18, 16)));                    // three taken
        Assert.Equal(2, w.Avatars.CarryCount[0]);                            // two left in hand
    }

    [Fact]
    public void AFrontThatHasUsedItsHourSurvivesSaveAndLoad()
    {
        var w = NewWorld();
        for (int i = 0; i < 2; i++) Assert.True(Sell(w, 3, 3, 3));
        var copy = Roundtrip(w);
        Assert.Equal(2, copy.FrontUsed(copy.EntityAt(3, 3)));
        Assert.Equal(w.ComputeHash(), copy.ComputeHash());
        Assert.True(Sell(copy, 3, 3, 3));
        Assert.False(Sell(copy, 3, 3, 3));                                   // the third was the last this hour
    }

    private static World Roundtrip(World w)
    {
        return World.ReadSnapshot(w.SnapshotBytes(), Defs);
    }

    [Fact]
    public void BadFrontDefinitionsAreRefused()
    {
        // buys an item nobody buys
        Assert.Throws<ArgumentException>(() => new World(1, 1, 5, new[] { default, Defs[1], FrontDef(FrontNoMarket, Item.Raw, 15_000, 3) }));
        // pays less than wholesale
        Assert.Throws<ArgumentException>(() => new World(1, 1, 5, new[] { default, Defs[1], FrontDef(FrontBad, Item1, 9_000, 3) }));
        // no capacity
        Assert.Throws<ArgumentException>(() => new World(1, 1, 5, new[] { default, Defs[1], FrontDef(FrontBad, Item1, 15_000, 0) }));
    }

    // ---- content ----------------------------------------------------------------------------------------

    private static string ShippedPath => Path.Combine(AppContext.BaseDirectory, "data", "content.json");

    private const string Market = @"""market"": { ""item"": ""bag"", ""basePrices"": [10, 20, 30, 40, 50], ""dropBp"": 100, ""recoverBp"": 3000, ""floorBp"": 500 }";

    private static string Mini(string front) => @"{ ""items"": [ { ""id"": ""raw_material"" }, { ""id"": ""product"" }, { ""id"": ""bag"" }, { ""id"": ""other"" } ],
          ""buildings"": [
            { ""id"": ""dealer"", ""size"": [2, 2], ""rotatable"": false, ""kind"": ""dealer"", " + Market + @" },
            { ""id"": ""f"", ""size"": [2, 2], ""rotatable"": false, ""kind"": ""front"", " + front + @" } ],
          ""recipes"": [] }";

    private const string GoodFront = @"""item"": ""bag"", ""retailBp"": 15000, ""capacity"": 4";

    [Fact]
    public void TheShippedFrontsShareTheirDealersMarketAndPayMoreThanWholesale()
    {
        var c = ContentLoader.LoadFile(ShippedPath);
        foreach ((string front, string dealer) in new[] { ("flower_front", "flower_dealer"), ("gummy_front", "gummy_dealer") })
        {
            BuildingDef f = c.Buildings[c.BuildingId(front)], d = c.Buildings[c.BuildingId(dealer)];
            Assert.Equal(BuildingKind.Front, f.Kind);
            Assert.False(f.Rotatable);
            Assert.Equal(d.Market!.Item, f.Param);                 // the same product, so the same demand
            Assert.InRange(f.RetailBp, 10_001, 20_000);
            Assert.InRange(f.Capacity, 1, 50);
        }
        Assert.NotEqual(0, c.Buildings[c.BuildingId("gummy_front")].Unlock);   // gummies stay behind their unlock
        Assert.Equal(0, c.Buildings[c.BuildingId("flower_front")].Unlock);
        var w = c.CreateWorld(1, 1, 1);                                        // the world accepts the table
        Assert.NotNull(w);
    }

    [Fact]
    public void TheLoaderChecksFrontFields()
    {
        string Msg(string front) => Assert.Throws<ContentException>(() => ContentLoader.Parse(Mini(front))).Message;
        Assert.NotNull(ContentLoader.Parse(Mini(GoodFront)));
        Assert.Contains("missing field 'item'", Msg(@"""retailBp"": 15000, ""capacity"": 4"));
        Assert.Contains("unknown item 'nope'", Msg(GoodFront.Replace("\"bag\"", "\"nope\"")));
        Assert.Contains("no dealer buys 'other'", Msg(GoodFront.Replace("\"bag\"", "\"other\"")));
        Assert.Contains("retailBp", Msg(GoodFront.Replace("15000", "9000")));
        Assert.Contains("capacity", Msg(GoodFront.Replace("\"capacity\": 4", "\"capacity\": 0")));
        Assert.Contains("a front must set", Assert.Throws<ContentException>(() => ContentLoader.Parse(Mini(GoodFront).Replace("\"rotatable\": false, \"kind\": \"front\"", "\"kind\": \"front\""))).Message);
        Assert.Contains("only a front has retailBp and capacity",
            Assert.Throws<ContentException>(() => ContentLoader.Parse(Mini(GoodFront).Replace("\"kind\": \"dealer\"", "\"kind\": \"dealer\", \"capacity\": 3"))).Message);

        ulong hash = ContentLoader.Parse(Mini(GoodFront)).Hash;
        Assert.NotEqual(hash, ContentLoader.Parse(Mini(GoodFront.Replace("15000", "15001"))).Hash);
        Assert.NotEqual(hash, ContentLoader.Parse(Mini(GoodFront.Replace("\"capacity\": 4", "\"capacity\": 5"))).Hash);
    }
}
