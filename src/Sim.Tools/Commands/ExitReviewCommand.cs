using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Reorg.Cli;
using Reorg.Content;
using Reorg.Net;
using Reorg.Sim;

namespace Reorg.Tools.Commands;

/// <summary>
/// Measures the M1 exit criteria (M1 spec section 1) in one run and prints PASS or FAIL for each. The soaks run on a virtual clock, so a
/// 60-minute session takes minutes. Two things stay manual: running the replay on a second operating system (criterion 2) and the playtest
/// with a person who has not seen the game (criterion 7).
/// </summary>
internal static class ExitReviewCommand
{
    private sealed class Check
    {
        public readonly int Number;
        public readonly string Name;
        public bool Passed;
        public string Detail = "not run";
        public Check(int number, string name) { Number = number; Name = name; }
    }

    /// <summary>Cents each bot of the recorded soak starts with, enough to buy the gummy unlock and convert the chain inside a 12-minute soak.</summary>
    private const int SoakCash = 150_000;

    private const int EconomyMinutes = 50; // the chain is up at about minute 21; the last six game days must all come after it

    public static int Run(Args a)
    {
        bool quick = a.Has("quick");
        int minutes = a.GetInt("minutes", quick ? 12 : 60, 2, 10_000);
        ulong seed = a.GetUlong("seed", 1);
        string? reportPath = a.Get("report");
        string replayPath = a.GetString("replay", Path.Combine("sessions", "exit-review.replay"));
        ContentData content = Common.LoadContent(a);
        a.RejectUnused();

        int joinAt = quick ? 8 : 10;
        if (joinAt >= minutes) joinAt = Math.Max(1, minutes / 2);

        var checks = new[]
        {
            new Check(1, "Automated chain: farm bots build plot, water, harvester, processors, packager and dealer from the starting cash and then earn a profit every game day, with no hand-carrying"),
            new Check(2, $"Determinism: a {minutes}-minute soak with three bots running the full economy (and buying the gummy unlock) has zero hash mismatches, and its recording replays to the identical final hash"),
            new Check(3, "Save and load: saving mid-growth with the market depressed, then continuing, gives the same hashes as an uninterrupted run, at two split points"),
            new Check(4, $"Join in progress: a player who joins at minute {joinAt} gets the wallets, prices, plants and day clock, and matches every hash afterwards"),
            new Check(5, "Speed: 20,000 belt items, 1,000 machines and 2,000 plants simulate within 8 ms per tick on the worst tick"),
            new Check(6, "Market behaviour: flooding drops the price and it recovers; the best simple selling loop is profitable but bounded"),
            new Check(7, "Regression (M0 criterion 6): four bots, two of them random, placing and removing at once never desync"),
            new Check(8, "M2 economy: a farm that buys the gummy unlock out-earns flower alone, and the unlock and conversion pay for themselves in bounded time"),
        };

        var total = Stopwatch.StartNew();
        Console.WriteLine($"M1 exit review, {minutes} simulated minutes per soak{(quick ? " (quick mode)" : "")}, content hash {content.Hash:X16}");
        Console.WriteLine();

        // ---- criterion 1: one farm bot, game day by game day ----
        Console.WriteLine($"[1] one farm bot for {EconomyMinutes} simulated minutes");
        EconomyResult eco = EconomyRunner.Run(content, new EconomySettings { Minutes = EconomyMinutes, Bots = 1, Seed = seed });
        checks[0].Passed = eco.Passed;
        checks[0].Detail = eco.Passed
            ? $"first sale {Common.SimTime(eco.FirstSaleTick)}, first operating profit {Common.SimTime(eco.FirstProfitTick)}, first bag sold {Common.SimTime(eco.FirstBagTick)}, {eco.ProfitableOperatingDays} of {eco.OperatingDays} operating days in profit, {Common.Money(eco.SteadyProfitPerDay)} a day over the last {EconomyRunner.SteadyDays} days, nothing carried by hand"
            : string.Join("; ", eco.Failures);
        Console.WriteLine();

        // ---- criteria 2 and 4: three farm bots plus a joiner, recorded ----
        Console.WriteLine("[2, 4] soak with three farm bots and a late joiner");
        var recording = new MemoryStream();
        SoakResult soakA = SoakRunner.Run(content, new SoakSettings { Minutes = minutes, Players = 3, JoinAtMinute = joinAt, Seed = seed, ReplayStream = recording, DiagDir = "diag", FarmBots = 3, Gummies = true, StartingCash = SoakCash });
        Console.WriteLine();

        // ---- criteria 2 and 3: use the recorded session ----
        Console.WriteLine("[2, 3] replay and save/load checks on the recorded session");
        var replayCheck = new Check(0, "replay");
        ReplayData? replay = null;
        try { replay = ReplayWriter.Read(recording.ToArray()); }
        catch (InvalidDataException e) { replayCheck.Detail = checks[2].Detail = "the recording is unreadable: " + e.Message; }
        if (replay != null)
        {
            CheckReplay(replayCheck, replay, content, soakA, replayPath, recording.ToArray());
            CheckSaveLoad(checks[2], replay, content);
        }
        bool economyRan = soakA.Revenue > 0;
        bool unlockSeen = soakA.GummyOwners > 0 || Common.KitFor(content).CanGummy == false;
        checks[1].Passed = soakA.Passed && economyRan && unlockSeen && replayCheck.Passed;
        checks[1].Detail = soakA.Passed
            ? $"{soakA.Ticks} ticks, {soakA.HashesChecked} hashes compared, no mismatch, the markets paid {Common.Money(soakA.Revenue)}"
              + (economyRan ? "" : " (NOTHING WAS SOLD: the economy did not run)")
              + $", {soakA.GummyOwners} players bought the gummy unlock" + (unlockSeen ? "" : " (NOBODY DID: the unlock state was not exercised)") + ". Replay: " + replayCheck.Detail
            : string.Join("; ", soakA.Failures);
        checks[3].Passed = soakA.Passed && soakA.JoinerHashes > 0 && soakA.RevenueAtJoin > 0;
        checks[3].Detail = soakA.Passed
            ? $"the joiner arrived when the markets had paid {Common.Money(soakA.RevenueAtJoin)} (wallets held {Common.Money(soakA.WalletsAtJoin)}) and reported {soakA.JoinerHashes} hashes, all equal to the others"
              + (soakA.RevenueAtJoin > 0 ? "" : " (the economy had not started yet, so this proves little: use a later join minute)")
            : "the soak failed, see criterion 2";
        Console.WriteLine();

        // ---- criterion 5: benchmark ----
        Console.WriteLine("[5] large-factory benchmark, with 2,000 plants");
        BenchResult bench = BenchRunner.Run(content, new BenchSettings());
        checks[4].Passed = bench.Passed;
        checks[4].Detail = bench.Passed
            ? $"worst tick {bench.WorstMs:F3} ms (average {bench.AvgMs:F3}, 99th percentile {bench.P99Ms:F3}) with {bench.BeltItems} belt items, {bench.Machines} machines and {bench.Plants} plants"
            : string.Join("; ", bench.Failures);
        Console.WriteLine();

        // ---- criterion 6: markets ----
        Console.WriteLine("[6] markets");
        CheckMarkets(checks[5], content, eco);
        Console.WriteLine();

        // ---- criterion 8 (M2): the gummy line against flower alone ----
        Console.WriteLine("[8] gummy line against flower alone");
        CheckGummyEconomy(checks[7], content, seed);
        Console.WriteLine();

        // ---- criterion 7: four bots, two of them random ----
        Console.WriteLine("[7] soak with four bots, two of them random");
        SoakResult soakB = SoakRunner.Run(content, new SoakSettings { Minutes = minutes, Players = 4, JoinAtMinute = 0, Seed = seed + 1000, DiagDir = "diag", FarmBots = 2 });
        checks[6].Passed = soakB.Passed;
        checks[6].Detail = soakB.Passed ? $"{soakB.Ticks} ticks, {soakB.HashesChecked} hashes compared, {soakB.Entities} buildings placed, no mismatch" : string.Join("; ", soakB.Failures);
        Console.WriteLine();

        // ---- summary ----
        Console.WriteLine("Exit criteria");
        Console.WriteLine("-------------");
        bool all = true;
        foreach (Check c in checks)
        {
            Console.WriteLine($"{c.Number}. {(c.Passed ? "PASS" : "FAIL")}  {c.Name}");
            Console.WriteLine("          " + c.Detail);
            all &= c.Passed;
        }
        Console.WriteLine();
        Console.WriteLine($"Finished in {total.Elapsed.TotalMinutes:F1} minutes. " + (all ? $"All {checks.Length} checks pass on this machine." : "Not all checks pass."));
        Console.WriteLine("Still manual: run the replay on a second machine or operating system and compare the final hash (criterion 2), repeat the mutation check on the new systems, and the playtest (M1 spec criterion 7): a person who has not seen the game goes from an empty lot to automated sales in 30 minutes with only the in-game hints.");

        if (reportPath != null)
        {
            string? dir = Path.GetDirectoryName(Path.GetFullPath(reportPath));
            if (dir != null) Directory.CreateDirectory(dir);
            File.WriteAllText(reportPath, BuildReport(checks, minutes, quick, content, total.Elapsed));
            Console.WriteLine("Report written to " + Path.GetFullPath(reportPath));
        }
        return all ? 0 : 2;
    }

