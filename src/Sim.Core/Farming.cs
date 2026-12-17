using System;
using System.IO;

namespace Reorg.Sim;

public enum PlantStage : byte
{
    Empty = 0,
    Seed = 1,
    Growing = 2,
    Ripe = 3,
    Wilted = 4, // a plant that stayed dry too long; harvesting it (by hand or by a harvester machine) just clears the cell
}

/// <summary>
/// Plots and plants (M1 spec step 4).
///
/// A plot is a building of kind <see cref="BuildingKind.Plot"/>, not rotatable, with one plant cell per tile (at most
/// <see cref="MaxCells"/>). The crop it grows is part of its definition (<see cref="BuildingDef.Crop"/>), so a different crop
/// is a different plot type. Cell state lives in three arrays indexed by (entity index * MaxCells + cell), where cell is
/// row-major from the plot's top left tile. The arrays are saved and hashed with the entities, only for plots that exist.
///
/// A plant grows on the hour: every <see cref="GameClock.TicksPerHour"/> ticks each seed or growing cell gains one hour, becoming
/// "growing" after SeedHours and "ripe" after GrowHours. Growth never reads a clock or the RNG. The RNG (its own stream) is used
/// once per harvest, for the yield.
///
/// Water. A crop with WiltHours above 0 needs it. On each hour tick the world works out which cells are watered: a sprinkler
/// runs if some well is within the well's feed radius of it (squared distance between their origin tiles, whole numbers), and a running
/// sprinkler waters every plot cell within its own radius. A watered seed or growing plant gains its hour. A dry one does not
/// grow and counts a dry hour; after WiltHours dry hours in a row it wilts. A ripe plant needs no more water. Harvesting a wilted
/// plant just clears the cell. Whether a cell is watered is recomputed every hour and is not saved.
///
/// Hand actions: a player must be within <see cref="ReachTiles"/> tiles (square distance from the avatar to the tile's centre)
/// to plant, harvest or deposit. A harvest goes onto the avatar's carry stack, one kind of item at a time.
/// </summary>
public sealed partial class World
{
    public const int MaxCells = 16;
    public const int ReachTiles = 3;
    private static readonly Fx Reach = Fx.FromInt(ReachTiles) + Fx.Half;

    private byte[] _cellStage = Array.Empty<byte>();
    private ushort[] _cellHours = Array.Empty<ushort>();
    private byte[] _cellQuality = Array.Empty<byte>();
    private ushort[] _cellDry = Array.Empty<ushort>();   // dry hours in a row
    private byte[] _cellWet = Array.Empty<byte>();       // scratch, rebuilt on every hour tick, not state
    private int[] _wellScratch = new int[16];

    private const int MaxReachRadius = 32;

    // ---- storage -----------------------------------------------------------------------------------------

    private static int CellCount(in BuildingDef d)
    {
        int n = d.Width * d.Height;
        return n > MaxCells ? MaxCells : n;
    }

    private void EnsureCells(int entity)
    {
        int need = (entity + 1) * MaxCells;
        if (_cellStage.Length >= need) return;
        int size = Math2.NextPow2(need);
        Array.Resize(ref _cellStage, size);
        Array.Resize(ref _cellHours, size);
        Array.Resize(ref _cellQuality, size);
        Array.Resize(ref _cellDry, size);
        Array.Resize(ref _cellWet, size);
    }

    private void ResetPlot(int entity)
    {
        EnsureCells(entity);
        int b = entity * MaxCells;
        for (int i = 0; i < MaxCells; i++) { _cellStage[b + i] = 0; _cellHours[b + i] = 0; _cellQuality[b + i] = 0; _cellDry[b + i] = 0; }
    }

    /// <summary>The plot cell at a tile, if that tile belongs to a plot that grows something.</summary>
    private bool FindCell(int x, int y, out int entity, out int cell, out BuildingDef def)
    {
        entity = -1; cell = 0; def = default;
        int e = EntityAt(x, y);
        if (e < 0) return false;
        if (!TryGetDef(Entities.TypeOf(e), out def) || def.Kind != BuildingKind.Plot) return false;
        if (def.Rotatable || Entities.RotOf(e) != 0) return false;
        if (def.Crop.GrowHours == 0 || def.Crop.OutputItem == 0) return false;
        if (!CellOf(e, def, x, y, out cell)) return false;
        entity = e;
        return true;
    }

