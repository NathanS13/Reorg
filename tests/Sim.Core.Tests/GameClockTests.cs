using System;
using Reorg.Sim;
using Xunit;

namespace Reorg.Sim.Tests;

public class GameClockTests
{
    private static readonly BuildingDef[] Defs = { default, new BuildingDef(1, 1, 1, true) };

    private static World NewWorld() => new(1, 1, 5, Defs);

    private static void Run(World w, int ticks)
    {
        for (int i = 0; i < ticks; i++) w.Step(ReadOnlySpan<Command>.Empty);
    }

    [Fact]
    public void ADayHasAWholeNumberOfHours()
    {
        Assert.Equal(12_000, GameClock.TicksPerDay);
        Assert.Equal(0, GameClock.TicksPerDay % GameClock.HoursPerDay);
        Assert.Equal(500, GameClock.TicksPerHour);
    }

    [Fact]
    public void ANewWorldStartsAtTheBeginningOfDayZero()
    {
        var w = NewWorld();
        Assert.Equal(0u, w.Day);
        Assert.Equal(0, w.TickOfDay);
        Assert.Equal(0, w.Hour);
        Assert.Equal(0, w.Minute);
        Assert.True(GameClock.IsDayStart(w.Tick));
    }

    [Fact]
    public void TheDayTurnsOverOnTheTwelveThousandthTick()
    {
        var w = NewWorld();
        Run(w, GameClock.TicksPerDay - 1);
        Assert.Equal(0u, w.Day);
        Assert.Equal(GameClock.TicksPerDay - 1, w.TickOfDay);
        Assert.Equal(23, w.Hour);
        Assert.Equal(59, w.Minute);
        Assert.False(GameClock.IsDayStart(w.Tick));

        Run(w, 1);
        Assert.Equal(1u, w.Day);
        Assert.Equal(0, w.TickOfDay);
        Assert.Equal(0, w.Hour);
        Assert.True(GameClock.IsDayStart(w.Tick));

        Run(w, GameClock.TicksPerDay);
        Assert.Equal(2u, w.Day);
    }

    [Fact]
    public void HoursAndMinutesFollowTheTicks()
    {
        Assert.Equal(0, GameClock.HourOf(499));
        Assert.Equal(1, GameClock.HourOf(500));
        Assert.Equal(30, GameClock.MinuteOf(250));
        Assert.Equal(1, GameClock.HourOf(GameClock.TicksPerDay + 500));   // the second day restarts the hours
        Assert.Equal(0, GameClock.MinuteOf(GameClock.TicksPerDay + 500));
        Assert.True(GameClock.IsHourStart(1000));
        Assert.False(GameClock.IsHourStart(1001));
        Assert.True(GameClock.IsHourStart(GameClock.TicksPerDay));        // a day start is an hour start
    }

    [Fact]
    public void EveryTickMapsToAValidTimeAndTheMinuteNeverGoesBackwardsWithinAnHour()
    {
        int lastMinute = -1;
        for (uint t = 0; t < GameClock.TicksPerDay * 2u; t++)
        {
            int hour = GameClock.HourOf(t), minute = GameClock.MinuteOf(t);
            Assert.InRange(hour, 0, GameClock.HoursPerDay - 1);
            Assert.InRange(minute, 0, GameClock.MinutesPerHour - 1);
            if (GameClock.IsHourStart(t)) { Assert.Equal(0, minute); lastMinute = 0; }
            else { Assert.True(minute >= lastMinute); lastMinute = minute; }
        }
    }

    [Fact]
    public void TheDayIsTheSameAfterSaveAndLoad()
    {
        var w = NewWorld();
        Run(w, GameClock.TicksPerDay * 2 + 4321);   // saved part way through day 2

        World loaded = World.ReadSnapshot(w.SnapshotBytes(), Defs);
        Assert.Equal(2u, loaded.Day);
        Assert.Equal(w.Day, loaded.Day);
        Assert.Equal(w.TickOfDay, loaded.TickOfDay);
        Assert.Equal(w.ComputeHash(), loaded.ComputeHash());

        // Carry on across two more day boundaries: both worlds must agree at every day start.
        for (int i = 0; i < GameClock.TicksPerDay * 2; i++)
        {
            w.Step(ReadOnlySpan<Command>.Empty);
            loaded.Step(ReadOnlySpan<Command>.Empty);
            if (GameClock.IsDayStart(w.Tick))
            {
                Assert.Equal(w.Day, loaded.Day);
                Assert.Equal(w.ComputeHash(), loaded.ComputeHash());
            }
        }
        Assert.Equal(4u, loaded.Day);
    }
}
