# Syndicate (working title)

Top-down factory / crime-empire game, co-op first. This repo is milestone **M0: deterministic lockstep core**.
Design docs live outside the repo (Game Design Doc and M0 Prototype Spec). Section numbers below refer to the M0 spec.

## Requirements
- .NET 10 SDK (`global.json` pins 10.0.100) to build, plus the .NET 8 runtime (projects target net8.0; the Godot client targets net10.0)
- No other tools. NuGet restore needs network access once.

## Build, test, run
```
dotnet build
dotnet test
dotnet run --project src/Sim.Tools -- belts           # a source, ten belts and a sink: the delivered counter climbs
dotnet run --project src/Sim.Tools -- process         # source -> processor -> belts -> sink, loaded from data/content.json
dotnet run --project src/Sim.Tools -- demo            # two worlds, same seeded bot script, hashes must match
dotnet run -c Release --project src/Sim.Tools -- demo 1800 7
```

## M0 status (spec section 11)
- [x] 1. Skeleton: solution, projects, CI (Linux and Windows, Debug and Release), banned-API analyzer
- [x] 2. Foundations: `Fx` Q16.16, PCG32, canonical writer/reader, FNV-1a state hash, unit tests
- [x] 3. World and commands: chunks, entity pools, `Step`, command ordering and validation, place/remove/rotate, avatars, sub-hashed state hash, demo tool
- [x] 4. Belts, source and sink: slot-based lanes, turns, side entry, splitter, counters (written, awaiting first build)
- [x] 5. Offline Godot viewer (written, awaiting first run)
- [x] 6. Processor machine, recipes, content loader and content hash (written, awaiting first build)
- [ ] 7. Save, load, replay
- [ ] 8. Lockstep server and client
- [ ] 9. Join in progress and hash checks
- [ ] 10. Bots, soak and benchmark
- [ ] 11. Exit review

**Build status.** Steps 1 to 3 built and passed on the first run (35 tests); step 4 added 9 more, all passing except one test-only bug that is now fixed. Steps 4 and 5 were written without a compiler:
run `dotnet test` and fix anything it finds before starting step 5.

## Verifying step 1 (the analyzer)
Add this line inside any method in `src/Sim.Core`:
```csharp
float x = 1.5f;
```
`dotnet build` must fail with `RS0030` (banned API: System.Single). Remove the line again. The banned list is
`src/Sim.Core/BannedSymbols.txt`: floats, `System.Math`, `Random`, clocks, `Environment`, threads and tasks,
`HashSet`, dictionary iteration, `GetHashCode`, file IO and sockets.

## Rules that protect determinism
- `Sim.Core` depends on nothing but the .NET base library. No engine, network, clock, file or thread access.
- All state changes happen in `World.Step(commands)`. One call is one tick.
- Commands are sorted by (player, seq) before applying, so arrival order within a tick never matters.
- Invalid commands are dropped and counted, never thrown. A command's tick must equal the world tick; its seq must be
  higher than the player's last seq (duplicates and old sequence numbers are dropped).
- Players act only after the server issues `PlayerJoin` for their slot. Joins and leaves are commands in the ordered stream.
- State is hashed through the same canonical writer used for saves (little-endian, no padding). `WorldHash` carries
  sub-hashes (tiles, entities, avatars, rng, meta) so a desync names the area that diverged.

## Layout
```
src/Sim.Core        simulation, no dependencies
src/Sim.Content     JSON content loader and content hash
src/Net.Lockstep    (step 8) protocol and transport
src/Sim.Tools       console tools: demo now; replay runner, bots, benchmark later
src/Server          (step 8) headless host
tests/              Sim.Core.Tests, Determinism.Tests, Net.Lockstep.Tests
data/content.json   items, buildings (ids by position, starting at 1) and the single M0 recipe
```
Client.Godot is added at step 5 (needs Godot 4 .NET installed).

## Step 5: the Godot viewer (`src/Client.Godot`)
Requires **Godot 4.8 (.NET edition)** and the **.NET 10 SDK** (Godot 4.8 needs it for C# projects; your .NET 8 SDK stays for
the rest of the repo). The client targets `net10.0` and references `Sim.Core` (`net8.0`). It is deliberately not part of
`Syndicate.sln`, so `dotnet build` and CI keep working without Godot.

Open it: Godot project manager, Import, pick `src/Client.Godot/project.godot`, then press F5. If your installed Godot is
not exactly 4.8.0, change the version in `Syndicate.Client.csproj` (`Godot.NET.Sdk/4.8.0`) to match.

