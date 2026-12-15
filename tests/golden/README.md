# Golden replay

`golden.replay` is a recorded session that the determinism tests replay on every machine. Record it with:

    dotnet run -c Release --project src/Sim.Tools -- soak --minutes 3 --players 3 --join-at-minute 1 --replay tests/golden/golden.replay

Commit the file. Record it again whenever simulation rules or `data/content.json` change on purpose.
Until it exists the golden tests pass without checking anything.
