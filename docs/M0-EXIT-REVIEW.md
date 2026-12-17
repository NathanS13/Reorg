# M0 exit review

M0 is done when all six criteria below pass on a real machine, the second-machine replay agrees, and the mutation check
shows that the tests notice non-determinism. Everything here was written without a compiler or a test run, so the first job
is `dotnet test Reorg.sln`. Do not start the review until that is green.

## 1. Run it

Quick pass first (about 5 simulated minutes per soak), then the full one (60 simulated minutes, a few minutes of real time
because the soaks run on a virtual clock):
```
dotnet run -c Release --project src/Sim.Tools -- exit-review --quick
dotnet run -c Release --project src/Sim.Tools -- exit-review --report docs/exit-review-results.md
```
It prints PASS or FAIL for each criterion with the numbers behind it and writes a markdown report. It also saves the recorded
session to `sessions/exit-review.replay` for step 2 below.

| # | Criterion (M0 spec section 1) | How it is measured | Result | Date and machine |
|---|---|---|---|---|
| 1 | Two clients and a headless server run 60 minutes with zero hash mismatches | soak A: two bots plus the joiner, server compares every client hash each 60 ticks | PASS | 60 min, 216000 ticks, 3599 hashes, no mismatch. 2026-12-15, Windows 10.0.26300, 20 logical processors, .NET 8.0.34 |
| 2 | A third client joins at minute 10 and matches every hash afterwards | soak A: the joiner's hash reports all equal the server's | PASS | joiner reported 2999 hashes, all equal. 2026-12-15, Windows 10.0.26300, 20 logical processors, .NET 8.0.34 |
| 3 | A recorded session replays to the identical final hash on a second machine | `replay` of the soak A recording; this machine in-process, a second machine by hand (below) | PASS | 3600 hashes matched, final F2D6357CA41A8992 at tick 215999. Second OS: Ubuntu 26.04 under WSL, .NET 10.0.16 (net8.0 rolled forward), same final hash and all 3600 hashes; golden replay recorded on Windows also passes there. 2026-12-15 |
| 4 | Save, load, continue gives the same hashes as an uninterrupted run | two split points in the recorded session, snapshot, reload, replay the rest | PASS | saves at ticks 72006 and 144012 matched 2399 and 1199 later hashes. 2026-12-15, Windows 10.0.26300, 20 logical processors, .NET 8.0.34 |
| 5 | 20,000 belt items and 1,000 machines simulate within 8 ms per tick (worst tick) | `bench`: 24 rings of 140 tiles plus 1,000 source-processor-belt-sink chains, Release build | PASS | worst tick 0.462 ms (avg 0.056, p99 0.195), 27496 belt items, 1000 machines, budget 8 ms. 2026-12-15, Windows 10.0.26300, 20 logical processors, .NET 8.0.34 |
| 6 | Two players placing at once never desync | soak B: four bots for 60 simulated minutes | PASS | four bots, 216000 ticks, 3609 buildings placed, no mismatch. 2026-12-15, Windows 10.0.26300, 20 logical processors, .NET 8.0.34 |

Record the machine (CPU, OS, .NET version) next to criterion 5: it is the only criterion that depends on speed.

## 2. Replay on a second machine (criterion 3)

The point is a different CPU, operating system or .NET build, because that is where hidden non-determinism shows up.

1. On machine A: `dotnet run -c Release --project src/Sim.Tools -- soak --minutes 10 --players 3 --join-at-minute 3 --seed 5 --replay sessions/second-machine.replay`
   It prints `final state hash ...`. Write it down.
2. Copy `sessions/second-machine.replay` and the same repo commit (including `data/content.json`) to machine B.
3. On machine B: `dotnet run -c Release --project src/Sim.Tools -- replay sessions/second-machine.replay`
   It must print `OK: every recorded hash matched.` and the same final hash as machine A.
4. If it does not, `hashdiff` finds the first difference. Replay machine B's own run, record it, and compare:
   `Sim.Tools hashdiff a.replay b.replay` names the first tick, which part of the state (tiles, entities, avatars, belts, rng, meta)
   and the commands around that tick.

CI covers the same ground continuously: `tests/golden/golden.replay` is replayed on Windows and Linux in every run
(see the README for how to record it). Record it before closing M0.

## 3. Mutation check

The tests are only useful if they fail when the simulation stops being deterministic. Prove it once:

**Mutation 1, a clock (the analyzer must stop it).** In `src/Sim.Core/World.cs`, inside `Step`, add `var t = System.DateTime.Now;`.
`dotnet build` must fail with `RS0030` (banned API). Remove the line.

**Mutation 2, hidden state outside the world (the tests must stop it).** In `World.cs` add a field
`private static int _mutation;` and, in `Step` just before `RunSources();`, the line
`if (++_mutation % 5000 == 0) RunSources();`. Every world in the process shares the counter, so two worlds that should stay in
step drift apart (and a replay no longer matches the live run it recorded). `dotnet test Reorg.sln` must fail in
`Determinism.Tests` (shuffle and replay tests) and in `Net.Lockstep.Tests` (sessions comparing clients). Remove the lines.

Record below which tests failed. If a mutation does not make a test fail, that is a hole in the tests: add a test before closing M0.

| Mutation | Build or test that failed | Date |
|---|---|---|
| 1. `DateTime.Now` in `Step` | build: error RS0030, 'DateTime' is banned (No clocks in the simulation) | 2026-12-15 |
| 2. static counter calls `RunSources` twice | 13 of 140 tests failed, including SessionTests.The_server_replay_reproduces_the_session_exactly | 2026-12-15 |

## 4. If a criterion fails

- **1, 2 or 6 (soak).** The run prints the seeds it used and writes `diag/desync-tick<N>.txt`. Re-run with the same `--seed` and
  `--replay file`, then `replay file --stop <tick before N>` to bisect. The diagnostic names the first differing part of the state.
- **3 or 4 (replay, save/load).** `replay` names the tick and area of the first mismatch. A save/load failure means something that
  affects the future is not in the snapshot: compare `SnapshotBytes()` against a world that was never saved.
- **5 (speed).** `bench` prints average, median, 99th percentile and worst tick. A worst tick that is far above the 99th is usually
  the garbage collector or the machine, not the simulation: run it again and use `--ticks 3000`. A consistently high average means the
  hot loops need work (belts and machines are the first places to look).

## 5. Sign-off

- [x] `dotnet test Reorg.sln` green on Windows (Debug locally, Debug and Release in CI)
- [x] CI green on Windows and Linux, including the golden replay (2026-12-15)
- [x] `exit-review` full run: all six PASS (attach `docs/M0-exit-review-results.md`; the command's `--report docs/exit-review-results.md` now holds the latest M1 results, so that M0 run is kept under its own name)
- [x] Replay checked on a second OS (WSL Ubuntu), same final hash
- [x] Both mutations caught
- [x] A real session with the Godot client: Host and Join (two instances on one PC, localhost), both placed buildings, 211 hashes checked, no desync report (2026-12-15). A true two-machine session is still worth doing once.
