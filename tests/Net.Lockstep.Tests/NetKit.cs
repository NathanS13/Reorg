using System;
using System.IO;
using Reorg.Content;
using Reorg.Net;

namespace Reorg.Net.Tests;

internal static class NetKit
{
    /// <summary>The shipped content, so these tests exercise the same buildings and recipes the game uses.</summary>
    public static readonly ContentData Content = ContentLoader.LoadFile(Path.Combine(AppContext.BaseDirectory, "data", "content.json"));

    public static BotKit Kit() => new()
    {
        Belt = Content.BuildingId("belt"),
        Source = Content.BuildingId("source"),
        Sink = Content.BuildingId("sink"),
        Splitter = Content.BuildingId("splitter"),
        Processor = Content.BuildingId("processor"),
        DefaultRecipe = Content.RecipeId("process_basic"),
    };

    /// <summary>The same kit plus every farm building, for <see cref="FarmBot"/>.</summary>
    public static BotKit FarmKit()
    {
        BotKit k = Kit();
        k.Plot = Content.BuildingId("cannabis_plot"); k.Well = Content.BuildingId("well"); k.Sprinkler = Content.BuildingId("sprinkler");
        k.Planter = Content.BuildingId("planter"); k.Harvester = Content.BuildingId("harvester");
        k.Dryer = Content.BuildingId("dryer"); k.Trimmer = Content.BuildingId("trimmer"); k.Packager = Content.BuildingId("packager");
        k.CornerDealer = Content.BuildingId("corner_dealer"); k.FlowerDealer = Content.BuildingId("flower_dealer");
        return k;
    }

    public static int Item(string name) => Array.IndexOf(Content.ItemNames, name);

    public static ServerOptions Options(Action<ServerOptions>? tweak = null)
    {
        var o = new ServerOptions
        {
            ChunksX = 2, ChunksY = 2, Seed = 4321,
            Defs = Content.Buildings, Recipes = Content.Recipes, Unlocks = Content.Unlocks, ContentHash = Content.Hash,
        };
        tweak?.Invoke(o);
        return o;
    }

    public static BotPlayer Bot(ulong seed) => new(seed, Kit());
}
