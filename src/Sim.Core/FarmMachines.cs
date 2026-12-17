namespace Reorg.Sim;

/// <summary>
/// Harvester and planter machines (M1 spec step 6): the farm works without an avatar.
///
/// Both are 1x1 buildings with a reach radius (<see cref="BuildingDef.Param"/>, whole tiles, a circle: dx*dx + dy*dy &lt;= r*r from the
/// machine's tile to the plant cell's tile) and an <see cref="BuildingDef.Interval"/>, the number of ticks between two actions.
/// Cells are scanned in row-major order (top row of the circle first, left to right), so which cell is chosen is the same on every machine.
/// A machine that finds nothing to do waits one interval and looks again.
///
/// Harvester (rotatable: the rotation is the output direction). Takes the first ripe cell in reach, with the same rules as a hand
/// harvest: it needs room for the crop's biggest possible yield, and it holds one kind and grade of item at a time, so a cell whose
/// crop is different waits until the buffer has emptied. A wilted plant in reach is cleared without yield, whatever the buffer holds.
/// Each tick it also pushes one finished item onto whatever sits on the tile in front (belt, splitter, sink or processor),
/// trying the preferred lane first and then the other.
///   A = item count (bits 0-7) | ticks until the next action (bits 8-23)
///   B = item (bits 0-15, type | grade &lt;&lt; 8) | next output lane (bit 16)
///
/// Planter (not rotatable). Plants the first empty cell in reach. The seed cost is charged to the wallet of the player who placed the
/// machine, even if that player is offline; if the wallet cannot pay, that cell is skipped. A machine with no owner plants nothing.
///   A = ticks until the next action (bits 8-23)
///   B = unused
///
/// Both run after processors and before belts in the tick (see <see cref="Step"/>), so an item a harvester puts on a belt moves
/// on the next belt step like any other.
/// </summary>
public sealed partial class World
{
    private const int CooldownShift = 8, CooldownMask = 0xFFFF;

    private void RunFarmMachines()
    {
        uint stamp = Tick + 1;
        for (int e = 0; e < Entities.HighWater; e++)
        {
            if (!Entities.IsAlive(e)) continue;
            TryGetDef(Entities.TypeOf(e), out var def);
            if (def.Kind == BuildingKind.Harvester) RunHarvester(e, def, stamp);
            else if (def.Kind == BuildingKind.Planter) RunPlanter(e, def);
        }
    }

    private void RunHarvester(int e, in BuildingDef def, uint stamp)
    {
        int a = Entities.GetA(e), bw = Entities.GetB(e);
        int count = a & 0xFF, cooldown = (a >> CooldownShift) & CooldownMask;
        int item = bw & 0xFFFF, lane = (bw >> 16) & 1;
        int dir = Entities.RotOf(e);

        // 1. one finished item onto whatever is in front
        if (count > 0)
        {
            int nx = Entities.XOf(e) + DirX[dir], ny = Entities.YOf(e) + DirY[dir];
            int l = lane;
            bool ok = Deliver(nx, ny, dir, l, item, stamp, false);
            if (!ok) { l ^= 1; ok = Deliver(nx, ny, dir, l, item, stamp, false); }
            if (ok)
            {
                Deliver(nx, ny, dir, l, item, stamp, true);
                count--;
                lane = l ^ 1;
                if (count == 0) item = 0;
            }
        }

        // 2. work: one cell per interval
        if (cooldown > 0) cooldown--;
        else
        {
            HarvestOneCell(e, def, ref count, ref item);
            cooldown = def.Interval > 0 ? def.Interval - 1 : 0;
        }

        Entities.SetA(e, count | (cooldown << CooldownShift));
        Entities.SetB(e, item | (lane << 16));
    }

    private void HarvestOneCell(int e, in BuildingDef def, ref int count, ref int item)
    {
        int r = ReachRadius(def), sx = Entities.XOf(e), sy = Entities.YOf(e);
        for (int ty = sy - r; ty <= sy + r; ty++)
            for (int tx = sx - r; tx <= sx + r; tx++)
            {
                int dx = tx - sx, dy = ty - sy;
                if (dx * dx + dy * dy > r * r) continue;
                if (!FindCell(tx, ty, out int pe, out int cell, out var plot)) continue;
                int i = pe * MaxCells + cell;
                byte stage = _cellStage[i];
                if (stage == (byte)PlantStage.Wilted) { ClearCell(i); return; }
                if (stage != (byte)PlantStage.Ripe) continue;

                CropDef crop = plot.Crop;
                int produce = Item.Make(crop.OutputItem, _cellQuality[i]);
                if (count > 0 && item != produce) continue;           // holding something else: this cell waits
                if (count + MaxYield(crop) > MachineBuffer) continue; // no room for the biggest possible yield
                int yield = DrawYield(crop);
                item = produce;
                count += yield;
                ClearCell(i);
                return;
            }
    }

    private void RunPlanter(int e, in BuildingDef def)
    {
        int cooldown = (Entities.GetA(e) >> CooldownShift) & CooldownMask;
        if (cooldown > 0) { Entities.SetA(e, (cooldown - 1) << CooldownShift); return; }

        PlantOneCell(e, def);
        cooldown = def.Interval > 0 ? def.Interval - 1 : 0;
        Entities.SetA(e, cooldown << CooldownShift);
    }

    private void PlantOneCell(int e, in BuildingDef def)
    {
        int owner = Entities.OwnerOf(e);
        if (owner >= Avatars.MaxPlayers) return;
        int account = AccountOf(owner);
        int r = ReachRadius(def), sx = Entities.XOf(e), sy = Entities.YOf(e);
        for (int ty = sy - r; ty <= sy + r; ty++)
            for (int tx = sx - r; tx <= sx + r; tx++)
            {
                int dx = tx - sx, dy = ty - sy;
                if (dx * dx + dy * dy > r * r) continue;
                if (!FindCell(tx, ty, out int pe, out int cell, out var plot)) continue;
                int i = pe * MaxCells + cell;
                if (_cellStage[i] != (byte)PlantStage.Empty) continue;
                if (!TryCharge(account, plot.Crop.SeedCost)) continue;   // cannot afford this crop's seed: try the next cell
                _cellStage[i] = (byte)PlantStage.Seed;
                _cellHours[i] = 0;
                _cellDry[i] = 0;
                _cellQuality[i] = plot.Crop.Quality;
                return;
            }
    }

    /// <summary>Items a harvester is holding (waiting to go out) and what they are (type | grade &lt;&lt; 8). For renderers, tools and tests.</summary>
    public int HarvesterItems(int entity) => Entities.GetA(entity) & 0xFF;
    public int HarvesterItem(int entity) => Entities.GetB(entity) & 0xFFFF;
}
