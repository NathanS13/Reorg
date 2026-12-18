namespace Reorg.Sim;

// Testing helpers. A server only forwards a Cheat command when its options allow cheats (ServerOptions.AllowCheats, off by default),
// so a normal game never sees one. The simulation itself treats it like any other command, which keeps replays and every peer in step.
public sealed partial class World
{
    /// <summary>Cheat kinds (P0 of a Cheat command).</summary>
    public const int CheatCash = 1;        // P1 = cents to add to the player's wallet, 1 to MaxCheatCash
    public const int CheatUnlockAll = 2;   // every unlock, free

    public const int CheatGive = 3;        // P1 = item type (one a dealer buys), P2 = quality 1 to 5, P3 = count; goes on the avatar's carry stack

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
            case CheatGive:
            {
                int p = c.Player, type = c.P1, quality = c.P2, count = c.P3;
                if (!HasMarket(type) || quality < Item.MinQuality || quality > Item.MaxQuality || count < 1 || count > Avatars.MaxCarry) return false;
                int item = Item.Make(type, quality);
                int have = Avatars.CarryCount[p];
                if (have > 0 && Avatars.CarryItem[p] != item) return false;   // hands are full of something else
                int total = have + count > Avatars.MaxCarry ? Avatars.MaxCarry : have + count;
                Avatars.CarryItem[p] = item;
                Avatars.CarryCount[p] = (byte)total;
                return true;
            }
            default: return false;
        }
    }
}
