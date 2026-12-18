using System;
using Reorg.Cli;
using Reorg.Content;
using Reorg.Net;

namespace Reorg.Tools;

internal static class Common
{
    public const string DefaultContent = "data/content.json";

    public static ContentData LoadContent(Args a) => ContentLoader.LoadFile(a.GetString("content", DefaultContent));

    /// <summary>The building and recipe ids the bots place, looked up by name so they follow whatever the content file defines.</summary>
    public static BotKit KitFor(ContentData c)
    {
        ushort Find(string name) => Array.IndexOf(c.BuildingNames, name) is int i && i > 0 ? (ushort)i : (ushort)0;   // 0 = this content has none
        return new()
        {
            Belt = c.BuildingId("belt"),
            Source = c.BuildingId("source"),
            Sink = c.BuildingId("sink"),
            Splitter = c.BuildingId("splitter"),
            Processor = c.BuildingId("processor"),
            DefaultRecipe = c.RecipeNames.Length > 1 ? (ushort)1 : (ushort)0,
            Plot = Find("cannabis_plot"), Well = Find("well"), Sprinkler = Find("sprinkler"), Planter = Find("planter"), Harvester = Find("harvester"),
            Dryer = Find("dryer"), Trimmer = Find("trimmer"), Packager = Find("packager"),
            CornerDealer = Find("corner_dealer"), FlowerDealer = Find("flower_dealer"),
            GummyUnlock = Array.IndexOf(c.UnlockNames, "gummy_line") is int u && u > 0 ? (byte)u : (byte)0,
            Grinder = Find("grinder"), Mixer = Find("mixer"), MoldLine = Find("mold_line"),
            SweetSupplier = Find("sweet_supplier"), GelSupplier = Find("gel_supplier"), GummyDealer = Find("gummy_dealer"),
            PackGummies = Array.IndexOf(c.RecipeNames, "pack_gummies") is int r && r > 0 ? (ushort)r : (ushort)0,
        };
    }

    /// <summary>Cents as dollars, for reports.</summary>
    public static string Money(long cents) => (cents < 0 ? "-$" : "$") + (Math.Abs(cents) / 100).ToString("N0") + "." + (Math.Abs(cents) % 100).ToString("00");

    /// <summary>Simulated time for a tick count at 60 ticks per second, as m:ss.</summary>
    public static string SimTime(long ticks)
    {
        long seconds = ticks / 60;
        return (seconds / 60) + ":" + (seconds % 60).ToString("00");
    }
}
