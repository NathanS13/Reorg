namespace Reorg.Sim;

/// <summary>What a building does. The simulation switches on this, never on the building's id or name.</summary>
public enum BuildingKind : byte
{
    Inert = 0,     // occupies tiles, does nothing
    Belt = 1,      // one tile, rotation = flow direction
    Source = 2,    // one tile, rotation = output direction, Param = ticks between emissions
    Sink = 3,      // one tile, accepts items from any belt that points at it and counts them
    Splitter = 4,  // two tiles side by side across the flow, rotation = flow direction
    Processor = 5, // 2x2 machine, rotation = output side, Param = default recipe id (see Machines.cs)
}

/// <summary>
/// Item ids. An item in a belt slot is (type | quality &lt;&lt; 8); 0 means empty.
/// The second byte is the item's quality grade: 0 = ungraded (everything M0 made), 1 to 5 = tier 1 (worst) to tier 5 (best).
/// M0 called this byte the "variant" and the test sources still fill it with a random 0 to 3, which exercises the same path.
/// Belts and splitters move the whole int and never look inside it. Processors blend grades (see Machines.cs),
/// and sinks add them up.
/// </summary>
public static class Item
{
    public const int Raw = 1;
    public const int Product = 2;

    public const int Ungraded = 0;
    public const int MinQuality = 1;
    public const int MaxQuality = 5;

    public static int TypeOf(int item) => item & 0xFF;
    public static int VariantOf(int item) => (item >> 8) & 0xFF;     // the same byte as QualityOf, kept for M0 code
    public static int QualityOf(int item) => (item >> 8) & 0xFF;

    /// <summary>Quality as the economy counts it: anything above the top tier counts as the top tier.</summary>
    public static int GradeOf(int item)
    {
        int q = (item >> 8) & 0xFF;
        return q > MaxQuality ? MaxQuality : q;
    }

    public static int Make(int type, int quality) => (type & 0xFF) | ((quality & 0xFF) << 8);
}

/// <summary>Static description of a building type. Built from data files by Sim.Content, or by hand in tests.</summary>
public readonly struct BuildingDef
{
    public readonly ushort Id;       // 0 is reserved: "no such building"
    public readonly byte Width;
    public readonly byte Height;
    public readonly bool Rotatable;
    public readonly BuildingKind Kind;
    public readonly int Param;
    public readonly int Cost;        // build cost in cents, 0 = free (M1 spec step 1)

    public BuildingDef(ushort id, byte width, byte height, bool rotatable, BuildingKind kind = BuildingKind.Inert, int param = 0, int cost = 0)
    {
        Id = id; Width = width; Height = height; Rotatable = rotatable; Kind = kind; Param = param; Cost = cost;
    }
}
