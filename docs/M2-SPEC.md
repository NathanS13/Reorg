# M2 spec: progression and selling

Status: draft for sign-off, 2026-12-17. Replaces `docs/M2-NOTES.md` once agreed.

**Goal.** The factory you already have becomes a game with a reason to keep building: you pay to unlock new product lines, belts cost money so layout matters, you can copy a layout instead of rebuilding it, and you can sell by hand through shops for a better price. Still no enemies; pressure (police first) is M3.

**Decisions made (2026-12-17)**
- M2 theme: progression and selling. Pressure systems are M3, police first.
- Unlocks are bought with cash from the player's own wallet, and are per player. (Both were defaults you accepted.)
- Gummies are the first gated line, as a sample of the system.
- Belts cost money.

**Scope rule (unchanged).** A feature not in the exit criteria is cut before one that is delayed. Cut order if time runs out: wax, then pre-rolls, then fronts, then blueprint saving to disk (copy and paste in the session stays).

## Build order

1. **Belt cost and re-tune.** Content only: a `cost` on belt (target 50 cents a tile), splitter (200). The FarmBot budgets for belts. Re-run `economy` and `exit-review`; first operating profit must stay within 12 minutes. Change the content hash, re-record the golden replay, update the bench cash.
2. **Unlock system.**
   - Content: an `unlocks` list (`id`, `name`, `cost`, and the buildings and recipes it opens). Buildings and recipes may name the unlock they need.
   - Sim: per-player unlocked set, in the world state, the hash, and the save format. New command `Unlock` (P0 = unlock id) charges the player's account once. `PlaceBuilding` and `ConfigureMachine` reject anything locked for that player.
   - Server allow-list must be extended to the new command (this is the bug that hid F/G/H in M1; a test must submit every command type through a real client).
   - First unlock: **Gummy line** (grinder, mixer, mold line, sweet and gel suppliers, gummy dealer, the gummy packager recipe), price to be tuned (target about $150).
   - Format, replay and protocol versions go to 7.
3. **Blueprints (client side, no sim change).** Select a rectangle of your own buildings, copy, paste with a ghost that tints for cost and reach. Paste sends ordinary `PlaceBuilding` commands, then `ConfigureMachine` for processors once they exist (the two-step pattern the test scenes already use). Locked or unaffordable pieces are skipped and listed. Saved blueprints are JSON files in the user data folder. The server batch cap is 1,024 commands, which is plenty.
4. **Fronts and manual selling.** A front is a dealer-like building that buys items you carry or belt in at a retail price (about 1.5 times wholesale) but only up to a per-hour capacity, so it is a premium, low-volume outlet next to the automated dealer. It uses the same district market, so selling there also drops demand. Details are settled at the start of this step.
5. **Pre-rolls and wax** (content, not code): a roller (trimmed flower plus a paper supplier gives pre-rolls) and an extractor (ground flower plus a solvent supplier gives wax, then jars). Each gets a dealer market with its own prices and `dropBp`.
6. **Client UI:** locked buildings greyed in the palette with the price, an unlock panel, blueprint tools and a blueprint list.
7. **Bots and tuning:** the FarmBot learns belt costs, buys the gummy unlock when it can afford it, and runs a second line. Update the economy and market model checks. M2 exit review.

## Exit criteria

1. **M1 still holds, with belt costs:** the 60-minute 3-bot determinism soak plus replay on both OSes, save and load at two split points mid-growth, join at minute 10, and the speed check (20,000 belt items, 1,000 machines, 2,000 plants within 8 ms worst tick).
2. **Unlock correctness:** a locked building cannot be placed or configured by hand, by a bot, or by a hand-made command; buying twice charges once; an unlock is per player (a second player still sees it locked); an unlock survives save and load and replays identically; every command type is accepted from a real client over the server.
3. **Economy:** with belt costs, the first chain still earns an operating profit within 12 minutes; the gummy line after unlocking earns more per game day than flower alone and still pays back its unlock within a bounded time; the best simple loop for every product is profitable but bounded (the flood model as in M1, now for each new market).
4. **Blueprints:** copying and pasting a 40-piece layout reproduces it exactly and works in a joined session; a paste with locked or unaffordable pieces places the rest and reports what it skipped.
5. **Fronts:** capacity limits are enforced per game hour, the retail price is above wholesale, and flooding a front still drops the shared market price.
6. **Player test** by someone who has not seen the game: from an empty lot, unlock gummies and use a blueprint within 60 minutes, hints only. (The M1 outside test, empty lot to automated sales in 30 minutes, runs first on the current build.)

## Risks

- Belt cost changes the economy timeline; expect a second tuning pass after the unlock price is set.
- The per-player unlock set must be in the state hash and the save, or desync and save bugs appear (the same mutation checks as M1 apply: drop it from the hash and from the save, and tests must fail).
- Blueprint paste across a lagging connection can partly fail; the client must report, not retry silently.

## Out of M2 (M3 and later)

Police, farmers and rival gangs; land and more districts; oils, drinks and breeding; research with timers; shared team unlocks.

## Progress

