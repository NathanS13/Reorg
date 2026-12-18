using System;
using System.IO;

namespace Reorg.Sim;

/// <summary>
/// Dealers and the market (M1 spec step 8).
///
/// A market is the demand state for one product in one district. M1 has exactly one district (<see cref="Districts"/>), but every market
/// value is keyed by district id, so districts are more data later and not a rewrite. A product has a market when some dealer building
/// buys it (<see cref="BuildingDef.Market"/>); one dealer type per product.
///
/// A dealer (<see cref="BuildingKind.Dealer"/>) takes the item it buys from any belt, hand or machine that offers it, at once, and credits the
/// wallet of the player who placed it: price = base price for the item's grade * demand / 10000, rounded down. Then demand falls by the
/// market's DropBp of its current value (rounded up, never below the floor). Other items are refused, so the belt in front backs up. A dealer
/// with no owner takes nothing.
///
/// Recovery. On every game hour start, demand rises by that hour's share of the market's RecoverBp per day (a whole number split over 24
/// hours, so exactly RecoverBp over any 24 hours), capped at 10000. Because each sale removes a fraction of the current demand and recovery
/// is a fixed amount a day, a market can absorb only a bounded amount of money per day however much is dumped into it (see MarketTests).
///
/// Saved and hashed with the economy: demand per district and item, and how many items and how many cents each market has taken in total.
/// Each dealer also keeps its own totals in its entity words: A = items taken, B = cents paid (both stop at the int limit).
/// </summary>
public sealed partial class World
{
    /// <summary>Districts in M1: exactly one. Market values are keyed by district id (0) all the same.</summary>
    public const int Districts = 1;

    private const int ItemSlots = 256;

    private MarketDef?[] _markets = new MarketDef?[ItemSlots];     // by item type, from the dealer definitions. Not state.
    private int[] _demand = new int[Districts * ItemSlots];        // basis points, 10000 = full price
    private uint[] _marketSold = new uint[Districts * ItemSlots];  // items taken, ever
    private long[] _marketPaid = new long[Districts * ItemSlots];  // cents paid out, ever

    private void InitMarkets()
    {
        for (int i = 1; i < _defs.Length; i++)
        {
            MarketDef? m = _defs[i].Market;
            if (_defs[i].Kind != BuildingKind.Dealer || m == null) continue;
            if (m.Item == 0) throw new ArgumentException("dealer building " + i + " buys no item");
            if (_markets[m.Item] != null) throw new ArgumentException("two dealer buildings buy item " + m.Item);
            _markets[m.Item] = m;
        }
        for (int i = 0; i < _demand.Length; i++) _demand[i] = MarketDef.One;
        for (int i = 1; i < _defs.Length; i++)
        {
            if (_defs[i].Kind != BuildingKind.Front) continue;
            BuildingDef f = _defs[i];
            if (f.Param <= 0 || f.Param >= ItemSlots || _markets[f.Param] == null) throw new ArgumentException("front building " + i + " buys an item no dealer buys");
            if (f.RetailBp < MarketDef.One || f.RetailBp > 10 * MarketDef.One) throw new ArgumentException("front building " + i + ": the retail price must be 1 to 10 times wholesale");
            if (f.Capacity < 1 || f.Capacity > 10_000) throw new ArgumentException("front building " + i + ": capacity must be 1 to 10000 items an hour");
        }
    }

    private static int DemandIndex(int district, int item) => district * ItemSlots + item;

    // ---- selling -----------------------------------------------------------------------------------------

    private static int TierOf(int item)
    {
        int g = Item.GradeOf(item);
        return g < 1 ? 0 : g - 1;
    }

    /// <summary>Offers an item to a dealer. True when it buys that kind of item; with commit the sale happens.</summary>
    private bool DealerTake(int e, in BuildingDef def, int item, bool commit)
    {
        MarketDef? m = def.Market;
        if (m == null || Item.TypeOf(item) != m.Item) return false;
        int owner = Entities.OwnerOf(e);
        if (owner >= Avatars.MaxPlayers) return false;
        if (!commit) return true;
        Sale(e, m, owner, item, MarketDef.One);
        return true;
    }

    /// <summary>
    /// Offers an item to a front (M2 spec step 4). It buys what the dealer of its item buys, from the same shared demand, at RetailBp of the wholesale price,
    /// but only Capacity items in each game hour: after that it refuses, so the belt in front backs up until the next hour starts.
    /// Each sale lowers the shared demand exactly as a dealer's sale does.
    /// </summary>
    private bool FrontTake(int e, in BuildingDef def, int item, bool commit)
    {
        if (Item.TypeOf(item) != def.Param) return false;
        MarketDef? m = _markets[def.Param];
        if (m == null) return false;
        int owner = Entities.OwnerOf(e);
        if (owner >= Avatars.MaxPlayers) return false;
        if (Entities.GetC(e) >= def.Capacity) return false;
        if (!commit) return true;
        Sale(e, m, owner, item, def.RetailBp);
        Entities.SetC(e, Entities.GetC(e) + 1);
        return true;
    }

