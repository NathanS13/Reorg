using System;
using Reorg.Sim;
using Xunit;

namespace Reorg.Sim.Tests;

/// <summary>M1 step 8: dealers buy one product each, pay the player who placed them, and push the price down; waiting brings it back.</summary>
public class MarketTests
{
    private const ushort DealerA = 1, DealerB = 2, DealerFloor = 3, DealerFree = 4, Plot = 5;
    private const int ItemA = Item.Product, ItemB = Item.Raw, ItemFloor = 5, ItemFree = 7;

    private static readonly int[] PricesA = { 100, 200, 300, 400, 500 };

    private static readonly BuildingDef[] Defs =
    {
        default,
        new BuildingDef(DealerA, 2, 2, false, BuildingKind.Dealer, market: new MarketDef(ItemA, PricesA, 500, 2400)),                 // 5% a sale, +24 points a day
        new BuildingDef(DealerB, 2, 2, false, BuildingKind.Dealer, market: new MarketDef(ItemB, new[] { 1000, 1000, 1000, 1000, 1000 }, 100, 1200)),
        new BuildingDef(DealerFloor, 2, 2, false, BuildingKind.Dealer, market: new MarketDef(ItemFloor, PricesA, 2500, 2400, 3000)),   // never below 30%
        new BuildingDef(DealerFree, 2, 2, false, BuildingKind.Dealer, market: new MarketDef(ItemFree, new[] { 0, 0, 0, 0, 0 }, 500, 2400)),
        new BuildingDef(Plot, 4, 4, false, BuildingKind.Plot, 0, 0, new CropDef(0, 1, 2, 2, 2, ItemA, 3)),
    };

    private static uint seq = 90000;

    /// <summary>Players 0 and 1 (10,000 cents each). Player 1 owns the dealers at (3, 3), (6, 3), (9, 3) and (12, 3).</summary>
    private static World NewWorld()
    {
        seq = 90000;
        var w = new World(1, 1, 5, Defs);
        w.Step(new[] { new Command(w.Tick, World.ServerPlayer, 1, CommandType.PlayerJoin, 0, 10_000) });
        w.Step(new[] { new Command(w.Tick, World.ServerPlayer, 2, CommandType.PlayerJoin, 1, 10_000) });
        Place(w, 1, DealerA, 3, 3); Place(w, 1, DealerB, 6, 3); Place(w, 1, DealerFloor, 9, 3); Place(w, 1, DealerFree, 12, 3);
        return w;
    }

    private static void Place(World w, byte player, ushort type, int x, int y)
    {
        uint dropped = w.DroppedCommands;
        w.Step(new[] { Command.Place(w.Tick, player, ++seq, type, x, y, 0) });
        Assert.Equal(dropped, w.DroppedCommands);
    }

    private static void Run(World w, int ticks) { for (int i = 0; i < ticks; i++) w.Step(default); }
    private static bool Sell(World w, int x, int y, int type, int grade) => w.PutItem(x, y, 0, 0, Item.Make(type, grade));

    /// <summary>The same sale written out in whole numbers, to compare the world against.</summary>
    private static (int price, int demand) Expected(int basePrice, int demand, int dropBp, int floorBp = 0)
    {
        int price = (int)((long)basePrice * demand / 10_000);
        demand -= (int)(((long)demand * dropBp + 9_999) / 10_000);
        if (demand < floorBp) demand = floorBp;
        return (price, demand);
    }

    [Fact]
    public void ASaleCreditsTheDealersOwnerAtBasePriceTimesDemandAndLowersDemand()
    {
        var w = NewWorld();
        Assert.Equal(10_000, w.MarketDemand(0, ItemA));
        Assert.Equal(300, w.MarketPrice(0, Item.Make(ItemA, 3)));
        long owner = w.Balance(1), other = w.Balance(0);

        Assert.True(Sell(w, 3, 3, ItemA, 3));
        Assert.Equal(owner + 300, w.Balance(1));
        Assert.Equal(other, w.Balance(0));                 // the player who delivered it is not paid, the dealer's owner is
        Assert.Equal(9_500, w.MarketDemand(0, ItemA));     // 5% off

        Assert.True(Sell(w, 3, 3, ItemA, 3));
        Assert.Equal(owner + 300 + 285, w.Balance(1));     // 300 * 9500 / 10000
        Assert.Equal(9_025, w.MarketDemand(0, ItemA));
        Assert.Equal(2u, w.MarketSold(0, ItemA));
        Assert.Equal(585, w.MarketPaid(0, ItemA));
        int dealer = w.EntityAt(3, 3);
        Assert.Equal(2, w.DealerSold(dealer)); Assert.Equal(585, w.DealerPaid(dealer));
    }