Controls: `1` belt, `2` source, `3` sink, `4` splitter, `5` eraser. `R` rotates the ghost, `T` rotates the building under
the cursor. Left click or drag places, right click removes. Middle drag or WASD pans, mouse wheel zooms, space pauses.

What you should see on first launch:
1. Two demo factories: a source, a belt run with a turn and a sink (the sink number climbs), and a source feeding a splitter
   that sends alternate items to two sinks.
2. Orange, cyan, magenta and green items sliding smoothly along the belts, in two lanes.
3. The HUD line "emitted = delivered + on belts" holding true at all times.
4. A blue ghost under the mouse that turns red where placing is invalid. Drag to lay a belt line.
5. Items piling up behind a belt you delete, and resuming when you rebuild it.

The viewer is offline: clicks become commands in a local queue that the 60 Hz loop applies. It uses the same `World` and
command validation the network version will, so what you see here is what clients will agree on later.

### If the build says "NETSDK1045" or "MSB4062 ... System.Runtime 10.0.0.0"
The whole repo builds with the .NET 10 SDK (root `global.json`), while Sim.Core and the tests still target net8.0 (the
.NET 8 runtime must stay installed to run tests). Check that `dotnet --list-sdks` shows a 10.x SDK.

### If the build shows CS8802 / "Xunit could not be found" / "Sim.Core.csproj does not exist"
That means Godot was opened on a copy of the client files placed at the repo root (or anywhere other than
`src/Client.Godot`). Keep the repo layout intact and import exactly `src/Client.Godot/project.godot`. Delete any stray
`Syndicate.Client.csproj`, `project.godot`, `Main.tscn` and `.godot` folder from the repo root. The csproj now compiles only
its own folder's `*.cs`, but its `../Sim.Core` reference still needs the real layout.

### If Godot says "Cannot instantiate C# script ... associated class could not be found"
That means no built assembly was loaded. Godot expects the project file to be named after `project/assembly_name`, so it is
`Syndicate.Client.csproj`. After importing: close the project, delete the `.godot` folder inside `src/Client.Godot`, reopen it,
click the hammer (Build) at the top right, and read the MSBuild panel at the bottom. A compile error there is the real cause.

## VS Code setup
1. Install **VS Code**, the **.NET 8 and .NET 10 SDKs** and **Godot 4.8 .NET**. Check with `dotnet --list-sdks`.
2. File, Open Folder, pick the repo root (the folder with `Syndicate.sln`). Accept the recommended extensions
   (C# Dev Kit and godot-tools).
3. Edit `.vscode/settings.json` and `.vscode/launch.json`: set the Godot executable path to where you put it.
4. Ctrl+Shift+B builds the sim, and the test task runs `dotnet test`. Run and Debug has "Sim.Tools demo".
5. Godot: in Godot, Editor, Editor Settings, Dotnet, Editor, set External Editor to Visual Studio Code, so double-clicking a
   script opens it in VS Code. Keep Godot open for the project (`src/Client.Godot`) and run the client with F5 there, or via
   the "Godot client (play)" launch profile.
6. Sim.Core stays net8.0 and the client is net10.0. Both build with the .NET 10 SDK, pinned in the root `global.json`.

## Step 6: processor and content data
- `Processor` is a 2x2 building. Items from a belt or source pointing at any of its tiles go into its input buffer (max 8).
  Each batch takes exactly the recipe's tick count. Finished product waits in an output buffer (max 8) and is pushed onto the
  first tile along its facing edge, one item per tick, alternating lanes. A full output buffer stops it (`BlockedOutput`).
- Status (`World.GetMachineStatus`): `Working`, `StarvedInput`, `BlockedOutput`, `Idle` (no recipe). The Godot viewer colours the
  machine green, yellow or red and shows `input > output` plus a progress bar.
- `ConfigureMachine` command switches the recipe (must belong to that machine; clears the buffers).
- `data/content.json` is loaded by `Syndicate.Content.ContentLoader`. Ids are positions in the file, starting at 1. Bad data throws
  `ContentException` with a message naming the field. `ContentData.Hash` is a canonical hash of the meaning of the data
  (formatting, comments and key order do not matter); clients will compare it at join (step 9).
- Viewer keys changed: 5 = processor, 6 = eraser. Place source -> processor -> belts -> sink and watch the status colours.
- Expected: `dotnet test` now runs 62 tests plus 1 skipped (16 new: 10 in `ProcessorTests`, 6 in `ContentTests`).
