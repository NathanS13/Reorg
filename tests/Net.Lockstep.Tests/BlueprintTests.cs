using System;
using System.Collections.Generic;
using System.IO;
using Reorg.Net;
using Reorg.Sim;
using Xunit;

namespace Reorg.Net.Tests;

/// <summary>M2 step 3: copy, rotate, paste and save blueprints, checked through real clients on a real server.</summary>
public class BlueprintTests
{
    private static readonly BlueprintNames Names = new(NetKit.Content.BuildingNames, NetKit.Content.RecipeNames);

    private sealed class Rig : IDisposable
    {
        public readonly LockstepServer Server;
        public readonly List<LockstepClient> Clients = new();
        private readonly MemoryListener _listener = new();

        public Rig(int cash, int players = 1)
        {
            Server = new LockstepServer(NetKit.Options(o => o.StartingCash = cash));
            Server.AddListener(_listener);
            for (int i = 0; i < players; i++)
                Clients.Add(new LockstepClient(_listener.Connect(), NetKit.Content.Buildings, NetKit.Content.Recipes, NetKit.Content.Hash, "p" + i, NetKit.Content.Unlocks));
            Pump(12);
        }

        public LockstepClient C => Clients[0];
        public World W => Clients[0].World!;

        public void Pump(int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                Server.Poll();
                Server.Tick();
                foreach (var c in Clients)
                {
                    c.Poll();
                    while (c.TryStep(countStall: false)) { }
                }
            }
        }