    [Theory]
    [InlineData(0, 100)]     // ungraded sells at the lowest tier
    [InlineData(1, 100)]
    [InlineData(2, 200)]
    [InlineData(3, 300)]
    [InlineData(4, 400)]
    [InlineData(5, 500)]
    [InlineData(200, 500)]   // out-of-range grades count as the top tier
    public void TheGradeSetsTheBasePrice(int grade, int expected)
    {
        var w = NewWorld();
        long before = w.Balance(1);
        Assert.True(Sell(w, 3, 3, ItemA, grade));
        Assert.Equal(before + expected, w.Balance(1));
    }

    [Fact]
    public void FloodingTheMarketDropsThePriceOnEverySale()
    {
        var w = NewWorld();
        int demand = 10_000, lastPrice = int.MaxValue;
        long paid = 0;
        for (int n = 0; n < 40; n++)
        {
            int quoted = w.MarketPrice(0, Item.Make(ItemA, 5));
            var (price, next) = Expected(500, demand, 500);
            Assert.Equal(price, quoted);                    // the quote is what the sale pays
            Assert.True(quoted < lastPrice, "sale " + n + " should pay less than the one before");
            lastPrice = quoted;
            Assert.True(Sell(w, 3, 3, ItemA, 5));
            demand = next; paid += price;
            Assert.Equal(demand, w.MarketDemand(0, ItemA));
        }
        Assert.Equal(paid, w.MarketPaid(0, ItemA));
        Assert.True(w.MarketDemand(0, ItemA) < 1_500);      // 95% to the 40th power is about 13%
    }

    [Fact]
    public void WaitingRestoresThePriceByAFixedAmountPerGameDay()
    {
        var w = NewWorld();
        for (int n = 0; n < 40; n++) Sell(w, 3, 3, ItemA, 5);
        int flooded = w.MarketDemand(0, ItemA);
        int priceFlooded = w.MarketPrice(0, Item.Make(ItemA, 5));

        int previous = flooded;
        for (int hour = 1; hour <= GameClock.HoursPerDay; hour++)
        {
            Run(w, GameClock.TicksPerHour);
            int now = w.MarketDemand(0, ItemA);
            Assert.InRange(now - previous, 100, 101);       // 2400 over 24 hours: exactly 100 an hour
            previous = now;
        }
        Assert.Equal(flooded + 2400, w.MarketDemand(0, ItemA));
        Assert.True(w.MarketPrice(0, Item.Make(ItemA, 5)) > priceFlooded);

        // and it comes all the way back, and stops at full price
        Run(w, 10 * GameClock.TicksPerDay);
        Assert.Equal(10_000, w.MarketDemand(0, ItemA));
        Assert.Equal(500, w.MarketPrice(0, Item.Make(ItemA, 5)));
    }

    [Fact]
    public void ADayOfRecoverySplitsExactlyEvenWhenItDoesNotDivideBy24()
    {
        var def = new[] { default, new BuildingDef(1, 2, 2, false, BuildingKind.Dealer, market: new MarketDef(ItemA, PricesA, 5000, 1000)) };   // 1000 over 24 hours
        var w = new World(1, 1, 5, def);
        w.Step(new[] { new Command(w.Tick, World.ServerPlayer, 1, CommandType.PlayerJoin, 0, 0) });
        w.Step(new[] { Command.Place(w.Tick, 0, 2, 1, 3, 3, 0) });
        Assert.True(w.PutItem(3, 3, 0, 0, Item.Make(ItemA, 1)));     // demand 10000 -> 5000
        Assert.Equal(5_000, w.MarketDemand(0, ItemA));

        // run to the start of a day, then one full day: exactly 1000 comes back
        while (w.Tick % GameClock.TicksPerDay != 0) w.Step(default);
        int start = w.MarketDemand(0, ItemA);
        Run(w, GameClock.TicksPerDay);
        Assert.Equal(start + 1000, w.MarketDemand(0, ItemA));
    }

