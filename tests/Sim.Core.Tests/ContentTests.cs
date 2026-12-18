using System;
using System.IO;
using Reorg.Content;
using Reorg.Sim;
using Xunit;

namespace Reorg.Sim.Tests;

public class ContentTests
{
    private static string ShippedPath => Path.Combine(AppContext.BaseDirectory, "data", "content.json");

    private static string Mini(int ticks = 120, string machine = "processor", string extraItem = "") => @"{
      ""items"": [ { ""id"": ""raw_material"" }, { ""id"": ""product"" }" + extraItem + @" ],
      ""buildings"": [
        { ""id"": ""processor"", ""size"": [2, 2], ""kind"": ""processor"", ""recipe"": ""make"" }
      ],
      ""recipes"": [
        { ""id"": ""make"", ""machine"": """ + machine + @""",
          ""inputs"": [ { ""item"": ""raw_material"", ""count"": 2 } ],
          ""outputs"": [ { ""item"": ""product"", ""count"": 1 } ],
          ""ticks"": " + ticks + @" }
      ]
    }";

    [Fact]
    public void ShippedFileLoadsWithTheIdsTheClientAndTestsExpect()
    {
        var c = ContentLoader.LoadFile(ShippedPath);
        Assert.Equal(1, c.BuildingId("belt"));
        Assert.Equal(2, c.BuildingId("source"));
        Assert.Equal(3, c.BuildingId("sink"));
        Assert.Equal(4, c.BuildingId("splitter"));
        Assert.Equal(5, c.BuildingId("processor"));
        Assert.Equal(1, c.RecipeId("process_basic"));

        var p = c.Buildings[5];
        Assert.Equal(BuildingKind.Processor, p.Kind);
        Assert.Equal(2, p.Width); Assert.Equal(2, p.Height);
        Assert.Equal(1, p.Param); // default recipe
        Assert.Equal(16, c.Buildings[2].Param); // source period
        Assert.Equal(1, c.Buildings[4].Width); Assert.Equal(2, c.Buildings[4].Height);

        var r = c.Recipes[1];
        Assert.Equal(120, r.Ticks);
        Assert.Equal(2, r.InputCount); Assert.Equal(Item.Raw, r.InputItem);
        Assert.Equal(1, r.OutputCount); Assert.Equal(Item.Product, r.OutputItem);
        Assert.Equal(5, r.Machine);
    }

    [Fact]
    public void HashIgnoresFormattingCommentsAndKeyOrder()
    {
        string reordered = @"{ // comment
          ""recipes"": [ { ""ticks"": 120, ""outputs"": [ { ""count"": 1, ""item"": ""product"" } ],
                           ""inputs"": [ { ""count"": 2, ""item"": ""raw_material"" } ], ""machine"": ""processor"", ""id"": ""make"" } ],
          ""buildings"": [ { ""recipe"": ""make"", ""kind"": ""processor"", ""size"": [2,2], ""id"": ""processor"" } ],
          ""items"": [ {""id"":""raw_material""},{""id"":""product""} ] }";
        Assert.Equal(ContentLoader.Parse(Mini()).Hash, ContentLoader.Parse(reordered).Hash);
    }

    [Fact]
    public void HashChangesWhenTheDataChanges()
    {
        Assert.NotEqual(ContentLoader.Parse(Mini(120)).Hash, ContentLoader.Parse(Mini(121)).Hash);
        Assert.NotEqual(ContentLoader.Parse(Mini()).Hash, ContentLoader.Parse(Mini(extraItem: ", { \"id\": \"extra\" }")).Hash);
    }

    [Fact]
    public void LoadingTwiceGivesTheSameHash()
    {
        Assert.Equal(ContentLoader.LoadFile(ShippedPath).Hash, ContentLoader.LoadFile(ShippedPath).Hash);
    }

    [Fact]
    public void BadDataFailsWithAMessageThatNamesTheProblem()
    {
        var e1 = Assert.Throws<ContentException>(() => ContentLoader.Parse(Mini(machine: "nothing")));
        Assert.Contains("unknown machine 'nothing'", e1.Message);

        var e2 = Assert.Throws<ContentException>(() => ContentLoader.Parse(Mini(ticks: 0)));
        Assert.Contains("ticks", e2.Message);

        var e3 = Assert.Throws<ContentException>(() => ContentLoader.Parse(Mini(extraItem: ", { \"id\": \"product\" }")));
        Assert.Contains("duplicate item", e3.Message);

        var e4 = Assert.Throws<ContentException>(() => ContentLoader.Parse("{ \"items\": [] }"));
        Assert.Contains("raw_material", e4.Message);

        var e5 = Assert.Throws<ContentException>(() => ContentLoader.Parse("not json"));
        Assert.Contains("invalid JSON", e5.Message);
    }

    [Fact]
    public void AFactoryBuiltFromLoadedContentRuns()
    {
        var c = ContentLoader.LoadFile(ShippedPath);
        var w = c.CreateWorld(1, 1, 7);
        uint seq = 0;
        w.Step(new[] { new Command(w.Tick, World.ServerPlayer, ++seq, CommandType.PlayerJoin, 0, 100_000) });
        void Put(string name, int x, int y) => w.Step(new[] { Command.Place(w.Tick, 0, ++seq, c.BuildingId(name), x, y, 0) });
        Put("source", 2, 5); Put("processor", 3, 5);
        for (int x = 5; x <= 9; x++) Put("belt", x, 5);
        Put("sink", 10, 5);
        Assert.Equal(0u, w.DroppedCommands);
        for (int t = 0; t < 3000; t++) w.Step(default);
        Assert.True(w.Entities.GetA(w.EntityAt(10, 5)) > 5);
    }

    private static string WithPlot(string plotFields, string crop = "\"crop\": { \"seedCost\": 200, \"seedHours\": 6, \"growHours\": 36, \"yieldMin\": 2, \"yieldMax\": 4, \"output\": \"flower\", \"quality\": 3 }")
        => @"{
      ""items"": [ { ""id"": ""raw_material"" }, { ""id"": ""product"" }, { ""id"": ""flower"" } ],
      ""buildings"": [
        { ""id"": ""processor"", ""size"": [2, 2], ""kind"": ""processor"", ""recipe"": ""make"" },
        { ""id"": ""field"", " + plotFields + ", " + crop + @" }
      ],
      ""recipes"": [
        { ""id"": ""make"", ""machine"": ""processor"",
          ""inputs"": [ { ""item"": ""raw_material"", ""count"": 2 } ],
          ""outputs"": [ { ""item"": ""product"", ""count"": 1 } ], ""ticks"": 120 }
      ]
    }";

    private const string GoodPlot = "\"size\": [4, 4], \"rotatable\": false, \"kind\": \"plot\", \"cost\": 5000";

    [Fact]
    public void TheShippedPlotAndItsCropLoad()
    {
        var c = ContentLoader.LoadFile(ShippedPath);
        var plot = c.Buildings[c.BuildingId("cannabis_plot")];
        Assert.Equal(BuildingKind.Plot, plot.Kind);
        Assert.False(plot.Rotatable);
        Assert.Equal(4, plot.Width); Assert.Equal(4, plot.Height);
        Assert.Equal(5000, plot.Cost);
        Assert.Equal(200, plot.Crop.SeedCost);
        Assert.Equal(6, plot.Crop.SeedHours); Assert.Equal(36, plot.Crop.GrowHours);
        Assert.Equal(2, plot.Crop.YieldMin); Assert.Equal(4, plot.Crop.YieldMax);
        Assert.Equal(3, plot.Crop.Quality);
        Assert.Equal("fresh_flower", c.ItemNames[plot.Crop.OutputItem]);
    }

    [Fact]
    public void ACropIsPartOfTheContentHash()
    {
        string a = WithPlot(GoodPlot);
        string b = a.Replace("\"growHours\": 36", "\"growHours\": 37");
        Assert.NotEqual(ContentLoader.Parse(a).Hash, ContentLoader.Parse(b).Hash);
    }

    [Fact]
    public void BadPlotsAndCropsAreRefusedWithAClearMessage()
    {
        string Msg(string json) => Assert.Throws<ContentException>(() => ContentLoader.Parse(json)).Message;

        Assert.Contains("rotatable", Msg(WithPlot("\"size\": [4, 4], \"kind\": \"plot\"")));
        Assert.Contains("at most 16 cells", Msg(WithPlot("\"size\": [5, 4], \"rotatable\": false, \"kind\": \"plot\"")));
        Assert.Contains("unknown output item 'weed'", Msg(WithPlot(GoodPlot).Replace("\"flower\"", "\"weed\"").Replace("{ \"id\": \"weed\" }", "{ \"id\": \"flower\" }")));
        Assert.Contains("seedHours must be less than growHours", Msg(WithPlot(GoodPlot).Replace("\"seedHours\": 6", "\"seedHours\": 36")));
        Assert.Contains("yieldMax must be at least yieldMin", Msg(WithPlot(GoodPlot).Replace("\"yieldMax\": 4", "\"yieldMax\": 1")));
        Assert.Contains("quality", Msg(WithPlot(GoodPlot).Replace("\"quality\": 3", "\"quality\": 6")));
        Assert.Contains("missing field 'crop'", Msg(WithPlot(GoodPlot, crop: "\"note\": 1")));
        Assert.Contains("only a plot can have a crop", Msg(WithPlot("\"size\": [1, 1], \"kind\": \"belt\"")));
    }

    [Fact]
    public void TheShippedWaterBuildingsAndWiltWindowLoad()
    {
        var c = ContentLoader.LoadFile(ShippedPath);
        var well = c.Buildings[c.BuildingId("well")];
        var sprinkler = c.Buildings[c.BuildingId("sprinkler")];
        Assert.Equal(BuildingKind.Well, well.Kind); Assert.Equal(12, well.Param); Assert.Equal(3000, well.Cost);
        Assert.Equal(BuildingKind.Sprinkler, sprinkler.Kind); Assert.Equal(5, sprinkler.Param); Assert.Equal(800, sprinkler.Cost);
        Assert.Equal(8, c.Buildings[c.BuildingId("cannabis_plot")].Crop.WiltHours);
    }

    [Fact]
    public void WaterBuildingsNeedARadius()
    {
        string Msg(string json) => Assert.Throws<ContentException>(() => ContentLoader.Parse(json)).Message;
        string well = "\"size\": [1, 1], \"rotatable\": false, \"kind\": \"well\"";
        Assert.Contains("missing field 'radius'", Msg(WithPlot(well, crop: "\"note\": 1")));
        Assert.Contains("'radius' must be an integer from 1 to 32", Msg(WithPlot(well + ", \"radius\": 0", crop: "\"note\": 1")));
        Assert.Equal(7, ContentLoader.Parse(WithPlot(well + ", \"radius\": 7", crop: "\"note\": 1")).Buildings[2].Param);
    }

    [Fact]
    public void TheShippedHarvesterAndPlanterLoad()
    {
        var c = ContentLoader.LoadFile(ShippedPath);
        var harvester = c.Buildings[c.BuildingId("harvester")];
        var planter = c.Buildings[c.BuildingId("planter")];
        Assert.Equal(BuildingKind.Harvester, harvester.Kind); Assert.True(harvester.Rotatable);
        Assert.Equal(6, harvester.Param); Assert.Equal(60, harvester.Interval); Assert.Equal(6000, harvester.Cost);
        Assert.Equal(BuildingKind.Planter, planter.Kind); Assert.False(planter.Rotatable);
        Assert.Equal(6, planter.Param); Assert.Equal(60, planter.Interval); Assert.Equal(3500, planter.Cost);
    }

    [Fact]
    public void FarmMachinesNeedARadiusAnIntervalAndASingleTile()
    {
        string Msg(string json) => Assert.Throws<ContentException>(() => ContentLoader.Parse(json)).Message;
        string NoCrop = "\"note\": 1";
        string harvester = "\"size\": [1, 1], \"kind\": \"harvester\"";
        string planter = "\"size\": [1, 1], \"rotatable\": false, \"kind\": \"planter\"";

        Assert.Contains("missing field 'radius'", Msg(WithPlot(harvester + ", \"interval\": 30", NoCrop)));
        Assert.Contains("missing field 'interval'", Msg(WithPlot(harvester + ", \"radius\": 4", NoCrop)));
        Assert.Contains("'interval' must be an integer from 1 to 3600", Msg(WithPlot(harvester + ", \"radius\": 4, \"interval\": 0", NoCrop)));
        Assert.Contains("1x1", Msg(WithPlot(harvester.Replace("[1, 1]", "[2, 1]") + ", \"radius\": 4, \"interval\": 30", NoCrop)));
        Assert.Contains("a planter must set", Msg(WithPlot(planter.Replace("\"rotatable\": false, ", "") + ", \"radius\": 4, \"interval\": 30", NoCrop)));
        Assert.Contains("only a harvester, planter or supplier has an interval", Msg(WithPlot("\"size\": [1, 1], \"kind\": \"belt\", \"interval\": 5", NoCrop)));

        var ok = ContentLoader.Parse(WithPlot(harvester + ", \"radius\": 4, \"interval\": 30", NoCrop));
        Assert.Equal(30, ok.Buildings[2].Interval);
        Assert.NotEqual(ok.Hash, ContentLoader.Parse(WithPlot(harvester + ", \"radius\": 4, \"interval\": 31", NoCrop)).Hash);
    }

    [Fact]
    public void TheShippedChainHasMultiInputRecipesQualityShiftsAndSuppliers()
    {
        var c = ContentLoader.LoadFile(ShippedPath);
        var mix = c.Recipes[c.RecipeId("mix_gummies")];
        Assert.Equal(3, mix.InputKinds);
        Assert.Equal(1, mix.InputCount); Assert.Equal(2, mix.Input1Count); Assert.Equal(1, mix.Input2Count);
        Assert.Equal("ground_flower", c.ItemNames[mix.InputItem]);
        Assert.Equal("sweet_base", c.ItemNames[mix.Input1Item]);
        Assert.Equal("gel_base", c.ItemNames[mix.Input2Item]);
        Assert.Equal(4, mix.OutputCount);
        Assert.Equal(1, c.Recipes[c.RecipeId("trim_flower")].QualityShift);
        Assert.Equal(-1, c.Recipes[c.RecipeId("grind_flower")].QualityShift);
        Assert.Equal(2, c.Recipes[c.RecipeId("grind_flower")].OutputCount);
        Assert.Equal(1, c.Recipes[c.RecipeId("dry_flower")].InputKinds);

        // both packaging recipes belong to the one packager
        ushort packager = c.BuildingId("packager");
        Assert.Equal(packager, c.Recipes[c.RecipeId("bag_flower")].Machine);
        Assert.Equal(packager, c.Recipes[c.RecipeId("pack_gummies")].Machine);

        var sweet = c.Buildings[c.BuildingId("sweet_supplier")];
        Assert.Equal(BuildingKind.Supplier, sweet.Kind);
        Assert.Equal("sweet_base", c.ItemNames[Item.TypeOf(sweet.Param)]);
        Assert.Equal(3, Item.QualityOf(sweet.Param));
        Assert.Equal(120, sweet.Interval); Assert.Equal(40, sweet.Price);
    }

    private const string ChainItems = "\"items\": [ { \"id\": \"raw_material\" }, { \"id\": \"product\" }, { \"id\": \"a\" }, { \"id\": \"b\" }, { \"id\": \"c\" }, { \"id\": \"d\" } ]";

    private static string Recipe(string inputs, string extra = "")
        => "{ " + ChainItems + @", ""buildings"": [ { ""id"": ""m"", ""size"": [2, 2], ""kind"": ""processor"", ""recipe"": ""r"" } ],
            ""recipes"": [ { ""id"": ""r"", ""machine"": ""m"", ""inputs"": [ " + inputs + @" ], ""outputs"": [ { ""item"": ""d"", ""count"": 1 } ], ""ticks"": 10" + extra + @" } ] }";

    [Fact]
    public void RecipesTakeOneToThreeDifferentInputsAndAQualityShift()
    {
        string Msg(string json) => Assert.Throws<ContentException>(() => ContentLoader.Parse(json)).Message;
        string a = "{ \"item\": \"a\", \"count\": 1 }", b = "{ \"item\": \"b\", \"count\": 2 }", c = "{ \"item\": \"c\", \"count\": 3 }", d = "{ \"item\": \"d\", \"count\": 1 }";

        var ok = ContentLoader.Parse(Recipe(a + ", " + b + ", " + c, ", \"qualityShift\": -2")).Recipes[1];
        Assert.Equal(3, ok.InputKinds); Assert.Equal(3, ok.Input2Count); Assert.Equal(-2, ok.QualityShift);

        Assert.Contains("one to three entries", Msg(Recipe(a + ", " + b + ", " + c + ", " + d)));
        Assert.Contains("one to three entries", Msg(Recipe("")));
        Assert.Contains("listed twice", Msg(Recipe(a + ", " + a)));
        Assert.Contains("unknown item 'zzz'", Msg(Recipe(a + ", { \"item\": \"zzz\", \"count\": 1 }")));
        Assert.Contains("'qualityShift' must be an integer from -4 to 4", Msg(Recipe(a, ", \"qualityShift\": 5")));
        Assert.NotEqual(ContentLoader.Parse(Recipe(a)).Hash, ContentLoader.Parse(Recipe(a, ", \"qualityShift\": 1")).Hash);
        Assert.NotEqual(ContentLoader.Parse(Recipe(a)).Hash, ContentLoader.Parse(Recipe(a + ", " + b)).Hash);
    }

    [Fact]
    public void SuppliersNeedAnItemAGradeAnIntervalAndAPrice()
    {
        string Msg(string json) => Assert.Throws<ContentException>(() => ContentLoader.Parse(json)).Message;
        string NoCrop = "\"note\": 1";
        string basic = "\"size\": [1, 1], \"kind\": \"supplier\"";
        string full = basic + ", \"item\": \"flower\", \"quality\": 3, \"interval\": 60, \"price\": 25";

        var ok = ContentLoader.Parse(WithPlot(full, NoCrop)).Buildings[2];
        Assert.Equal(60, ok.Interval); Assert.Equal(25, ok.Price); Assert.Equal(3, Item.QualityOf(ok.Param));

        Assert.Contains("missing field 'item'", Msg(WithPlot(basic, NoCrop)));
        Assert.Contains("unknown item 'weed'", Msg(WithPlot(full.Replace("\"flower\"", "\"weed\""), NoCrop)));
        Assert.Contains("'quality' must be an integer from 1 to 5", Msg(WithPlot(full.Replace("\"quality\": 3", "\"quality\": 0"), NoCrop)));
        Assert.Contains("missing field 'interval'", Msg(WithPlot(full.Replace(", \"interval\": 60", ""), NoCrop)));
        Assert.Contains("missing field 'price'", Msg(WithPlot(full.Replace(", \"price\": 25", ""), NoCrop)));
        Assert.Contains("a supplier is 1x1", Msg(WithPlot(full.Replace("[1, 1]", "[2, 1]"), NoCrop)));
        Assert.Contains("only a supplier has a price", Msg(WithPlot("\"size\": [1, 1], \"kind\": \"belt\", \"price\": 5", NoCrop)));
        Assert.NotEqual(ContentLoader.Parse(WithPlot(full, NoCrop)).Hash, ContentLoader.Parse(WithPlot(full.Replace("\"price\": 25", "\"price\": 26"), NoCrop)).Hash);
    }

    [Fact]
    public void TheShippedDealersBuyOneProductEachWithTheirOwnDemandCurve()
    {
        var c = ContentLoader.LoadFile(ShippedPath);
        foreach (string name in new[] { "corner_dealer", "flower_dealer", "gummy_dealer" })
        {
            var d = c.Buildings[c.BuildingId(name)];
            Assert.Equal(BuildingKind.Dealer, d.Kind);
            Assert.False(d.Rotatable);
            Assert.NotNull(d.Market);
        }
        var flower = c.Buildings[c.BuildingId("flower_dealer")].Market!;
        Assert.Equal("flower_bag", c.ItemNames[flower.Item]);
        Assert.Equal(5, flower.BasePrice.Length);
        for (int t = 1; t < 5; t++) Assert.True(flower.BasePrice[t] > flower.BasePrice[t - 1], "a better grade should sell for more");

        // a world made from it has a market for each of the three products and none for the rest
        var w = c.CreateWorld(1, 1, 3);
        Assert.True(w.HasMarket(Array.IndexOf(c.ItemNames, "fresh_flower")));
        Assert.True(w.HasMarket(Array.IndexOf(c.ItemNames, "flower_bag")));
        Assert.True(w.HasMarket(Array.IndexOf(c.ItemNames, "gummy_pack")));
        Assert.False(w.HasMarket(Array.IndexOf(c.ItemNames, "dried_flower")));
    }

    private static string WithDealer(string fields)
        => @"{ ""items"": [ { ""id"": ""raw_material"" }, { ""id"": ""product"" }, { ""id"": ""bag"" } ],
              ""buildings"": [ { ""id"": ""d"", ""size"": [2, 2], ""kind"": ""dealer"", " + fields + @" } ],
              ""recipes"": [] }";

    private const string GoodMarket = "\"market\": { \"item\": \"bag\", \"basePrices\": [10, 20, 30, 40, 50], \"dropBp\": 100, \"recoverBp\": 2400, \"floorBp\": 500 }";

    [Fact]
    public void DealersNeedAWellFormedMarket()
    {
        string Msg(string json) => Assert.Throws<ContentException>(() => ContentLoader.Parse(json)).Message;
        string rigid = "\"rotatable\": false, ";

        var ok = ContentLoader.Parse(WithDealer(rigid + GoodMarket)).Buildings[1].Market!;
        Assert.Equal(40, ok.BasePrice[3]); Assert.Equal(100, ok.DropBp); Assert.Equal(2400, ok.RecoverBp); Assert.Equal(500, ok.FloorBp);

        Assert.Contains("a dealer must set", Msg(WithDealer(GoodMarket)));
        Assert.Contains("missing field 'market'", Msg(WithDealer(rigid + "\"cost\": 5")));
        Assert.Contains("unknown item 'nope'", Msg(WithDealer(rigid + GoodMarket.Replace("\"bag\"", "\"nope\""))));
        Assert.Contains("must hold 5 numbers", Msg(WithDealer(rigid + GoodMarket.Replace("[10, 20, 30, 40, 50]", "[10, 20, 30]"))));
        Assert.Contains("each base price", Msg(WithDealer(rigid + GoodMarket.Replace("[10, 20, 30, 40, 50]", "[10, 20, -3, 40, 50]"))));
        Assert.Contains("'dropBp' must be an integer from 1 to 5000", Msg(WithDealer(rigid + GoodMarket.Replace("\"dropBp\": 100", "\"dropBp\": 0"))));
        Assert.Contains("'recoverBp' must be an integer from 0 to 10000", Msg(WithDealer(rigid + GoodMarket.Replace("\"recoverBp\": 2400", "\"recoverBp\": 10001"))));
        string belt = @"{ ""items"": [ { ""id"": ""raw_material"" }, { ""id"": ""product"" }, { ""id"": ""bag"" } ],
              ""buildings"": [ { ""id"": ""b"", ""size"": [1, 1], ""kind"": ""belt"", " + GoodMarket + @" } ], ""recipes"": [] }";
        Assert.Contains("only a dealer has a market", Msg(belt));

        // changing any number of the market changes the content hash
        ulong hash = ContentLoader.Parse(WithDealer(rigid + GoodMarket)).Hash;
        Assert.NotEqual(hash, ContentLoader.Parse(WithDealer(rigid + GoodMarket.Replace("[10, 20, 30, 40, 50]", "[10, 20, 30, 40, 51]"))).Hash);
        Assert.NotEqual(hash, ContentLoader.Parse(WithDealer(rigid + GoodMarket.Replace("\"floorBp\": 500", "\"floorBp\": 501"))).Hash);
    }

    [Fact]
    public void TwoDealersMayNotBuyTheSameProduct()
    {
        string json = @"{ ""items"": [ { ""id"": ""raw_material"" }, { ""id"": ""product"" }, { ""id"": ""bag"" } ],
              ""buildings"": [
                { ""id"": ""d1"", ""size"": [2, 2], ""rotatable"": false, ""kind"": ""dealer"", " + GoodMarket + @" },
                { ""id"": ""d2"", ""size"": [2, 2], ""rotatable"": false, ""kind"": ""dealer"", " + GoodMarket + @" } ],
              ""recipes"": [] }";
        Assert.Contains("another dealer already buys 'bag'", Assert.Throws<ContentException>(() => ContentLoader.Parse(json)).Message);

        var d = new MarketDef(Item.Raw, new[] { 1, 2, 3, 4, 5 }, 100, 100);
        var defs = new[] { default, new BuildingDef(1, 2, 2, false, BuildingKind.Dealer, market: d), new BuildingDef(2, 2, 2, false, BuildingKind.Dealer, market: d) };
        Assert.Throws<ArgumentException>(() => new World(1, 1, 1, defs));
    }

    private static string WithCash(string cash)
        => "{ " + cash + @" ""items"": [ { ""id"": ""raw_material"" }, { ""id"": ""product"" } ],
              ""buildings"": [ { ""id"": ""b"", ""size"": [1, 1], ""rotatable"": true, ""kind"": ""belt"" } ], ""recipes"": [] }";

    [Fact]
    public void StartingCashIsOptionalCheckedAndNotPartOfTheHash()
    {
        Assert.Equal(25_000, ContentLoader.LoadFile(ShippedPath).StartingCash);
        Assert.Equal(0, ContentLoader.Parse(WithCash("")).StartingCash);
        Assert.Equal(1234, ContentLoader.Parse(WithCash(@"""startingCash"": 1234,")).StartingCash);

        string Msg(string cash) => Assert.Throws<ContentException>(() => ContentLoader.Parse(WithCash(cash))).Message;
        Assert.Contains("'startingCash' must be an integer", Msg(@"""startingCash"": -1,"));
        Assert.Contains("'startingCash' must be an integer", Msg(@"""startingCash"": 1.5,"));
        Assert.Contains("'startingCash' must be an integer", Msg(@"""startingCash"": ""lots"","));
        Assert.Contains("'startingCash' must be an integer", Msg(@"""startingCash"": 100000001,"));

        // the amount is carried by the server's join command, so clients with a different value still join the same game
        Assert.Equal(ContentLoader.Parse(WithCash("")).Hash, ContentLoader.Parse(WithCash(@"""startingCash"": 99,")).Hash);
    }
}
