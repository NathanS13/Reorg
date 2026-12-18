namespace Reorg.Sim;

// Testing helpers. A server only forwards a Cheat command when its options allow cheats (ServerOptions.AllowCheats, off by default),
// so a normal game never sees one. The simulation itself treats it like any other command, which keeps replays and every peer in step.
public sealed partial class World
{
    /// <summary>Cheat kinds (P0 of a Cheat command).</summary>
    public const int CheatCash = 1;        // P1 = cents to add to the player's wallet, 1 to MaxCheatCash
    public const int CheatUnlockAll = 2;   // every unlock, free

    public const int MaxCheatCash = 100_000_000;

    private bool DoCheat(in Command c)
    {
        if ((uint)c.Player >= (uint)Avatars.MaxPlayers) return false;
        int account = AccountOf(c.Player);
        switch (c.P0)
        {
            case CheatCash:
                if (c.P1 < 1 || c.P1 > MaxCheatCash) return false;
                Credit(account, c.P1);
                return true;
            case CheatUnlockAll:
            {
                uint all = 0;
                for (int i = 1; i <= UnlockCount; i++) all |= 1u << i;
                if ((_unlocked[account] | all) == _unlocked[account]) return false;
                _unlocked[account] |= all;
                return true;
            }
            default: return false;
        }
    }
}