    [Fact]
    public void EveryProductHasItsOwnMarket()
    {
        var w = NewWorld();
        for (int n = 0; n < 20; n++) Sell(w, 3, 3, ItemA, 3);
        Assert.True(w.MarketDemand(0, ItemA) < 4_000);
        Assert.Equal(10_000, w.MarketDemand(0, ItemB));
        Assert.Equal(1000, w.MarketPrice(0, Item.Make(ItemB, 2)));
        Assert.True(w.HasMarket(ItemA)); Assert.True(w.HasMarket(ItemB));
        Assert.False(w.HasMarket(ItemFloor + 1));
        Assert.Equal(0, w.MarketPrice(0, Item.Make(ItemFloor + 1, 3)));    // nobody buys it
    }

    [Fact]
    public void ADealerTakesOnlyItsOwnProduct()
    {
        var w = NewWorld();
        long before = w.Balance(1);
        Assert.False(Sell(w, 3, 3, ItemB, 3));             // dealer A buys item A only
        Assert.False(Sell(w, 3, 3, 9, 3));
        Assert.Equal(before, w.Balance(1));
        Assert.Equal(10_000, w.MarketDemand(0, ItemA));
        Assert.Equal(0u, w.MarketSold(0, ItemA));
    }

    [Fact]
    public void DemandNeverFallsBelowTheMarketsFloor()
    {
        var w = NewWorld();
        for (int n = 0; n < 100; n++) Assert.True(Sell(w, 9, 3, ItemFloor, 5));
        Assert.Equal(3_000, w.MarketDemand(0, ItemFloor));
        Assert.Equal(150, w.MarketPrice(0, Item.Make(ItemFloor, 5)));    // 500 * 30%
    }

    [Fact]
    public void ADealerKeepsItsOwnTotalsButSharesTheMarket()
    {
        var w = NewWorld();
        Place(w, 0, DealerB, 20, 20);                      // a second dealer for the same product, owned by player 0
        long p0 = w.Balance(0), p1 = w.Balance(1);
        Assert.True(Sell(w, 6, 3, ItemB, 2));              // player 1's dealer
        Assert.True(Sell(w, 20, 20, ItemB, 2));            // player 0's dealer, one sale later
        Assert.Equal(p1 + 1000, w.Balance(1));
        Assert.Equal(p0 + 990, w.Balance(0));              // 1000 * 9900 / 10000: the same market, already pushed down by 1%
        Assert.Equal(1, w.DealerSold(w.EntityAt(6, 3))); Assert.Equal(1, w.DealerSold(w.EntityAt(20, 20)));
        Assert.Equal(2u, w.MarketSold(0, ItemB));
    }

    [Fact]
    public void WhateverTheVolumeAMarketPaysOnlyABoundedAmount()
    {
        // No floor, so nothing but the demand curve limits the money: the best loop there is is to sell as fast as the belt can carry, forever.
        const int days = 10, perTick = 20;
        var w = NewWorld();
        for (int t = 0; t < days * GameClock.TicksPerDay; t++)
        {
            for (int i = 0; i < perTick; i++) w.PutItem(3, 3, 0, 0, Item.Make(ItemA, 5));
            w.Step(default);
        }
        long paid = w.MarketPaid(0, ItemA);

        // each sale removes at least drop% of the current demand, so the demand removed (at most the start plus what recovered)
        // bounds the sum of the demands the sales were made at: revenue <= base * (10000 + recovery * days) / drop
        long bound = 500L * (10_000 + 2_400 * days) / 500;
        Assert.True(paid <= bound, "paid " + paid + " cents, bound " + bound);
        Assert.True(paid > bound / 3, "the loop should still earn real money: paid " + paid + " of a bound of " + bound);
        Assert.True(w.MarketSold(0, ItemA) > 1_000_000);
    }

