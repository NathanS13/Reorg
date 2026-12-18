using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Reorg.Content;
using Reorg.Net;
using Reorg.Sim;

namespace Reorg.Tools.Commands;

internal sealed class SoakSettings
{
    public int Minutes = 60;
    public int Players = 4;
    /// <summary>Minute at which one more bot joins, or 0 for nobody.</summary>
    public int JoinAtMinute = 10;
    public int Latency = 2, Jitter = 2;
    public int InputDelay = 4;
    public int ReportEveryMinutes = 5;
    public ulong Seed = 1;
    /// <summary>How many of the bots (the last ones, and the late joiner) play the economy as a <see cref="FarmBot"/>; the rest throw random commands.</summary>
    public int FarmBots;
    /// <summary>Cents each wallet starts with, or null to use the content file's <c>startingCash</c>.</summary>
    public int? StartingCash;
    /// <summary>The farm bots buy the gummy unlock and turn their chain into the gummy line (M2), so the soak carries unlock state.</summary>
    public bool Gummies;
    public int ChunksX = 2, ChunksY = 2;
    public Stream? ReplayStream;
    public string? DiagDir;
    public TextWriter Out = Console.Out;
}

internal sealed class SoakResult
{
    public readonly List<string> Failures = new();
    public bool Passed => Failures.Count == 0;
    public long Ticks;
    public uint ServerTick;
    public int HashesChecked;
    public int JoinerHashes;
    public WorldHash FinalHash;
    public int Entities;
    public double Seconds;
    /// <summary>Cents the markets paid out in all, and the wallets' total at the end.</summary>
    public long Revenue, Wallets;
    /// <summary>Players who owned the gummy unlock when the soak ended.</summary>
    public int GummyOwners;
    /// <summary>What the markets had paid, and what the wallets held, at the moment the late joiner arrived (0 when nobody joined).</summary>
    public long RevenueAtJoin, WalletsAtJoin;
    /// <summary>One line per farm bot: its stage, site and how many sites it abandoned.</summary>
    public readonly List<string> FarmReports = new();
}

/// <summary>
/// Bot players against a lockstep server on a virtual clock (M0 spec section 8). Every tick of simulated time is one call to
/// <see cref="SimulatedSession.Step"/>, so an hour of play takes minutes of real time. This is the main desync detector and the
/// measurement behind exit criteria 1, 2 and 6.
/// </summary>
internal static class SoakRunner
{
    public static SoakResult Run(ContentData content, SoakSettings cfg)
    {
        var result = new SoakResult();
        string? desyncName = null, desyncText = null;
        var options = new ServerOptions
        {
            ChunksX = cfg.ChunksX, ChunksY = cfg.ChunksY, Seed = cfg.Seed,
            Defs = content.Buildings, Recipes = content.Recipes, Unlocks = content.Unlocks, ContentHash = content.Hash,
            InputDelay = cfg.InputDelay, MaxPlayers = Avatars.MaxPlayers, StartingCash = cfg.StartingCash ?? content.StartingCash,
            ReplayStream = cfg.ReplayStream,
            DiagnosticSink = (name, body) => { desyncName = name; desyncText = body; },
            Log = text => cfg.Out.WriteLine("    server: " + text),
        };
        BotKit kit = Common.KitFor(content);
        ulong BotSeed(int index) => cfg.Seed * 1000 + (ulong)index + 1;
        bool farmer = kit.CanFarm && cfg.FarmBots > 0;
        // the last FarmBots of the players, and the late joiner, farm; the first ones stay random so the soak keeps its noise
        IBot MakeBot(int index) => farmer && (index >= cfg.Players - cfg.FarmBots) ? new FarmBot(BotSeed(index), kit, cfg.Gummies) : new BotPlayer(BotSeed(index), kit);

        long total = cfg.Minutes * 3600L;
        long joinAt = cfg.JoinAtMinute > 0 ? cfg.JoinAtMinute * 3600L : -1;
        long reportEvery = Math.Max(1, cfg.ReportEveryMinutes) * 3600L;

        cfg.Out.WriteLine($"soak: {cfg.Players} bots" + (joinAt >= 0 ? $" plus one joining at minute {cfg.JoinAtMinute}" : "") + $", {cfg.Minutes} simulated minutes, link latency {cfg.Latency} jitter {cfg.Jitter} ticks, input delay {cfg.InputDelay}, world seed {cfg.Seed}");
        var seeds = new List<string>();
        for (int i = 0; i <= cfg.Players; i++) seeds.Add(BotSeed(i).ToString());
        cfg.Out.WriteLine("bot seeds (in join order): " + string.Join(", ", seeds));

        var clock = Stopwatch.StartNew();
        WorldHash finalHash;
        using (var session = new SimulatedSession(options, cfg.Latency, cfg.Jitter, cfg.Seed))
        {
            for (int i = 0; i < cfg.Players; i++) session.AddClient("bot" + i, MakeBot(i));

            SimClient? joiner = null;
            long t = 0;
            for (; t < total && !session.Server.Halted; t++)
            {
                if (t == joinAt)
                {
                    World now = session.Server.World;
                    result.RevenueAtJoin = now.MarketRevenue();
                    for (int p = 0; p < Avatars.MaxPlayers; p++) result.WalletsAtJoin += now.Balance(p);
                    joiner = session.AddClient("joiner", MakeBot(cfg.Players));
                }
                session.Step();
                if ((t + 1) % reportEvery == 0) Report(cfg.Out, session, t + 1, clock);
            }

            result.Ticks = t;
            result.HashesChecked = session.Server.HashesChecked;
            result.Entities = session.Server.World.Entities.AliveCount;
            finalHash = session.Server.World.ComputeHash();
            result.FinalHash = finalHash;
            result.ServerTick = session.Server.World.Tick;
            World end = session.Server.World;
            result.Revenue = end.MarketRevenue();
            if (kit.GummyUnlock != 0)
                for (int p = 0; p < Avatars.MaxPlayers; p++) if (end.IsUnlocked(p, kit.GummyUnlock)) result.GummyOwners++;
            for (int p = 0; p < Avatars.MaxPlayers; p++) result.Wallets += end.Balance(p);
            foreach (var c in session.Clients)
                if (c.Bot is FarmBot fb)
                    result.FarmReports.Add($"{c.Name}: {fb.Stage}, site ({fb.SiteX},{fb.SiteY}), {fb.Abandoned} sites abandoned, {fb.Submitted} commands");
            Evaluate(result, session, joiner, total, joinAt, desyncName, desyncText, cfg);
        }
        result.Seconds = clock.Elapsed.TotalSeconds;
        return result;
    }