- [x] Step 1: belt cost (belt 50c, splitter 200c). Economy timeline unchanged (first operating profit 6:40, about $136 a day). Tests that join players now give them cash. Golden replay re-recorded. Commit 2a21c39.
- [x] Step 2: unlock system. `unlocks` table in `data/content.json` (`gummy_line`, $150), per-account unlock masks in the economy state (hash and save), `Unlock` command (9), gating in `CanPlace`/`DoPlace` and `ConfigureMachine`, loader rules (unknown names, a building's starting recipe may not need more than the building), format, replay and protocol versions 7. The server allow-list now covers `Unlock`, and a test walks every `CommandType` through a real client. Client: locked buildings are greyed with their price, picking one says what it needs, U buys, C skips locked recipes; the test scenes buy the unlock first. Mutation checks: removing the gate fails 3 tests, dropping ownership from hash and save fails 2 (the session-level soaks cannot see it until a bot buys an unlock: step 7).
- [x] Step 3: blueprints, client side only (no sim change, no version bump). `src/Net.Lockstep/Blueprint.cs`: capture the player's own buildings fully inside a rectangle (relative to the top-left piece), quarter-turn rotation, a paste plan that checks unlocks, placement and cumulative cost (locked and unaffordable pieces are skipped and reported, a locked recipe falls back to the default), JSON save and load with validation, and a paster that sends the placements and then the recipe configuration once each building exists. 11 tests, including a 42-piece flower+gummy line that reproduces exactly. Client (`BlueprintUi.cs`): Ctrl+C then hold left click and drag a box (release copies and starts paste mode), Ctrl+V paste again with a ghost (blue = will place, red = blocked or skipped), R turns it, Ctrl+S saves to the user data `blueprints` folder, Ctrl+O loads the next saved file.
- [x] Step 4: fronts. New building kind `front` (not rotatable): buys one item at `retailBp` (15000 = 1.5 times) of the dealer's price, at most `capacity` items per game hour (counter in the entity, reset at each hour start, saved and hashed with the entities), then refuses so the belt backs up. It shares the dealer's demand: each front sale drops the shared price like a dealer sale. The loader requires a dealer for the same item, retail 1x to 10x, capacity 1 to 10000. Shipped: `flower_front` ($60, flower bags, 3 an hour) and `gummy_front` ($70, gummy packs, 6 an hour, needs the gummy unlock). Hand deposits work (stops at capacity). No state format change. 10 new tests; golden replay re-recorded; client draws it with used/capacity.
- [x] Step 5: pre-rolls and wax, content only. Items rolling_paper, pre_roll, solvent, wax, wax_jar. Unlock `roll_line` ($100): roller (1 trimmed flower + 2 paper gives 2 pre-rolls), paper supplier, pre-roll dealer (best grade $16.50, dropBp 150). Unlock `extracts` ($300): extractor (2 ground flower + 1 solvent gives 1 wax), jarrer (2 wax gives 1 jar), solvent supplier, wax dealer (best grade $35, dropBp 80). Neither needs the gummy line. Market check: pre_roll best loop 20 a day earns $305, wax_jar best loop 40 a day earns $1,145, both profitable and bounded (flooding at 640 a day loses money). 5 chain tests with hand-worked counts and grades. Golden re-recorded.
- [x] Step 6: client UI. Locked buildings greyed with price (step 2), blueprint tools (step 3), fronts drawn with used/capacity (step 4), and the M panel now lists every unlock with its price or "owned". U buys the unlock you last tried to use, or the next one you do not own.
- [x] Step 7: bots and the M2 economy check. `FarmBot(seed, kit, gummies: true)` saves up, buys `gummy_line`, removes the trimmer, packager and flower dealer, and builds grinder, mixer (with both suppliers below it), mold line, packager on `pack_gummies` and a gummy dealer (`economy --gummies`). The recorded soak in `exit-review` now runs gummy bots with $1,500 so soaks, save/load at two split points, the joiner and the golden replay all carry unlock state (mutation check: writing zeros for ownership passes the soaks because live and replay agree, and fails 2 unit tests; unit tests stay the guard for it). Exit review check 8: flower alone $136.16 a day, with the gummy line $188.42 a day, unlock plus conversion cost $440 net, payback 8.4 game days (limit 15). Markets check covers all five products (pre_roll and wax_jar profitable and bounded). 3 bot session tests.
- [x] M2 exit review written: `docs/M2-EXIT-REVIEW.md` (all developer checks pass; the outside player test is open).
- [x] Test scenes for M2: progression, blueprints, fronts, extras (`src/Client.Godot/Scenes.cs`, menu buttons and `--scene-*` flags). See `docs/M2-EXIT-REVIEW.md`.
- [x] Testing cheats: `CommandType.Cheat` = 10 (`src/Sim.Core/Cheats.cs`): +cash for the asking player (1 to $1,000,000) and unlock everything, free. A server forwards it only with `ServerOptions.AllowCheats` (off by default, on in the Godot client). Client panel on the left edge (F1 hides): +$200, +$10,000, unlock everything, and a speed button (x1, x4, x10, offline games only). Replays and hashes are unchanged unless a cheat is used. 5 tests.
- [x] Blueprint selection takes any of your buildings the rectangle touches (one corner is enough), and Ctrl+X cuts: it copies, removes what it took (part refund), and starts paste mode so the group can be placed elsewhere (placing charges the cost again).
- [x] Limits test scene (`--scene-limits`) and a third cheat, `CheatGive` (item a dealer buys, quality 1 to 5, up to 40 on the avatar's carry stack), with F1 buttons for flower bags, gummy packs, pre-rolls and wax jars. Walk next to a dealer or front and press H over it. A real line makes only about 4 bags a day, far below a front's 3 an hour, so this is the quick way to test the hourly caps. 3 more tests.
