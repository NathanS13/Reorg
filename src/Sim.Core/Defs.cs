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
    Plot = 6,      // farm plot, not rotatable, up to 16 plant cells (one per tile), the crop is in BuildingDef.Crop (see Farming.cs)
    Well = 7,      // Param = feed radius in tiles: sprinklers within this distance run (see Farming.cs)
    Sprinkler = 8, // Param = spray radius in tiles: plant cells within this distance are watered, if a well feeds the sprinkler
    Harvester = 9, // 1x1, rotation = output direction, Param = reach radius in tiles, Interval = ticks per cell (see FarmMachines.cs)
    Planter = 10,  // 1x1, not rotatable, Param = reach radius in tiles, Interval = ticks per cell (see FarmMachines.cs)
    Dealer = 12,   // not rotatable, Market = what it buys and the demand curve (see Market.cs). Takes that item from any belt, hand or machine and pays its owner.
    Front = 13,    // not rotatable, Param = the item type it buys (some dealer must buy it, that is its market), RetailBp = price multiplier, Capacity = items it takes per game hour (see Market.cs)
    Supplier = 11, // 1x1, rotation = output direction, Param = the item it sells (type | grade << 8), Interval = ticks per item, Price = cents per item, paid by its owner (see Supply.cs)
}

/// <summary>
/// What a plot grows. Part of the plot's building definition, so a different crop is a different plot type.
/// Times are in game hours (see <see cref="GameClock"/>). A plant is a seed for <see cref="SeedHours"/>, then growing,
/// and ripe once <see cref="GrowHours"/> have passed since planting. A crop that needs water (<see cref="WiltHours"/> above 0)
/// only grows in hours when a running sprinkler covers it, and wilts after that many dry hours in a row.
/// </summary>
public readonly struct CropDef
{
    public readonly int SeedCost;      // cents, charged to the planter for each cell planted
    public readonly ushort SeedHours;
    public readonly ushort GrowHours;  // 0 means "this plot grows nothing"
    public readonly byte YieldMin;     // items per harvested cell, drawn evenly from YieldMin to YieldMax
    public readonly byte YieldMax;
    public readonly byte OutputItem;   // item type of the harvest
    public readonly byte Quality;      // grade of the harvest, 1 to 5
    public readonly ushort WiltHours;  // dry hours in a row before the plant wilts. 0 = needs no water at all.

    public CropDef(int seedCost, int seedHours, int growHours, int yieldMin, int yieldMax, int outputItem, int quality, int wiltHours = 0)
    {
        SeedCost = seedCost; SeedHours = (ushort)seedHours; GrowHours = (ushort)growHours;
        YieldMin = (byte)yieldMin; YieldMax = (byte)yieldMax; OutputItem = (byte)outputItem; Quality = (byte)quality;
        WiltHours = (ushort)wiltHours;
    }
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

/// <summary>
/// What a dealer buys and how the price behaves (M1 spec step 8). The price of one item is
/// <c>BasePrice[grade] * demand / 10000</c> in cents, where demand (basis points, 10000 = 100%) belongs to the item's market and is shared by every
/// dealer that buys it. Each sale lowers demand by <see cref="DropBp"/> of its current value (rounded up, never below <see cref="FloorBp"/>),
/// and demand recovers by <see cref="RecoverBp"/> basis points over each game day. Whole numbers only.
/// A class, not a struct, so that copying a <see cref="BuildingDef"/> stays cheap.
/// </summary>
public sealed class MarketDef
{
    public const int One = 10_000;
    public const int Tiers = 5;

    public readonly byte Item;
    public readonly int[] BasePrice;   // cents, index = grade 1 to 5 minus one (an ungraded item sells at the tier 1 price)
    public readonly int DropBp;        // 1 to 5000: the share of the current demand lost on each sale
    public readonly int RecoverBp;     // basis points regained per game day
    public readonly int FloorBp;       // demand never falls below this

    public MarketDef(int item, int[] basePrice, int dropBp, int recoverBp, int floorBp = 0)
    {
        if (basePrice == null || basePrice.Length != Tiers) throw new System.ArgumentException("a market needs " + Tiers + " base prices");
        Item = (byte)item; BasePrice = (int[])basePrice.Clone(); DropBp = dropBp; RecoverBp = recoverBp; FloorBp = floorBp;
    }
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
    public readonly CropDef Crop;    // only meaningful for plots
    public readonly int Interval;    // ticks between actions, only meaningful for harvesters, planters and suppliers
    public readonly int Price;       // cents per item, only meaningful for suppliers
    public readonly MarketDef? Market; // only meaningful for dealers
    public readonly byte Unlock;     // id of the unlock a player must own to place this building, 0 = open to everyone (M2 spec step 2)
    public readonly int RetailBp;    // only meaningful for fronts: price as basis points of the wholesale price (15000 = 1.5 times)
    public readonly int Capacity;    // only meaningful for fronts: items taken per game hour

    public BuildingDef(ushort id, byte width, byte height, bool rotatable, BuildingKind kind = BuildingKind.Inert, int param = 0, int cost = 0, CropDef crop = default, int interval = 0, int price = 0, MarketDef? market = null, byte unlock = 0, int retailBp = 0, int capacity = 0)
    {
        Id = id; Width = width; Height = height; Rotatable = rotatable; Kind = kind; Param = param; Cost = cost; Crop = crop; Interval = interval; Price = price; Market = market; Unlock = unlock; RetailBp = retailBp; Capacity = capacity;
    }
}

/// <summary>
/// Something a player buys once to open up buildings and recipes (M2 spec step 2). Ids are positions in the world's unlock table,
/// starting at 1 (0 means "no unlock needed"), at most <see cref="World.MaxUnlocks"/>. Owned per account, like money.
/// </summary>
public readonly struct UnlockDef
{
    public readonly byte Id;
    public readonly int Cost;   // cents, charged once to the buyer's wallet

    public UnlockDef(byte id, int cost) { Id = id; Cost = cost; }
}