    // The server's own recording, replayed from scratch, must end on the hash the live session ended on.
    private static void CheckReplay(Check check, ReplayData replay, ContentData content, SoakResult soak, string path, byte[] bytes)
    {
        ReplayResult r = ReplayRunner.Run(replay, content.Buildings, content.Recipes, out World _, unlocks: content.Unlocks);
        var problems = new List<string>();
        if (!replay.Complete) problems.Add("the recording has no end marker");
        if (!r.Ok) problems.Add($"a recorded hash did not match at tick {r.MismatchTick} ('{r.MismatchArea}')");
        if (r.EndTick != soak.ServerTick && soak.Passed) problems.Add($"the replay ends at tick {r.EndTick}, the live server at {soak.ServerTick}");
        if (soak.Passed && !r.FinalHash.Equals(soak.FinalHash)) problems.Add($"final hash {r.FinalHash} differs from the live session's {soak.FinalHash}");

        string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (dir != null) Directory.CreateDirectory(dir);
        File.WriteAllBytes(path, bytes);

        check.Passed = problems.Count == 0;
        check.Detail = check.Passed
            ? $"{r.HashesChecked} recorded hashes matched; final hash {r.FinalHash} at tick {r.EndTick}. Second machine: copy {path} there and run 'Sim.Tools replay {path}'; it must print the same final hash."
            : string.Join("; ", problems);
    }

