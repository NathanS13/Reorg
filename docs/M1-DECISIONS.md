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
- Recipes that raise or lower the grade, multi-input recipes and the packager came in step 7 (below).
- No format version changed, because the entity words and the item slots keep their size. The rules changed, so the golden replay was re-recorded.
- Benchmark after the change: worst tick 0.365 ms, average 0.058 ms (M0: 0.462 and 0.056) with 27,496 belt items and 1,000 machines.

## Plots and plants (M1 step 4, implemented)

- A plot is one building (`kind: "plot"`, 4x4, not rotatable) with one plant cell per tile, at most 16. Cells are not entities: their state (stage, hours grown, grade) sits in arrays indexed by plot entity and cell, saved and hashed with the entities, only for plots that exist. That keeps saves sparse and the plant count cheap.
- **The crop belongs to the plot type** (`crop` object in `content.json`: seed cost, seed hours, grow hours, yield range, output item, grade). A different crop, or a breeding plot later, is a different plot type, so no separate crop table has to be passed around.
- Stages: Empty, Seed, Growing, Ripe, plus Wilted (step 5). Plants grow once per game hour (every 500 ticks), not every tick. Starting values for cannabis: 6 hours as a seed, ripe at 36 hours (a game day and a half, about 5 real minutes), 2 to 4 flowers a cell, grade 3, seeds 200 cents a cell, plot 5,000 cents. All of these are guesses for step 12 to tune.
- Hand actions, new commands: `PlantSeed` (the planter pays), `Harvest` (the crop goes onto the avatar's carry stack) and `Deposit` (carried items go into a machine, sink or belt). Any player can work any plot; ownership only matters for refunds. The avatar must be within 3.5 tiles of the tile's centre.
- **Avatars now carry one stack** (one kind and grade of item, up to 40). Harvest needs room for the biggest possible yield and refuses if the hands hold a different item. Leaving the game drops the stack. This was not in the spec table; it is what makes "a player can earn the first money by hand" possible.
- Yield uses its own random stream (`SystemId.Farming`), drawn once per successful harvest, so refused commands never move it.
- Formats: world snapshot, replay and network protocol are now version 3 (new avatar carry fields, one more random stream, plant cells). The golden replay was re-recorded.
- Demolishing a plot refunds the plot and loses its plants (seeds are not refunded).

## Water (M1 step 5, implemented)

- Two new building kinds, both 1x1 and not rotatable: a **well** (`kind: "well"`, `radius` = how far its water reaches) and a **sprinkler** (`kind: "sprinkler"`, `radius` = how far it sprays). No pipes (the decision from the M1 questions; re-evaluate after playtest). Starting values: well radius 12, 3,000 cents; sprinkler radius 5, 800 cents.
- A sprinkler **runs** while at least one well is within the well's radius of it. A sprinkler **covers** a plant cell if the cell is within the sprinkler's radius. Both tests use whole tiles and squared distance (`dx*dx + dy*dy <= r*r`), measured between building origin tiles for well and sprinkler, and from the sprinkler's tile to the cell's tile for plants. No floats. `World.WaterCovers(x, y)` answers the second question for the client's water overlay.
- Water is checked once per game hour, with the growth step. Each hour a Seed or Growing plant that is covered grows one hour and its dry counter resets to 0. An uncovered plant does **not grow** and its dry counter goes up by one. When the dry counter reaches the crop's `wiltHours` (cannabis: 8), the plant is **Wilted** and stays that way. Ripe plants need no more water, so they never wilt.
- So a short outage costs growth time but not the plant: a plant that gets water again before its dry window runs out starts over with a dry counter of 0, and keeps the hours it had already grown.
- `wiltHours` belongs to the crop (0 means the crop needs no water, which is also what every step 4 test uses). It is in the content hash.
- Harvesting a Wilted plant clears the cell: no yield, no random draw, and it works even with full hands. The cell can be planted again straight away. Seeds are not refunded.
- Demolishing a well or sprinkler refunds it like any building; the effect on plants shows up at the next hour boundary.
- Cost per hour is small: one pass to find the wells, one pass over the sprinklers (each marks the plot cells in its square), then the plant cells. Wet marks are scratch data, rebuilt every hour, so they are not saved. Only the per-cell dry counter is saved and hashed.
- Formats: world snapshot, replay and network protocol are now version 4. The golden replay was re-recorded.
- Open question for playtesting: whether 5 tiles of spray and 8 dry hours (a third of a game day) feel right. Both are plain numbers in `content.json`.

## Harvester and planter machines (M1 step 6, implemented)

- Two new building kinds, both 1x1: a **harvester** (rotatable, the rotation is the output direction) and a **planter** (not rotatable). Each has a reach `radius` (a circle of whole tiles, same test as the sprinkler) and an `interval` (ticks between two actions). Starting values: both radius 6 (a 4x4 plot is fully in reach from the tile next to it), interval 60 (one cell a second). Harvester 6,000 cents, planter 3,500. All tuning guesses for step 12.
- Cells are scanned in row-major order from the top of the circle, so every machine picks the same cell. A machine that finds nothing waits one interval and looks again, so idle machines are cheap.
- **Harvester**: takes the first ripe cell in reach with the same rules as a hand harvest. It needs room for the crop's biggest yield (buffer of 8, the same as processors), and it holds one kind and grade of item at a time, so a cell with a different crop waits until the buffer is empty. A wilted plant in reach is cleared with no yield and no random draw, even when the buffer is full. Each tick it pushes one item onto the tile in front: belt, splitter, sink or processor, trying the preferred lane first. With nothing in front it fills up and stops.
- **Planter**: plants the first empty cell in reach and charges the seed to the wallet of the player who placed it, whether or not that player is online. If the wallet cannot pay for a cell it skips that cell. A machine with no owner plants nothing. So a farm with a planter and a harvester runs by itself and spends seed money forever; leaving the game does not stop it.
- State sits in the entity words, so it is hashed and saved with no format change: harvester A = count | cooldown, B = item | lane; planter A = cooldown. The step order is processors, farm machines, belts, then the hourly plant growth.
- Demolishing refunds like any building. Items inside a demolished harvester are lost.
- The planter does not look at water. It will happily seed a plot nobody waters, and the seeds wilt; the harvester then clears them and the planter reseeds. A smarter planter (skip dry cells) is a possible later upgrade.
- Content rules: `radius` 1 to 32 and `interval` 1 to 3600 are required for both, size must be 1x1, a planter must set `"rotatable": false`, and `interval` is refused on anything else. Both are in the content hash.
- No format version changed. The golden replay was re-recorded only because the content hash moved; the final state hash is the same as step 5 because the bots do not use the new buildings.

## Recipes, packager, gummy line and suppliers (M1 step 7, implemented)

- **A recipe takes one to three different inputs** (a count of each, at most 8, the buffer size) and makes one output item. Input 0 is the old single input, so every M0 recipe and test is unchanged. Each input has its own buffer of 8 and only takes its own item; a machine starts a batch only when every input is stocked and the output has room.
- **Quality.** A batch's grade is the average grade of everything it consumed, rounded half up, plus the recipe's `qualityShift` (-4 to 4), kept between 1 and 5. An ungraded batch (average 0) stays ungraded. Because the average runs over all inputs, a cheap low-grade ingredient pulls a premium flower down, which makes ingredient grade a real choice. Worked example in the tests: ground flower grade 2 + two sweet base grade 3 + one gel base grade 3 = 11 over 4 items = 2.75, which rounds to 3.
- **Cutting.** The grinder turns 1 dried flower into 2 ground flower at shift -1: more items, lower grade (the spec's "cutting raises volume and lowers quality"). The trimmer goes the other way: 2 dried into 1 trimmed at shift +1.
- **State.** Entities get a third word, C, saved and hashed with the entities. Input 0 stays in A and B exactly as before (count in A, grade sum in B). C holds inputs 1 and 2 (count and grade sum each). Changing a machine's recipe clears all three inputs. **Snapshot, replay and protocol are now format version 5**, and the golden replay was re-recorded.
- **Every way an item arrives** (belt, splitter hand-off, harvester, supplier, an avatar's deposit) goes through one function, `ProcessorTake`, so multi-input machines work with all of them.
- **The packager is an ordinary processor with two recipes**: `bag_flower` (3 trimmed flower into 1 flower bag) and `pack_gummies` (4 gummies into 1 gummy pack). A player picks which with the existing configure command; the default recipe is the one in `content.json`.
- **Suppliers** are new 1x1 buildings (`kind: "supplier"`, rotatable, `item`, `quality`, `interval`, `price`). A supplier sells one kind and grade of item onto the tile in front of it, and the owner pays `price` for each item that really goes out. It never takes money when the item cannot go out, and it stops (without error) when the owner cannot pay. They exist so the gummy line has sweet and gel bases to buy. Starting values: sweet base 40 cents every 120 ticks, gel base 60 cents every 240 ticks, both grade 3, 1,500 cents to build.
- **The shipped chain** (all prices and times are guesses for step 12): fresh flower -> dryer (3 into 2, 600 ticks) -> dried flower -> trimmer (2 into 1, +1 grade, 300 ticks) -> packager (3 into 1 bag, 240 ticks). Gummies: dried flower -> grinder (1 into 2, -1 grade, 180 ticks) -> mixer (1 ground + 2 sweet + 1 gel into 4 mix, 480 ticks) -> mold line (4 into 4 gummies, 360 ticks) -> packager (4 into 1 pack, 240 ticks).
- **The gummy unlock is not gated yet.** The sample product tree says gummies are a cash purchase after first profit. In the sim today any player can place any building. The gate is a per-player (later per-team) unlock list plus one command, which fits best next to the market in step 8 or the client in step 11; it is left out of this step on purpose.
- Benchmark after the change: worst tick 0.375 ms (step 3: 0.365), average 0.093 ms (step 3: 0.058) with 27,496 belt items and 1,000 machines. About 35 ns more per machine per tick for the multi-input handling, still more than 20 times under the 8 ms budget.

## Dealer and market (M1 step 8, implemented)

- **One district, one market per product.** A dealer is a new 2x2, non-rotatable building (`kind: "dealer"`, with a `market` object). It buys one product, whatever arrives: from a belt, a harvester, a machine, or an avatar depositing by hand. Content refuses two dealers for the same product, so every product has at most one market. `Districts = 1` in the code; the market views already take a district number so a second district later does not change the call sites.
- **Price = base price x demand.** Each market has 5 base prices (one per grade; ungraded counts as grade 1, grades above 5 as grade 5) and a demand number in basis points, 10,000 meaning full price. A sale pays `basePrice[grade] * demand / 10000` (whole cents, rounded down) to the player who placed the dealer, whether or not that player is online, then lowers demand by `dropBp` of its current value (rounded up, never below the market's `floorBp`).
- **Waiting restores it.** Every game hour demand recovers by `recoverBp / 24` (the remainder is spread over the first hours of the day, so a day gives exactly `recoverBp`), capped at 10,000. This is the only thing that happens over time; there is no random price movement.
- **Flooding is bounded, on purpose.** With `floorBp = 0`, total revenue over `T` days is at most `base * (10000 + recoverBp * T) / dropBp`, so the best possible loop (sell as fast as items arrive, forever) earns a number you can compute in advance. With a floor above 0, selling at the floor has no volume limit, so the floor price has to stay under the marginal production cost. Shipped floors are 5%: a flower bag floors at about 140 cents against about 600 cents of cost, a gummy pack at about 47 cents against about 190. These are the numbers to watch in step 12.
- **Shipped dealers (all guesses for step 12):** corner dealer (1,500 cents, fresh flower, 60 to 250 cents by grade, drop 2% a sale, recover 30% a day), flower dealer (4,000 cents, flower bag, 900 to 4,000, drop 1.5%, recover 30%), gummy dealer (5,000 cents, gummy pack, 500 to 1,800, drop 1.2%, recover 30%). The corner dealer is the "sell by hand or off a belt before you have a chain" sink for the first ten minutes.
- **State.** Demand per item and per-market totals (items sold, cents paid) are in the economy section of the snapshot and its sub-hash; each dealer keeps its own items and cents in entity words A and B (saturating). On load, demand must lie between the market's floor and 10,000 (10,000 exactly for items with no market) or the snapshot is refused. **Snapshot, replay and protocol are now format version 6**, and the golden replay was re-recorded.
- **Not in M1:** selling through fronts, several districts, and the unlock gating mentioned in step 7. The bots do not sell yet (step 9).
- Benchmark after the change: worst tick 0.369 ms, average 0.095 ms with 27,496 belt items and 1,000 machines.

## Bots that play the economy (M1 step 9, implemented)

- **`startingCash` in content.** An optional top-level number of cents (0 to 100,000,000, default 0). Hosts copy it into `ServerOptions.StartingCash`: the server, the Godot host and the soak tool all do. It is deliberately **not** in the content hash: the amount travels in the server's `PlayerJoin` command, so clients never have to agree on it. Shipped value: 25,000 cents (a test checks it pays for the first line plus one planting).
- **`FarmBot`** (`src/Net.Lockstep/FarmBot.cs`) is a second kind of bot next to the random one, behind a small `IBot` interface. It plays like a person: picks a random free site where the whole layout fits, then builds step by step, waiting for money before each step.
  - First line (19,800 cents): a 4x4 plot, a well and a sprinkler on its left, a planter, a harvester on its right, two belts, a corner dealer. After the corner dealer is up the planter and harvester run it by themselves.
  - Upgrade: once it holds the chain's price (about 24,000 after the refund) plus the seed money for one planting, it removes the corner dealer and builds dryer, trimmer, packager and flower dealer in the same row.
  - If something else gets built on its ground it retries three times, then abandons the site (the half farm stays) and starts again somewhere else. An upgrade that is blocked is simply given up.
  - It decides from the world it is playing in and answers only with commands. All its randomness is its own seed, so any run replays.
- **Soak tool.** `--farm-bots N` (default: half the players, rounded up; the last N bots and the late joiner farm) and `--cash CENTS` (overrides the content). The report shows market revenue and what every farmer is doing. The bot tool takes `--kind random|farm`.
- **The "5-minute soak makes money" check became 12 minutes.** A cannabis crop needs 36 game hours, which is exactly 5 minutes, and then the harvest and the belt have to deliver. The tests run longer sessions: two farmers must reach "saving for the upgrade" and have sold flowers within 12 minutes; one farmer with 150,000 cents must finish the whole chain and sell flower bags within 15 minutes; both with no hash mismatch. All of it on the shipped content, over the lockstep network with latency and jitter.
- **Not yet real:** the M0 buildings (belt, source, sink, splitter, processor) are still free, because many older tests place them with no cash. Giving belts a price is a step 12 decision. The golden replay is only 3 minutes, so it contains farms being built but no sales; step 10 should make it cover sales (that needs the soak task in `.vscode/tasks.json` changed, which the user has to apply).
- Net tests got slower (about 50 s in all) because they simulate up to 15 minutes at 60 ticks a second.

## Save, load, join and replay with the economy (M1 step 10, implemented)

- `tests/Net.Lockstep.Tests/EconomySessionTests.cs` plays one 12 minute session on the shipped content over the lockstep network (latency 2, jitter 2): three `FarmBot` players from the start and a fourth joining at minute 7, after the first harvests have been sold. The server records it. Three things are then checked on that one session, the same three M0 criteria as before but with farms, wallets, plants, machine batches and market demand in the state:
  - **Late join (criterion 2):** the joiner arrives when the markets have already paid and the flower demand is still depressed, so its snapshot carries live economy state; it then reports every hash and none disagrees with the others.
  - **Replay (criterion 3):** the recording replayed from scratch matches every recorded hash, the live session's final hash, its end tick and its total market revenue.
  - **Save, load, continue (criterion 4):** replayed to minute 9, saved, loaded into a fresh world and continued: wallets, revenue and the full hash match at the load, every later recorded hash matches, and the final hash equals the live session's.
- **Why no random bot in that session.** The random bot rotates and removes buildings at random, and in 7 minutes it wrecked both farms (5 flowers sold instead of about 50 each). A lone farm behaves as designed: 53 flowers sold in the first cycle at 5.5 minutes, the second crop already growing. The random bot stays in the soak (the golden replay, CI, the exit review) as noise; the economy tests are where sales are asserted. If we want bots that survive the random one, `FarmBot` would need a repair pass (re-place missing buildings, re-rotate); not needed for M1.
- The exit review now has one `FarmBot` in its two-bot soak and two in the four-bot soak.
- **Golden replay.** Still the 3 minute recording from step 9: it holds farms being built but no sales. Making it cover sales needs a longer recording with only farm bots, for example `soak --minutes 8 --players 3 --join-at-minute 6 --farm-bots 3`, and that means changing the `record golden replay` task in `.vscode/tasks.json`, which has to be applied by the user. Planned for step 12, together with the final content tuning, so it only has to be recorded once more.

## Client: build menu, HUD, market panel, overlays (M1 step 11, implemented)

The client is still only a viewer and a command sender: every rule stays in `Sim.Core`. New code is `src/Client.Godot/Economy.cs` (a second half of `Main`); `Main.cs` was changed only where it hooks in.

- **Build menu from the content.** The palette is built from the loaded content, not hard-coded, in this order: belt, splitter, plot, well, sprinkler, planter, harvester, the named processors (dryer, trimmer, grinder, mixer, mold line, packager), suppliers, dealers, then the M0 source, sink and generic processor, and last "Erase". Each button shows its key and its price. Keys 1 to 0 pick the first ten, X picks the eraser. Buildings that cannot be rotated are always sent with rotation 0, because the server drops anything else.
- **Ghost.** The ghost is tinted by whether the avatar is within reach, shows the price, and goes red if you cannot afford it or the footprint is blocked.
- **HUD.** One line with your cash, what you carry, and the market's revenue so far; a hover line for whatever is under the cursor (plot growth and water, machine recipe and batch, dealer sales and earnings, current price for the item); and one hint line.
- **Hand actions.** F plants, G harvests, H sells what you carry (deposit), C cycles the recipe of the machine under the cursor. All act on the tile under the mouse and need the avatar within 3 tiles, as the server enforces.
- **Market panel (M).** Per product: demand as a percent, the price for each quality grade, how many were sold and how much was paid. It follows the world, so it is the same on every client.
- **Water overlay (O).** Tints the tiles that a well or sprinkler waters, so the radius of each is visible before you build. Computed on the client from the world's building list, never sent.
- **Hints.** In order, until each is no longer true: build a plot, add a well and a sprinkler, some plot cells are dry, you are carrying something, a plot has crops to plant, crops ready to harvest, you need a dealer, nothing sold yet, a pricing tip about flooding a market.
- **Demo factory.** The offline game used to start with the M0 demo factory. It now starts empty (the player starts with nothing); `--demo` after `--` brings the demo back.
- **Verification.** `build client` compiles. Nothing in step 11 can be run from my side, because Godot cannot run in this environment, so the look and feel is **untested**. The check is: Host and Join on two copies, both build a farm and sell, no desync in the HUD.
- **Known rough edges.** Hover and hint text are plain labels; no sound; no tooltips on the palette buttons. All are cut before M1 exit unless the playtest says they matter.
