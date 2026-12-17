namespace Reorg.Sim;

/// <summary>
/// Game time. A game day is a fixed number of ticks, so the clock is the tick counter and nothing else:
/// there is no separate clock state to save, hash or keep in step, and a loaded or joining world cannot disagree
/// about the day because it cannot disagree about the tick.
///
/// Systems that do daily or hourly work run it inside <see cref="World.Step"/>, where <see cref="World.Tick"/>
/// is the tick being simulated (it is bumped last). For example: <c>if (GameClock.IsDayStart(Tick)) RecoverMarkets();</c>
///
/// Days count from 0 in the simulation. A HUD shows <c>Day + 1</c>.
/// </summary>
public static class GameClock
{
    public const int HoursPerDay = 24;
    public const int MinutesPerHour = 60;

    /// <summary>12,000 ticks, about 3.3 real minutes at 60 ticks a second. Revisit when tuning (docs/M1-DECISIONS.md).</summary>
    public const int TicksPerDay = 12_000;

    /// <summary>500 ticks. TicksPerDay must divide evenly by HoursPerDay (a unit test checks it).</summary>
    public const int TicksPerHour = TicksPerDay / HoursPerDay;

    public static uint DayOf(uint tick) => tick / TicksPerDay;
    public static int TickOfDay(uint tick) => (int)(tick % TicksPerDay);
    public static int HourOf(uint tick) => TickOfDay(tick) / TicksPerHour;
    public static int MinuteOf(uint tick) => TickOfDay(tick) % TicksPerHour * MinutesPerHour / TicksPerHour;

    /// <summary>True on the first tick of each game day (tick 0, 12,000, 24,000, ...).</summary>
    public static bool IsDayStart(uint tick) => tick % TicksPerDay == 0;

    /// <summary>True on the first tick of each game hour. A day start is also an hour start.</summary>
    public static bool IsHourStart(uint tick) => tick % TicksPerHour == 0;
}

public sealed partial class World
{
    /// <summary>Game day of the tick about to be simulated, counted from 0.</summary>
    public uint Day => GameClock.DayOf(Tick);

    /// <summary>Ticks since the day began, 0 to <see cref="GameClock.TicksPerDay"/> minus 1.</summary>
    public int TickOfDay => GameClock.TickOfDay(Tick);

    /// <summary>Hour of the game day, 0 to 23.</summary>
    public int Hour => GameClock.HourOf(Tick);

    /// <summary>Minute of the game hour, 0 to 59.</summary>
    public int Minute => GameClock.MinuteOf(Tick);
}
