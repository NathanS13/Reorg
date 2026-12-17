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



## Item quality (M1 step 3, implemented)

- The existing item int is `type | quality << 8`. The second byte was M0's "variant", so no belt, splitter or snapshot code changed. `Item.QualityOf` and `Item.VariantOf` read the same byte. Quality 0 is "ungraded" (everything M0 made), 1 to 5 are the tiers, and anything above 5 counts as 5 (`Item.GradeOf`).
- Belts and splitters move the whole int, so grades travel for free. M0's test sources still emit a random 0 to 3, which keeps their old tests meaningful.
- A processor keeps counts, not individual items, so its buffers are blends. It stores the sum of the grades in its input buffer, in its output buffer and in the batch being worked on (the unused high bits of its B word). A batch takes its proportional share of the input sum, and its grade is that share's average, rounded half up. Each item that leaves carries the average of the output buffer, rounded half up. Integers only.
- A sink counts items (A) and sums their grades (B). The dealer in step 8 will price by grade instead.
- Recipes that raise or lower the grade, multi-input recipes and the packager come in step 7. They build on the same bit fields, but multi-input recipes will need per-input buffers, so expect the machine words to be reworked there.
- No format version changed, because the entity words and the item slots keep their size. The rules changed, so the golden replay was re-recorded.
- Benchmark after the change: worst tick 0.365 ms, average 0.058 ms (M0: 0.462 and 0.056) with 27,496 belt items and 1,000 machines.

## Plots and plants (M1 step 4, implemented)

- A plot is one building (`kind: "plot"`, 4x4, not rotatable) with one plant cell per tile, at most 16. Cells are not entities: their state (stage, hours grown, grade) sits in arrays indexed by plot entity and cell, saved and hashed with the entities, only for plots that exist. That keeps saves sparse and the plant count cheap.
- **The crop belongs to the plot type** (`crop` object in `content.json`: seed cost, seed hours, grow hours, yield range, output item, grade). A different crop, or a breeding plot later, is a different plot type, so no separate crop table has to be passed around.
- Stages: Empty, Seed, Growing, Ripe, plus Wilted, which is reserved for the water step. Plants grow once per game hour (every 500 ticks), not every tick. Starting values for cannabis: 6 hours as a seed, ripe at 36 hours (a game day and a half, about 5 real minutes), 2 to 4 flowers a cell, grade 3, seeds 200 cents a cell, plot 5,000 cents. All of these are guesses for step 12 to tune.
- Hand actions, new commands: `PlantSeed` (the planter pays), `Harvest` (the crop goes onto the avatar's carry stack) and `Deposit` (carried items go into a machine, sink or belt). Any player can work any plot; ownership only matters for refunds. The avatar must be within 3.5 tiles of the tile's centre.
- **Avatars now carry one stack** (one kind and grade of item, up to 40). Harvest needs room for the biggest possible yield and refuses if the hands hold a different item. Leaving the game drops the stack. This was not in the spec table; it is what makes "a player can earn the first money by hand" possible.
- Yield uses its own random stream (`SystemId.Farming`), drawn once per successful harvest, so refused commands never move it.
- Formats: world snapshot, replay and network protocol are now version 3 (new avatar carry fields, one more random stream, plant cells). The golden replay was re-recorded.
- Demolishing a plot refunds the plot and loses its plants (seeds are not refunded).

