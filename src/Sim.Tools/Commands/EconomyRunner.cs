using System;
using System.Collections.Generic;
using System.IO;
using Reorg.Content;
using Reorg.Net;
using Reorg.Sim;

namespace Reorg.Tools.Commands;

internal sealed class EconomySettings
{
    public int Minutes = 40;
    /// <summary>How many <see cref="FarmBot"/> players start together. One gives a clean timeline of a single farm.</summary>
    public int Bots = 1;
    /// <summary>Cents each wallet starts with, or null to use the content file's <c>startingCash</c>.</summary>
    public int? StartingCash;
    public int Latency = 2, Jitter = 2;
    public ulong Seed = 1;
    /// <summary>The bots buy the gummy unlock once they can afford it and turn their chain into the gummy line (M2).</summary>
    public bool Gummies;
    public TextWriter Out = Console.Out;
}

internal sealed class EconomyResult
{
    public readonly List<string> Failures = new();
    public bool Passed => Failures.Count == 0;
    /// <summary>First tick at which: any market paid, a game day ended with an operating profit, a flower bag was sold, every farm bot had finished building.</summary>
    public long FirstSaleTick = -1, FirstProfitTick = -1, FirstBagTick = -1, DoneTick = -1;
    public long Revenue, Wallets;
    public int Days, OperatingDays, ProfitableOperatingDays;
    /// <summary>Average cents the wallets gained per game day over the last <see cref="EconomyRunner.SteadyDays"/> days, once the chain stands.</summary>
    public long SteadyProfitPerDay;
    /// <summary>Did any avatar ever hold an item? (The farm bots never use their hands, so this must stay false.)</summary>
    public bool Carried;
    /// <summary>The fresh flower market's lowest demand (basis points) and the highest it reached again after that: a price that fell and came back.</summary>
    public int FlowerMinDemand = 10_000, FlowerRecoveredTo = 10_000;
    public int BagMinDemand = 10_000;
    /// <summary>With gummy bots: the tick the first bot owned the unlock, and what the gummy market paid in all.</summary>
    public long UnlockTick = -1, GummyPaid;
}

/// <summary>
/// The M1 economy timeline (spec criterion 1 and the step 12 tuning targets): farm bots start from the content's starting cash and build
/// the whole chain by themselves, on a virtual clock, with nobody carrying anything. Every game day is one row: wallets, what the markets
/// paid, the change in the wallets, how many buildings stand. A day with no construction and a positive change is an operating profit:
/// what the farm earned that day after paying for its own seeds.
/// </summary>
internal static class EconomyRunner
{
    private const int SampleEvery = 60;                               // ticks, one simulated second
    /// <summary>A crop cycle is about a day and a half, so single days swing between a harvest and none: profit is judged over this many days together.</summary>
    public const int SteadyDays = 6;
    public const long FirstSaleLimit = 10 * 3600L;                    // ticks: 10 minutes
    public const long FirstProfitLimit = 12 * 3600L;                  // "about 10 minutes", with a little room
    public const long FullChainLimit = 30 * 3600L;

