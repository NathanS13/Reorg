# Reorg (working title)

Top-down factory / crime-empire game, co-op first. This repo is milestone **M0: the deterministic lockstep core**:
a simulation that gives identical results on every machine, a server and client that keep four or five players in step,
and the tools to prove it. The design docs are in `docs/design/` (PDF snapshots of the Game Design Doc and M0 Prototype Spec, written when the game was called Syndicate; the live versions are Claude Docs). Prototype art is in `art/`. Section numbers
below refer to the M0 spec.

## Requirements
- **.NET 10 SDK** to build everything (`global.json` pins 10.0.100, newer 10.0.x is fine). Godot 4.8 needs it.
- **.NET 8 runtime** to run tests and tools (the libraries target net8.0; only the Godot client targets net10.0).
- **Godot 4.8 .NET edition**, only for the viewer in `src/Client.Godot`.
- NuGet restore needs network access once. Check with `dotnet --list-sdks` and `dotnet --list-runtimes`.

## Quick start
```
dotnet build Reorg.sln
dotnet test Reorg.sln                                  # about 290 tests, the network ones take about a minute
dotnet run -c Release --project src/Sim.Tools -- exit-review --quick
```
Use `-c Release` for anything timing related (`bench`, `exit-review`, long soaks). Debug builds are several times slower.

## Layout
```
src/Sim.Core        the simulation: Fx, Pcg32, World, belts, machines, snapshots, replays. Depends on nothing.
src/Sim.Content     loads data/content.json, validates it, computes the content hash
src/Net.Lockstep    protocol, transports (memory and TCP), LockstepServer, LockstepClient, bots, SimulatedSession
src/Server          headless dedicated server (a thin shell around LockstepServer)
src/Sim.Tools       console tools: factory, replay, hashdiff, soak, bot, bench, economy, exit-review
src/Client.Godot    the Godot 4.8 viewer: offline, host and join (not part of the solution, see below)
src/Shared          command-line parsing shared by Server and Sim.Tools
tests/              Sim.Core.Tests, Net.Lockstep.Tests, Determinism.Tests, golden/ (the recorded replay)
data/content.json   items, buildings (ids are positions, starting at 1) and recipes
docs/               M0-EXIT-REVIEW.md and M1-EXIT-REVIEW.md: how to measure and record the exit criteria; M1-DECISIONS.md
```

## The tools
All of them are `dotnet run -c Release --project src/Sim.Tools -- <command>`. Exit code: 0 success, 1 bad command line or
unreadable input, 2 the check failed. `--help` works everywhere.

| command | what it does |
|---|---|
| `factory [--ticks N]` | Source, processor, belts and sink from the content file; prints progress. A smoke test. |
| `soak [--minutes 60] [--players 4] [--join-at-minute 10] [--latency 2] [--jitter 2] [--delay 4] [--seed 1] [--replay FILE] [--diag-dir DIR]` | Bots against a real server on a virtual clock, with a late joiner. Fails on any hash mismatch. Runs far faster than real time. |
| `replay FILE [--stop TICK]` | Re-runs a recorded session headless and checks every recorded hash. |
| `hashdiff A B` | Compares two replays (for example the same game recorded on two machines): first tick that differs, which part of the state, and the commands around it. |
| `bot [--host 127.0.0.1] [--port 7777] [--seed 1] [--name bot] [--minutes 0]` | One real-time bot player for a running server. |
| `bench [--ticks 1200] [--warmup 5000] [--cells 1000] [--loops 24] [--plots 125] [--budget-ms 8]` | Builds 20,000+ belt items, 1,000 machines and 2,000 plants and times every tick. |
| `economy [--minutes 50] [--bots 1] [--cash CENTS] [--seed 1]` | Farm bots build and run the whole chain; one row per game day. The tool for tuning prices and times. |
| `exit-review [--minutes 60] [--quick] [--report FILE]` | Measures the M1 exit criteria and prints PASS or FAIL for each. |

Every run also keeps a copy of its output in `sessions/last-run.txt`.

### Server
```
dotnet run -c Release --project src/Server -- --port 7777
```
Options: `--port`, `--content`, `--chunks WxH`, `--seed`, `--delay` (input delay in ticks, default 4), `--max-players` (1 to 5),
`--replay FILE|none`, `--diag-dir`, `--no-pause`, `--quiet`. It records every session to `sessions/session-<time>.replay`
and writes a diagnostic file to `diag/` if hashes ever disagree (then it halts and exits with code 2).
Stop it with Ctrl+C so the replay is closed properly (a replay from a crashed server still works: the part that exists is checked).

