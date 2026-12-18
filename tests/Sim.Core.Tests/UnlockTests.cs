using System;
using System.IO;
using Reorg.Content;
using Reorg.Sim;
using Xunit;

namespace Reorg.Sim.Tests;

/// <summary>M2 step 2: unlocks are bought once with the player's own money, gate buildings and recipes inside the simulation, and are saved and hashed.</summary>
public class UnlockTests
{
    private static string ShippedPath => Path.Combine(AppContext.BaseDirectory, "data", "content.json");

    private readonly ContentData _c = ContentLoader.LoadFile(ShippedPath);
    private uint _seq;

    private byte Gummy => _c.UnlockId("gummy_line");
    private int GummyCost => _c.Unlocks[Gummy].Cost;

    private World NewWorld(long cash0 = 100_000, long cash1 = 100_000)
    {
        var w = _c.CreateWorld(1, 1, 11);
        w.Step(new[] { new Command(w.Tick, World.ServerPlayer, ++_seq, CommandType.PlayerJoin, 0, (int)cash0) });
        w.Step(new[] { new Command(w.Tick, World.ServerPlayer, ++_seq, CommandType.PlayerJoin, 1, (int)cash1) });
        return w;
    }

    /// <summary>Runs one command and says whether the simulation accepted it.</summary>
    private bool Run(World w, Command c)
    {
        uint dropped = w.DroppedCommands;
        w.Step(new[] { c });
        return w.DroppedCommands == dropped;
    }

    private bool Place(World w, byte player, string building, int x, int y)
        => Run(w, Command.Place(w.Tick, player, ++_seq, _c.BuildingId(building), x, y, 0));

    private bool Buy(World w, byte player, int unlock) => Run(w, Command.UnlockIt(w.Tick, player, ++_seq, unlock));

    [Fact]
    public void TheShippedFileGatesTheWholeGummyLine()
    {
        foreach (string name in new[] { "grinder", "mixer", "mold_line", "sweet_supplier", "gel_supplier", "gummy_dealer" })
        {
            Assert.True(_c.Buildings[_c.BuildingId(name)].Unlock == Gummy, name + " should need the gummy line");
        }
        Assert.Equal(Gummy, _c.Recipes[_c.RecipeId("pack_gummies")].Unlock);
        Assert.Equal(0, _c.Buildings[_c.BuildingId("dryer")].Unlock);        // the flower line stays open
        Assert.Equal(0, _c.Buildings[_c.BuildingId("packager")].Unlock);
        Assert.Equal(0, _c.Recipes[_c.RecipeId("bag_flower")].Unlock);
    }

    [Fact]
    public void ALockedBuildingCannotBePlacedAndCostsNothingUntilTheUnlockIsBought()
    {
        var w = NewWorld();
        long before = w.Balance(0);

        Assert.False(Place(w, 0, "mixer", 5, 5));
        Assert.Equal(-1, w.EntityAt(5, 5));
        Assert.Equal(before, w.Balance(0));
        Assert.False(w.CanPlace(0, _c.BuildingId("mixer"), 5, 5, 0));

        Assert.True(Buy(w, 0, Gummy));
        Assert.True(w.CanPlace(0, _c.BuildingId("mixer"), 5, 5, 0));
        Assert.True(Place(w, 0, "mixer", 5, 5));
        Assert.True(w.EntityAt(5, 5) >= 0);
    }

    [Fact]
    public void AnOpenBuildingNeedsNoUnlock()
    {
        var w = NewWorld();
        Assert.True(Place(w, 0, "dryer", 5, 5));
        Assert.True(w.CanPlace(0, _c.BuildingId("belt"), 9, 9, 0));
    }

    [Fact]
    public void BuyingChargesTheWalletOnce()
    {
        var w = NewWorld();
        long start = w.Balance(0);

        Assert.True(Buy(w, 0, Gummy));
        Assert.Equal(start - GummyCost, w.Balance(0));
        Assert.True(w.IsUnlocked(0, Gummy));

        Assert.False(Buy(w, 0, Gummy));                 // already owned: dropped, not charged again
        Assert.Equal(start - GummyCost, w.Balance(0));
    }

