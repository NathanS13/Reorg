# AGENTS.md

Guidance for AI agents (and humans) working in this repo. Read README.md for the full picture; this file is the short version of what matters when changing code.

## Project
Syndicate (working title): 2D top-down factory / crime-empire game, co-op first (4-5 players, one city per save, PC). Godot 4.8 .NET client, C#. Current milestone: **M0, the deterministic lockstep core** (spec: M0 Prototype Spec; exit criteria in `docs/M0-EXIT-REVIEW.md`).

## Layout
- `src/Sim.Core` deterministic simulation. Depends on nothing. Banned-API analyzer enforced.
- `src/Sim.Content` loads `data/content.json`, computes the content hash.
- `src/Net.Lockstep` protocol, transports, `LockstepServer`, `LockstepClient`, bots, `SimulatedSession`.
- `src/Server` headless server. `src/Sim.Tools` CLI: factory, replay, hashdiff, soak, bot, bench, exit-review.
- `src/Client.Godot` viewer (not in the .sln). `src/Shared` CLI arg parsing.
- `tests/` Sim.Core.Tests, Net.Lockstep.Tests, Determinism.Tests, `golden/golden.replay`.

## Build and test
- .NET 10 SDK builds everything (`global.json`); libraries and tests target net8.0 (needs the .NET 8 runtime), the Godot client targets net10.0.
- `dotnet build Syndicate.sln` then `dotnet test Syndicate.sln`.
- Timing-sensitive tools use `-c Release`: `dotnet run -c Release --project src/Sim.Tools -- exit-review --quick`.
- `TreatWarningsAsErrors` is on (plus xUnit analyzers). A warning fails the build.
- If the shell has no .NET SDK, you cannot compile: review carefully and say the code is unverified.

## Determinism rules (never break these)
- Sim.Core: no floats, `System.Math`, `Random`, clocks, `Environment`, threads/tasks, `HashSet`, dictionary iteration, `GetHashCode`, file IO or sockets. Use `Fx` (Q16.16), `Pcg32` (one stream per system), struct-of-arrays pools.
- All state changes happen in `World.Step(commands)`; commands are sorted by (player, seq); invalid commands are dropped and counted, never thrown.
- Anything that affects future ticks must be in the snapshot and the state hash.
- `Pcg32` is a mutable struct: never store it in a `readonly` field.
- Belts update in entity-index order (deterministic, but placement order affects speed).
- Changing sim rules or `data/content.json` changes the golden replay: re-record `tests/golden/golden.replay` (command in `tests/golden/README.md`).
- Net code is single-threaded and clock-free except the TCP reader thread; keep time out of `LockstepServer`/`LockstepClient`.

## C# gotchas learned here
- `InvalidDataException` is sealed. Truncated reads are `InvalidDataException` with `EndOfData.Is(e)`.
- `ImplicitUsings` is off: add every `using`.
- Sim.Core tests that create types named like members (`World` property vs type) rely on the Color-Color rule; fully qualify when ambiguous.
- Godot clashes: use `System.IO.Path`, `System.Environment` fully qualified in `Main.cs`.

## Workflow
- Small, reviewed commits. Run the tests before committing. Do not commit `bin/`, `obj/`, `.godot/`, `sessions/`, `diag/`.
- Do not edit `.github/workflows/` or `.vscode/` through remote device tools (they are refused); hand the file to the user.
- State plainly what was not run or verified.

## Status
M0 steps 1-10 written; steps 7-10 and the Godot rewrite were written without a compiler and are still being brought to a green build. Step 11 (exit review) is open.
