using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Reorg.Sim;

namespace Reorg.Net;

/// <summary>
/// Blueprints (M2 spec step 3). A blueprint is a copy of some of a player's buildings, stored by name and by position relative to
/// the top left corner of the group, so it survives content changes that only renumber things. It lives entirely in the client:
/// pasting is nothing but ordinary <c>PlaceBuilding</c> and <c>ConfigureMachine</c> commands, so the simulation, the server and
/// the replay format know nothing about it, and every rule (cost, unlocks, free ground) is enforced as usual.
/// </summary>
public sealed class BlueprintPiece
{
    public string Building { get; set; } = "";
    public int X { get; set; }
    public int Y { get; set; }
    public int Rot { get; set; }
    /// <summary>Recipe name for a processor, null for everything else.</summary>
    public string? Recipe { get; set; }
}

public sealed class Blueprint
{
    public string Name { get; set; } = "";
    public List<BlueprintPiece> Pieces { get; set; } = new();

    public bool IsEmpty => Pieces.Count == 0;
}

/// <summary>Name lookups for blueprint work. Build it from the loaded content (<c>BuildingNames</c> and <c>RecipeNames</c>, slot 0 unused).</summary>
public sealed class BlueprintNames
{
    private readonly string[] _buildings, _recipes;

    public BlueprintNames(string[] buildings, string[] recipes) { _buildings = buildings; _recipes = recipes; }

    public string BuildingName(int id) => id > 0 && id < _buildings.Length ? _buildings[id] : "";
    public string RecipeName(int id) => id > 0 && id < _recipes.Length ? _recipes[id] : "";
    public int BuildingId(string name) => name.Length == 0 ? 0 : Math.Max(0, Array.IndexOf(_buildings, name));
    public int RecipeId(string name) => name.Length == 0 ? 0 : Math.Max(0, Array.IndexOf(_recipes, name));
}

/// <summary>One building a paste will try to place.</summary>
public readonly struct PlannedPiece
{
    public readonly int Building, X, Y, Rot;
    public readonly int Recipe;   // recipe id to select after placing, 0 = leave the default
    public PlannedPiece(int building, int x, int y, int rot, int recipe) { Building = building; X = x; Y = y; Rot = rot; Recipe = recipe; }
}

/// <summary>What a paste would do right now, and what it cannot.</summary>
public sealed class PastePlan
{
    public readonly List<PlannedPiece> Place = new();
    public long Cost;
    public int Blocked;        // something is in the way, or off the map, or the name is unknown
    public int Locked;         // needs an unlock the player does not own
    public int Unaffordable;   // the wallet runs out
    public int LockedRecipes;  // placed, but left on the default recipe because the chosen one is locked
    public readonly SortedSet<int> MissingUnlocks = new();

    public int Skipped => Blocked + Locked + Unaffordable;
    public bool Complete => Skipped == 0 && LockedRecipes == 0;

    public string Summary()
    {
        var parts = new List<string> { Place.Count + " to place for " + Cost / 100 + "." + (Cost % 100).ToString("00") };
        if (Blocked > 0) parts.Add(Blocked + " blocked");
        if (Locked > 0) parts.Add(Locked + " locked");
        if (Unaffordable > 0) parts.Add(Unaffordable + " too expensive");
        if (LockedRecipes > 0) parts.Add(LockedRecipes + " recipes locked");
        return string.Join(", ", parts);
    }
}

public static class Blueprints
{
    public const int MaxPieces = 2000;

    /// <summary>
    /// Copy the player's own buildings that touch the rectangle at all (corners in either order, inclusive): a building with just one
    /// corner inside the rectangle is part of the copy.
    /// Positions become relative to the group's top left. Pieces are sorted so the same copy always gives the same blueprint.
    /// </summary>
    public static Blueprint Capture(World w, int player, int xa, int ya, int xb, int yb, BlueprintNames names, string name = "")
    {
        int x0 = Math.Min(xa, xb), x1 = Math.Max(xa, xb), y0 = Math.Min(ya, yb), y1 = Math.Max(ya, yb);
        var found = new List<(int X, int Y, BlueprintPiece Piece)>();
        for (int e = 0; e < w.Entities.HighWater && found.Count < MaxPieces; e++)
        {
            if (!w.Entities.IsAlive(e) || w.Entities.OwnerOf(e) != player) continue;
            if (!w.TryGetDef(w.Entities.TypeOf(e), out BuildingDef def)) continue;
            int rot = w.Entities.RotOf(e);
            World.Footprint(def, rot, out int fw, out int fh);
            int x = w.Entities.XOf(e), y = w.Entities.YOf(e);
            if (x > x1 || y > y1 || x + fw - 1 < x0 || y + fh - 1 < y0) continue;
            string? recipe = def.Kind == BuildingKind.Processor ? names.RecipeName(w.MachineRecipe(e)) : null;
            found.Add((x, y, new BlueprintPiece { Building = names.BuildingName(def.Id), X = x, Y = y, Rot = rot, Recipe = recipe }));
        }

        var bp = new Blueprint { Name = name };
        if (found.Count == 0) return bp;
        int ox = int.MaxValue, oy = int.MaxValue;
        foreach (var f in found) { ox = Math.Min(ox, f.X); oy = Math.Min(oy, f.Y); }
        foreach (var f in found) { f.Piece.X -= ox; f.Piece.Y -= oy; bp.Pieces.Add(f.Piece); }
        Sort(bp);
        return bp;
    }

