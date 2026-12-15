using Syndicate.Sim;

namespace Syndicate.Determinism.Tests;

internal static class Helpers
{
    public static BuildingDef[] Defs() => new[]
    {
        default(BuildingDef),                         // id 0 is reserved
        new BuildingDef(1, 2, 2, true),               // processor
        new BuildingDef(2, 1, 1, true),               // belt
        new BuildingDef(3, 3, 1, true),               // wide piece, for rotation tests
    };

    public static World NewWorld(ulong seed = 1234) => new(2, 2, seed, Defs());
}