Try it on one machine: start the server, then run `bot --minutes 2` in two more terminals, then connect the Godot client with Join.

### Godot client
Open Godot, Import, pick `src/Client.Godot/project.godot`, press F5. If your Godot is not exactly 4.8.0, change the version in
`Reorg.Client.csproj` (`Godot.NET.Sdk/4.8.0`). The menu has three modes:
- **Offline**: an in-process server and one client, with a demo factory. Space pauses.
- **Host**: the same, plus a TCP listener (default port 7777) so others can join you.
- **Join**: connect to `host:port`.

Command line (after `--`): `--offline`, `--host [port]`, `--join host:port`.

Keys: `1` belt, `2` source, `3` sink, `4` splitter, `5` processor, `6` eraser. `R` rotates the ghost, `T` rotates the building under
the cursor. Left click or drag places, right click removes. WASD pans, mouse wheel zooms, arrow keys move your avatar,
Esc returns to the menu. The HUD shows tick, server tick, buffered batches, stalls, ping, the latest hash check, and a
desync report path if one happens. Sessions are recorded to `sessions/` and desync reports go to `diag/` under Godot's user data folder.

The client is deliberately not in `Reorg.sln`, so `dotnet build` and CI keep working without Godot installed.
CI builds it in a separate job (`dotnet build src/Client.Godot/Reorg.Client.csproj`).

## How it stays in sync
- **Lockstep.** Only commands cross the network. The server collects them, puts them in order by tick and broadcasts a batch per tick.
  Every machine runs the same `World.Step(commands)` and gets the same state. Input delay `D` (default 4 ticks) hides latency:
  a command made at tick T runs at T + D.
- **Join in progress.** The server sends `Welcome`, then the world as a compressed snapshot in chunks, then every batch since
  the snapshot tick, then queues a `PlayerJoin` command. The new client's hashes are compared like everyone else's.
- **Hash checks.** Every 60 ticks each client sends its state hash (with sub-hashes for tiles, entities, avatars, belts, rng and meta).
  The server compares it with its own. A mismatch halts the session, tells everyone, and writes `desync-tick<N>.txt` naming
  the first differing part.
- **Failure handling.** A client more than 600 ticks behind is kicked. A disconnect becomes a `PlayerLeave` command.
  Garbage, wrong protocol, wrong content hash, a full server and illegal command types are all rejected and counted, never trusted.
- **Known limit.** A command in the same batch as its own `PlayerJoin` is dropped. Clients wait for `IsJoined` before acting.

## Rules that protect determinism
- `Sim.Core` depends on nothing but the .NET base library. No engine, network, clock, file or thread access.
  A banned-API analyzer (`src/Sim.Core/BannedSymbols.txt`) fails the build on floats, `System.Math`, `Random`, clocks,
  `Environment`, threads and tasks, `HashSet`, dictionary iteration, `GetHashCode`, file IO and sockets.
- All state changes happen in `World.Step(commands)`. One call is one tick, 60 per second.
- Commands are sorted by (player, seq) before applying, so arrival order never matters. A command's tick must equal the world tick,
  and its seq must be higher than the player's last one. Invalid commands are dropped and counted, never thrown.
- Players act only after the server issues `PlayerJoin` for their slot. Joins and leaves are commands in the ordered stream.
- State is hashed through the same canonical writer used for saves (little-endian, no padding), with FNV-1a 64.
- Numbers are `Fx` (Q16.16 integers). Randomness is PCG32 with one stream per system.
- Belts have two lanes of four slots and a shared step every 8 ticks. **Belts update in entity-index order**, which is
  deterministic but means a line placed upstream-first moves a little slower than one placed downstream-first.
- Content (`data/content.json`) is part of the simulation: ids are positions in the file, and clients and server compare the
  content hash at join. Changing the file on purpose changes the golden replay (below).

## Cross-platform check: the golden replay
`tests/golden/golden.replay` is one recorded session that every machine replays in the tests. CI does this on Windows and Linux,
so a platform difference in the simulation fails the build. The tests pass without checking anything until the file exists.
Record it once, then commit it:
```
dotnet run -c Release --project src/Sim.Tools -- soak --minutes 12 --players 3 --join-at-minute 8 --farm-bots 3 --replay tests/golden/golden.replay
```
Record it again whenever simulation rules or `data/content.json` change on purpose. The test names the first tick and part of the
state that differs, and says when the content hash is the reason.

## Verifying the analyzer
Add this line inside any method in `src/Sim.Core` and `dotnet build` must fail with `RS0030` (banned API: System.Single):
```csharp
float x = 1.5f;
```
Remove it again. The exit review procedure (`docs/M0-EXIT-REVIEW.md`) also describes a mutation check for the tests.