        public void Dispose()
        {
            foreach (var c in Clients) c.Dispose();
            Server.Dispose();
        }
    }

    private static int B(string name) => NetKit.Content.BuildingId(name);

    /// <summary>A flower line and a gummy tail, 42 pieces in all, built with the first client's own commands.</summary>
    private static void BuildLine(Rig r, LockstepClient c)
    {
        void Put(string name, int x, int y, int rot = 0) => c.Submit(CommandType.PlaceBuilding, B(name), x, y, rot);
        Put("cannabis_plot", 10, 10); Put("well", 8, 10); Put("sprinkler", 9, 11); Put("planter", 9, 12); Put("harvester", 14, 11);
        for (int x = 15; x <= 44; x++) Put("belt", x, 11);
        for (int x = 15; x <= 17; x++) Put("belt", x, 12);
        Put("dryer", 45, 11); Put("grinder", 47, 11); Put("packager", 49, 11); Put("gummy_dealer", 51, 11);
        r.Pump(20);
    }

    private static Rig LineRig()
    {
        var r = new Rig(1_000_000);
        r.C.Submit(CommandType.Unlock, NetKit.Content.UnlockId("gummy_line"));
        r.Pump(8);
        BuildLine(r, r.C);
        // the packager makes gummy packs, not bags
        int e = r.W.EntityAt(49, 11);
        EntityId id = r.W.Entities.IdOf(e);
        r.C.Submit(CommandType.ConfigureMachine, id.Index, id.Generation, NetKit.Content.RecipeId("pack_gummies"));
        r.Pump(8);
        return r;
    }

    private static Blueprint Copy(Rig r, int player = 0) => Blueprints.Capture(r.W, player, 8, 10, 52, 13, Names, "line");

    [Fact]
    public void Copying_takes_what_the_player_owns_inside_the_rectangle_relative_to_its_corner()
    {
        using var r = LineRig();
        Blueprint bp = Copy(r);

        Assert.Equal(42, bp.Pieces.Count);
        Assert.Contains(bp.Pieces, p => p.Building == "well" && p.X == 0 && p.Y == 0);             // the top left piece sits at 0, 0
        Assert.Contains(bp.Pieces, p => p.Building == "cannabis_plot" && p.X == 2 && p.Y == 0);
        Assert.Contains(bp.Pieces, p => p.Building == "packager" && p.X == 41 && p.Y == 1 && p.Recipe == "pack_gummies");

        // a rectangle that only reaches a corner of a building still takes the whole building
        Blueprint corner = Blueprints.Capture(r.W, 0, 8, 10, 11, 13, Names);
        Assert.Contains(corner.Pieces, p => p.Building == "cannabis_plot");
        Assert.Contains(corner.Pieces, p => p.Building == "well");
        Assert.DoesNotContain(corner.Pieces, p => p.Building == "harvester");

        // one that stops short of it does not
        Blueprint short1 = Blueprints.Capture(r.W, 0, 8, 10, 9, 13, Names);
        Assert.DoesNotContain(short1.Pieces, p => p.Building == "cannabis_plot");
        Assert.Contains(short1.Pieces, p => p.Building == "well");

        // the cut list names exactly the buildings the copy took
        Assert.Equal(bp.Pieces.Count, Blueprints.Touching(r.W, 0, 8, 10, 52, 13).Count);
        Assert.Equal(corner.Pieces.Count, Blueprints.Touching(r.W, 0, 8, 10, 11, 13).Count);

        // the corners can be given in either order
        Assert.Equal(Blueprints.ToJson(bp), Blueprints.ToJson(Blueprints.Capture(r.W, 0, 52, 13, 8, 10, Names, "line")));
    }

    [Fact]
    public void Pasting_a_forty_piece_layout_somewhere_else_reproduces_it_exactly()
    {
        using var r = LineRig();
        Blueprint bp = Copy(r);
        PastePlan plan = Blueprints.Plan(r.W, 0, bp, 8, 30, Names);
        Assert.True(plan.Complete, plan.Summary());
        Assert.Equal(42, plan.Place.Count);

        var paste = new BlueprintPaster(r.C, plan);
        Assert.True(paste.Start());
        for (int i = 0; i < 400 && !paste.Done; i++) { r.Pump(1); paste.Update(); }

        Assert.True(paste.Done);
        Assert.Equal(0, paste.Failed);
        Assert.Equal(42, paste.Placed);
        foreach (BlueprintPiece p in bp.Pieces)
        {
            int e = r.W.EntityAt(8 + p.X, 30 + p.Y);
            Assert.True(e >= 0, "nothing was built for " + p.Building);
            Assert.Equal(B(p.Building), r.W.Entities.TypeOf(e));
            Assert.Equal(p.Rot, r.W.Entities.RotOf(e));
            if (p.Recipe != null) Assert.Equal(NetKit.Content.RecipeId(p.Recipe), r.W.MachineRecipe(e));
        }
        Assert.Equal(0, r.Server.RejectedSubmits);
    }

    [Fact]
    public void A_paste_costs_what_the_buildings_cost()
    {
        using var r = LineRig();
        PastePlan plan = Blueprints.Plan(r.W, 0, Copy(r), 8, 30, Names);
        long before = r.W.Balance(r.C.Slot);

        var paste = new BlueprintPaster(r.C, plan);
        paste.Start();
        for (int i = 0; i < 400 && !paste.Done; i++) { r.Pump(1); paste.Update(); }

        // the buildings cost exactly the plan's total; the only other spending is seeds, which the pasted planter buys by itself
        long spent = before - r.W.Balance(r.C.Slot);
        long seeds = spent - plan.Cost;
        Assert.True(plan.Cost > 0);
        Assert.InRange(seeds, 0, 16 * 200);
        Assert.Equal(0, seeds % 200);
    }

    [Fact]
    public void Turning_the_blueprint_four_times_gives_back_the_same_one_and_every_turn_still_fits()
    {
        using var r = LineRig();
        Blueprint bp = Copy(r);

        Blueprint t = bp;
        for (int i = 0; i < 4; i++)
        {
            t = Blueprints.Rotated(t, r.W, Names);
            Assert.Equal(bp.Pieces.Count, t.Pieces.Count);
            // the turned-sideways versions are tall (4 x 45), so they go in the free strip at the left; the others are wide (45 x 4)
            PastePlan plan = i % 2 == 0 ? Blueprints.Plan(r.W, 0, t, 0, 0, Names) : Blueprints.Plan(r.W, 0, t, 8, 30, Names);
            Assert.Equal(0, plan.Blocked);
        }
        Assert.Equal(Blueprints.ToJson(bp), Blueprints.ToJson(t));

        // one quarter turn: the belt row along +x now runs along +y, and the belts face +y
        Blueprint once = Blueprints.Rotated(bp, r.W, Names);
        var belts = once.Pieces.FindAll(p => p.Building == "belt");
        Assert.All(belts, p => Assert.Equal(1, p.Rot));
    }

    [Fact]
    public void A_turned_paste_is_built_turned_and_its_processors_keep_their_recipes()
    {
        using var r = LineRig();
        Blueprint once = Blueprints.Rotated(Copy(r), r.W, Names);
        PastePlan plan = Blueprints.Plan(r.W, 0, once, 0, 0, Names);
        Assert.True(plan.Complete, plan.Summary());

        var paste = new BlueprintPaster(r.C, plan);
        paste.Start();
        for (int i = 0; i < 400 && !paste.Done; i++) { r.Pump(1); paste.Update(); }

        Assert.Equal(0, paste.Failed);
        foreach (BlueprintPiece p in once.Pieces)
        {
            int e = r.W.EntityAt(p.X, p.Y);
            Assert.Equal(B(p.Building), r.W.Entities.TypeOf(e));
            Assert.Equal(p.Rot, r.W.Entities.RotOf(e));
            if (p.Recipe != null) Assert.Equal(NetKit.Content.RecipeId(p.Recipe), r.W.MachineRecipe(e));
        }
    }

    [Fact]
    public void Ground_that_is_taken_is_reported_not_overbuilt()
    {
        using var r = LineRig();
        Blueprint bp = Copy(r);
        PastePlan onItself = Blueprints.Plan(r.W, 0, bp, 8, 10, Names);

        Assert.Empty(onItself.Place);
        Assert.Equal(42, onItself.Blocked);
        Assert.False(onItself.Complete);
        Assert.Contains("42 blocked", onItself.Summary());
    }

    [Fact]
    public void Locked_pieces_are_left_out_and_a_locked_recipe_stays_on_the_default()
    {
        using var r = new Rig(1_000_000, players: 2);
        // player 0 buys the gummy line and builds; player 1 does not
        r.Clients[0].Submit(CommandType.Unlock, NetKit.Content.UnlockId("gummy_line"));
        r.Pump(8);
        BuildLine(r, r.Clients[0]);
        EntityId id = r.W.Entities.IdOf(r.W.EntityAt(49, 11));
        r.Clients[0].Submit(CommandType.ConfigureMachine, id.Index, id.Generation, NetKit.Content.RecipeId("pack_gummies"));
        r.Pump(8);
        Blueprint bp = Copy(r);

        LockstepClient other = r.Clients[1];
        PastePlan plan = Blueprints.Plan(other.World!, other.Slot, bp, 8, 30, Names);

        Assert.Equal(2, plan.Locked);                       // the grinder and the gummy dealer
        Assert.Equal(1, plan.LockedRecipes);                // the packager is open, its gummy recipe is not
        Assert.Contains((int)NetKit.Content.UnlockId("gummy_line"), plan.MissingUnlocks);
        Assert.Equal(40, plan.Place.Count);
        Assert.Contains("2 locked", plan.Summary());

        var paste = new BlueprintPaster(other, plan);
        paste.Start();
        for (int i = 0; i < 400 && !paste.Done; i++) { r.Pump(1); paste.Update(); }

        Assert.Equal(0, paste.Failed);
        Assert.Equal(-1, other.World!.EntityAt(8 + 39, 30 + 1));           // the grinder's tile is empty
        int packager = other.World.EntityAt(8 + 41, 30 + 1);
        Assert.Equal(B("packager"), other.World.Entities.TypeOf(packager));
        Assert.Equal(NetKit.Content.RecipeId("bag_flower"), other.World.MachineRecipe(packager));
        Assert.Equal(0, r.Server.RejectedSubmits);
    }

    [Fact]
    public void When_the_money_runs_out_the_later_pieces_are_the_ones_left_out()
    {
        using var r = new Rig(20_000);
        var bp = new Blueprint();
        for (int i = 0; i < 6; i++) bp.Pieces.Add(new BlueprintPiece { Building = "dryer", X = i * 2, Y = 0 });   // 80.00 each

        PastePlan plan = Blueprints.Plan(r.W, 0, bp, 10, 10, Names);

        Assert.Equal(2, plan.Place.Count);
        Assert.Equal(4, plan.Unaffordable);
        Assert.Equal(16_000, plan.Cost);
        Assert.Equal(10, plan.Place[0].X);
        Assert.Equal(12, plan.Place[1].X);
    }

    [Fact]
    public void Other_players_buildings_are_not_copied()
    {
        using var r = new Rig(100_000, players: 2);
        r.Clients[0].Submit(CommandType.PlaceBuilding, B("belt"), 10, 10, 0);
        r.Clients[1].Submit(CommandType.PlaceBuilding, B("belt"), 11, 10, 0);
        r.Pump(12);

        Assert.Single(Blueprints.Capture(r.W, r.Clients[0].Slot, 0, 0, 30, 30, Names).Pieces);
        Assert.Single(Blueprints.Capture(r.W, r.Clients[1].Slot, 0, 0, 30, 30, Names).Pieces);
        Assert.Empty(Blueprints.Capture(r.W, r.Clients[0].Slot, 20, 20, 30, 30, Names).Pieces);
    }

    [Fact]
    public void A_blueprint_survives_being_saved_and_loaded_and_bad_files_are_refused()
    {
        using var r = LineRig();
        Blueprint bp = Copy(r);

        Blueprint back = Blueprints.FromJson(Blueprints.ToJson(bp));
        Assert.Equal(Blueprints.ToJson(bp), Blueprints.ToJson(back));

        Assert.Throws<InvalidDataException>(() => Blueprints.FromJson("not json"));
        Assert.Throws<InvalidDataException>(() => Blueprints.FromJson("null"));
        Assert.Throws<InvalidDataException>(() => Blueprints.FromJson("{\"Name\":\"x\",\"Pieces\":[{\"Building\":\"belt\",\"X\":0,\"Y\":0,\"Rot\":9}]}"));
        Assert.Throws<InvalidDataException>(() => Blueprints.FromJson("{\"Name\":\"x\",\"Pieces\":[{\"Building\":\"\",\"X\":0,\"Y\":0,\"Rot\":0}]}"));
        Assert.Throws<InvalidDataException>(() => Blueprints.FromJson("{\"Name\":\"x\",\"Pieces\":[{\"Building\":\"belt\",\"X\":-5,\"Y\":0,\"Rot\":0}]}"));
    }

    [Fact]
    public void An_unknown_building_name_is_counted_as_blocked_instead_of_crashing()
    {
        using var r = new Rig(100_000);
        var bp = new Blueprint();
        bp.Pieces.Add(new BlueprintPiece { Building = "teleporter", X = 0, Y = 0 });
        bp.Pieces.Add(new BlueprintPiece { Building = "belt", X = 1, Y = 0 });

        PastePlan plan = Blueprints.Plan(r.W, 0, bp, 10, 10, Names);

        Assert.Equal(1, plan.Blocked);
        Assert.Single(plan.Place);
    }
}
