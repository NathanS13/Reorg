using System;
using System.Collections.Generic;
using Reorg.Sim;

namespace Reorg.Net;

/// <summary>Building ids a bot needs. Net.Lockstep does not read content files, so the host fills this in.</summary>
public sealed class BotKit
{
    public ushort Belt, Source, Sink, Splitter, Processor;
    public ushort DefaultRecipe = 1;

    // the farm line (M1): zero means the content has no such building
    public ushort Plot, Well, Sprinkler, Planter, Harvester;
    public ushort Dryer, Trimmer, Packager, CornerDealer, FlowerDealer;

    // the gummy line (M2): the unlock that opens it, its buildings and the packager's gummy recipe
    public byte GummyUnlock;
    public ushort Grinder, Mixer, MoldLine, SweetSupplier, GelSupplier, GummyDealer, PackGummies;

    /// <summary>Does the content have everything a <see cref="FarmBot"/> needs for its first line (grow, harvest, sell)?</summary>
    public bool CanFarm => Belt != 0 && Plot != 0 && Well != 0 && Sprinkler != 0 && Planter != 0 && Harvester != 0 && CornerDealer != 0;

    /// <summary>Can it also upgrade to the dry, trim, bag and sell chain?</summary>
    public bool CanProcess => CanFarm && Dryer != 0 && Trimmer != 0 && Packager != 0 && FlowerDealer != 0;

    /// <summary>Can it also turn that chain into the gummy line (buy the unlock, swap the trimmer and bagging for grinder, mixer, mold line and a gummy dealer)?</summary>
    public bool CanGummy => CanProcess && GummyUnlock != 0 && Grinder != 0 && Mixer != 0 && MoldLine != 0 && SweetSupplier != 0 && GelSupplier != 0 && GummyDealer != 0 && PackGummies != 0;
}

/// <summary>Something that plays by submitting commands through a client, once per tick.</summary>
public interface IBot
{
    ulong Seed { get; }
    int Submitted { get; }
    void Think(LockstepClient client);
}

/// <summary>
/// A bot player (M0 spec section 8): issues random but mostly valid commands from its own seeded RNG, which is separate from the
/// simulation's. Running several of them against a server is the main desync detector. The seed is logged by the tools, so any
/// failure can be reproduced.
/// </summary>
public sealed class BotPlayer : IBot
{
    private readonly BotKit _kit;
    private Pcg32 _rng; // mutable struct: keep this field non-readonly
    private readonly Queue<(CommandType Type, int P0, int P1, int P2, int P3)> _plan = new();

    public ulong Seed { get; }
    public int Submitted { get; private set; }

    public BotPlayer(ulong seed, BotKit kit)
    {
        Seed = seed;
        _kit = kit;
        _rng = Pcg32.Create(seed, 4242);
    }

    /// <summary>Call once per tick. Issues at most one command, on average about ten a second.</summary>
    public void Think(LockstepClient client)
    {
        if (!client.IsLive || !client.IsJoined) return;
        if (_plan.Count == 0)
        {
            if (_rng.NextBounded(6) != 0) return;
            MakePlan(client.World!);
        }
        if (_plan.Count == 0) return;
        var c = _plan.Dequeue();
        if (client.Submit(c.Type, c.P0, c.P1, c.P2, c.P3)) Submitted++;
    }

    private int Rand(int bound) => (int)_rng.NextBounded((uint)bound);

    private void MakePlan(World w)
    {
        int roll = Rand(100);
        if (roll < 35) PlanFactory(w);
        else if (roll < 60) PlanSinglePlacement(w);
        else if (roll < 73) PlanOnRandomBuilding(w, CommandType.RemoveBuilding);
        else if (roll < 83) PlanOnRandomBuilding(w, CommandType.RotateBuilding);
        else if (roll < 90) PlanOnRandomBuilding(w, CommandType.ConfigureMachine);
        else if (roll < 96) _plan.Enqueue((CommandType.MoveAvatar, Rand(3) - 1, Rand(3) - 1, 0, 0));
        else PlanJunk(w);
    }

    // source -> processor -> three belts -> sink, flowing in the +x direction
    private void PlanFactory(World w)
    {
        if (w.Width < 12 || w.Height < 6) return;
        int x = 1 + Rand(w.Width - 9), y = 1 + Rand(w.Height - 3);
        _plan.Enqueue((CommandType.PlaceBuilding, _kit.Source, x, y, 0));
        _plan.Enqueue((CommandType.PlaceBuilding, _kit.Processor, x + 1, y, 0));
        for (int i = 3; i <= 5; i++) _plan.Enqueue((CommandType.PlaceBuilding, _kit.Belt, x + i, y, 0));
        _plan.Enqueue((CommandType.PlaceBuilding, _kit.Sink, x + 6, y, 0));
    }

    private void PlanSinglePlacement(World w)
    {
        ushort[] types = { _kit.Belt, _kit.Belt, _kit.Belt, _kit.Source, _kit.Sink, _kit.Splitter, _kit.Processor };
        ushort type = types[Rand(types.Length)];
        int x = Rand(w.Width), y = Rand(w.Height), rot = Rand(4);
        if (w.CanPlace(type, x, y, rot)) _plan.Enqueue((CommandType.PlaceBuilding, type, x, y, rot));
    }

    private void PlanOnRandomBuilding(World w, CommandType type)
    {
        int hw = w.Entities.HighWater;
        if (hw == 0) return;
        int i = Rand(hw);
        if (!w.Entities.IsAlive(i)) return;
        EntityId id = w.Entities.IdOf(i);
        switch (type)
        {
            case CommandType.RemoveBuilding: _plan.Enqueue((type, id.Index, id.Generation, 0, 0)); break;
            case CommandType.RotateBuilding: _plan.Enqueue((type, id.Index, id.Generation, Rand(4), 0)); break;
            default: _plan.Enqueue((type, id.Index, id.Generation, _kit.DefaultRecipe, 0)); break;
        }
    }

    // Commands that must be dropped identically on every machine: unknown building, far outside the world, stale ids.
    private void PlanJunk(World w)
    {
        switch (Rand(4))
        {
            case 0: _plan.Enqueue((CommandType.PlaceBuilding, 999, Rand(w.Width), Rand(w.Height), 0)); break;
            case 1: _plan.Enqueue((CommandType.PlaceBuilding, _kit.Belt, int.MaxValue - Rand(3), -Rand(5), 0)); break;
            case 2: _plan.Enqueue((CommandType.RemoveBuilding, Rand(w.Entities.HighWater + 5), 0, 0, 0)); break;
            default: _plan.Enqueue((CommandType.ConfigureMachine, Rand(50), 1, 99, 0)); break;
        }
    }
}
