using System;
using System.IO;

namespace Reorg.Sim;

/// <summary>
/// Unlocks (M2 spec step 2). A player buys an unlock once with the Unlock command and from then on may place the buildings and select
/// the recipes that name it. Ownership is per account (so it follows the wallet), is part of the economy hash and of saves,
/// and is checked by the simulation itself: a client that sends a command for something locked just has it dropped.
/// </summary>
public sealed partial class World
{
    /// <summary>Unlock ids run 1 to 31 so one account's set fits in a 32-bit mask.</summary>
    public const int MaxUnlocks = 31;

    private readonly UnlockDef[] _unlockDefs;                         // slot 0 is "none"
    private readonly uint[] _unlocked = new uint[Avatars.MaxPlayers]; // bit n set = unlock n owned, indexed by account

    /// <summary>How many unlocks this world's content defines.</summary>
    public int UnlockCount => _unlockDefs.Length > 1 ? _unlockDefs.Length - 1 : 0;

    public bool TryGetUnlock(int unlockId, out UnlockDef def)
    {
        if (unlockId > 0 && unlockId < _unlockDefs.Length && _unlockDefs[unlockId].Id == unlockId) { def = _unlockDefs[unlockId]; return true; }
        def = default;
        return false;
    }

    /// <summary>True when the player may use things that need this unlock. Unlock 0 is "needs nothing".</summary>
    public bool IsUnlocked(int player, int unlockId)
    {
        if (unlockId == 0) return true;
        if (unlockId < 0 || unlockId > MaxUnlocks || (uint)player >= (uint)Avatars.MaxPlayers) return false;
        return ((_unlocked[AccountOf(player)] >> unlockId) & 1u) != 0;
    }

    private bool DoUnlock(in Command c)
    {
        if (!TryGetUnlock(c.P0, out UnlockDef def)) return false;
        int account = AccountOf(c.Player);
        if (((_unlocked[account] >> c.P0) & 1u) != 0) return false;   // already owned: nothing to charge
        if (!TryCharge(account, def.Cost)) return false;
        _unlocked[account] |= 1u << c.P0;
        return true;
    }

    // Every def that names an unlock must name one that exists, and a building's starting recipe must not need more than the building does.
    private void CheckUnlocks(BuildingDef[] defs, RecipeDef[]? recipes)
    {
        if (_unlockDefs.Length > MaxUnlocks + 1) throw new ArgumentException("at most " + MaxUnlocks + " unlocks");
        for (int i = 1; i < _unlockDefs.Length; i++)
            if (_unlockDefs[i].Id != i) throw new ArgumentException("unlock " + i + " has the wrong id");
        foreach (var d in defs)
            if (d.Unlock != 0 && d.Unlock >= _unlockDefs.Length) throw new ArgumentException("building " + d.Id + " needs an unlock that does not exist");
        if (recipes != null)
            foreach (var r in recipes)
                if (r.Unlock != 0 && r.Unlock >= _unlockDefs.Length) throw new ArgumentException("recipe " + r.Id + " needs an unlock that does not exist");
    }

    private void WriteUnlocks(CanonSink s)
    {
        for (int i = 0; i < _unlocked.Length; i++) s.WriteU32(_unlocked[i]);
    }

    private void ReadUnlocks(CanonReader r)
    {
        uint valid = 0;
        for (int i = 1; i <= UnlockCount; i++) valid |= 1u << i;
        for (int i = 0; i < _unlocked.Length; i++)
        {
            uint mask = r.ReadU32();
            if ((mask & ~valid) != 0) throw new InvalidDataException("snapshot owns an unlock that does not exist");
            _unlocked[i] = mask;
        }
    }
}