    /// <summary>The player's own buildings that <see cref="Capture"/> would take for this rectangle, for cutting them out of the world.</summary>
    public static List<EntityId> Touching(World w, int player, int xa, int ya, int xb, int yb)
    {
        int x0 = Math.Min(xa, xb), x1 = Math.Max(xa, xb), y0 = Math.Min(ya, yb), y1 = Math.Max(ya, yb);
        var ids = new List<EntityId>();
        for (int e = 0; e < w.Entities.HighWater && ids.Count < MaxPieces; e++)
        {
            if (!w.Entities.IsAlive(e) || w.Entities.OwnerOf(e) != player) continue;
            if (!w.TryGetDef(w.Entities.TypeOf(e), out BuildingDef def)) continue;
            World.Footprint(def, w.Entities.RotOf(e), out int fw, out int fh);
            int x = w.Entities.XOf(e), y = w.Entities.YOf(e);
            if (x > x1 || y > y1 || x + fw - 1 < x0 || y + fh - 1 < y0) continue;
            ids.Add(w.Entities.IdOf(e));
        }
        return ids;
    }

    private static void Sort(Blueprint bp)
        => bp.Pieces.Sort((a, b) => a.Y != b.Y ? a.Y.CompareTo(b.Y) : (a.X != b.X ? a.X.CompareTo(b.X) : string.CompareOrdinal(a.Building, b.Building)));

    /// <summary>
    /// The blueprint turned a quarter turn (the same direction as a building's rotation going from 0 to 1). Everything keeps its place
    /// relative to everything else, and each rotatable building turns with the group. A building that cannot turn and is not square
    /// is dropped, because its footprint would change.
    /// </summary>
    public static Blueprint Rotated(Blueprint bp, World w, BlueprintNames names)
    {
        var turned = new List<BlueprintPiece>();
        foreach (BlueprintPiece p in bp.Pieces)
        {
            int id = names.BuildingId(p.Building);
            if (id == 0 || !w.TryGetDef(id, out BuildingDef def)) continue;
            World.Footprint(def, p.Rot, out int fw, out int fh);
            if (!def.Rotatable && fw != fh) continue;
            // cells (cx, cy) map to (-cy, cx); the new origin is the smallest corner of the turned footprint
            turned.Add(new BlueprintPiece
            {
                Building = p.Building, X = -(p.Y + fh - 1), Y = p.X, Rot = def.Rotatable ? (p.Rot + 1) & 3 : 0, Recipe = p.Recipe,
            });
        }

        var result = new Blueprint { Name = bp.Name, Pieces = turned };
        if (turned.Count == 0) return result;
        int minX = int.MaxValue, minY = int.MaxValue;
        foreach (var p in turned) { minX = Math.Min(minX, p.X); minY = Math.Min(minY, p.Y); }
        foreach (var p in turned) { p.X -= minX; p.Y -= minY; }
        Sort(result);
        return result;
    }

    /// <summary>
    /// Work out what pasting with the top left corner at (ox, oy) would place for this player right now, using the same checks the
    /// simulation will use. Pieces are taken in order, so when money runs short the later pieces are the ones left out.
    /// </summary>
    public static PastePlan Plan(World w, int player, Blueprint bp, int ox, int oy, BlueprintNames names)
    {
        var plan = new PastePlan();
        long balance = w.Balance(player);
        foreach (BlueprintPiece p in bp.Pieces)
        {
            int id = names.BuildingId(p.Building);
            if (id == 0 || !w.TryGetDef(id, out BuildingDef def)) { plan.Blocked++; continue; }
            if (!w.IsUnlocked(player, def.Unlock)) { plan.Locked++; plan.MissingUnlocks.Add(def.Unlock); continue; }
            int x = ox + p.X, y = oy + p.Y;
            if (!w.CanPlace(player, id, x, y, p.Rot)) { plan.Blocked++; continue; }
            if (def.Cost > balance) { plan.Unaffordable++; continue; }

            int recipe = 0;
            if (def.Kind == BuildingKind.Processor && p.Recipe != null)
            {
                int rid = names.RecipeId(p.Recipe);
                if (rid != 0 && rid != (def.Param & 0xFFFF) && w.TryGetRecipe(rid, out RecipeDef r) && r.Machine == def.Id)
                {
                    if (w.IsUnlocked(player, r.Unlock)) recipe = rid;
                    else { plan.LockedRecipes++; plan.MissingUnlocks.Add(r.Unlock); }
                }
            }
            balance -= def.Cost;
            plan.Cost += def.Cost;
            plan.Place.Add(new PlannedPiece(id, x, y, p.Rot, recipe));
        }
        return plan;
    }