    /// <summary>Which cell of plot entity e the tile (x, y) is, if any.</summary>
    private bool CellOf(int e, in BuildingDef def, int x, int y, out int cell)
    {
        cell = 0;
        int cx = x - Entities.XOf(e), cy = y - Entities.YOf(e);
        if (cx < 0 || cy < 0 || cx >= def.Width || cy >= def.Height) return false;
        int idx = cy * def.Width + cx;
        if (idx >= MaxCells) return false;
        cell = idx;
        return true;
    }

    private bool InReach(int player, int x, int y)
    {
        Fx dx = Avatars.X[player] - (Fx.FromInt(x) + Fx.Half);
        Fx dy = Avatars.Y[player] - (Fx.FromInt(y) + Fx.Half);
        return Fx.Abs(dx) <= Reach && Fx.Abs(dy) <= Reach;
    }

    // ---- commands ----------------------------------------------------------------------------------------

    private bool DoPlant(in Command c)
    {
        if (!FindCell(c.P0, c.P1, out int e, out int cell, out var def)) return false;
        if (!InReach(c.Player, c.P0, c.P1)) return false;
        int i = e * MaxCells + cell;
        if (_cellStage[i] != (byte)PlantStage.Empty) return false;
        if (!TryCharge(AccountOf(c.Player), def.Crop.SeedCost)) return false;
        _cellStage[i] = (byte)PlantStage.Seed;
        _cellHours[i] = 0;
        _cellDry[i] = 0;
        _cellQuality[i] = def.Crop.Quality;
        return true;
    }

    private bool DoHarvest(in Command c)
    {
        if (!FindCell(c.P0, c.P1, out int e, out int cell, out var def)) return false;
        if (!InReach(c.Player, c.P0, c.P1)) return false;
        int i = e * MaxCells + cell;
        if (_cellStage[i] == (byte)PlantStage.Wilted)   // a dead plant is just cleared away: no yield, no hands needed
        {
            ClearCell(i);
            return true;
        }
        if (_cellStage[i] != (byte)PlantStage.Ripe) return false;

        CropDef crop = def.Crop;
        int item = Item.Make(crop.OutputItem, _cellQuality[i]);
        int have = Avatars.CarryCount[c.Player];
        if (have > 0 && Avatars.CarryItem[c.Player] != item) return false; // hands are full of something else
        if (have + MaxYield(crop) > Avatars.MaxCarry) return false;         // room is checked for the biggest possible yield

        int yield = DrawYield(crop);
        Avatars.CarryItem[c.Player] = item;
        Avatars.CarryCount[c.Player] = (byte)(have + yield);
        ClearCell(i);
        return true;
    }

    private static int MaxYield(in CropDef crop) => crop.YieldMax < crop.YieldMin ? crop.YieldMin : crop.YieldMax;

    /// <summary>How many items one harvested cell gives. Draws from the farming stream exactly once per harvest (not at all when the range is a single number).</summary>
    private int DrawYield(in CropDef crop)
    {
        int lo = crop.YieldMin, hi = MaxYield(crop);
        return lo + (hi > lo ? (int)_rng[(int)SystemId.Farming].NextBounded((uint)(hi - lo + 1)) : 0);
    }

    private void ClearCell(int i)
    {
        _cellStage[i] = 0; _cellHours[i] = 0; _cellQuality[i] = 0; _cellDry[i] = 0;
    }

    private bool DoDeposit(in Command c)
    {
        int p = c.Player;
        int count = Avatars.CarryCount[p];
        if (count == 0) return false;
        int e = EntityAt(c.P0, c.P1);
        if (e < 0 || !InReach(p, c.P0, c.P1)) return false;

        int item = Avatars.CarryItem[p];
        int dir = Entities.RotOf(e);      // a belt or splitter is entered from behind, never head-on
        uint stamp = Tick + 1;
        int moved = 0, lane = 0;
        while (count > 0)
        {
            if (!Deliver(c.P0, c.P1, dir, lane, item, stamp, false))
            {
                lane ^= 1;
                if (!Deliver(c.P0, c.P1, dir, lane, item, stamp, false)) break;
            }
            Deliver(c.P0, c.P1, dir, lane, item, stamp, true);
            lane ^= 1;
            count--; moved++;
        }
        if (moved == 0) return false;
        Avatars.CarryCount[p] = (byte)count;
        if (count == 0) Avatars.CarryItem[p] = 0;
        return true;
    }

    // ---- growth ------------------------------------------------------------------------------------------

