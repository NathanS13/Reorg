using System;
using System.IO;
using Syndicate.Content;
using Syndicate.Net;

namespace Syndicate.Net.Tests;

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

    public static ServerOptions Options(Action<ServerOptions>? tweak = null)
    {
        var o = new ServerOptions
        {
            ChunksX = 2, ChunksY = 2, Seed = 4321,
            Defs = Content.Buildings, Recipes = Content.Recipes, ContentHash = Content.Hash,
        };
        tweak?.Invoke(o);
        return o;
    }

    public static BotPlayer Bot(ulong seed) => new(seed, Kit());
}