    [Fact]
    public void ACommandThatCannotBePaidForChangesNothing()
    {
        var w = NewWorld(cash0: GummyCost - 1);

        Assert.False(Buy(w, 0, Gummy));
        Assert.Equal(GummyCost - 1, w.Balance(0));
        Assert.False(w.IsUnlocked(0, Gummy));

        Assert.False(Buy(w, 0, 0));                     // "no unlock" is not for sale
        Assert.False(Buy(w, 0, 17));                    // nor is something that does not exist
        Assert.False(Buy(w, 0, -3));
        Assert.Equal(GummyCost - 1, w.Balance(0));
    }

    [Fact]
    public void AnUnlockBelongsToThePlayerWhoBoughtIt()
    {
        var w = NewWorld();
        Assert.True(Buy(w, 0, Gummy));

        Assert.True(w.IsUnlocked(0, Gummy));
        Assert.False(w.IsUnlocked(1, Gummy));
        Assert.False(Place(w, 1, "mixer", 20, 20));     // the other player still cannot build it
        Assert.Equal(100_000, w.Balance(1));

        Assert.True(Buy(w, 1, Gummy));                  // and buys their own copy
        Assert.True(Place(w, 1, "mixer", 20, 20));
    }

    [Fact]
    public void ALockedRecipeCannotBeSelectedOnAnOpenMachine()
    {
        var w = NewWorld();
        Assert.True(Place(w, 0, "packager", 5, 5));
        var id = w.Entities.IdOf(w.EntityAt(5, 5));
        int gummyPacks = _c.RecipeId("pack_gummies");
        int before = w.MachineRecipe(w.EntityAt(5, 5));
        Assert.False(Run(w, new Command(w.Tick, 0, ++_seq, CommandType.ConfigureMachine, id.Index, id.Generation, gummyPacks)));
        Assert.Equal(before, w.MachineRecipe(w.EntityAt(5, 5)));

        Assert.True(Buy(w, 0, Gummy));
        Assert.True(Run(w, new Command(w.Tick, 0, ++_seq, CommandType.ConfigureMachine, id.Index, id.Generation, gummyPacks)));
        Assert.Equal(gummyPacks, w.MachineRecipe(w.EntityAt(5, 5)));
    }

    [Fact]
    public void AnUnlockSurvivesLeavingAndRejoining()
    {
        var w = NewWorld();
        Assert.True(Buy(w, 0, Gummy));

        w.Step(new[] { new Command(w.Tick, World.ServerPlayer, ++_seq, CommandType.PlayerLeave, 0) });
        w.Step(new[] { new Command(w.Tick, World.ServerPlayer, ++_seq, CommandType.PlayerJoin, 0, 100_000) });

        Assert.True(w.IsUnlocked(0, Gummy));
    }

    [Fact]
    public void ASavedWorldKeepsItsUnlocksAndContinuesTheSame()
    {
        var a = NewWorld();
        Assert.True(Buy(a, 0, Gummy));
        Assert.True(Place(a, 0, "mixer", 5, 5));
        for (int t = 0; t < 200; t++) a.Step(default);

        World b = World.ReadSnapshot(a.SnapshotBytes(), _c.Buildings, _c.Recipes, _c.Unlocks);
        Assert.Equal(a.ComputeHash(), b.ComputeHash());
        Assert.True(b.IsUnlocked(0, Gummy));
        Assert.False(b.IsUnlocked(1, Gummy));

        // the loaded world keeps enforcing the gate, and both worlds stay identical from here
        Assert.False(Place(b, 1, "grinder", 20, 20));
        Assert.True(Place(b, 0, "grinder", 20, 20));
        Assert.True(Place(a, 0, "grinder", 20, 20));
        a.Step(new[] { Command.Place(a.Tick, 1, ++_seq, _c.BuildingId("grinder"), 30, 30, 0) });
        for (int t = 0; t < 300; t++) { a.Step(default); b.Step(default); }
        // b did not see player 1's rejected placement, but a dropped it too, so the worlds agree except for the drop counter
        Assert.Equal(a.ComputeHash().Entities, b.ComputeHash().Entities);
        Assert.Equal(a.ComputeHash().Economy, b.ComputeHash().Economy);
    }