    // What the economy looks like at one moment: plants still growing, the lowest market demand, all wallets.
    private static (int Growing, int MinDemand, long Wallets) Glimpse(World w, ContentData content)
    {
        int growing = 0;
        for (int y = 0; y < w.Height; y++)
            for (int x = 0; x < w.Width; x++)
            {
                PlantStage s = w.PlantAt(x, y);
                if (s == PlantStage.Seed || s == PlantStage.Growing) growing++;
            }
        int min = MarketDef.One;
        for (int item = 1; item < content.ItemNames.Length; item++)
            if (w.HasMarket(item)) min = Math.Min(min, w.MarketDemand(0, item));
        long wallets = 0;
        for (int p = 0; p < Avatars.MaxPlayers; p++) wallets += w.Balance(p);
        return (growing, min, wallets);
    }

    // Stop at a tick, save, load the save, carry on, and compare with a world that never stopped. The save must catch the economy mid-flight.
    private static void CheckSaveLoad(Check check, ReplayData replay, ContentData content)
    {
        ReplayHeader h = replay.Header;
        var expected = new Dictionary<uint, WorldHash>();
        var straight = new World(h.ChunksX, h.ChunksY, h.Seed, content.Buildings, content.Recipes, content.Unlocks);
        foreach (Command[] batch in replay.Batches)
        {
            straight.Step(batch);
            if (straight.Tick % 60 == 0) expected[straight.Tick] = straight.ComputeHash();
        }

        var details = new List<string>();
        var problems = new List<string>();
        bool anyDepressed = false;
        uint end = (uint)replay.Batches.Count;
        // Two save points, deliberately not on a hash tick.
        foreach (uint split in new[] { end / 3 + 7, end * 2 / 3 + 13 })
        {
            if (split >= end) continue;
            var world = new World(h.ChunksX, h.ChunksY, h.Seed, content.Buildings, content.Recipes, content.Unlocks);
            int i = 0;
            for (; i < replay.Batches.Count && world.Tick < split; i++) world.Step(replay.Batches[i]);
            var (growing, minDemand, wallets) = Glimpse(world, content);
            if (growing == 0) problems.Add($"nothing was growing at the save at tick {split}, so it did not test saving mid-growth");
            if (minDemand < MarketDef.One) anyDepressed = true;
            byte[] saved = world.SnapshotBytes();
            world = World.ReadSnapshot(saved, content.Buildings, content.Recipes, content.Unlocks);

            int compared = 0;
            for (; i < replay.Batches.Count; i++)
            {
                world.Step(replay.Batches[i]);
                if (world.Tick % 60 != 0) continue;
                compared++;
                if (!expected.TryGetValue(world.Tick, out WorldHash want) || !want.Equals(world.ComputeHash()))
                {
                    problems.Add($"after loading a save from tick {split}, the hash at tick {world.Tick} differs from the uninterrupted run");
                    break;
                }
            }
            if (problems.Count == 0 && !world.ComputeHash().Equals(straight.ComputeHash())) problems.Add($"the final hash after loading a save from tick {split} differs");
            details.Add($"save at tick {split} ({saved.Length} bytes, {growing} plants growing, lowest demand {minDemand / 100}%, wallets {Common.Money(wallets)}): {compared} later hashes matched");
        }
        if (details.Count > 0 && !anyDepressed) problems.Add("no market was depressed at either save point, so the saves did not test market state");

        check.Passed = problems.Count == 0 && details.Count > 0;
        check.Detail = check.Passed ? string.Join("; ", details) : (problems.Count > 0 ? string.Join("; ", problems) : "the recording was too short to test");
    }

