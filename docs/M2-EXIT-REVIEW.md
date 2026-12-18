# M2 exit review

Status: all developer-checkable criteria pass on 2026-12-18. Open: the outside player test (criterion 6) and the second-OS replay of the 60-minute recording.

Full results of the 60-minute run are in `docs/M2-EXIT-REVIEW-RESULTS.md` (content hash 0678D267AE918621, 8 of 8 checks pass). Tests: 331 pass (Sim.Core 221, Determinism 21, Net.Lockstep 89).

| # | Criterion (docs/M2-SPEC.md) | Result | Evidence |
| --- | --- | --- | --- |
| 1 | M1 still holds with belt costs | PASS | 60-minute soak, 3599 hashes, no mismatch; replay matched 3600 hashes (final hash 480F550430D3929F); save and load at two split points (2399 and 1199 later hashes); join at minute 10 (2999 hashes); worst tick 1.037 ms with 27,496 belt items, 1,000 machines and 2,000 plants. The golden replay (12 minutes) runs on Linux and Windows in CI. |
| 2 | Unlock correctness | PASS | `UnlockTests` (14): locked buildings and recipes refused, charge once, per player, save/load, hash covers ownership, loader rules. `UnlockOverTheNetworkTests` walks every `CommandType` through a real client. The recorded soak buys the unlock with 4 players (including the late joiner) and replays and saves with it. Mutation checks: removing the gate fails 3 tests, writing zeros for ownership fails 2 (the soaks cannot see that one, both sides agree on the zeros). |
| 3 | Economy | PASS | First operating profit 6:40 with belt costs. Flower alone $136.16 a day; with the gummy line $188.42 a day; unlock and conversion cost $440 net, paid back in 8.4 game days (limit 15). All five markets profitable and bounded (flooding at 640 a day loses money): fresh flower, flower bag, gummy pack, pre-roll, wax jar. |
| 4 | Blueprints | PASS | `BlueprintTests` (11): a 42-piece flower and gummy line pasted through a real client reproduces exactly (recipes included); four rotations; blocked, locked and unaffordable pieces skipped and reported; JSON round trip. Client: Ctrl+C, Ctrl+V, R, Ctrl+S, Ctrl+O. The client builds and launches clean; the paste ghost and keys have not been used by a person yet. |
| 5 | Fronts | PASS | `FrontTests` (10): 1.5 times wholesale, capacity per game hour with refusal and reset, shared demand drops both ways, hand deposit stops at capacity, save and load, loader and world rules. |
| 6 | Outside player test | OPEN | Not run. Protocol: from an empty lot, unlock gummies and use a blueprint within 60 minutes, hints only. The M1 outside test (empty lot to automated sales in 30 minutes) goes first. |

Added beyond the criteria: pre-roll line (unlock $100) and wax (unlock $300), both with their own dealer and market; `economy --gummies`; exit review check 8.

Known gaps:
- Blueprint keys and the unlock list in the M panel have been smoke-run (no errors) but not clicked through; I cannot see the Godot window. First thing to try by hand: unlock gummies with U, build a few buildings, Ctrl+C two corners, Ctrl+V and R, click.
- Pre-roll and wax have chain tests and market checks but no test-scene layout and no bot.
- Retail fronts have no bot either.
