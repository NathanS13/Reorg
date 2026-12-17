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

/// <summary>Item ids. An item in a belt slot is (type | variant &lt;&lt; 8); 0 means empty.</summary>
public static class Item
{
    public const int Raw = 1;
    public const int Product = 2;
    public static int TypeOf(int item) => item & 0xFF;
    public static int VariantOf(int item) => (item >> 8) & 0xFF;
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