    private void RunFarm()
    {
        if (!GameClock.IsHourStart(Tick)) return;
        MarkWatered();
        for (int e = 0; e < Entities.HighWater; e++)
        {
            if (!Entities.IsAlive(e)) continue;
            TryGetDef(Entities.TypeOf(e), out var def);
            if (def.Kind != BuildingKind.Plot || def.Crop.GrowHours == 0) continue;
            CropDef crop = def.Crop;
            int b = e * MaxCells, n = CellCount(def);
            for (int k = 0; k < n; k++)
            {
                byte stage = _cellStage[b + k];
                if (stage != (byte)PlantStage.Seed && stage != (byte)PlantStage.Growing) continue;

                if (crop.WiltHours > 0 && _cellWet[b + k] == 0)
                {
                    int dry = _cellDry[b + k] + 1;                 // a dry hour: no growth, and the plant suffers
                    _cellDry[b + k] = (ushort)dry;
                    if (dry >= crop.WiltHours) _cellStage[b + k] = (byte)PlantStage.Wilted;
                    continue;
                }

                _cellDry[b + k] = 0;
                int hours = _cellHours[b + k] + 1;
                _cellHours[b + k] = (ushort)hours;
                if (hours >= crop.GrowHours) _cellStage[b + k] = (byte)PlantStage.Ripe;
                else if (hours >= crop.SeedHours) _cellStage[b + k] = (byte)PlantStage.Growing;
            }
        }
    }

    // ---- water -------------------------------------------------------------------------------------------

    private static int ReachRadius(in BuildingDef d) => d.Param < 0 ? 0 : (d.Param > MaxReachRadius ? MaxReachRadius : d.Param);

    /// <summary>Collects the entity indices of all wells into the scratch list and returns how many.</summary>
    private int CollectWells()
    {
        int n = 0;
        for (int e = 0; e < Entities.HighWater; e++)
        {
            if (!Entities.IsAlive(e)) continue;
            TryGetDef(Entities.TypeOf(e), out var def);
            if (def.Kind != BuildingKind.Well) continue;
            if (n == _wellScratch.Length) Array.Resize(ref _wellScratch, n * 2);
            _wellScratch[n++] = e;
        }
        return n;
    }

    /// <summary>A sprinkler runs when some well is within that well's feed radius of it.</summary>
    private bool SprinklerRuns(int sprinkler, int wellCount)
    {
        int sx = Entities.XOf(sprinkler), sy = Entities.YOf(sprinkler);
        for (int i = 0; i < wellCount; i++)
        {
            int w = _wellScratch[i];
            TryGetDef(Entities.TypeOf(w), out var wd);
            int r = ReachRadius(wd);
            int dx = Entities.XOf(w) - sx, dy = Entities.YOf(w) - sy;
            if (dx * dx + dy * dy <= r * r) return true;
        }
        return false;
    }

    /// <summary>Marks every plot cell that a running sprinkler covers. Rebuilt from scratch, so it never needs saving.</summary>
    private void MarkWatered()
    {
        Array.Clear(_cellWet, 0, _cellWet.Length);
        int wells = CollectWells();
        if (wells == 0) return;
        for (int s = 0; s < Entities.HighWater; s++)
        {
            if (!Entities.IsAlive(s)) continue;
            TryGetDef(Entities.TypeOf(s), out var sd);
            if (sd.Kind != BuildingKind.Sprinkler || !SprinklerRuns(s, wells)) continue;

            int r = ReachRadius(sd), sx = Entities.XOf(s), sy = Entities.YOf(s);
            for (int ty = sy - r; ty <= sy + r; ty++)
                for (int tx = sx - r; tx <= sx + r; tx++)
                {
                    int dx = tx - sx, dy = ty - sy;
                    if (dx * dx + dy * dy > r * r) continue;
                    int pe = EntityAt(tx, ty);
                    if (pe < 0) continue;
                    TryGetDef(Entities.TypeOf(pe), out var pd);
                    if (pd.Kind != BuildingKind.Plot || !CellOf(pe, pd, tx, ty, out int cell)) continue;
                    _cellWet[pe * MaxCells + cell] = 1;
                }
        }
    }

    /// <summary>Would a running sprinkler water this tile right now? For overlays and tests; the simulation itself works from MarkWatered.</summary>
    public bool WaterCovers(int x, int y)
    {
        int wells = CollectWells();
        if (wells == 0) return false;
        for (int s = 0; s < Entities.HighWater; s++)
        {
            if (!Entities.IsAlive(s)) continue;
            TryGetDef(Entities.TypeOf(s), out var sd);
            if (sd.Kind != BuildingKind.Sprinkler) continue;
            int r = ReachRadius(sd), dx = x - Entities.XOf(s), dy = y - Entities.YOf(s);
            if (dx * dx + dy * dy <= r * r && SprinklerRuns(s, wells)) return true;
        }
        return false;
    }