## M0 status (spec section 11)
- [x] 1. Skeleton: solution, projects, CI (Linux and Windows, Debug and Release), banned-API analyzer
- [x] 2. Foundations: `Fx`, PCG32, canonical writer and reader, FNV-1a state hash
- [x] 3. World and commands: chunks, entity pools, `Step`, command ordering and validation, avatars, sub-hashed state hash
- [x] 4. Belts, source, sink, splitter
- [x] 5. Offline Godot viewer
- [x] 6. Processor machine, recipes, content loader and content hash
- [x] 7. Save, load, replay (`Snapshot`, `ReplayWriter`, `ReplayRunner`)
- [x] 8. Lockstep server and client (memory and TCP transports)
- [x] 9. Join in progress and hash checks
- [x] 10. Bots, soak and benchmark
- [x] 11. Exit review: run it and record the results in `docs/M0-EXIT-REVIEW.md`

M0 is done. All six exit criteria pass, the replay agrees across Windows and Linux, CI is green, both mutations are caught,
and a Host/Join session with the Godot client ran with no desync (results in `docs/M0-EXIT-REVIEW.md`).

## M1 status (factory core)
Decisions are in `docs/M1-DECISIONS.md`.
- [x] 1. Economy core: integer money, per-player wallets, costs and refunds, Economy sub-hash, format version bump
- [x] 2. Game-day clock (12,000 ticks)
- [x] 3. Items with quality (the belt item variant byte)
- [x] 4. Plots and plants
- [x] 5. Water: wells and sprinklers
- [x] 6. Harvester and planter machines
- [x] 7. Quality recipes, packager, gummy line
- [x] 8. Dealer and market (one district)
- [x] 9. Bots run the economy; real costs and starting cash in content
- [x] 10. Save, load, join and replay with the economy; re-record the golden replay
- [x] 11. Client: build menu, HUD, market panel, overlays
- [x] 12. Tuning and the M1 exit review (every measured criterion passes; the playtest and a second-OS replay are still manual)

M1 is done on the bot side: the exit review passes all seven checks (`docs/M1-EXIT-REVIEW.md`, results in `docs/exit-review-results.md`),
and both new mutations are caught. What is left is a human playtest of the Godot client and a replay on a second OS.

## VS Code setup
1. Install **VS Code**, the **.NET 8 runtime and .NET 10 SDK** and **Godot 4.8 .NET**.
2. File, Open Folder, pick the repo root (the folder with `Reorg.sln`). Accept the recommended extensions
   (C# Dev Kit, C#, godot-tools, EditorConfig).
3. Set the Godot executable path in `.vscode/settings.json` and `.vscode/launch.json`.
4. Ctrl+Shift+B builds the solution, the test task runs `dotnet test`. Run and Debug has launch profiles for the server, a bot,
   a short soak, the quick exit review, and the Godot client (play, or join localhost).
5. In Godot, Editor, Editor Settings, Dotnet, Editor, set External Editor to Visual Studio Code, so double-clicking a script opens it there.

## Troubleshooting
**`NETSDK1045` or `MSB4062 ... System.Runtime 10.0.0.0`.** The repo builds with the .NET 10 SDK (root `global.json`) while
Sim.Core and the tests target net8.0. Check that `dotnet --list-sdks` shows a 10.x SDK. In VS Code the tasks clear the
`CustomAfterMicrosoftCommonTargets` variables that C# Dev Kit injects, which is the cause of the MSB4062 error. If you run
`dotnet build` in a VS Code terminal and see it, run it from a normal terminal or use the tasks.

**`CS8802`, "Xunit could not be found" or "Sim.Core.csproj does not exist" when Godot builds.** Godot was opened on files
copied outside `src/Client.Godot`. Import exactly `src/Client.Godot/project.godot` and delete any stray `Reorg.Client.csproj`,
`project.godot`, `Main.tscn` or `.godot` folder in the repo root.

**"Cannot instantiate C# script ... associated class could not be found".** No built assembly was loaded. Close the project,
delete the `.godot` folder inside `src/Client.Godot`, reopen it, click the hammer (Build) and read the MSBuild panel.
A compile error there is the real cause.

**Tests that rely on the clock.** `TcpSessionTests` use real loopback sockets and a short real-time loop. If one fails on a very
slow machine, run it again alone before suspecting the code.

**`bench` fails the budget in Debug.** Use `-c Release`. The 8 ms budget is for the worst single tick of the optimised build.
