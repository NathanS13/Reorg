using System;
using System.Collections.Generic;
using Reorg.Sim;

namespace Reorg.Net;

/// <summary>Where a <see cref="FarmBot"/> is in its life.</summary>
public enum FarmStage
{
    /// <summary>Looking for a free patch of ground.</summary>
    Choosing,
    /// <summary>Building the first line: plot, well, sprinkler, planter, harvester, belts, corner dealer.</summary>
    Building,
    /// <summary>The first line stands; saving up for the dry, trim, bag and sell chain.</summary>
    Saving,
    /// <summary>Swapping the corner dealer for the chain.</summary>
    Upgrading,
    /// <summary>The chain stands; a bot told to play the gummy line is saving up for the unlock and the conversion.</summary>
    SavingGummy,
    /// <summary>Buying the gummy unlock and swapping the trimmer and bagging for grinder, mixer, mold line and a gummy dealer.</summary>
    ConvertingGummy,
    /// <summary>Nothing left to build (or the ground was taken and the bot gave up on the upgrade).</summary>
    Done,
}

/// <summary>
/// A bot that plays the M1 economy the way a player would (M1 spec, step 9): it picks a free spot, builds a watered plot with a
/// planter and a harvester, belts the flowers to a corner dealer, and once it can afford it swaps the dealer for a dryer, trimmer,
/// packager and flower dealer. It only places a building when its wallet can pay, so a soak with these bots exercises costs, seed
/// money, quality and the market for real. It reads the world it is playing in and answers with commands, nothing else; all its
/// randomness comes from its own seed, so a failure replays.
///
/// The layout, with the plot at (x, y) and the belt row at y + 1 (rotation 0 faces +x):
/// <code>
///   well . plot(4x4) harvester belt belt corner_dealer(2x2)        later: dryer trimmer packager flower_dealer (each 2x2)
///   sprinkler / planter sit on the left edge of the plot
/// </code>
/// </summary>
public sealed class FarmBot : IBot
{
    private enum Op : byte { Place, Remove, Unlock, Configure }

    private readonly struct Step
    {
        public readonly Op Op;
        public readonly ushort Type;
        public readonly int X, Y, Rot;
        public Step(Op op, ushort type, int x, int y, int rot = 0) { Op = op; Type = type; X = x; Y = y; Rot = rot; }
    }

    /// <summary>Ticks to wait after a command before looking again: longer than the round trip through the server.</summary>
    private const int AfterCommand = 24;
    private const int Cells = World.MaxCells;

    private readonly BotKit _kit;
    private readonly bool _gummies;
    private Pcg32 _rng; // mutable struct: keep this field non-readonly
    private readonly List<Step> _steps = new();
    private int _next, _cooldown, _blocked;
    private int _x, _y;

    public ulong Seed { get; }
    public int Submitted { get; private set; }
    public FarmStage Stage { get; private set; } = FarmStage.Choosing;
    /// <summary>How many sites it started on and later gave up (something else was built in the way).</summary>
    public int Abandoned { get; private set; }
    public int SiteX => _x;
    public int SiteY => _y;

    /// <summary>With <paramref name="gummies"/> the bot, once its chain stands and it can afford it, buys the gummy unlock and turns the chain into the gummy line (M2).</summary>
    public FarmBot(ulong seed, BotKit kit, bool gummies = false)
    {
        if (!kit.CanFarm) throw new ArgumentException("this content has no farm buildings for a FarmBot to use");
        Seed = seed;
        _kit = kit;
        _gummies = gummies && kit.CanGummy;
        _rng = Pcg32.Create(seed, 5151);
    }

    private int Rand(int bound) => (int)_rng.NextBounded((uint)bound);

    public void Think(LockstepClient client)
    {
        if (!client.IsLive || !client.IsJoined) return;
        if (_cooldown > 0) { _cooldown--; return; }
        World w = client.World!;
        int me = client.Slot;

        switch (Stage)
        {
            case FarmStage.Choosing:
                if (ChooseSite(w))
                {
                    BuildFirstLine();
                    Stage = FarmStage.Building;
                }
                else _cooldown = 90;
                break;

            case FarmStage.Building:
                if (Work(client, w, me))
                {
                    Stage = _kit.CanProcess ? FarmStage.Saving : FarmStage.Done;
                    _blocked = 0;
                }
                break;

            case FarmStage.Saving:
                if (w.Balance(me) >= UpgradeCost(w) + SeedReserve(w))
                {
                    BuildUpgrade();
                    Stage = FarmStage.Upgrading;
                }
                else _cooldown = 120;
                break;

            case FarmStage.Upgrading:
                if (Work(client, w, me))
                {
                    Stage = _gummies ? FarmStage.SavingGummy : FarmStage.Done;
                    _blocked = 0;
                }
                break;

            case FarmStage.SavingGummy:
                if (w.Balance(me) >= GummyCost(w, me) + SeedReserve(w))
                {
                    BuildGummy();
                    Stage = FarmStage.ConvertingGummy;
                }
                else _cooldown = 120;
                break;

            case FarmStage.ConvertingGummy:
                if (Work(client, w, me)) Stage = FarmStage.Done;
                break;

            default:
                _cooldown = 300;
                break;
        }
    }

