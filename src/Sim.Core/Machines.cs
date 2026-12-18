using System;

namespace Reorg.Sim;

/// <summary>
/// One recipe: consumes up to three kinds of item (a count of each) and produces one kind over <see cref="Ticks"/> ticks.
/// Input 0 is the original single input (<see cref="InputItem"/>, <see cref="InputCount"/>); inputs 1 and 2 are optional and are
/// used when their count is above 0. The output grade is the average grade of everything the batch consumed plus
/// <see cref="QualityShift"/>, kept between 1 and 5 (an ungraded batch stays ungraded).
/// </summary>
public readonly struct RecipeDef
{
    public readonly ushort Id;        // 0 is reserved: "no recipe"
    public readonly ushort Machine;   // building type id that can run it
    public readonly byte InputItem;
    public readonly byte InputCount;
    public readonly byte OutputItem;
    public readonly byte OutputCount;
    public readonly ushort Ticks;
    public readonly sbyte QualityShift;   // added to the average input grade: positive refines, negative degrades
    public readonly byte Input1Item;
    public readonly byte Input1Count;     // 0 = this recipe has no second input
    public readonly byte Input2Item;
    public readonly byte Input2Count;     // 0 = this recipe has no third input
    public readonly byte Unlock;          // id of the unlock a player needs to select this recipe, 0 = open to everyone

    public RecipeDef(ushort id, ushort machine, byte inputItem, byte inputCount, byte outputItem, byte outputCount, ushort ticks,
                     int qualityShift = 0, byte input1Item = 0, byte input1Count = 0, byte input2Item = 0, byte input2Count = 0, byte unlock = 0)
    {
        Unlock = unlock;
        Id = id; Machine = machine; InputItem = inputItem; InputCount = inputCount;
        OutputItem = outputItem; OutputCount = outputCount; Ticks = ticks; QualityShift = (sbyte)qualityShift;
        Input1Item = input1Item; Input1Count = input1Count; Input2Item = input2Item; Input2Count = input2Count;
    }

    /// <summary>How many kinds of item the recipe takes (1 to 3).</summary>
    public int InputKinds => Input2Count > 0 ? 3 : (Input1Count > 0 ? 2 : 1);

    public int NeedOf(int k) => k == 0 ? InputCount : (k == 1 ? Input1Count : Input2Count);
    public int InputItemOf(int k) => k == 0 ? InputItem : (k == 1 ? Input1Item : Input2Item);

    /// <summary>Which input an item of this type fills, or -1 when the recipe does not use it.</summary>
    public int InputSlotOf(int itemType)
    {
        if (itemType == InputItem) return 0;
        if (Input1Count > 0 && itemType == Input1Item) return 1;
        if (Input2Count > 0 && itemType == Input2Item) return 2;
        return -1;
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
/// Processor machines (M0 spec section 7, extended in M1 step 7). A processor is a 2x2 building. It accepts input items from any belt or
/// source pointing at one of its tiles, works for the recipe's tick count, and pushes finished items onto the tile just in front
/// of its facing edge (first tile of that edge). State lives in the entity's three words, so it is hashed with the entities:
///   A = input 0 count (bits 0-7) | output count (bits 8-15) | progress (bits 16-31, 0 = not working, 1..Ticks = working)
///   B = recipe id (bits 0-15) | next output lane (bit 16) | input 0 grade sum (bits 17-22) | output grade sum (bits 23-28) | batch grade (bits 29-31)
///   C = input 1 count (bits 0-7) | input 1 grade sum (bits 8-13) | input 2 count (bits 14-21) | input 2 grade sum (bits 22-27)
/// A recipe with one input uses only A and B, exactly as in M0 and M1 step 3.
///
/// Quality. Items carry a grade 0 to 5 (<see cref="Item"/>). A machine does not remember items one by one, only counts and
/// the sum of their grades per input, so a buffer is a blend. When a batch starts it takes its proportional share of each input's sum;
/// the batch grade is the average over everything it took, rounded half up, plus the recipe's quality shift, kept from 1 to 5 (an average of 0, an ungraded
/// batch, stays 0). Finished items join the output sum, and each item pushed out carries the average grade of what is waiting, rounded half up.
/// Whole numbers only.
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
        if (!IsUnlocked(c.Player, r.Unlock)) return false;
        int lane = (Entities.GetB(id.Index) >> 16) & 1;
        Entities.SetB(id.Index, r.Id | (lane << 16));
        Entities.SetA(id.Index, 0); // switching recipes empties the buffers (and their grade sums) and cancels work in progress
        Entities.SetC(id.Index, 0);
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
        Span<int> cnt = stackalloc int[3];   // per input: items waiting, and the sum of their grades
        Span<int> sum = stackalloc int[3];
        for (int e = 0; e < Entities.HighWater; e++)
        {
            if (!Entities.IsAlive(e)) continue;
            TryGetDef(Entities.TypeOf(e), out var def);
            if (def.Kind != BuildingKind.Processor) continue;

            int bw = Entities.GetB(e);
            if (!TryGetRecipe(bw & 0xFFFF, out var r)) continue;
            int a = Entities.GetA(e), cw = Entities.GetC(e);
            int outn = (a >> 8) & 0xFF, prog = (a >> 16) & 0xFFFF, lane = (bw >> 16) & 1;
            int outQ = (bw >> OutQualityShift) & QualitySumMask;
            int batchQ = (bw >> BatchQualityShift) & BatchQualityMask;
            cnt[0] = a & 0xFF; sum[0] = (bw >> InQualityShift) & QualitySumMask;
            cnt[1] = cw & 0xFF; sum[1] = (cw >> 8) & QualitySumMask;
            cnt[2] = (cw >> 14) & 0xFF; sum[2] = (cw >> 22) & QualitySumMask;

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

            // 3. start a new batch if every input is stocked and there is room for the result
            if (prog == 0 && outn + r.OutputCount <= MachineBuffer)
            {
                int kinds = r.InputKinds;
                bool ready = true;
                for (int k = 0; k < kinds; k++) if (cnt[k] < r.NeedOf(k)) { ready = false; break; }
                if (ready)
                {
                    int total = 0, grades = 0;
                    for (int k = 0; k < kinds; k++)
                    {
                        int need = r.NeedOf(k), take = 0;
                        if (cnt[k] > 0 && need > 0) take = sum[k] * need / cnt[k];   // this batch's share of the buffered grade sum
                        grades += take; total += need;
                        sum[k] -= take;
                        cnt[k] -= need;
                        if (cnt[k] == 0) sum[k] = 0;
                    }
                    batchQ = total > 0 ? (grades + total / 2) / total : 0;           // average grade of the whole batch, rounded half up
                    if (batchQ > 0 && r.QualityShift != 0)
                    {
                        batchQ += r.QualityShift;
                        if (batchQ < Item.MinQuality) batchQ = Item.MinQuality;
                        if (batchQ > Item.MaxQuality) batchQ = Item.MaxQuality;
                    }
                    prog = 1;
                }
            }

            Entities.SetA(e, cnt[0] | (outn << 8) | (prog << 16));
            Entities.SetB(e, (bw & 0xFFFF) | (lane << 16) | (sum[0] << InQualityShift) | (outQ << OutQualityShift) | (batchQ << BatchQualityShift));
            Entities.SetC(e, cnt[1] | (sum[1] << 8) | (cnt[2] << 14) | (sum[2] << 22));
        }
    }

    /// <summary>
    /// Offers an item to a processor. True when its recipe uses that kind of item and the kind's buffer has room; with commit the item
    /// is taken (its count goes up and its grade joins that input's sum). Used by every way an item can arrive: belts, sources, harvesters, suppliers and hands.
    /// </summary>
    private bool ProcessorTake(int e, int item, bool commit)
    {
        int bw = Entities.GetB(e);
        if (!TryGetRecipe(bw & 0xFFFF, out var recipe)) return false;
        int slot = recipe.InputSlotOf(Item.TypeOf(item));
        if (slot < 0) return false;
        int grade = Item.GradeOf(item);
        if (slot == 0)
        {
            int a = Entities.GetA(e);
            int inn = a & 0xFF;
            if (inn >= MachineBuffer) return false;
            if (commit)
            {
                Entities.SetA(e, (a & ~0xFF) | (inn + 1));
                Entities.SetB(e, bw + (grade << InQualityShift));
            }
            return true;
        }
        int c = Entities.GetC(e);
        int shift = slot == 1 ? 0 : 14;
        int n = (c >> shift) & 0xFF;
        if (n >= MachineBuffer) return false;
        if (commit)
        {
            c = (c & ~(0xFF << shift)) | ((n + 1) << shift);
            c += grade << (shift + 8);
            Entities.SetC(e, c);
        }
        return true;
    }

    // ---- read-only views for renderers, tools and tests ---------------------------------------------------

    /// <summary>Items waiting in the buffer of input 0 (the only input of a one-input recipe).</summary>
    public int MachineInput(int entity) => Entities.GetA(entity) & 0xFF;
    /// <summary>Items waiting in the buffer of input k (0 to 2).</summary>
    public int MachineInputCount(int entity, int k) => k == 0 ? Entities.GetA(entity) & 0xFF : (k == 1 ? Entities.GetC(entity) & 0xFF : (Entities.GetC(entity) >> 14) & 0xFF);
    /// <summary>Sum of the grades of the items waiting in the buffer of input k (0 to 2).</summary>
    public int MachineInputGradeSum(int entity, int k) => k == 0 ? (Entities.GetB(entity) >> InQualityShift) & QualitySumMask : (k == 1 ? (Entities.GetC(entity) >> 8) & QualitySumMask : (Entities.GetC(entity) >> 22) & QualitySumMask);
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
        for (int k = 0; k < r.InputKinds; k++)
            if (MachineInputCount(entity, k) < r.NeedOf(k)) return MachineStatus.StarvedInput;
        return MachineStatus.Working;
    }
}
