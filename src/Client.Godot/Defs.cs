using Syndicate.Sim;

namespace Syndicate.Client;

/// <summary>Building table for the offline viewer. Replaced by data loaded from content files at M0 step 6.</summary>
public static class Defs
{
    public const ushort Belt = 1, Source = 2, Sink = 3, Splitter = 4;

    public static BuildingDef[] All() => new[]
    {
        default(BuildingDef),
        new BuildingDef(Belt, 1, 1, true, BuildingKind.Belt),
        new BuildingDef(Source, 1, 1, true, BuildingKind.Source, 16),
        new BuildingDef(Sink, 1, 1, true, BuildingKind.Sink),
        new BuildingDef(Splitter, 1, 2, true, BuildingKind.Splitter),
    };
}