    /// <summary>
    /// Do the next unfinished step. Returns true when every step is finished. A step that cannot be placed because the tiles are
    /// taken counts as blocked; after a few tries a first-line site is abandoned for a fresh one, an upgrade is given up.
    /// </summary>
    private bool Work(LockstepClient client, World w, int me)
    {
        while (_next < _steps.Count && Satisfied(w, me, _steps[_next])) _next++;
        if (_next >= _steps.Count) return true;

        Step s = _steps[_next];
        if (s.Op == Op.Unlock)
        {
            if (!w.TryGetUnlock(s.Type, out var unlock)) { GiveUp(); return false; }
            if (w.Balance(me) < unlock.Cost) { _cooldown = 120; return false; }
            if (client.Submit(CommandType.Unlock, s.Type)) Submitted++;
            _cooldown = AfterCommand;
            return false;
        }
        if (s.Op == Op.Configure)
        {
            int target = w.EntityAt(s.X, s.Y);
            if (target < 0) { GiveUp(); return false; }
            EntityId machine = w.Entities.IdOf(target);
            if (client.Submit(CommandType.ConfigureMachine, machine.Index, machine.Generation, s.Type, 0)) Submitted++;
            _cooldown = AfterCommand;
            return false;
        }
        if (s.Op == Op.Remove)
        {
            int e = w.EntityAt(s.X, s.Y);
            EntityId id = w.Entities.IdOf(e);
            if (client.Submit(CommandType.RemoveBuilding, id.Index, id.Generation, 0, 0)) Submitted++;
            _cooldown = AfterCommand;
            return false;
        }

        if (!w.TryGetDef(s.Type, out var def)) { GiveUp(); return false; }
        if (!w.CanPlace(s.Type, s.X, s.Y, s.Rot))
        {
            if (++_blocked >= 3) GiveUp();
            else _cooldown = 60;
            return false;
        }
        if (w.Balance(me) < def.Cost) { _cooldown = 120; return false; }   // wait for income

        _blocked = 0;
        if (client.Submit(CommandType.PlaceBuilding, s.Type, s.X, s.Y, s.Rot)) Submitted++;
        _cooldown = AfterCommand;
        return false;
    }

    /// <summary>The ground is taken. Before anything is built, look for another site; once an upgrade is half done, just stop.</summary>
    private void GiveUp()
    {
        _blocked = 0;
        if (Stage == FarmStage.Upgrading || Stage == FarmStage.ConvertingGummy) { Stage = FarmStage.Done; return; }
        Abandoned++;
        _steps.Clear();
        _next = 0;
        Stage = FarmStage.Choosing;
    }

    private static bool Satisfied(World w, int me, in Step s)
    {
        if (s.Op == Op.Unlock) return w.IsUnlocked(me, s.Type);
        int e = w.EntityAt(s.X, s.Y);
        if (s.Op == Op.Configure) return e >= 0 && w.MachineRecipe(e) == s.Type;
        bool there = e >= 0 && w.Entities.TypeOf(e) == s.Type && w.Entities.XOf(e) == s.X && w.Entities.YOf(e) == s.Y && w.Entities.OwnerOf(e) == me;
        return s.Op == Op.Place ? there : !there;
    }

    // ---- the plan -------------------------------------------------------------------------------------------

    private IEnumerable<Step> FirstLine(int x, int y)
    {
        int row = y + 1;
        yield return new Step(Op.Place, _kit.Plot, x, y);
        yield return new Step(Op.Place, _kit.Well, x - 2, y);
        yield return new Step(Op.Place, _kit.Sprinkler, x - 1, y + 1);
        yield return new Step(Op.Place, _kit.Planter, x - 1, y + 2);
        yield return new Step(Op.Place, _kit.Harvester, x + 4, row, 0);
        yield return new Step(Op.Place, _kit.Belt, x + 5, row, 0);
        yield return new Step(Op.Place, _kit.Belt, x + 6, row, 0);
        yield return new Step(Op.Place, _kit.CornerDealer, x + 7, row);
    }

    private IEnumerable<Step> Upgrade(int x, int y)
    {
        int row = y + 1;
        yield return new Step(Op.Remove, _kit.CornerDealer, x + 7, row);
        yield return new Step(Op.Place, _kit.Dryer, x + 7, row, 0);
        yield return new Step(Op.Place, _kit.Trimmer, x + 9, row, 0);
        yield return new Step(Op.Place, _kit.Packager, x + 11, row, 0);
        yield return new Step(Op.Place, _kit.FlowerDealer, x + 13, row);
    }

