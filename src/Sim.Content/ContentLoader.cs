using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using Reorg.Sim;

namespace Reorg.Content;

public sealed class ContentException : Exception
{
    public ContentException(string message) : base(message) { }
}

/// <summary>
/// Loaded game data. Ids are assigned by position in the file starting at 1 (0 means "none"), so the same file gives the same
/// ids on every machine. <see cref="Hash"/> covers the meaning of the data, not its formatting, and is what clients compare at join.
/// </summary>
public sealed class ContentData
{
    public BuildingDef[] Buildings { get; }
    public RecipeDef[] Recipes { get; }
    public string[] ItemNames { get; }      // index = item id (slot 0 empty)
    public string[] BuildingNames { get; }  // index = building id
    public string[] RecipeNames { get; }    // index = recipe id
    public UnlockDef[] Unlocks { get; }     // index = unlock id (slot 0 is "none"); pass to every World, server and client built from this content
    public string[] UnlockNames { get; }    // index = unlock id
    public string[] UnlockTitles { get; }   // display names, index = unlock id
    public ulong Hash { get; }
    /// <summary>Cents each wallet gets when its player first joins. A host setting, not part of <see cref="Hash"/>: the amount travels in
    /// the server's join command, so clients never need to agree on it ahead of time.</summary>
    public int StartingCash { get; }

    internal ContentData(BuildingDef[] buildings, RecipeDef[] recipes, string[] items, string[] buildingNames, string[] recipeNames, ulong hash, int startingCash,
                         UnlockDef[] unlocks, string[] unlockNames, string[] unlockTitles)
    {
        Buildings = buildings; Recipes = recipes; ItemNames = items; BuildingNames = buildingNames; RecipeNames = recipeNames; Hash = hash; StartingCash = startingCash;
        Unlocks = unlocks; UnlockNames = unlockNames; UnlockTitles = unlockTitles;
    }

    public byte UnlockId(string name)
    {
        int i = Array.IndexOf(UnlockNames, name);
        if (i <= 0) throw new ContentException("unknown unlock '" + name + "'");
        return (byte)i;
    }

    public ushort BuildingId(string name)
    {
        int i = Array.IndexOf(BuildingNames, name);
        if (i <= 0) throw new ContentException("unknown building '" + name + "'");
        return (ushort)i;
    }

    public ushort RecipeId(string name)
    {
        int i = Array.IndexOf(RecipeNames, name);
        if (i <= 0) throw new ContentException("unknown recipe '" + name + "'");
        return (ushort)i;
    }

    public World CreateWorld(int chunksX, int chunksY, ulong seed) => new World(chunksX, chunksY, seed, Buildings, Recipes, Unlocks);
}

public static class ContentLoader
{
    public static ContentData LoadFile(string path)
    {
        string text;
        try { text = File.ReadAllText(path, Encoding.UTF8); }
        catch (IOException e) { throw new ContentException("cannot read " + path + ": " + e.Message); }
        return Parse(text);
    }

