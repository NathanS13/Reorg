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
        w.Step(new[] { new Command(w.Tick, World.ServerPlayer, ++seq, CommandType.PlayerJoin, 0) });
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
        Assert.Contains("only a harvester or planter has an interval", Msg(WithPlot("\"size\": [1, 1], \"kind\": \"belt\", \"interval\": 5", NoCrop)));

        var ok = ContentLoader.Parse(WithPlot(harvester + ", \"radius\": 4, \"interval\": 30", NoCrop));
        Assert.Equal(30, ok.Buildings[2].Interval);
        Assert.NotEqual(ok.Hash, ContentLoader.Parse(WithPlot(harvester + ", \"radius\": 4, \"interval\": 31", NoCrop)).Hash);
    }
}