    [Fact]
    public void TheMarketIsPartOfTheEconomyHash()
    {
        var a = NewWorld();
        var b = NewWorld();
        Assert.Equal(a.ComputeHash(), b.ComputeHash());
        Assert.True(Sell(b, 12, 3, ItemFree, 3));          // pays nothing, so no wallet changes: only the demand does
        Assert.Equal(a.Balance(1), b.Balance(1));
        Assert.NotEqual(a.ComputeHash().Economy, b.ComputeHash().Economy);
    }

    [Fact]
    public void SavingAndLoadingKeepsDemandAndTotals()
    {
        var w = NewWorld();
        for (int n = 0; n < 25; n++) { Sell(w, 3, 3, ItemA, 1 + n % 5); Sell(w, 6, 3, ItemB, 3); }
        Run(w, 3 * GameClock.TicksPerHour + 17);

        World loaded = World.ReadSnapshot(w.SnapshotBytes(), Defs);
        Assert.Equal(w.ComputeHash(), loaded.ComputeHash());
        Assert.Equal(w.MarketDemand(0, ItemA), loaded.MarketDemand(0, ItemA));
        Assert.Equal(w.MarketPaid(0, ItemA), loaded.MarketPaid(0, ItemA));
        Assert.Equal(w.DealerPaid(w.EntityAt(3, 3)), loaded.DealerPaid(loaded.EntityAt(3, 3)));

        for (int i = 0; i < 2 * GameClock.TicksPerDay; i++)
        {
            if (i % 700 == 0) { Sell(w, 3, 3, ItemA, 4); Sell(loaded, 3, 3, ItemA, 4); }
            w.Step(default); loaded.Step(default);
            if (i % 500 == 0) Assert.Equal(w.ComputeHash(), loaded.ComputeHash());
        }
        Assert.Equal(w.ComputeHash(), loaded.ComputeHash());
    }

    [Fact]
    public void ACorruptDemandValueIsRefusedOnLoad()
    {
        var w = NewWorld();
        byte[] bytes = w.SnapshotBytes();
        // the first market entry holds demand 10000 (0x2710, little endian 10 27 00 00), no sales and nothing paid: make the demand 20000 (20 4E 00 00)
        int at = IndexOf(bytes, new byte[] { 0x10, 0x27, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 });
        Assert.True(at >= 0);
        bytes[at] = 0x20; bytes[at + 1] = 0x4E;
        Assert.ThrowsAny<Exception>(() => World.ReadSnapshot(bytes, Defs));
    }

    private static int IndexOf(byte[] data, byte[] pattern)
    {
        for (int i = 0; i + pattern.Length <= data.Length; i++)
        {
            bool ok = true;
            for (int j = 0; j < pattern.Length && ok; j++) ok = data[i + j] == pattern[j];
            if (ok) return i;
        }
        return -1;
    }

    [Fact]
    public void HandCarriedProductCanBeSoldToADealer()
    {
        // the first money can be earned by hand: plant, wait, harvest, carry, deposit at a dealer
        seq = 90000;
        var w = new World(1, 1, 5, Defs);
        w.Step(new[] { new Command(w.Tick, World.ServerPlayer, 1, CommandType.PlayerJoin, 0, 0) });
        bool Do(Command c) { uint d = w.DroppedCommands; w.Step(new[] { c }); return w.DroppedCommands == d; }
        Assert.True(Do(Command.Place(w.Tick, 0, ++seq, Plot, 14, 14, 0)));
        Assert.True(Do(Command.Place(w.Tick, 0, ++seq, DealerA, 18, 16, 0)));
        Assert.True(Do(Command.Plant(w.Tick, 0, ++seq, 15, 15)));
        Run(w, 3 * GameClock.TicksPerHour);
        Assert.Equal(PlantStage.Ripe, w.PlantAt(15, 15));
        Assert.True(Do(Command.HarvestCell(w.Tick, 0, ++seq, 15, 15)));
        Assert.Equal(2, w.Avatars.CarryCount[0]);

        Assert.True(Do(Command.DepositCarried(w.Tick, 0, ++seq, 18, 16)));
        Assert.Equal(0, w.Avatars.CarryCount[0]);
        Assert.Equal(300 + 285, w.Balance(0));             // two grade-3 items into a fresh market
        Assert.Equal(2u, w.MarketSold(0, ItemA));
    }
}