    // ---- criterion 6 ----

    // M2 criterion 3: the same farm with and without the gummy unlock. Both run long enough that the last six game days are steady.
    private const int GummyEconomyMinutes = 150;
    private const double MaxPaybackDays = 15;

    private static void CheckGummyEconomy(Check check, ContentData content, ulong seed)
    {
        BotKit kit = Common.KitFor(content);
        if (!kit.CanGummy) { check.Passed = true; check.Detail = "this content has no gummy line to compare"; return; }
        EconomyResult flower = EconomyRunner.Run(content, new EconomySettings { Minutes = GummyEconomyMinutes, Bots = 1, Seed = seed, Out = TextWriter.Null });
        EconomyResult gummy = EconomyRunner.Run(content, new EconomySettings { Minutes = GummyEconomyMinutes, Bots = 1, Seed = seed, Gummies = true, Out = TextWriter.Null });

        long Cost(ushort type) => type > 0 && type < content.Buildings.Length ? content.Buildings[type].Cost : 0;
        long outlay = content.Unlocks[kit.GummyUnlock].Cost
            + Cost(kit.Grinder) + Cost(kit.Mixer) + Cost(kit.MoldLine) + Cost(kit.SweetSupplier) + Cost(kit.GelSupplier) + Cost(kit.Packager) + Cost(kit.GummyDealer)
            - Cost(kit.Trimmer) - Cost(kit.Packager) - Cost(kit.FlowerDealer);
        long gain = gummy.SteadyProfitPerDay - flower.SteadyProfitPerDay;
        double payback = gain > 0 ? outlay / (double)gain : double.PositiveInfinity;

        var problems = new List<string>();
        if (!flower.Passed) problems.AddRange(flower.Failures.ConvertAll(f => "flower only: " + f));
        if (gummy.UnlockTick < 0) problems.Add("the gummy bot never bought the unlock");
        if (gummy.GummyPaid <= 0) problems.Add("the gummy market never paid anything");
        if (gain <= 0) problems.Add($"the gummy line earns {Common.Money(gummy.SteadyProfitPerDay)} a day against {Common.Money(flower.SteadyProfitPerDay)} for flower alone: it does not out-earn it");
        else if (payback > MaxPaybackDays) problems.Add($"the unlock and conversion cost {Common.Money(outlay)} and the gain is {Common.Money(gain)} a day, a payback of {payback:F1} game days (limit {MaxPaybackDays})");
        foreach (string f in gummy.Failures) if (!problems.Contains(f)) problems.Add("gummy run: " + f);

        string detail = $"flower alone {Common.Money(flower.SteadyProfitPerDay)} a day, with the gummy line {Common.Money(gummy.SteadyProfitPerDay)} a day (unlock bought at {(gummy.UnlockTick < 0 ? "never" : Common.SimTime(gummy.UnlockTick))}); unlock and conversion cost {Common.Money(outlay)} net, paid back in {payback:F1} game days (limit {MaxPaybackDays})";
        check.Passed = problems.Count == 0;
        check.Detail = (check.Passed ? "" : string.Join("; ", problems) + ". ") + detail;
        Console.WriteLine("  " + detail);
    }