    private static void Report(TextWriter output, SimulatedSession session, long ticks, Stopwatch clock)
    {
        World w = session.Server.World;
        long stalls = 0;
        foreach (var c in session.Clients) stalls += c.Client.StallCount;
        output.WriteLine($"  {Common.SimTime(ticks),6} simulated | tick {w.Tick,7} | entities {w.Entities.AliveCount,5} | belt items {w.CountItems(),6} | revenue {Common.Money(w.MarketRevenue()),10} | hashes checked {session.Server.HashesChecked,5} | stalls {stalls,6} | {clock.Elapsed:mm\\:ss} elapsed");
    }

    private static void Evaluate(SoakResult result, SimulatedSession session, SimClient? joiner, long total, long joinAt, string? desyncName, string? desyncText, SoakSettings cfg)
    {
        LockstepServer server = session.Server;
        if (server.Halted)
        {
            result.Failures.Add("the server halted: " + server.HaltReason);
            if (desyncText != null)
            {
                if (cfg.DiagDir != null)
                {
                    Directory.CreateDirectory(cfg.DiagDir);
                    string path = Path.Combine(cfg.DiagDir, desyncName ?? "desync.txt");
                    File.WriteAllText(path, desyncText);
                    result.Failures.Add("desync report written to " + Path.GetFullPath(path));
                }
                else result.Failures.Add("desync report:" + Environment.NewLine + desyncText);
            }
        }
        else if (result.Ticks < total) result.Failures.Add("stopped after " + result.Ticks + " of " + total + " ticks");

        string? disagreement = session.FindHashDisagreement();
        if (disagreement != null) result.Failures.Add("clients reported different hashes: " + disagreement);

        foreach (var c in session.Clients)
        {
            if (c.Client.Phase != ClientPhase.Live) result.Failures.Add(c.Name + " ended in phase " + c.Client.Phase + (c.Client.Error != null ? " (" + c.Client.Error + ")" : ""));
            else if (!c.Client.IsJoined) result.Failures.Add(c.Name + " never got an avatar");
        }
        if (!server.Halted && server.LiveClientCount != session.Clients.Count)
            result.Failures.Add("the server has " + server.LiveClientCount + " connected players, expected " + session.Clients.Count);

        long expectedHashes = result.Ticks / 60 - 10;
        if (server.HashesChecked < expectedHashes) result.Failures.Add("the server compared only " + server.HashesChecked + " hashes, expected at least " + expectedHashes);

        if (joiner != null)
        {
            result.JoinerHashes = joiner.Client.HashLog.Count;
            long expectedJoiner = (result.Ticks - joinAt) / 60 - 5;
            if (result.JoinerHashes < expectedJoiner)
                result.Failures.Add("the late joiner reported only " + result.JoinerHashes + " hashes, expected at least " + expectedJoiner);
        }
    }
}