    /// <summary>One sale into the shared market: pay the owner base * demand * retail, lower the demand, and keep the counters.</summary>
    private void Sale(int e, MarketDef m, int owner, int item, int retailBp)
    {
        int idx = DemandIndex(0, m.Item);
        int demand = _demand[idx];
        long price = (long)m.BasePrice[TierOf(item)] * demand / MarketDef.One;
        if (retailBp != MarketDef.One) price = price * retailBp / MarketDef.One;
        Credit(AccountOf(owner), price);

        int drop = (int)(((long)demand * m.DropBp + (MarketDef.One - 1)) / MarketDef.One);
        demand -= drop;
        if (demand < m.FloorBp) demand = m.FloorBp;
        _demand[idx] = demand;

        _marketSold[idx]++;
        _marketPaid[idx] += price;
        long sold = (long)Entities.GetA(e) + 1, paid = (long)Entities.GetB(e) + price;
        Entities.SetA(e, sold > int.MaxValue ? int.MaxValue : (int)sold);
        Entities.SetB(e, paid > int.MaxValue ? int.MaxValue : (int)paid);
    }

    // ---- recovery ----------------------------------------------------------------------------------------

    private void RunMarket()
    {
        if (!GameClock.IsHourStart(Tick)) return;
        int hour = GameClock.HourOf(Tick);
        for (int e = 0; e < Entities.HighWater; e++)
            if (Entities.IsAlive(e) && _defs[Entities.TypeOf(e)].Kind == BuildingKind.Front) Entities.SetC(e, 0);   // a new hour: fronts take items again
        for (int item = 1; item < ItemSlots; item++)
        {
            MarketDef? m = _markets[item];
            if (m == null) continue;
            int step = m.RecoverBp / GameClock.HoursPerDay + (hour < m.RecoverBp % GameClock.HoursPerDay ? 1 : 0);
            int idx = DemandIndex(0, item);
            int demand = _demand[idx] + step;
            _demand[idx] = demand > MarketDef.One ? MarketDef.One : demand;
        }
    }

    // ---- views for the HUD, tools and tests --------------------------------------------------------------

    /// <summary>True when some dealer buys this item, so it has a market.</summary>
    public bool HasMarket(int item) => (uint)item < ItemSlots && _markets[item] != null;

    /// <summary>Demand for an item in a district, in basis points (10000 = full price).</summary>
    public int MarketDemand(int district, int item)
        => district == 0 && (uint)item < ItemSlots ? _demand[DemandIndex(district, item)] : 0;

    /// <summary>Cents a dealer would pay right now for one item (type and grade in the item int). 0 when nobody buys it.</summary>
    public int MarketPrice(int district, int item)
    {
        if (district != 0 || !HasMarket(Item.TypeOf(item))) return 0;
        MarketDef m = _markets[Item.TypeOf(item)]!;
        return (int)((long)m.BasePrice[TierOf(item)] * _demand[DemandIndex(0, m.Item)] / MarketDef.One);
    }

    /// <summary>Items a market has taken since the world began.</summary>
    public uint MarketSold(int district, int item) => district == 0 && (uint)item < ItemSlots ? _marketSold[DemandIndex(district, item)] : 0;

    /// <summary>Cents a market has paid out since the world began.</summary>
    public long MarketPaid(int district, int item) => district == 0 && (uint)item < ItemSlots ? _marketPaid[DemandIndex(district, item)] : 0;

    /// <summary>Cents every market has paid out since the world began.</summary>
    public long MarketRevenue()
    {
        long total = 0;
        for (int i = 0; i < _marketPaid.Length; i++) total += _marketPaid[i];
        return total;
    }

    /// <summary>Items and cents one dealer has taken and paid (stop at the int limit).</summary>
    public int DealerSold(int entity) => Entities.GetA(entity);
    public int DealerPaid(int entity) => Entities.GetB(entity);

    /// <summary>Items a front has taken in the current game hour (it refuses more once this reaches its capacity).</summary>
    public int FrontUsed(int entity) => Entities.GetC(entity);

    /// <summary>Cents a front would pay right now for one item (type and grade in the item int). 0 when the item is not what it buys.</summary>
    public int FrontPrice(int entity, int item)
    {
        BuildingDef def = _defs[Entities.TypeOf(entity)];
        if (def.Kind != BuildingKind.Front || Item.TypeOf(item) != def.Param) return 0;
        return (int)((long)MarketPrice(0, item) * def.RetailBp / MarketDef.One);
    }

    // ---- save, load and hash -----------------------------------------------------------------------------

    private void WriteMarket(CanonSink s)
    {
        for (int i = 0; i < _demand.Length; i++) { s.WriteI32(_demand[i]); s.WriteU32(_marketSold[i]); s.WriteI64(_marketPaid[i]); }
    }

    private void ReadMarket(CanonReader r)
    {
        for (int i = 0; i < _demand.Length; i++)
        {
            int demand = r.ReadI32(); uint sold = r.ReadU32(); long paid = r.ReadI64();
            int item = i % ItemSlots;
            MarketDef? m = _markets[item];
            int floor = m == null ? MarketDef.One : m.FloorBp;
            if (demand < floor || demand > MarketDef.One) throw new InvalidDataException("market demand out of range");
            if (paid < 0 || paid > MaxBalance * Avatars.MaxPlayers) throw new InvalidDataException("market total out of range");
            _demand[i] = demand; _marketSold[i] = sold; _marketPaid[i] = paid;
        }
    }
}