    /// <summary>For tests and benchmarks: plant every empty cell of every plot as a fresh seed, for free. Returns how many were planted.</summary>
    internal int PlantEverything()
    {
        int planted = 0;
        for (int e = 0; e < Entities.HighWater; e++)
        {
            if (!Entities.IsAlive(e)) continue;
            TryGetDef(Entities.TypeOf(e), out var def);
            if (def.Kind != BuildingKind.Plot || def.Crop.GrowHours == 0 || def.Crop.OutputItem == 0) continue;
            int b = e * MaxCells, n = CellCount(def);
            for (int k = 0; k < n; k++)
            {
                if (_cellStage[b + k] != (byte)PlantStage.Empty) continue;
                _cellStage[b + k] = (byte)PlantStage.Seed; _cellHours[b + k] = 0; _cellQuality[b + k] = def.Crop.Quality;
                planted++;
            }
        }
        return planted;
    }

    // ---- views for renderers, tools and tests ------------------------------------------------------------

    public PlantStage PlantAt(int x, int y)
        => FindCell(x, y, out int e, out int cell, out _) ? (PlantStage)_cellStage[e * MaxCells + cell] : PlantStage.Empty;

    /// <summary>Game hours a planted cell has grown (0 for an empty cell).</summary>
    public int PlantHoursAt(int x, int y)
        => FindCell(x, y, out int e, out int cell, out _) ? _cellHours[e * MaxCells + cell] : 0;

    /// <summary>Dry hours in a row (0 for an empty or watered cell).</summary>
    public int PlantDryHoursAt(int x, int y)
        => FindCell(x, y, out int e, out int cell, out _) ? _cellDry[e * MaxCells + cell] : 0;

    /// <summary>Grade the plant will be harvested at (0 for an empty cell).</summary>
    public int PlantQualityAt(int x, int y)
        => FindCell(x, y, out int e, out int cell, out _) ? _cellQuality[e * MaxCells + cell] : 0;

    // ---- save, load and hash -----------------------------------------------------------------------------

    private void WriteFarm(CanonSink s)
    {
        for (int e = 0; e < Entities.HighWater; e++)
        {
            if (!Entities.IsAlive(e)) continue;
            TryGetDef(Entities.TypeOf(e), out var def);
            if (def.Kind != BuildingKind.Plot) continue;
            EnsureCells(e);
            int b = e * MaxCells, n = CellCount(def);
            for (int k = 0; k < n; k++) { s.WriteU8(_cellStage[b + k]); s.WriteU16(_cellHours[b + k]); s.WriteU8(_cellQuality[b + k]); s.WriteU16(_cellDry[b + k]); }
        }
    }

    private void ReadFarm(CanonReader r)
    {
        for (int e = 0; e < Entities.HighWater; e++)
        {
            if (!Entities.IsAlive(e)) continue;
            TryGetDef(Entities.TypeOf(e), out var def);
            if (def.Kind != BuildingKind.Plot) continue;
            ResetPlot(e);
            int b = e * MaxCells, n = CellCount(def);
            for (int k = 0; k < n; k++)
            {
                byte stage = r.ReadU8(); ushort hours = r.ReadU16(); byte quality = r.ReadU8(); ushort dry = r.ReadU16();
                if (stage > (byte)PlantStage.Wilted) throw new InvalidDataException("plant stage out of range");
                if (quality > Item.MaxQuality) throw new InvalidDataException("plant quality out of range");
                if (stage == (byte)PlantStage.Empty && (hours != 0 || quality != 0 || dry != 0)) throw new InvalidDataException("empty plant cell holds data");
                if (stage == (byte)PlantStage.Wilted ? (def.Crop.WiltHours == 0 || dry != def.Crop.WiltHours) : dry >= (def.Crop.WiltHours == 0 ? 1 : def.Crop.WiltHours))
                    throw new InvalidDataException("plant dry hours do not fit its stage");
                if (stage == (byte)PlantStage.Ripe && dry != 0) throw new InvalidDataException("ripe plant is marked dry");
                if (stage != (byte)PlantStage.Empty && hours > def.Crop.GrowHours) throw new InvalidDataException("plant has grown longer than its crop allows");
                if ((stage == (byte)PlantStage.Seed || stage == (byte)PlantStage.Growing) && hours >= def.Crop.GrowHours) throw new InvalidDataException("unripe plant has reached its full growth");
                _cellStage[b + k] = stage; _cellHours[b + k] = hours; _cellQuality[b + k] = quality; _cellDry[b + k] = dry;
            }
        }
    }
}
