using System;
using System.IO;

namespace Reorg.Sim;

public enum PlantStage : byte
{
    Empty = 0,
    Seed = 1,
    Growing = 2,
    Ripe = 3,
    Wilted = 4, // reserved for the water step: a plant that stayed dry too long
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
    }

    private void ResetPlot(int entity)
    {
        EnsureCells(entity);
        int b = entity * MaxCells;
        for (int i = 0; i < MaxCells; i++) { _cellStage[b + i] = 0; _cellHours[b + i] = 0; _cellQuality[b + i] = 0; }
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
        int cx = x - Entities.XOf(e), cy = y - Entities.YOf(e);
        if (cx < 0 || cy < 0 || cx >= def.Width || cy >= def.Height) return false;
        int idx = cy * def.Width + cx;
        if (idx >= MaxCells) return false;
        entity = e; cell = idx;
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
        _cellQuality[i] = def.Crop.Quality;
        return true;
    }

    private bool DoHarvest(in Command c)
    {
        if (!FindCell(c.P0, c.P1, out int e, out int cell, out var def)) return false;
        if (!InReach(c.Player, c.P0, c.P1)) return false;
        int i = e * MaxCells + cell;
        if (_cellStage[i] != (byte)PlantStage.Ripe) return false;

        CropDef crop = def.Crop;
        int lo = crop.YieldMin, hi = crop.YieldMax < lo ? lo : crop.YieldMax;
        int item = Item.Make(crop.OutputItem, _cellQuality[i]);
        int have = Avatars.CarryCount[c.Player];
        if (have > 0 && Avatars.CarryItem[c.Player] != item) return false; // hands are full of something else
        if (have + hi > Avatars.MaxCarry) return false;                     // room is checked for the biggest possible yield

        int yield = lo + (hi > lo ? (int)_rng[(int)SystemId.Farming].NextBounded((uint)(hi - lo + 1)) : 0);
        Avatars.CarryItem[c.Player] = item;
        Avatars.CarryCount[c.Player] = (byte)(have + yield);
        _cellStage[i] = 0; _cellHours[i] = 0; _cellQuality[i] = 0;
        return true;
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
        for (int e = 0; e < Entities.HighWater; e++)
        {
            if (!Entities.IsAlive(e)) continue;
            TryGetDef(Entities.TypeOf(e), out var def);
            if (def.Kind != BuildingKind.Plot || def.Crop.GrowHours == 0) continue;
            int b = e * MaxCells, n = CellCount(def);
            for (int k = 0; k < n; k++)
            {
                byte stage = _cellStage[b + k];
                if (stage != (byte)PlantStage.Seed && stage != (byte)PlantStage.Growing) continue;
                int hours = _cellHours[b + k] + 1;
                _cellHours[b + k] = (ushort)hours;
                if (hours >= def.Crop.GrowHours) _cellStage[b + k] = (byte)PlantStage.Ripe;
                else if (hours >= def.Crop.SeedHours) _cellStage[b + k] = (byte)PlantStage.Growing;
            }
        }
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
            for (int k = 0; k < n; k++) { s.WriteU8(_cellStage[b + k]); s.WriteU16(_cellHours[b + k]); s.WriteU8(_cellQuality[b + k]); }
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
                byte stage = r.ReadU8(); ushort hours = r.ReadU16(); byte quality = r.ReadU8();
                if (stage > (byte)PlantStage.Wilted) throw new InvalidDataException("plant stage out of range");
                if (quality > Item.MaxQuality) throw new InvalidDataException("plant quality out of range");
                if (stage == (byte)PlantStage.Empty && (hours != 0 || quality != 0)) throw new InvalidDataException("empty plant cell holds data");
                if (stage != (byte)PlantStage.Empty && hours > def.Crop.GrowHours) throw new InvalidDataException("plant has grown longer than its crop allows");
                if ((stage == (byte)PlantStage.Seed || stage == (byte)PlantStage.Growing) && hours >= def.Crop.GrowHours) throw new InvalidDataException("unripe plant has reached its full growth");
                _cellStage[b + k] = stage; _cellHours[b + k] = hours; _cellQuality[b + k] = quality;
            }
        }
    }
}
