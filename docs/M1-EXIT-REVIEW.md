# M1 exit review

M1 is done when the seven checks below pass on a real machine, the long replay agrees on a second operating system, the mutation
check shows that the tests notice non-determinism in the new systems, and one person who has not seen the game has played from
an empty lot to automated sales (the playtest). The spec is the Claude Doc "Reorg M1: Factory Core Spec", section "Goal and exit
criteria". Price and timing decisions are in `docs/M1-DECISIONS.md`.

## 1. Run it

```
dotnet run -c Release --project src/Sim.Tools -- exit-review --quick
dotnet run -c Release --project src/Sim.Tools -- exit-review --report docs/exit-review-results.md
```
The quick pass uses 12 simulated minutes per soak (the joiner arrives at minute 8); the full one uses 60 (joiner at minute 10) and takes under
a minute of real time. Either prints PASS or FAIL for each check, with the numbers behind it, and keeps the whole output in `sessions/last-run.txt`.
The one-farm timeline (check 1) always runs 50 simulated minutes, because the chain is only finished at about minute 21 and the last six game
days have to come after it. The recorded session is saved to `sessions/exit-review.replay`.

To tune, run `economy` (see the README): the same one-farm timeline, one row per game day.

| # | Criterion (M1 spec) | How it is measured | Result (2026-12-17, Windows 10.0.26300, 20 logical processors, .NET 8.0.34) |
|---|---|---|---|
| 1 | Automated chain: bots build plot, water, harvester, processor, packager and dealer from nothing and reach positive profit per game day, no manual carrying | `economy` run: one `FarmBot`, 25,000 cents, 50 minutes. Needs a first sale within 10 minutes, a first operating profit within 12, a first bag within 30, no avatar ever carrying anything, and the last six game days all without construction and together in profit | PASS. First sale 5:03, first operating profit 6:40, chain finished 20:14, first bag 20:52, 136 dollars a day over the last six game days, nothing carried |
| 2 | Determinism: a 60-minute soak with three bots running the full economy ends with zero hash mismatches; the recording replays to the same final hash (on Windows and Linux) | Soak of 3 `FarmBot`s plus a joiner, replayed in-process; second OS by hand (section 2) | PASS here: 216,000 ticks, 3,599 hashes, no mismatch, markets paid 3,231.79 dollars, replay matched all 3,600 hashes, final F917AF55B834D47D at tick 215999. Second OS (WSL Ubuntu): same final hash |
| 3 | Save and load: saving mid-growth with the market depressed gives the same hashes as an uninterrupted run, at two split points | Two saves in the recorded session; each must have plants growing, and at least one a depressed market | PASS. Saves at ticks 72006 (18 plants growing, lowest demand 81%) and 144012: 2,399 and 1,199 later hashes matched |
| 4 | Join in progress: a player who joins at minute 10 gets the right wallets, prices, plants and clock, and matches every hash afterwards | The joiner of the same soak; the markets must already have paid out when it arrives | PASS. Arrived after 103.30 dollars of sales, reported 2,999 hashes, all equal |
| 5 | Speed: 20,000 belt items, 1,000 machines and 2,000 plants within 8 ms per tick, worst tick | `bench`, Release | PASS. Worst tick 0.407 ms (average 0.101, p99 0.274), 27,496 belt items, 1,000 machines, 2,000 plants |
| 6 | Market behaviour: flooding drops the price and it recovers; the best simple loop is profitable but not unbounded | Fresh flower demand in the farm run (fell to 61%, came back to 100%), plus a model of each market at 2 to 640 items a day against what the item costs to make | PASS. Best rate about 40 a day in every market, flooding at 640 a day loses money, floor price below cost everywhere |
| 7 | (Regression, M0 criterion 6) four bots, two of them random, never desync | Soak of 4 players, 60 minutes | PASS. 3,599 hashes, 3,578 buildings placed, no mismatch |

The spec's criterion 7, the **playtest**, is not a command: see section 4.

## 2. Replay on a second machine (criterion 2)

CI already replays `tests/golden/golden.replay` (12 minutes, three farm bots, a joiner at minute 8, real sales) on Windows and Linux in every run. For the
60-minute session as well:

1. Run `exit-review` in full on machine A. It writes `sessions/exit-review.replay` and prints the final hash (above: `F917AF55B834D47D` at tick 215999 for seed 1).
2. Copy the file and the same commit (including `data/content.json`) to machine B (WSL Ubuntu is enough; `sessions/` is not in git, copy it by hand).
3. On B: `dotnet run -c Release --project src/Sim.Tools -- replay sessions/exit-review.replay`. It must print `OK: every recorded hash matched.` and the same final hash.
4. If not, `hashdiff` between machine A's and B's own recordings names the first tick and the part of the state (tiles, entities, avatars, belts, economy, rng, meta).

## 3. Mutation check on the new systems