    public static ContentData Parse(string json)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        }
        catch (JsonException e) { throw new ContentException("invalid JSON: " + e.Message); }

        using (doc)
        {
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new ContentException("content root must be an object");

            // items
            var itemNames = new List<string> { "" };
            foreach (JsonElement it in Arr(root, "items"))
            {
                string id = Str(it, "id");
                if (itemNames.Contains(id)) throw new ContentException("duplicate item '" + id + "'");
                itemNames.Add(id);
            }
            if (itemNames.Count - 1 > 255) throw new ContentException("too many items (max 255)");
            // The M0 simulation hard-codes these two ids (Item.Raw, Item.Product).
            if (itemNames.Count < 3 || itemNames[Item.Raw] != "raw_material" || itemNames[Item.Product] != "product")
                throw new ContentException("items must start with raw_material then product");

            // unlocks (optional): buildings and recipes may name one. Ids are positions starting at 1.
            var unlockNames = new List<string> { "" };
            var unlockTitles = new List<string> { "" };
            var unlockDefs = new List<UnlockDef> { default };
            if (root.TryGetProperty("unlocks", out _))
            {
                foreach (JsonElement u in Arr(root, "unlocks"))
                {
                    string id = Str(u, "id");
                    if (unlockNames.Contains(id)) throw new ContentException("duplicate unlock '" + id + "'");
                    if (unlockNames.Count > World.MaxUnlocks) throw new ContentException("too many unlocks (max " + World.MaxUnlocks + ")");
                    int ucost = Int(u, "cost", 0, 100_000_000, "unlock '" + id + "'");
                    unlockNames.Add(id);
                    unlockTitles.Add(u.TryGetProperty("name", out _) ? Str(u, "name") : id);
                    unlockDefs.Add(new UnlockDef((byte)unlockDefs.Count, ucost));
                }
            }
            byte UnlockOf(JsonElement el, string where)
            {
                if (!el.TryGetProperty("unlock", out _)) return 0;
                string name = Str(el, "unlock");
                int ui = unlockNames.IndexOf(name);
                if (ui <= 0) throw new ContentException(where + ": unknown unlock '" + name + "'");
                return (byte)ui;
            }

            // building names first (recipes refer to them), then recipes, then the building table with recipe params
            var buildingEls = new List<JsonElement>();
            var buildingNames = new List<string> { "" };
            foreach (JsonElement b in Arr(root, "buildings"))
            {
                string id = Str(b, "id");
                if (buildingNames.Contains(id)) throw new ContentException("duplicate building '" + id + "'");
                buildingNames.Add(id);
                buildingEls.Add(b);
            }
            if (buildingNames.Count > 65535) throw new ContentException("too many buildings");

            var kinds = new BuildingKind[buildingNames.Count];
            for (int i = 0; i < buildingEls.Count; i++) kinds[i + 1] = Kind(Str(buildingEls[i], "kind"), buildingNames[i + 1]);

            var recipeNames = new List<string> { "" };
            var recipes = new List<RecipeDef> { default };
            foreach (JsonElement r in Arr(root, "recipes"))
            {
                string id = Str(r, "id");
                if (recipeNames.Contains(id)) throw new ContentException("duplicate recipe '" + id + "'");
                recipeNames.Add(id);

                string machine = Str(r, "machine");
                int mid = buildingNames.IndexOf(machine);
                if (mid <= 0) throw new ContentException("recipe '" + id + "': unknown machine '" + machine + "'");
                if (kinds[mid] != BuildingKind.Processor) throw new ContentException("recipe '" + id + "': '" + machine + "' is not a processor");

                Inputs(r, id, itemNames, out int[] inItems, out int[] inCounts);
                Stack(r, "outputs", id, itemNames, out int outItem, out int outCount);
                int ticks = Int(r, "ticks", 1, 30000, "recipe '" + id + "'");
                int shift = r.TryGetProperty("qualityShift", out _) ? Int(r, "qualityShift", -4, 4, "recipe '" + id + "'") : 0;
                byte recipeUnlock = UnlockOf(r, "recipe '" + id + "'");
                recipes.Add(new RecipeDef((ushort)(recipes.Count), (ushort)mid, (byte)inItems[0], (byte)inCounts[0], (byte)outItem, (byte)outCount, (ushort)ticks,
                                          shift, (byte)inItems[1], (byte)inCounts[1], (byte)inItems[2], (byte)inCounts[2], recipeUnlock));
            }
            if (recipes.Count > 65535) throw new ContentException("too many recipes");

            var defs = new BuildingDef[buildingNames.Count];
            var marketItems = new HashSet<int>();
            var frontItems = new List<(string Building, int Item)>();
            for (int i = 0; i < buildingEls.Count; i++)
            {
                JsonElement b = buildingEls[i];
                string id = buildingNames[i + 1];
                JsonElement size = Req(b, "size");
                if (size.ValueKind != JsonValueKind.Array || size.GetArrayLength() != 2) throw new ContentException("building '" + id + "': size must be [w, h]");
                int w = Small(size[0], "building '" + id + "' width"), h = Small(size[1], "building '" + id + "' height");
                bool rot = !b.TryGetProperty("rotatable", out JsonElement rv) || rv.ValueKind != JsonValueKind.False;
                int param = b.TryGetProperty("param", out _) ? Int(b, "param", 0, int.MaxValue, "building '" + id + "'") : 0;
                int interval = 0, price = 0;
                bool farmMachine = kinds[i + 1] == BuildingKind.Harvester || kinds[i + 1] == BuildingKind.Planter;
                bool supplier = kinds[i + 1] == BuildingKind.Supplier;
                if (kinds[i + 1] == BuildingKind.Well || kinds[i + 1] == BuildingKind.Sprinkler || farmMachine)
                    param = Int(b, "radius", 1, 32, "building '" + id + "'");
                if (farmMachine)
                {
                    interval = Int(b, "interval", 1, 3600, "building '" + id + "'");
                    if (kinds[i + 1] == BuildingKind.Planter && rot) throw new ContentException("building '" + id + "': a planter must set \"rotatable\": false");
                    if (w != 1 || h != 1) throw new ContentException("building '" + id + "': a harvester or planter is 1x1");
                }
                if (supplier)
                {
                    string where = "building '" + id + "'";
                    string itemName = Str(b, "item");
                    int itemId = itemNames.IndexOf(itemName);
                    if (itemId <= 0) throw new ContentException(where + ": unknown item '" + itemName + "'");
                    param = Item.Make(itemId, Int(b, "quality", Item.MinQuality, Item.MaxQuality, where));
                    interval = Int(b, "interval", 1, 3600, where);
                    price = Int(b, "price", 0, 1_000_000, where);
                    if (w != 1 || h != 1) throw new ContentException(where + ": a supplier is 1x1");
                }
                else if (!farmMachine && b.TryGetProperty("interval", out _)) throw new ContentException("building '" + id + "': only a harvester, planter or supplier has an interval");
                if (!supplier && b.TryGetProperty("price", out _)) throw new ContentException("building '" + id + "': only a supplier has a price");
                MarketDef? market = null;
                if (kinds[i + 1] == BuildingKind.Dealer)
                {
                    if (rot) throw new ContentException("building '" + id + "': a dealer must set \"rotatable\": false");
                    market = ReadMarketDef(b, id, itemNames);
                    if (!marketItems.Add(market.Item)) throw new ContentException("building '" + id + "': another dealer already buys '" + itemNames[market.Item] + "'");
                }
                else if (b.TryGetProperty("market", out _)) throw new ContentException("building '" + id + "': only a dealer has a market");
                int retailBp = 0, capacity = 0;
                if (kinds[i + 1] == BuildingKind.Front)
                {
                    string where = "building '" + id + "'";
                    if (rot) throw new ContentException(where + ": a front must set \"rotatable\": false");
                    string itemName = Str(b, "item");
                    int itemId = itemNames.IndexOf(itemName);
                    if (itemId <= 0) throw new ContentException(where + ": unknown item '" + itemName + "'");
                    param = itemId;
                    retailBp = Int(b, "retailBp", MarketDef.One, 10 * MarketDef.One, where);
                    capacity = Int(b, "capacity", 1, 10_000, where);
                    frontItems.Add((id, itemId));
                }
                else if (b.TryGetProperty("retailBp", out _) || b.TryGetProperty("capacity", out _)) throw new ContentException("building '" + id + "': only a front has retailBp and capacity");
                if (kinds[i + 1] == BuildingKind.Processor)
                {
                    string rname = Str(b, "recipe");
                    int rid = recipeNames.IndexOf(rname);
                    if (rid <= 0) throw new ContentException("building '" + id + "': unknown recipe '" + rname + "'");
                    param = rid;
                    byte need = recipes[rid].Unlock;
                    if (need != 0 && need != UnlockOf(b, "building '" + id + "'"))
                        throw new ContentException("building '" + id + "': its starting recipe '" + rname + "' needs unlock '" + unlockNames[need] + "', so the building must name the same unlock");
                }
                int cost = b.TryGetProperty("cost", out _) ? Int(b, "cost", 0, 100_000_000, "building '" + id + "'") : 0;
                CropDef crop = default;
                if (kinds[i + 1] == BuildingKind.Plot)
                {
                    if (rot) throw new ContentException("building '" + id + "': a plot must set \"rotatable\": false");
                    if (w * h > World.MaxCells) throw new ContentException("building '" + id + "': a plot holds at most " + World.MaxCells + " cells");
                    crop = ReadCrop(b, id, itemNames);
                }
                else if (b.TryGetProperty("crop", out _)) throw new ContentException("building '" + id + "': only a plot can have a crop");
                defs[i + 1] = new BuildingDef((ushort)(i + 1), (byte)w, (byte)h, rot, kinds[i + 1], param, cost, crop, interval, price, market, UnlockOf(b, "building '" + id + "'"), retailBp, capacity);
            }
            foreach ((string fb, int fi) in frontItems)
                if (!marketItems.Contains(fi)) throw new ContentException("building '" + fb + "': no dealer buys '" + itemNames[fi] + "', so a front has no market to share");

            RecipeDef[] recipeArr = recipes.ToArray();
            UnlockDef[] unlockArr = unlockDefs.ToArray();
            ulong hash = HashContent(itemNames, buildingNames, defs, recipeNames, recipeArr, unlockNames, unlockArr);
            int startingCash = 0;
            if (root.TryGetProperty("startingCash", out JsonElement cash))
            {
                if (cash.ValueKind != JsonValueKind.Number || !cash.TryGetInt32(out startingCash) || startingCash < 0 || startingCash > 100_000_000)
                    throw new ContentException("'startingCash' must be an integer number of cents from 0 to 100000000");
            }
            return new ContentData(defs, recipeArr, itemNames.ToArray(), buildingNames.ToArray(), recipeNames.ToArray(), hash, startingCash,
                                   unlockArr, unlockNames.ToArray(), unlockTitles.ToArray());
        }
    }

    /// <summary>Hash of the parsed data in canonical form: independent of whitespace, comments and key order in the file.</summary>
    private static ulong HashContent(List<string> items, List<string> buildingNames, BuildingDef[] defs, List<string> recipeNames, RecipeDef[] recipes, List<string> unlockNames, UnlockDef[] unlocks)
    {
        var s = new Fnv1a64Sink();
        s.WriteI32(items.Count);
        for (int i = 1; i < items.Count; i++) Text(s, items[i]);
        s.WriteI32(defs.Length);
        for (int i = 1; i < defs.Length; i++)
        {
            BuildingDef d = defs[i];
            Text(s, buildingNames[i]);
            s.WriteU16(d.Id); s.WriteU8(d.Width); s.WriteU8(d.Height); s.WriteBool(d.Rotatable); s.WriteU8((byte)d.Kind); s.WriteI32(d.Param); s.WriteI32(d.Cost); s.WriteI32(d.Interval); s.WriteI32(d.Price);
            s.WriteU8(d.Unlock);
            s.WriteI32(d.RetailBp); s.WriteI32(d.Capacity);
            s.WriteBool(d.Market != null);
            if (d.Market != null)
            {
                s.WriteU8(d.Market.Item);
                for (int t = 0; t < MarketDef.Tiers; t++) s.WriteI32(d.Market.BasePrice[t]);
                s.WriteI32(d.Market.DropBp); s.WriteI32(d.Market.RecoverBp); s.WriteI32(d.Market.FloorBp);
            }
            CropDef c = d.Crop;
            s.WriteI32(c.SeedCost); s.WriteU16(c.SeedHours); s.WriteU16(c.GrowHours);
            s.WriteU8(c.YieldMin); s.WriteU8(c.YieldMax); s.WriteU8(c.OutputItem); s.WriteU8(c.Quality); s.WriteU16(c.WiltHours);
        }
        s.WriteI32(recipes.Length);
        for (int i = 1; i < recipes.Length; i++)
        {
            RecipeDef r = recipes[i];
            Text(s, recipeNames[i]);
            s.WriteU16(r.Id); s.WriteU16(r.Machine); s.WriteU8(r.InputItem); s.WriteU8(r.InputCount);
            s.WriteU8(r.OutputItem); s.WriteU8(r.OutputCount); s.WriteU16(r.Ticks);
            s.WriteI32(r.QualityShift); s.WriteU8(r.Input1Item); s.WriteU8(r.Input1Count); s.WriteU8(r.Input2Item); s.WriteU8(r.Input2Count);
            s.WriteU8(r.Unlock);
        }
        s.WriteI32(unlocks.Length);
        for (int i = 1; i < unlocks.Length; i++) { Text(s, unlockNames[i]); s.WriteU8(unlocks[i].Id); s.WriteI32(unlocks[i].Cost); }
        return s.Hash;
    }

    private static void Text(CanonSink s, string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        s.WriteI32(bytes.Length);
        s.WriteBytes(bytes);
    }

    // ---- JSON helpers: every failure becomes a ContentException that names the field ------------------------

    private static JsonElement Req(JsonElement o, string name)
    {
        if (o.ValueKind != JsonValueKind.Object || !o.TryGetProperty(name, out JsonElement v)) throw new ContentException("missing field '" + name + "'");
        return v;
    }

    private static IEnumerable<JsonElement> Arr(JsonElement o, string name)
    {
        JsonElement v = Req(o, name);
        if (v.ValueKind != JsonValueKind.Array) throw new ContentException("'" + name + "' must be an array");
        return v.EnumerateArray();
    }

    private static string Str(JsonElement o, string name)
    {
        JsonElement v = Req(o, name);
        string? s = v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        if (string.IsNullOrEmpty(s)) throw new ContentException("'" + name + "' must be a non-empty string");
        return s;
    }

    private static int Int(JsonElement o, string name, int min, int max, string where)
    {
        JsonElement v = Req(o, name);
        if (v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out int n) || n < min || n > max)
            throw new ContentException(where + ": '" + name + "' must be an integer from " + min + " to " + max);
        return n;
    }

    private static CropDef ReadCrop(JsonElement building, string id, List<string> itemNames)
    {
        string where = "building '" + id + "' crop";
        JsonElement c = Req(building, "crop");
        if (c.ValueKind != JsonValueKind.Object) throw new ContentException(where + " must be an object");
        string outName = Str(c, "output");
        int output = itemNames.IndexOf(outName);
        if (output <= 0) throw new ContentException(where + ": unknown output item '" + outName + "'");
        int seedCost = Int(c, "seedCost", 0, 1_000_000, where);
        int seedHours = Int(c, "seedHours", 0, 10_000, where);
        int growHours = Int(c, "growHours", 1, 10_000, where);
        if (seedHours >= growHours) throw new ContentException(where + ": seedHours must be less than growHours");
        int yMin = Int(c, "yieldMin", 1, 20, where), yMax = Int(c, "yieldMax", 1, 20, where);
        if (yMax < yMin) throw new ContentException(where + ": yieldMax must be at least yieldMin");
        int quality = Int(c, "quality", Item.MinQuality, Item.MaxQuality, where);
        int wilt = c.TryGetProperty("wiltHours", out _) ? Int(c, "wiltHours", 0, 10_000, where) : 0;   // 0 = needs no water
        return new CropDef(seedCost, seedHours, growHours, yMin, yMax, output, quality, wilt);
    }

    private static MarketDef ReadMarketDef(JsonElement building, string id, List<string> itemNames)
    {
        string where = "building '" + id + "' market";
        JsonElement m = Req(building, "market");
        if (m.ValueKind != JsonValueKind.Object) throw new ContentException(where + " must be an object");
        string itemName = Str(m, "item");
        int item = itemNames.IndexOf(itemName);
        if (item <= 0) throw new ContentException(where + ": unknown item '" + itemName + "'");
        JsonElement prices = Req(m, "basePrices");
        if (prices.ValueKind != JsonValueKind.Array || prices.GetArrayLength() != MarketDef.Tiers)
            throw new ContentException(where + ": 'basePrices' must hold " + MarketDef.Tiers + " numbers, one per grade");
        var basePrice = new int[MarketDef.Tiers];
        for (int t = 0; t < MarketDef.Tiers; t++)
        {
            if (prices[t].ValueKind != JsonValueKind.Number || !prices[t].TryGetInt32(out int p) || p < 0 || p > 1_000_000)
                throw new ContentException(where + ": each base price must be an integer from 0 to 1000000 cents");
            basePrice[t] = p;
        }
        int drop = Int(m, "dropBp", 1, 5000, where);
        int recover = Int(m, "recoverBp", 0, MarketDef.One, where);
        int floor = m.TryGetProperty("floorBp", out _) ? Int(m, "floorBp", 0, 5000, where) : 0;
        return new MarketDef(item, basePrice, drop, recover, floor);
    }

    private static int Small(JsonElement v, string where)
    {
        if (v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out int n) || n < 1 || n > 8) throw new ContentException(where + " must be an integer from 1 to 8");
        return n;
    }

    private static void Stack(JsonElement recipe, string field, string recipeId, List<string> itemNames, out int item, out int count)
    {
        var list = new List<JsonElement>(Arr(recipe, field));
        if (list.Count != 1) throw new ContentException("recipe '" + recipeId + "': '" + field + "' must hold exactly one entry");
        string name = Str(list[0], "item");
        item = itemNames.IndexOf(name);
        if (item <= 0) throw new ContentException("recipe '" + recipeId + "': unknown item '" + name + "'");
        count = Int(list[0], "count", 1, World.MachineBuffer, "recipe '" + recipeId + "'");
    }

    /// <summary>A recipe's inputs: one to three different items with a count each. The arrays always have three slots; unused ones are 0.</summary>
    private static void Inputs(JsonElement recipe, string recipeId, List<string> itemNames, out int[] items, out int[] counts)
    {
        var list = new List<JsonElement>(Arr(recipe, "inputs"));
        if (list.Count < 1 || list.Count > 3) throw new ContentException("recipe '" + recipeId + "': 'inputs' must hold one to three entries");
        items = new int[3]; counts = new int[3];
        for (int k = 0; k < list.Count; k++)
        {
            string name = Str(list[k], "item");
            int item = itemNames.IndexOf(name);
            if (item <= 0) throw new ContentException("recipe '" + recipeId + "': unknown item '" + name + "'");
            for (int j = 0; j < k; j++)
                if (items[j] == item) throw new ContentException("recipe '" + recipeId + "': input item '" + name + "' is listed twice");
            items[k] = item;
            counts[k] = Int(list[k], "count", 1, World.MachineBuffer, "recipe '" + recipeId + "'");
        }
    }

    private static BuildingKind Kind(string text, string building)
    {
        switch (text)
        {
            case "inert": return BuildingKind.Inert;
            case "belt": return BuildingKind.Belt;
            case "source": return BuildingKind.Source;
            case "sink": return BuildingKind.Sink;
            case "splitter": return BuildingKind.Splitter;
            case "processor": return BuildingKind.Processor;
            case "plot": return BuildingKind.Plot;
            case "well": return BuildingKind.Well;
            case "sprinkler": return BuildingKind.Sprinkler;
            case "harvester": return BuildingKind.Harvester;
            case "planter": return BuildingKind.Planter;
            case "supplier": return BuildingKind.Supplier;
            case "dealer": return BuildingKind.Dealer;
            case "front": return BuildingKind.Front;
            default: throw new ContentException("building '" + building + "': unknown kind '" + text + "'");
        }
    }
}
