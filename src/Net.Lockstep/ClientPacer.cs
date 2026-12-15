
namespace Syndicate.Net;

/// <summary>
/// Turns real elapsed time into simulation steps for one <see cref="LockstepClient"/> (M0 spec section 9). Every host with a real
/// clock uses it: the Godot client, the bot tool. Each call runs the ticks that are due and, if the client has fallen behind, a
/// capped number of extra ticks to catch up. A tick whose batch has not arrived is a stall: the client waits and never guesses.
/// </summary>
public sealed class ClientPacer
{
    private FixedStep? _step;

    /// <summary>Most extra ticks run in one call while catching up.</summary>
    public int CatchUpCap { get; set; } = 64;

    /// <summary>Most due ticks run in one call. If more are due (the host hitched), the rest are dropped instead of spiralling.</summary>
    public int MaxDueTicks { get; set; } = 10;

    /// <summary>Ticks simulated by the most recent call, due plus catch-up.</summary>
    public int LastRan { get; private set; }

    /// <summary>How far into the next tick we are, 0 to 1, for interpolating motion on screen.</summary>
    public double Fraction => _step?.Fraction ?? 0;

    /// <summary>
    /// Read the network, then advance by <paramref name="seconds"/> of real time. Returns how many ticks were due
    /// (callers that issue commands once per tick, such as bots, do it that many times).
    /// </summary>
    public int Advance(LockstepClient client, double seconds)
    {
        LastRan = 0;
        client.Poll();
        if (!client.IsLive) return 0;

        _step ??= new FixedStep(client.TickRate);
        int due = _step.Advance(seconds, MaxDueTicks);
        for (int i = 0; i < due; i++)
            if (client.TryStep()) LastRan++;

        int extra = client.CatchUpTicks(CatchUpCap);
        for (int i = 0; i < extra; i++)
            if (client.TryStep(countStall: false)) LastRan++;
        return due;
    }
}