M0's two mutations (a clock the analyzer must refuse, hidden state the tests must catch) were done for M0. These repeat the second kind on the economy, plus one for the save format.

**Mutation 3, hidden state in the market.** In `src/Sim.Core/Market.cs`, add `private static int _mutation;` and change the first line of `RunMarket` to
`if (!GameClock.IsHourStart(Tick) && ++_mutation % 7000 != 0) return;`. Worlds in one process share the counter, so they drift apart.
**Mutation 4, state left out of the save.** In `WriteMarket` drop `s.WriteI32(_demand[i])` and in `ReadMarket` replace the demand read with `int demand = MarketDef.One;`.
A world loaded from a save then has a market at full price while the live one does not, so the wallets drift.

| Mutation | Tests that failed | Date |
|---|---|---|
| 3. static counter gives the market extra recovery ticks | 11 of 286 tests failed, including `FarmBotTests.TwoBotsWithTheSameSeedStillEndUpWithTwoFarms` (state hash mismatch at tick 18720) | 2026-12-17 |
| 4. market demand not saved | 7 of 286 failed, including `EconomySessionTests.SavingMidSessionThenLoadingAndContinuingGivesTheSameHashes` (the shared session threw while a late joiner and its saves disagreed with the live world) | 2026-12-17 |

Both were reverted afterwards and the suite is green again (286 passed).

## 4. Playtest (the last open criterion)

Needs the Godot client and a person who has not seen the game. The client compiles, but nobody has run it yet.

1. Start `Offline` (the map starts empty; `--demo` after `--` brings back the M0 demo factory). Say only: "You start with 250 dollars and an empty lot. Make money without carrying anything by hand." Do not explain the controls; the key list is at the bottom of the screen and the hint line tells them what to do next.
2. Watch, do not help. Write down the minute of: first building placed, plot and water standing, first seed planted, first harvest, first sale (the HUD cash goes up), the planter and harvester standing (automated), the first bag sold (the full chain).
3. Note every point where they stopped for more than about 20 seconds, and which hint they read.
4. Pass: first automated sale within 30 minutes with no help but the hints. Also record the time to the first sale of any kind (target about 10 minutes) and to the full chain (target about 30).
5. Then a two-player run: one instance Hosts, one Joins on localhost (or a second PC), both build and sell for ten minutes, and the HUD shows no desync.

## 5. If a check fails

- **1 (economy).** The table is the tool: look for the day where the wallet stops growing. A bot that never reaches "Done" means it could not afford the chain; look at the corner dealer's prices and the seed cost first. `economy --bots 2` shows what two farms do to the same market.
- **2, 4 and 7 (soaks).** As in M0: the run prints its seeds, a desync writes `diag/desync-tick<N>.txt`, and `replay file --stop <tick>` bisects it.
- **3 (save and load).** Something that affects the future is not in the snapshot; compare `SnapshotBytes()` with a world that was never saved.
- **5 (speed).** `bench` prints the percentiles. A worst tick far above p99 is usually the garbage collector or the machine: run again with `--ticks 3000`.
- **6 (markets).** The detail line lists, for each market, what it costs to make an item, the floor price and the profit at each selling rate. A floor price at or above the cost means flooding pays: lower `floorBp` or raise the cost.

## 6. Sign-off

- [x] `dotnet test Reorg.sln`: 286 passed (2026-12-17)
- [x] `exit-review` full run: all seven PASS (`docs/exit-review-results.md`)
- [x] Both new mutations caught
- [x] Golden replay re-recorded with real sales (12 minutes, content hash 39ECC9EFC70D6C1C, final hash 7767FD6D8186A715)
- [x] CI green on Windows and Linux with the new golden replay (runs for the step 12 commit, the second-OS commit and the two test-scene commits all passed; the run for the server fix failed once on `TcpSessionTests.A_content_mismatch_is_reported_over_a_real_socket`, a real-socket timing test, and passed unchanged on the next two runs - watch it, treat as flaky until it recurs) (2026-12-17)
- [x] Long replay on a second OS: WSL Ubuntu 26.04, .NET 10.0.16 (net8.0 rolled forward with `DOTNET_ROLL_FORWARD=Major`), all 3,600 hashes matched, final F917AF55B834D47D at tick 215999 (2026-12-16)
- [x] Host and Join session with the new client: two Godot instances on one PC, hashes matched (90 checked by the server, no mismatch) (2026-12-16)
- [x] Hand playtest by the developer in the client, offline (2026-12-16): plant (F), harvest (G), sell (H), automated flower line, automated gummy line, wrong recipe stalls the line and fixing it resumes, build keys and overlays, dealers built and flower sold by hand. Bugs found and fixed on the way: the server dropped plant/harvest/deposit commands from clients (b322d0f); test-scene fast-forward did not read hash reports.
- [ ] Playtest by a person who has not seen the game (criterion 7: empty lot to automated sales in 30 minutes, in-game hints only)