    // ---- files -----------------------------------------------------------------------------------------------

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string ToJson(Blueprint bp) => JsonSerializer.Serialize(bp, Json);

    /// <summary>Reads a blueprint file. Anything malformed or out of range is an <see cref="InvalidDataException"/>, never a crash.</summary>
    public static Blueprint FromJson(string text)
    {
        Blueprint? bp;
        try { bp = JsonSerializer.Deserialize<Blueprint>(text); }
        catch (JsonException e) { throw new InvalidDataException("not a blueprint: " + e.Message); }
        if (bp == null || bp.Pieces == null) throw new InvalidDataException("not a blueprint");
        if (bp.Pieces.Count > MaxPieces) throw new InvalidDataException("too many pieces (max " + MaxPieces + ")");
        if (bp.Name == null || bp.Name.Length > 100) throw new InvalidDataException("bad blueprint name");
        foreach (BlueprintPiece p in bp.Pieces)
        {
            if (p == null || string.IsNullOrEmpty(p.Building) || p.Building.Length > 100) throw new InvalidDataException("a piece has no building name");
            if (p.Rot < 0 || p.Rot > 3) throw new InvalidDataException("a piece has a bad rotation");
            if (p.X < 0 || p.Y < 0 || p.X > 10_000 || p.Y > 10_000) throw new InvalidDataException("a piece is out of range");
            if (p.Recipe != null && p.Recipe.Length > 100) throw new InvalidDataException("a piece has a bad recipe name");
        }
        return bp;
    }
}

/// <summary>
/// Carries out a <see cref="PastePlan"/> through a client: sends every placement, then, once a processor exists, selects its recipe
/// (the entity id is not known until it is built, which is why this is two steps). Call <see cref="Update"/> every frame. It never
/// retries; whatever the server refused is counted in <see cref="Failed"/> and the caller reports it.
/// </summary>
public sealed class BlueprintPaster
{
    /// <summary>Ticks to wait for the server to apply a command before counting it as failed (input delay plus a lag allowance).</summary>
    public const uint TimeoutTicks = 300;

    private enum State : byte { Waiting, Placed, Configured, Failed }

    private readonly LockstepClient _client;
    private readonly PastePlan _plan;
    private readonly State[] _state;
    private readonly bool[] _configSent;
    private uint _startTick;
    private bool _started;
    private uint _configTick;

    public BlueprintPaster(LockstepClient client, PastePlan plan)
    {
        _client = client; _plan = plan;
        _state = new State[plan.Place.Count];
        _configSent = new bool[plan.Place.Count];
    }

    public bool Done { get; private set; }
    public int Placed { get; private set; }
    public int Failed { get; private set; }
    public int Total => _plan.Place.Count;

    /// <summary>Sends the placements. Returns false when the client is not connected, and nothing was sent.</summary>
    public bool Start()
    {
        if (_started) return true;
        if (!_client.IsLive || !_client.IsJoined) return false;
        foreach (PlannedPiece p in _plan.Place)
            if (!_client.Submit(CommandType.PlaceBuilding, p.Building, p.X, p.Y, p.Rot)) return false;
        _started = true;
        _startTick = _client.World!.Tick;
        if (_plan.Place.Count == 0) Done = true;
        return true;
    }

    public void Update()
    {
        if (!_started || Done || _client.World == null) return;
        World w = _client.World;
        int me = _client.Slot;
        bool waiting = false;

        for (int i = 0; i < _plan.Place.Count; i++)
        {
            if (_state[i] == State.Failed || _state[i] == State.Configured) continue;
            PlannedPiece p = _plan.Place[i];
            int e = w.EntityAt(p.X, p.Y);
            bool there = e >= 0 && w.Entities.TypeOf(e) == p.Building && w.Entities.XOf(e) == p.X && w.Entities.YOf(e) == p.Y && w.Entities.OwnerOf(e) == me;

            if (_state[i] == State.Waiting)
            {
                if (there) { _state[i] = State.Placed; Placed++; }
                else if (w.Tick > _startTick + TimeoutTicks) { _state[i] = State.Failed; Failed++; continue; }
                else { waiting = true; continue; }
            }

            // placed: select the recipe if one was asked for
            if (p.Recipe == 0 || w.MachineRecipe(e) == p.Recipe) { _state[i] = State.Configured; continue; }
            if (!there) { _state[i] = State.Failed; Failed++; continue; }   // it was removed again in the meantime
            if (!_configSent[i])
            {
                EntityId id = w.Entities.IdOf(e);
                _client.Submit(CommandType.ConfigureMachine, id.Index, id.Generation, p.Recipe);
                _configSent[i] = true;
                _configTick = Math.Max(_configTick, w.Tick);
            }
            if (w.Tick > Math.Max(_configTick, _startTick) + TimeoutTicks) { _state[i] = State.Configured; Failed++; }   // placed, but the recipe never took
            else waiting = true;
        }
        if (!waiting) Done = true;
    }
}
