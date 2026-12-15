using Syndicate.Cli;
using Syndicate.Content;
using Syndicate.Net;

namespace Syndicate.Tools;

internal static class Common
{
    public const string DefaultContent = "data/content.json";

    public static ContentData LoadContent(Args a) => ContentLoader.LoadFile(a.GetString("content", DefaultContent));

    /// <summary>The building and recipe ids the bots place, looked up by name so they follow whatever the content file defines.</summary>
    public static BotKit KitFor(ContentData c) => new()
    {
        Belt = c.BuildingId("belt"),
        Source = c.BuildingId("source"),
        Sink = c.BuildingId("sink"),
        Splitter = c.BuildingId("splitter"),
        Processor = c.BuildingId("processor"),
        DefaultRecipe = c.RecipeNames.Length > 1 ? (ushort)1 : (ushort)0,
    };

    /// <summary>Simulated time for a tick count at 60 ticks per second, as m:ss.</summary>
    public static string SimTime(long ticks)
    {
        long seconds = ticks / 60;
        return (seconds / 60) + ":" + (seconds % 60).ToString("00");
    }
}