    [Fact]
    public void WhoOwnsWhatIsPartOfTheStateHash()
    {
        var a = NewWorld();
        var b = NewWorld(cash0: 100_000 - GummyCost);   // b has exactly the money a will have left after buying
        Assert.True(Buy(a, 0, Gummy));

        Assert.Equal(a.Balance(0), b.Balance(0));
        Assert.Equal(a.Balance(1), b.Balance(1));
        // the wallets match, so only the ownership can be what differs
        Assert.NotEqual(a.ComputeHash().Economy, b.ComputeHash().Economy);
    }

    [Fact]
    public void ASnapshotThatClaimsAnUnlockTheContentDoesNotHaveIsRefused()
    {
        var w = NewWorld();
        byte[] bytes = w.SnapshotBytes();
        // loading with a content set that has no unlock table at all must fail the consistency check, not silently continue
        Assert.True(Buy(w, 0, Gummy));
        byte[] owned = w.SnapshotBytes();
        Assert.ThrowsAny<Exception>(() => World.ReadSnapshot(owned, _c.Buildings, _c.Recipes, null));
        Assert.NotNull(World.ReadSnapshot(bytes, _c.Buildings, _c.Recipes, _c.Unlocks));
    }

    // ---- content file rules -------------------------------------------------------------------------------

    private static string Mini(string buildingUnlock = "", string recipeUnlock = "", string unlocks = "{ \"id\": \"u\", \"cost\": 100 }") => @"{
      ""items"": [ { ""id"": ""raw_material"" }, { ""id"": ""product"" } ],
      ""unlocks"": [ " + unlocks + @" ],
      ""buildings"": [
        { ""id"": ""processor"", ""size"": [2, 2], ""kind"": ""processor"", ""recipe"": ""make""" + buildingUnlock + @" }
      ],
      ""recipes"": [
        { ""id"": ""make"", ""machine"": ""processor""" + recipeUnlock + @",
          ""inputs"": [ { ""item"": ""raw_material"", ""count"": 2 } ],
          ""outputs"": [ { ""item"": ""product"", ""count"": 1 } ],
          ""ticks"": 120 }
      ]
    }";

    [Fact]
    public void TheContentFileMustNameRealUnlocksAndKeepStartingRecipesBehindTheirBuilding()
    {
        var ok = ContentLoader.Parse(Mini(", \"unlock\": \"u\"", ", \"unlock\": \"u\""));
        Assert.Equal(1, ok.Buildings[1].Unlock);
        Assert.Equal(1, ok.Recipes[1].Unlock);

        var e1 = Assert.Throws<ContentException>(() => ContentLoader.Parse(Mini(", \"unlock\": \"nope\"")));
        Assert.Contains("unknown unlock 'nope'", e1.Message);

        // a building that is open to everyone cannot start on a recipe that is not
        var e2 = Assert.Throws<ContentException>(() => ContentLoader.Parse(Mini("", ", \"unlock\": \"u\"")));
        Assert.Contains("must name the same unlock", e2.Message);

        var e3 = Assert.Throws<ContentException>(() => ContentLoader.Parse(Mini(unlocks: "{ \"id\": \"u\", \"cost\": 100 }, { \"id\": \"u\", \"cost\": 5 }")));
        Assert.Contains("duplicate unlock", e3.Message);

        var e4 = Assert.Throws<ContentException>(() => ContentLoader.Parse(Mini(unlocks: "{ \"id\": \"u\", \"cost\": -1 }")));
        Assert.Contains("cost", e4.Message);
    }

    [Fact]
    public void UnlockPricesAndGatesChangeTheContentHash()
    {
        ulong open = ContentLoader.Parse(Mini()).Hash;
        ulong gated = ContentLoader.Parse(Mini(", \"unlock\": \"u\"", ", \"unlock\": \"u\"")).Hash;
        ulong dearer = ContentLoader.Parse(Mini(", \"unlock\": \"u\"", ", \"unlock\": \"u\"", "{ \"id\": \"u\", \"cost\": 101 }")).Hash;
        Assert.NotEqual(open, gated);
        Assert.NotEqual(gated, dearer);
    }
}
