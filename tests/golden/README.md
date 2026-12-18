# Golden replay

`golden.replay` is a recorded session that the determinism tests replay on every machine. Record it with:

    dotnet run -c Release --project src/Sim.Tools -- soak --minutes 12 --players 3 --join-at-minute 8 --farm-bots 3 --replay tests/golden/golden.replay

Commit the file. Record it again whenever simulation rules or `data/content.json` change on purpose.
Until it exists the golden tests pass without checking anything.

## History

| When | Why | Final hash |
|---|---|---|
| M0 | First recording, 3 bots plus a late joiner, 10800 ticks | 55AC5153E841586A |
| M1 step 1 | Economy added: new sub-hash, snapshot and replay format version 2 | A7C14850E810EF2F |
| M1 step 3 | Item quality: sinks now sum the grades they take and processors carry grade sums (rules changed, no format change) | C73E117E1C0AF9DD |
| M1 step 4 | Plots and plants: avatar carry stack, farming RNG stream, plant cells in the snapshot. World snapshot, replay and protocol format version 3 | F35CF39738FDF40A |
| M1 step 5 | Water: wells, sprinklers, wilting. A dry counter per plant cell is saved and hashed. World snapshot, replay and protocol format version 4 | 0D9673844C97B0F6 |
| M1 step 6 | Harvester and planter added to `data/content.json` (new content hash; the bots do not use them, so the final state hash is unchanged). No format change | 0D9673844C97B0F6 |
| M1 step 7 | Machines get a third state word (extra recipe inputs), suppliers, the flower and gummy recipes in content. World snapshot, replay and protocol format version 5 | 02D74C735E629116 |
| M1 step 8 | Dealers and the market: per-product demand is saved and hashed in the economy section, dealer buildings in content. World snapshot, replay and protocol format version 6 | E6881F3AC8FEFF63 |
| M1 step 9 | Content gets `startingCash` (25,000 cents per wallet) and the soak now mixes bots: two of the three play the economy (`FarmBot`), one throws random commands, the late joiner farms. No format change | EF64170EC326FB76 |
| M1 step 12 | Retuned prices (`corner_dealer` and `flower_dealer`), so the content hash changed, and a longer recording: 12 minutes, three farm bots and a late joiner at minute 8, so it now holds real sales, wallets, depressed markets and a join into a running economy. It is the same session that `exit-review --quick` records (`sessions/exit-review.replay`), so that file can be copied instead of running the soak. No format change | 7767FD6D8186A715 |

A version bump makes the old file unreadable on purpose ("unsupported replay version"), so the golden tests fail until it is recorded again.
After recording, CI replays it on Linux and Windows, which is the cross-platform check.
| M2 step 1 | Belts cost 50 cents a tile and splitters 200 (content change, new content hash FCBD6D23694A918E), same 12-minute session recipe, re-recorded from `exit-review --quick`. No format change | 22F1A9777D081838 |
| M2 step 2 | Unlock system: format, replay and protocol versions 7 (per-account unlock masks in the economy state), `unlocks` table in the content (content hash 22BAF609CC574357), gummy line gated. Same 12-minute session recipe, re-recorded | BC94B2EF4714E5E7 |
| M2 step 4 | Fronts: `front` building kind (retail price multiple, hourly capacity, shares the dealer's market) and two shipped fronts, `flower_front` and `gummy_front` (content hash 74626EFF1A31586F). No state format change. Same recipe, re-recorded | BC94B2EF4714E5E7 |
| M2 step 5 | Pre-roll line (roller, paper supplier, pre-roll dealer, unlock `roll_line`) and wax (extractor, jarrer, solvent supplier, wax dealer, unlock `extracts`): content only, content hash 0678D267AE918621. Same recipe, re-recorded | BC94B2EF4714E5E7 |
| M2 step 7 | The recorded soak now has its farm bots buy the gummy unlock and convert their chain (start cash $1,500), so the recording carries `Unlock` and `ConfigureMachine` commands and unlock ownership in every hash. Same 12-minute recipe, re-recorded | 45EE7BA5A35B12F5 |
