using System;

namespace Reorg.Sim;

/// <summary>One recipe: consumes <see cref="InputCount"/> of one item, produces <see cref="OutputCount"/> of another over <see cref="Ticks"/> ticks.</summary>
public readonly struct RecipeDef
{
    public readonly ushort Id;        // 0 is reserved: "no recipe"
    public readonly ushort Machine;   // building type id that can run it
    public readonly byte InputItem;
    public readonly byte InputCount;
    public readonly byte OutputItem;
    public readonly byte OutputCount;
    public readonly ushort Ticks;

    public RecipeDef(ushort id, ushort machine, byte inputItem, byte inputCount, byte outputItem, byte outputCount, ushort ticks)
    {
        Id = id; Machine = machine; InputItem = inputItem; InputCount = inputCount;
        OutputItem = outputItem; OutputCount = outputCount; Ticks = ticks;
    }
}

public enum MachineStatus : byte
{
    None = 0,          // not a machine
    Idle = 1,          // no recipe set
    Working = 2,
    StarvedInput = 3,  // waiting for more input items
    BlockedOutput = 4, // output buffer full, nothing is taking the product
}

/// <summary>
/// Processor machines (M0 spec section 7). A processor is a 2x2 building. It accepts input items from any belt or source
/// pointing at one of its tiles, works for the recipe's tick count, and pushes finished items onto the tile just in front
/// of its facing edge (first tile of that edge). State lives in the entity's two words, so it is hashed with the entities:
///   A = input count (bits 0-7) | output count (bits 8-15) | progress (bits 16-31, 0 = not working, 1..Ticks = working)
///   B = recipe id (bits 0-15) | next output lane (bit 16) | input grade sum (bits 17-22) | output grade sum (bits 23-28) | batch grade (bits 29-31)
///
/// Quality. Items carry a grade 0 to 5 (<see cref="Item"/>). A machine does not remember items one by one, only counts and
/// the sum of their grades, so a buffer is a blend. When a batch starts it takes its proportional share of the input sum and
/// its grade is that share's average, rounded half up. Finished items join the output sum, and each item pushed out carries the
/// average grade of what is waiting, rounded half up. Whole numbers only. Recipes that raise or lower the grade come in M1 step 7.
/// </summary>
public sealed partial class World
{
    /// <summary>Capacity of a processor's input buffer and of its output buffer.</summary>
    public const int MachineBuffer = 8;

    private readonly RecipeDef[] _recipes;

    // layout of the quality bits in a processor's B word (see the comment above)
    private const int InQualityShift = 17, OutQualityShift = 23, BatchQualityShift = 29;
    private const int QualitySumMask = 63, BatchQualityMask = 7;

    public bool TryGetRecipe(int recipeId, out RecipeDef recipe)
    {
        if (recipeId > 0 && recipeId < _recipes.Length && _recipes[recipeId].Id == recipeId) { recipe = _recipes[recipeId]; return true; }
        recipe = default;
        return false;
    }

    private bool DoConfigure(in Command c)
    {
        var id = new EntityId(c.P0, c.P1);
        if (!Entities.IsValid(id)) return false;
        TryGetDef(Entities.TypeOf(id.Index), out var def);
        if (def.Kind != BuildingKind.Processor) return false;
        if (!TryGetRecipe(c.P2, out var r) || r.Machine != def.Id) return false;
        int lane = (Entities.GetB(id.Index) >> 16) & 1;
        Entities.SetB(id.Index, r.Id | (lane << 16));
        Entities.SetA(id.Index, 0); // switching recipes empties the buffers (and their grade sums) and cancels work in progress
        return true;
    }

    /// <summary>The tile a processor pushes its output onto.</summary>
    private void OutputTile(int entity, in BuildingDef def, out int ox, out int oy)
    {
        int x = Entities.XOf(entity), y = Entities.YOf(entity), rot = Entities.RotOf(entity);
        Footprint(def, rot, out int w, out int h);
        switch (rot)
        {
            case 0: ox = x + w; oy = y; break;
            case 1: ox = x; oy = y + h; break;
            case 2: ox = x - 1; oy = y; break;
            default: ox = x; oy = y - 1; break;
        }
    }

