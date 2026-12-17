namespace Reorg.Sim;

/// <summary>
/// Ingredient suppliers (M1 spec step 7). A supplier is a 1x1 rotatable building that sells one kind and grade of item
/// (<see cref="BuildingDef.Param"/> = type | grade &lt;&lt; 8) onto the tile in front of it, one every <see cref="BuildingDef.Interval"/> ticks,
/// for <see cref="BuildingDef.Price"/> cents each, charged to the wallet of the player who placed it (online or not).
/// It is how the gummy line gets its sweet and gel bases: a source that costs money.
///
/// When something is in the way (nothing in front that takes the item, or the owner cannot pay) it waits with a full timer and tries
/// again every tick, and the money is only taken on the tick the item really goes out. A supplier with no owner sells nothing.
///   A = ticks since the last item, capped at the interval
///   B = next output lane (bit 0)
/// </summary>
public sealed partial class World
{
    private void RunSuppliers()
    {
        uint stamp = Tick + 1;
        for (int e = 0; e < Entities.HighWater; e++)
        {
            if (!Entities.IsAlive(e)) continue;
            TryGetDef(Entities.TypeOf(e), out var def);
            if (def.Kind != BuildingKind.Supplier) continue;

            int a = Entities.GetA(e);
            if (a < def.Interval)
            {
                a++;
                Entities.SetA(e, a);
                if (a < def.Interval) continue;
            }

            int owner = Entities.OwnerOf(e);
            if (owner >= Avatars.MaxPlayers) continue;

            int dir = Entities.RotOf(e);
            int nx = Entities.XOf(e) + DirX[dir], ny = Entities.YOf(e) + DirY[dir];
            int lane = Entities.GetB(e) & 1;
            int item = def.Param;
            if (!Deliver(nx, ny, dir, lane, item, stamp, false))
            {
                lane ^= 1;
                if (!Deliver(nx, ny, dir, lane, item, stamp, false)) continue;
            }
            if (!TryCharge(AccountOf(owner), def.Price)) continue;
            Deliver(nx, ny, dir, lane, item, stamp, true);
            Entities.SetA(e, 0);
            Entities.SetB(e, lane ^ 1);
        }
    }
}
