# M2 notes (to plan properly before starting)

Decisions already made, carried over from M1. Nothing here is built yet.

## Step 1 candidates: progression and belt cost

Decided 2026-12-16: these go in M2, not M1, so the M1 sign-off (economy timeline, golden replay, content hash, bench) stays a stable baseline. Tag the last M1 commit as `m1` first.

1. **Belts cost money.** Today belt, source, sink, splitter and processor are free. Give belts a per-tile cost in `data/content.json`.
   - Tune together with blueprints: stamping many belts at once is why the cost matters.
   - Touches the FarmBot (it must budget for belts), the economy timeline in `economy` / `exit-review`, the bench cash, the golden replay and the content hash. Re-run the whole exit review after.
   - Re-tune the economy once, together with M2's new money sinks (police, farmers, rivals), not twice.
2. **Gummies gated behind an unlock** (a sample of the unlock system).
   - Needs new sim state: which unlocks each player (or the team) has, a command to buy or earn one, `PlaceBuilding` rejecting locked buildings, save and hash support, a format version bump.
   - Client: show locked buildings greyed in the palette with the unlock cost or condition.
   - Open: what unlocks it (cash cost, a sales milestone, or research), and whether unlocks are per player or shared by the team.
3. Then **blueprints** (copy, paste and save layouts).

## Other M2 items from M1

- Pre-rolls and wax as products.
- Manual selling through fronts to small-time dealers.
- Farmers, police and rival gangs (the pressure systems).
- Land and more districts (the market key already takes a district id).
- A FarmBot that expands and repairs.

## Open before M2 starts

- The outside player test for M1 criterion 7 (empty lot to automated sales in 30 minutes, hints only) runs on the current free-belt, ungated game.
- A known flaky test: `TcpSessionTests.A_content_mismatch_is_reported_over_a_real_socket` failed once in CI on a timing issue.