    // What it costs to make one unit of an item, in cents: seeds per harvested item for a crop, the price for a supplier's item,
    // otherwise the inputs of the recipe that makes it (ignoring machines and quality shifts).
    private static double UnitCost(ContentData content, int item, int depth = 0)
    {
        if (depth > 8) return 0;
        foreach (BuildingDef d in content.Buildings)
        {
            if (d.Kind == BuildingKind.Plot && d.Crop.GrowHours > 0 && d.Crop.OutputItem == item)
                return d.Crop.SeedCost / ((d.Crop.YieldMin + d.Crop.YieldMax) / 2.0);
            if (d.Kind == BuildingKind.Supplier && Item.TypeOf(d.Param) == item) return d.Price;
        }
        foreach (RecipeDef r in content.Recipes)
        {
            if (r.Id == 0 || r.OutputItem != item || r.OutputCount == 0) continue;
            double input = 0;
            for (int k = 0; k < r.InputKinds; k++) input += r.NeedOf(k) * UnitCost(content, r.InputItemOf(k), depth + 1);
            return input / r.OutputCount;
        }
        return 0;
    }

    // The market rules of Market.cs on plain numbers (a copy; the unit tests check the real thing): perDay items offered, spread over the 24
    // hours, for a number of days. Returns the average cents paid per day over the last ten days.
    private static double FloodRevenuePerDay(MarketDef m, int price, int perDay, int days)
    {
        long demand = MarketDef.One, revenue = 0;
        for (int day = 0; day < days; day++)
            for (int hour = 0; hour < GameClock.HoursPerDay; hour++)
            {
                demand = Math.Min(MarketDef.One, demand + m.RecoverBp / GameClock.HoursPerDay + (hour < m.RecoverBp % GameClock.HoursPerDay ? 1 : 0));
                int sells = perDay * (hour + 1) / GameClock.HoursPerDay - perDay * hour / GameClock.HoursPerDay;
                for (int s = 0; s < sells; s++)
                {
                    if (day >= days - 10) revenue += (long)price * demand / MarketDef.One;
                    demand -= (demand * m.DropBp + MarketDef.One - 1) / MarketDef.One;
                    if (demand < m.FloorBp) demand = m.FloorBp;
                }
            }
        return revenue / 10.0;
    }