    // The chain is dryer (x+7), trimmer (x+9), packager (x+11), flower dealer (x+13). The gummy line keeps the dryer and runs
    // grinder (x+9), mixer (x+11, fed from below by the two suppliers), mold line (x+13), packager (x+15, on its gummy recipe), gummy dealer (x+17).
    private IEnumerable<Step> Gummy(int x, int y)
    {
        int row = y + 1;
        yield return new Step(Op.Remove, _kit.Trimmer, x + 9, row);
        yield return new Step(Op.Remove, _kit.Packager, x + 11, row);
        yield return new Step(Op.Remove, _kit.FlowerDealer, x + 13, row);
        yield return new Step(Op.Unlock, _kit.GummyUnlock, 0, 0);
        yield return new Step(Op.Place, _kit.Grinder, x + 9, row, 0);
        yield return new Step(Op.Place, _kit.Mixer, x + 11, row, 0);
        yield return new Step(Op.Place, _kit.SweetSupplier, x + 11, row + 2, 3);
        yield return new Step(Op.Place, _kit.GelSupplier, x + 12, row + 2, 3);
        yield return new Step(Op.Place, _kit.MoldLine, x + 13, row, 0);
        yield return new Step(Op.Place, _kit.Packager, x + 15, row, 0);
        yield return new Step(Op.Configure, _kit.PackGummies, x + 15, row);
        yield return new Step(Op.Place, _kit.GummyDealer, x + 17, row);
    }

    private void BuildGummy()
    {
        _steps.Clear(); _next = 0; _blocked = 0;
        _steps.AddRange(Gummy(_x, _y));
    }

    private void BuildFirstLine()
    {
        _steps.Clear(); _next = 0; _blocked = 0;
        _steps.AddRange(FirstLine(_x, _y));
    }

    private void BuildUpgrade()
    {
        _steps.Clear(); _next = 0; _blocked = 0;
        _steps.AddRange(Upgrade(_x, _y));
    }

    /// <summary>Pick a random site where every building of the plan fits right now. False if a few tries found none.</summary>
    private bool ChooseSite(World w)
    {
        int reach = _gummies ? 22 : 16;               // tiles the plan needs to the right of the site
        if (w.Width < reach + 4 || w.Height < 8) return false;
        for (int attempt = 0; attempt < 24; attempt++)
        {
            int x = 2 + Rand(w.Width - reach), y = Rand(w.Height - 4);
            if (!SiteIsFree(w, x, y)) continue;
            _x = x; _y = y;
            return true;
        }
        return false;
    }

    private bool SiteIsFree(World w, int x, int y)
    {
        foreach (Step s in FirstLine(x, y))
            if (!w.CanPlace(s.Type, s.X, s.Y, s.Rot)) return false;
        if (_kit.CanProcess)
            foreach (Step s in Upgrade(x, y))
                if (s.Op == Op.Place && s.Type != _kit.Dryer && !w.CanPlace(s.Type, s.X, s.Y, s.Rot)) return false;   // the dryer takes the corner dealer's tiles
        if (_gummies)
            foreach (Step s in Gummy(x, y))
                if (s.Op == Op.Place && !w.CanPlace(s.Type, s.X, s.Y, s.Rot)) return false;
        return true;
    }

    // ---- money ---------------------------------------------------------------------------------------------

    private long UpgradeCost(World w)
    {
        long cost = 0;
        foreach (Step s in Upgrade(_x, _y))
            if (w.TryGetDef(s.Type, out var def)) cost += s.Op == Op.Place ? def.Cost : -def.Cost;   // removing the corner dealer refunds it
        return cost;
    }

    /// <summary>What the conversion takes from the wallet: the unlock and the new buildings, less the refund for the three it removes.</summary>
    private long GummyCost(World w, int me)
    {
        long cost = 0;
        foreach (Step s in Gummy(_x, _y))
        {
            if (s.Op == Op.Unlock) { if (w.TryGetUnlock(s.Type, out var unlock) && !w.IsUnlocked(me, s.Type)) cost += unlock.Cost; }
            else if (w.TryGetDef(s.Type, out var def)) cost += s.Op == Op.Place ? def.Cost : s.Op == Op.Remove ? -def.Cost : 0;
        }
        return cost;
    }

    /// <summary>Seed money for one planting of a whole plot, so the upgrade never leaves the farm unable to replant.</summary>
    private long SeedReserve(World w)
        => w.TryGetDef(_kit.Plot, out var plot) ? (long)plot.Crop.SeedCost * Cells : 0;
}
