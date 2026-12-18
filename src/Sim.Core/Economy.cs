using System.IO;

namespace Reorg.Sim;

/// <summary>
/// Money (M1 spec, step 1). Whole cents in a signed 64-bit integer, one wallet per account, no floats anywhere.
/// In M1 an account is a player slot (personal wallets). The later host setting for a shared team treasury only changes
/// <see cref="AccountOf"/>, so every rule below (charge, refund, starting cash) stays the same.
/// </summary>
public sealed partial class World
{
    /// <summary>Share of a building's cost returned to the player who placed it when it is demolished, in percent.</summary>
    public const int RefundPercent = 100;

    /// <summary>Balances are capped here so arithmetic can never overflow, even on corrupt data.</summary>
    public const long MaxBalance = 1_000_000_000_000_000L;

    private readonly long[] _wallet = new long[Avatars.MaxPlayers];
    private readonly bool[] _funded = new bool[Avatars.MaxPlayers]; // starting cash is paid once per wallet, not on every rejoin

    /// <summary>The wallet a player's money goes through. Personal wallets: the player's own slot.</summary>
    public int AccountOf(int player) => player;

    /// <summary>Cents in the wallet this player uses.</summary>
    public long Balance(int player) => _wallet[AccountOf(player)];

    // Takes the money or changes nothing. Free things (cost 0) always succeed.
    private bool TryCharge(int account, int cents)
    {
        if (cents <= 0) return true;
        if (_wallet[account] < cents) return false;
        _wallet[account] -= cents;
        return true;
    }

    private void Credit(int account, long cents)
    {
        if (cents <= 0) return;
        long v = _wallet[account] + cents;
        _wallet[account] = v > MaxBalance ? MaxBalance : v;
    }

    private void GrantStartingCash(int player, int cents)
    {
        int account = AccountOf(player);
        if (_funded[account]) return;
        _funded[account] = true;
        Credit(account, cents);
    }

    // The refund goes to whoever placed the building, not to whoever demolishes it.
    private void RefundOwner(int owner, int cost)
    {
        if (owner >= Avatars.MaxPlayers || cost <= 0) return;
        Credit(AccountOf(owner), (long)cost * RefundPercent / 100);
    }

    private void WriteEconomy(CanonSink s)
    {
        for (int i = 0; i < _wallet.Length; i++) { s.WriteI64(_wallet[i]); s.WriteBool(_funded[i]); }
        WriteUnlocks(s);
        WriteMarket(s);
    }

    private void ReadEconomy(CanonReader r)
    {
        for (int i = 0; i < _wallet.Length; i++)
        {
            long v = r.ReadI64();
            if (v < 0 || v > MaxBalance) throw new InvalidDataException("wallet balance out of range");
            _wallet[i] = v;
            _funded[i] = r.ReadBool();
        }
        ReadUnlocks(r);
        ReadMarket(r);
    }
}
