# M1 exit review results

- Date (UTC): 2026-12-17 03:32
- Machine: Microsoft Windows 10.0.26300, 20 logical processors, .NET 8.0.34
- Settings: 60 simulated minutes per soak, 50 minutes for the one-farm timeline, content hash 39ECC9EFC70D6C1C
- Run time: 0.9 minutes

| # | Criterion | Result | Detail |
| --- | --- | --- | --- |
| 1 | Automated chain: farm bots build plot, water, harvester, processors, packager and dealer from the starting cash and then earn a profit every game day, with no hand-carrying | PASS | first sale 5:03, first operating profit 6:40, first bag sold 20:52, 10 of 12 operating days in profit, $136.16 a day over the last 6 days, nothing carried by hand |
| 2 | Determinism: a 60-minute soak with three bots running the full economy has zero hash mismatches, and its recording replays to the identical final hash | PASS | 216000 ticks, 3599 hashes compared, no mismatch, the markets paid $3,231.79. Replay: 3600 recorded hashes matched; final hash F917AF55B834D47D at tick 215999. Second machine: copy sessions\exit-review.replay there and run 'Sim.Tools replay sessions\exit-review.replay'; it must print the same final hash. |
| 3 | Save and load: saving mid-growth with the market depressed, then continuing, gives the same hashes as an uninterrupted run, at two split points | PASS | save at tick 72006 (6004 bytes, 18 plants growing, lowest demand 81%, wallets $281.11): 2399 later hashes matched; save at tick 144012 (6091 bytes, 18 plants growing, lowest demand 100%, wallets $831.69): 1199 later hashes matched |
| 4 | Join in progress: a player who joins at minute 10 gets the wallets, prices, plants and day clock, and matches every hash afterwards | PASS | the joiner arrived when the markets had paid $103.30 (wallets held $93.30) and reported 2999 hashes, all equal to the others |
| 5 | Speed: 20,000 belt items, 1,000 machines and 2,000 plants simulate within 8 ms per tick on the worst tick | PASS | worst tick 0.407 ms (average 0.101, 99th percentile 0.274) with 27496 belt items, 1000 machines and 2000 plants |
| 6 | Market behaviour: flooding drops the price and it recovers; the best simple selling loop is profitable but bounded | PASS | in the farm run the fresh flower price fell to 61% and came back to 100%. fresh_flower: costs 67c to make, floor price 25c at the best grade; best loop 40 a day earns $122.21 a day; profit a day at each rate: 2:$8.66 5:$21.66 10:$43.33 20:$86.66 40:$122.21 80:$94.58 160:$39.33 320:-$72.77 640:-$253.70. flower_bag: costs 600c to make, floor price 325c at the best grade; best loop 40 a day earns $1,696.96 a day; profit a day at each rate: 2:$118.00 5:$295.00 10:$590.00 20:$1,180.00 40:$1,696.96 80:$1,446.96 160:$947.92 320:-$74.96 640:-$1,560.80. gummy_pack: costs 190c to make, floor price 90c at the best grade; best loop 40 a day earns $371.44 a day; profit a day at each rate: 2:$32.20 5:$80.50 10:$161.00 20:$322.00 40:$371.44 80:$292.48 160:$135.44 320:-$184.64 640:-$594.64 |
| 7 | Regression (M0 criterion 6): four bots, two of them random, placing and removing at once never desync | PASS | 216000 ticks, 3599 hashes compared, 3578 buildings placed, no mismatch |

