# M1 decisions

The live spec is the Claude Doc "Reorg M1: Factory Core Spec". This file records the decisions that shape the code, so they are in the repo.
Revisit each item marked "revisit" after the first playtest.

| # | Decision | Why it is cheap to change later |
|---|---|---|
| 1 | **Personal wallets.** Each player slot has its own balance. A host setting for a shared team treasury comes later. | All money goes through `World.AccountOf(player)`. A shared treasury changes that one function (return a team id) and the wallet array size. |
| 2 | **No blueprints until M2.** M1 places buildings one at a time. | Nothing in M1 depends on copy and paste. |
| 3 | **Product is cannabis in game terms** with invented strains and brands and abstract recipes. Flower is the core chain. Gummies are the M1 unlock (a multi-input recipe). Pre-rolls and wax come in M2. Oils, drinks and breeding come later. | The product tree lives in `data/content.json`, not in code. |
| 4 | **Game day is 12,000 ticks** (about 3.3 real minutes at 60 ticks a second). Revisit when tuning. | One constant. |
| 5 | **Sprinklers water by radius, no pipes.** Re-evaluate after playtest. | Water is a tile property. Pipes would add a building type, not change plants. |
| 6 | **One district, one market per product.** Markets are keyed by district id with a single entry. M1 has an automated dealer that buys at wholesale price. Manual selling through fronts to small-time dealers comes in M2. | The district id key means more districts need no format change. |

## Economy rules (M1 step 1, implemented)

- Money is integer cents (`long`). No floating point anywhere in the simulation.
- Starting cash is granted once per wallet by the server-issued `PlayerJoin` command (`P1` = cents), so it appears in replays and snapshots with no extra plumbing. `ServerOptions.StartingCash` sets it, default 0.
- A building costs `BuildingDef.Cost` (content field `cost`, default 0). A command that cannot be paid for is dropped and changes nothing. Cost is checked after placement validity and before anything is changed, so a blocked placement never charges.
- Every entity records its owner (the player who placed it). Demolishing refunds `World.RefundPercent` (100) of the cost to the **owner**, not the player who removed it.
- The Economy sub-hash covers wallets and the funded flags, so a desync report can say "economy".
- Format versions bumped: world snapshot 2, replay 2, protocol 2. The golden replay was re-recorded.

## Game clock (M1 step 2, implemented)

- Game time is derived from the tick counter (`GameClock`, `World.Day`, `Hour`, `Minute`, `TickOfDay`). There is no separate clock state, so nothing was added to snapshots or hashes and no format version changed. A loaded or joining world cannot disagree about the day, because it cannot disagree about the tick.
- 1 day = 12,000 ticks = 24 hours of 500 ticks. Days count from 0 in the sim; a HUD shows `Day + 1`.
- Daily or hourly work runs inside `World.Step` with `if (GameClock.IsDayStart(Tick))` or `IsHourStart(Tick)`. `Tick` is the tick being simulated, and it is bumped last.
- Changing `GameClock.TicksPerDay` changes when daily events happen, so it needs the golden replay re-recorded like any rule change.
- The `replay` tool prints the game time at the last tick it ran.