    private static void CheckMarkets(Check check, ContentData content, EconomyResult eco)
    {
        var problems = new List<string>();
        var lines = new List<string>();

        // both directions, measured on the one-farm run
        lines.Add($"in the farm run the fresh flower price fell to {eco.FlowerMinDemand / 100}% and came back to {eco.FlowerRecoveredTo / 100}%");
        if (eco.FlowerMinDemand > 9_500) problems.Add("the fresh flower price never fell, so flooding was not observed");
        else if (eco.FlowerRecoveredTo - eco.FlowerMinDemand < 500) problems.Add("the fresh flower price fell and did not come back");

        int[] rates = { 2, 5, 10, 20, 40, 80, 160, 320, 640 };
        for (int b = 1; b < content.Buildings.Length; b++)
        {
            BuildingDef d = content.Buildings[b];
            if (d.Kind != BuildingKind.Dealer || d.Market is not MarketDef m) continue;
            string name = content.ItemNames[m.Item];
            int price = m.BasePrice[MarketDef.Tiers - 1];                   // the best grade: the most generous case
            double cost = UnitCost(content, m.Item);
            double floorPrice = price * (double)m.FloorBp / MarketDef.One;
            double bestProfit = double.MinValue, flood = 0;
            int bestRate = 0;
            var table = new StringBuilder();
            foreach (int rate in rates)
            {
                double profit = FloodRevenuePerDay(m, price, rate, 40) - rate * cost;
                if (profit > bestProfit) { bestProfit = profit; bestRate = rate; }
                flood = profit;                                             // after the loop: the profit at the highest rate
                table.Append($" {rate}:{Common.Money((long)profit)}");
            }
            lines.Add($"{name}: costs {cost:F0}c to make, floor price {floorPrice:F0}c at the best grade; best loop {bestRate} a day earns {Common.Money((long)bestProfit)} a day; profit a day at each rate:{table}");
            if (cost <= 0) problems.Add(name + ": could not work out what it costs to make");
            if (bestProfit <= 0) problems.Add(name + ": no selling rate is profitable at the best grade, so the market is not worth serving");
            if (flood >= bestProfit) problems.Add(name + ": flooding the market at " + rates[^1] + " a day earns as much as the best loop, so selling is unbounded");
            if (cost > 0 && floorPrice >= cost) problems.Add(name + ": the floor price is not below what it costs to make, so flooding to the floor still pays");
        }

        check.Passed = problems.Count == 0;
        check.Detail = (check.Passed ? "" : string.Join("; ", problems) + ". ") + string.Join(". ", lines);
        foreach (string line in lines) Console.WriteLine("  " + line);
    }

    private static string BuildReport(Check[] checks, int minutes, bool quick, ContentData content, TimeSpan elapsed)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# M1 exit review results");
        sb.AppendLine();
        sb.AppendLine($"- Date (UTC): {DateTime.UtcNow:yyyy-MM-dd HH:mm}");
        sb.AppendLine($"- Machine: {RuntimeInformation.OSDescription}, {Environment.ProcessorCount} logical processors, {RuntimeInformation.FrameworkDescription}");
        sb.AppendLine($"- Settings: {minutes} simulated minutes per soak{(quick ? " (quick mode)" : "")}, {EconomyMinutes} minutes for the one-farm timeline, content hash {content.Hash:X16}");
        sb.AppendLine($"- Run time: {elapsed.TotalMinutes:F1} minutes");
        sb.AppendLine();
        sb.AppendLine("| # | Criterion | Result | Detail |");
        sb.AppendLine("| --- | --- | --- | --- |");
        foreach (Check c in checks)
            sb.AppendLine($"| {c.Number} | {c.Name} | {(c.Passed ? "PASS" : "FAIL")} | {c.Detail.Replace("|", "/")} |");
        sb.AppendLine();
        return sb.ToString();
    }
}