    public static EconomyResult Run(ContentData content, EconomySettings cfg)
    {
        var result = new EconomyResult();
        TextWriter output = cfg.Out;
        BotKit kit = Common.KitFor(content);
        if (!kit.CanProcess) { result.Failures.Add("the content lacks part of the farm chain (plot, well, sprinkler, planter, harvester, dryer, trimmer, packager, dealers)"); return result; }
        int fresh = Array.IndexOf(content.ItemNames, "fresh_flower");
        int bag = Array.IndexOf(content.ItemNames, "flower_bag");
        if (fresh <= 0 || bag <= 0) { result.Failures.Add("the content has no fresh_flower and flower_bag items"); return result; }

        int cash = cfg.StartingCash ?? content.StartingCash;
        var options = new ServerOptions
        {
            ChunksX = 2, ChunksY = 2, Seed = cfg.Seed,
            Defs = content.Buildings, Recipes = content.Recipes, Unlocks = content.Unlocks, ContentHash = content.Hash,
            InputDelay = 4, MaxPlayers = Avatars.MaxPlayers, StartingCash = cash,
            Log = _ => { },
        };
        long total = cfg.Minutes * 3600L;
        output.WriteLine($"economy: {cfg.Bots} farm bot(s) starting with {Common.Money(cash)} each, {cfg.Minutes} simulated minutes, game day = {GameClock.TicksPerDay} ticks ({GameClock.TicksPerDay / 3600.0:F1} minutes)");

        using var session = new SimulatedSession(options, cfg.Latency, cfg.Jitter, cfg.Seed);
        var bots = new List<(SimClient Client, FarmBot Bot)>();
        for (int i = 0; i < cfg.Bots; i++)
        {
            var bot = new FarmBot(cfg.Seed * 1000 + (ulong)i + 1, kit, cfg.Gummies);
            bots.Add((session.AddClient("farm" + i, bot), bot));
        }

        long dayWallets = 0, dayRevenue = 0;
        int prevBuildings = 0;
        bool dayBuilt = false;
        uint lastSample = uint.MaxValue;
        var profits = new List<(long Change, bool Operating)>();
        output.WriteLine("  day |   time | wallets      | paid by markets | change       | buildings | what");

        for (long t = 0; t < total && !session.Server.Halted; t++)
        {
            session.Step();
            World w = session.Server.World;
            uint tick = w.Tick;
            if (tick % SampleEvery != 0 || tick == lastSample) continue;
            lastSample = tick;

            long revenue = w.MarketRevenue();
            long wallets = 0;
            bool allDone = true;
            foreach (var (client, bot) in bots)
            {
                int slot = client.Client.Slot;
                if (slot >= 0)
                {
                    wallets += w.Balance(slot);
                    if (w.Avatars.CarryCount[slot] != 0) result.Carried = true;
                }
                if (bot.Stage != FarmStage.Done) allDone = false;
            }
            int buildings = w.Entities.AliveCount;
            if (buildings != prevBuildings) dayBuilt = true;
            prevBuildings = buildings;

            if (result.FirstSaleTick < 0 && revenue > 0) result.FirstSaleTick = tick;
            if (result.FirstBagTick < 0 && w.MarketPaid(0, bag) > 0) result.FirstBagTick = tick;
            if (result.DoneTick < 0 && allDone) result.DoneTick = tick;
            if (cfg.Gummies && result.UnlockTick < 0 && kit.GummyUnlock != 0)
                foreach (var (client, _) in bots) if (client.Client.Slot >= 0 && w.IsUnlocked(client.Client.Slot, kit.GummyUnlock)) result.UnlockTick = tick;

            int demand = w.MarketDemand(0, fresh);
            if (demand < result.FlowerMinDemand) { result.FlowerMinDemand = demand; result.FlowerRecoveredTo = demand; }
            else if (demand > result.FlowerRecoveredTo) result.FlowerRecoveredTo = demand;
            result.BagMinDemand = Math.Min(result.BagMinDemand, w.MarketDemand(0, bag));

            if (tick == 0 || tick % GameClock.TicksPerDay != 0) continue;

            // a game day just ended
            long change = wallets - dayWallets, paid = revenue - dayRevenue;
            bool operating = !dayBuilt;
            profits.Add((change, operating));
            if (operating)
            {
                result.OperatingDays++;
                if (change > 0)
                {
                    result.ProfitableOperatingDays++;
                    if (result.FirstProfitTick < 0) result.FirstProfitTick = tick;
                }
            }
            string stages = string.Join("/", bots.ConvertAll(b => b.Bot.Stage.ToString()));
            output.WriteLine($"  {tick / GameClock.TicksPerDay,3} | {Common.SimTime(tick),6} | {Common.Money(wallets),12} | {Common.Money(paid),15} | {Common.Money(change),12} | {buildings,9} | {(operating ? "operating" : "building")} ({stages})");
            dayWallets = wallets; dayRevenue = revenue; dayBuilt = false;
        }

        World end = session.Server.World;
        result.Revenue = end.MarketRevenue();
        foreach (var (client, _) in bots) if (client.Client.Slot >= 0) result.Wallets += end.Balance(client.Client.Slot);
        result.Days = profits.Count;
        int pack = Array.IndexOf(content.ItemNames, "gummy_pack");
        if (pack > 0) result.GummyPaid = end.MarketPaid(0, pack);

        if (session.Server.Halted) result.Failures.Add("the server halted: " + session.Server.HaltReason);
        string? disagreement = session.FindHashDisagreement();
        if (disagreement != null) result.Failures.Add("clients reported different hashes: " + disagreement);
        if (result.Carried) result.Failures.Add("an avatar picked something up: the chain was meant to run with no hand-carrying");

        if (result.FirstSaleTick < 0) result.Failures.Add("nothing was sold in " + cfg.Minutes + " minutes");
        else if (result.FirstSaleTick > FirstSaleLimit) result.Failures.Add("the first sale came at " + Common.SimTime(result.FirstSaleTick) + ", later than 10:00");
        if (result.FirstProfitTick < 0) result.Failures.Add("no game day ended with an operating profit");
        else if (result.FirstProfitTick > FirstProfitLimit) result.Failures.Add("the first operating profit came at " + Common.SimTime(result.FirstProfitTick) + ", later than 12:00");
        if (result.FirstBagTick < 0) result.Failures.Add("no flower bag was ever sold, so the full chain never ran");
        else if (result.FirstBagTick > FullChainLimit) result.Failures.Add("the first bag was sold at " + Common.SimTime(result.FirstBagTick) + ", later than 30:00");
        if (result.DoneTick < 0) result.Failures.Add("a farm bot never finished building the chain (see the stage column)");

        // the last SteadyDays whole days must all be operating days, and together they must earn a profit
        int n = profits.Count;
        if (n < SteadyDays + 3) result.Failures.Add("only " + n + " game days were played; run at least " + ((SteadyDays + 3) * GameClock.TicksPerDay / 3600 + 1) + " minutes to judge the daily profit");
        else
        {
            long sum = 0;
            bool allOperating = true;
            for (int i = n - SteadyDays; i < n; i++) { sum += profits[i].Change; allOperating &= profits[i].Operating; }
            result.SteadyProfitPerDay = sum / SteadyDays;
            if (!allOperating) result.Failures.Add("the farm was still building during the last " + SteadyDays + " game days");
            if (sum <= 0) result.Failures.Add("the last " + SteadyDays + " game days together lost money (" + Common.Money(sum) + ")");
        }

        if (result.FlowerMinDemand > 9_500) result.Failures.Add("the fresh flower price never fell below 95%: nothing was sold in volume");
        else if (result.FlowerRecoveredTo - result.FlowerMinDemand < 500) result.Failures.Add("the fresh flower price fell to " + result.FlowerMinDemand / 100 + "% and did not come back");

        output.WriteLine($"  first sale {Common.SimTime(Math.Max(0, result.FirstSaleTick))}, first operating profit {(result.FirstProfitTick < 0 ? "never" : Common.SimTime(result.FirstProfitTick))}, first bag sold {(result.FirstBagTick < 0 ? "never" : Common.SimTime(result.FirstBagTick))}, all farm bots done {(result.DoneTick < 0 ? "never" : Common.SimTime(result.DoneTick))}");
        if (cfg.Gummies) output.WriteLine($"  gummy unlock bought {(result.UnlockTick < 0 ? "never" : Common.SimTime(result.UnlockTick))}; the gummy market paid {Common.Money(result.GummyPaid)} in all");
        output.WriteLine($"  steady profit over the last {SteadyDays} game days: {Common.Money(result.SteadyProfitPerDay)} a day");
        output.WriteLine($"  markets paid {Common.Money(result.Revenue)} in all; wallets end at {Common.Money(result.Wallets)}; fresh flower demand fell to {result.FlowerMinDemand / 100}% and came back to {result.FlowerRecoveredTo / 100}%, bag demand fell to {result.BagMinDemand / 100}%");
        return result;
    }
}
