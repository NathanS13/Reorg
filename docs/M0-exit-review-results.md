# M0 exit review results

- Date (UTC): 2026-12-16 00:39
- Machine: Microsoft Windows 10.0.26300, 20 logical processors, .NET 8.0.34
- Settings: 60 simulated minutes per soak, content hash F0FA4CE6E82969B7
- Run time: 1.3 minutes

| # | Criterion | Result | Detail |
| --- | --- | --- | --- |
| 1 | Two clients and a headless server run 60 minutes with zero hash mismatches | PASS | 216000 ticks, 3599 hashes compared, no mismatch |
| 2 | A third client joins at minute 10 and matches every hash afterwards | PASS | the joiner reported 2999 hashes, all equal to the others |
| 3 | A recorded session replays to the identical final state hash | PASS | 3600 recorded hashes matched; final hash F2D6357CA41A8992 at tick 215999. Second machine: copy sessions\exit-review.replay there and run 'Sim.Tools replay sessions\exit-review.replay'; it must print the same final hash. |
| 4 | Save, then load, then continue gives the same hashes as an uninterrupted run | PASS | save at tick 72006 (117338 bytes): 2399 later hashes matched; save at tick 144012 (124937 bytes): 1199 later hashes matched |
| 5 | 20,000 belt items and 1,000 machines simulate within 8 ms per tick | PASS | worst tick 0.462 ms (average 0.056, 99th percentile 0.195) with 27496 belt items and 1000 machines |
| 6 | Placing machines and belts with four players at once never desyncs | PASS | 216000 ticks, 3599 hashes compared, 3609 buildings placed, no mismatch |