    private void RunMachines()
    {
        uint stamp = Tick + 1;
        for (int e = 0; e < Entities.HighWater; e++)
        {
            if (!Entities.IsAlive(e)) continue;
            TryGetDef(Entities.TypeOf(e), out var def);
            if (def.Kind != BuildingKind.Processor) continue;

            int bw = Entities.GetB(e);
            if (!TryGetRecipe(bw & 0xFFFF, out var r)) continue;
            int a = Entities.GetA(e);
            int inn = a & 0xFF, outn = (a >> 8) & 0xFF, prog = (a >> 16) & 0xFFFF, lane = (bw >> 16) & 1;
            int inQ = (bw >> InQualityShift) & QualitySumMask, outQ = (bw >> OutQualityShift) & QualitySumMask;
            int batchQ = (bw >> BatchQualityShift) & BatchQualityMask;

            // 1. push one finished item onto whatever is in front, trying the preferred lane first
            if (outn > 0)
            {
                OutputTile(e, def, out int ox, out int oy);
                int dir = Entities.RotOf(e);
                int l = lane;
                int q = (outQ + outn / 2) / outn;               // average grade of what is waiting, rounded half up
                if (q > Item.MaxQuality) q = Item.MaxQuality;
                int item = Item.Make(r.OutputItem, q);
                bool ok = Deliver(ox, oy, dir, l, item, stamp, false);
                if (!ok) { l ^= 1; ok = Deliver(ox, oy, dir, l, item, stamp, false); }
                if (ok)
                {
                    Deliver(ox, oy, dir, l, item, stamp, true);
                    outn--;
                    outQ = outn == 0 ? 0 : outQ - q;
                    lane = l ^ 1;
                }
            }

            // 2. work in progress
            if (prog > 0)
            {
                prog++;
                if (prog > r.Ticks) { outn += r.OutputCount; outQ += batchQ * r.OutputCount; prog = 0; batchQ = 0; }
            }

            // 3. start a new batch if there is input and room for the result
            if (prog == 0 && inn >= r.InputCount && outn + r.OutputCount <= MachineBuffer)
            {
                int take = 0;
                if (inn > 0 && r.InputCount > 0)
                {
                    take = inQ * r.InputCount / inn;                          // this batch's share of the buffered grade sum
                    batchQ = (take + r.InputCount / 2) / r.InputCount;        // its average grade, rounded half up
                }
                inQ -= take;
                inn -= r.InputCount;
                if (inn == 0) inQ = 0;
                prog = 1;
            }

            Entities.SetA(e, inn | (outn << 8) | (prog << 16));
            Entities.SetB(e, (bw & 0xFFFF) | (lane << 16) | (inQ << InQualityShift) | (outQ << OutQualityShift) | (batchQ << BatchQualityShift));
        }
    }

    // ---- read-only views for renderers, tools and tests ---------------------------------------------------

    public int MachineInput(int entity) => Entities.GetA(entity) & 0xFF;
    public int MachineOutput(int entity) => (Entities.GetA(entity) >> 8) & 0xFF;
    /// <summary>0 when not working, otherwise 1..recipe ticks.</summary>
    public int MachineProgress(int entity) => (Entities.GetA(entity) >> 16) & 0xFFFF;
    public int MachineRecipe(int entity) => Entities.GetB(entity) & 0xFFFF;
    /// <summary>Sum of the grades of the items waiting in the input buffer.</summary>
    public int MachineInputQualitySum(int entity) => (Entities.GetB(entity) >> InQualityShift) & QualitySumMask;
    /// <summary>Sum of the grades of the finished items waiting to leave.</summary>
    public int MachineOutputQualitySum(int entity) => (Entities.GetB(entity) >> OutQualityShift) & QualitySumMask;
    /// <summary>Grade of the batch being worked on (0 when idle).</summary>
    public int MachineBatchQuality(int entity) => (Entities.GetB(entity) >> BatchQualityShift) & BatchQualityMask;

    /// <summary>How many items a sink has taken, and the sum of their grades.</summary>
    public int SinkCount(int entity) => Entities.GetA(entity);
    public int SinkQualitySum(int entity) => Entities.GetB(entity);

    public MachineStatus GetMachineStatus(int entity)
    {
        if (!Entities.IsAlive(entity)) return MachineStatus.None;
        TryGetDef(Entities.TypeOf(entity), out var def);
        if (def.Kind != BuildingKind.Processor) return MachineStatus.None;
        if (!TryGetRecipe(MachineRecipe(entity), out var r)) return MachineStatus.Idle;
        if (MachineProgress(entity) > 0) return MachineStatus.Working;
        if (MachineOutput(entity) + r.OutputCount > MachineBuffer) return MachineStatus.BlockedOutput;
        if (MachineInput(entity) < r.InputCount) return MachineStatus.StarvedInput;
        return MachineStatus.Working;
    }
}
