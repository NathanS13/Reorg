using Syndicate.Sim;

namespace Syndicate.Client;

/// <summary>Building table for the offline viewer. Mirrors data/content.json until the client loads content files (step 8).</summary>
public static class Defs
{
    public const ushort Belt = 1, Source = 2, Sink = 3, Splitter = 4, Processor = 5;

    public static BuildingDef[] All() => new[]
    {
        default(BuildingDef),
        new BuildingDef(Belt, 1, 1, true, BuildingKind.Belt),
        new BuildingDef(Source, 1, 1, true, BuildingKind.Source, 16),
        new BuildingDef(Sink, 1, 1, true, BuildingKind.Sink),
        new BuildingDef(Splitter, 1, 2, true, BuildingKind.Splitter),
        new BuildingDef(Processor, 2, 2, true, BuildingKind.Processor, 1),
    };

    /// <summary>Same numbers as data/content.json (ids by position). Sim.Content tests pin those ids so the two cannot drift silently.</summary>
    public static RecipeDef[] Recipes() => new[]
    {
        default(RecipeDef),
        new RecipeDef(1, Processor, Item.Raw, 2, Item.Product, 1, 120),
    };
}
