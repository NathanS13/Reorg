using System;
using System.Collections.Generic;
using System.Text;
using Godot;
using Reorg.Sim;

namespace Reorg.Client;

/// <summary>
/// The economy half of the client (M1 step 11): the build palette, cash and carry readout, the market panel, hover information,
/// hints, the farm hand actions, and the drawing of plots, wells, sprinklers, machines and dealers. Like the rest of the client it
/// reads the world and answers with commands; it holds no rules.
/// </summary>
public partial class Main
{
    // ---- the build palette ----------------------------------------------------------------------------------

    private sealed class PaletteEntry
    {
        public string Name = "";
        public ushort Type;                // building id, or 0 for the eraser
        public int Cost;
        public byte Unlock;                // the unlock this building needs, 0 = none
        public string BaseText = "";      // button text when the building is open to the player
        public bool Erase => Type == 0;
    }

    private readonly List<PaletteEntry> _palette = new();
    private readonly List<Button> _toolButtons = new();
    private int _toolIndex;
    private Control _bottom;
    private Label _hover, _hint, _marketLabel;
    private PanelContainer _marketPanel;
    private bool _showWater, _showMarket;   // the market panel starts folded up to a one-line reminder
    private readonly HashSet<int> _wet = new();       // tiles a running sprinkler covers; rebuilt every frame (a few sprinklers, cheap)

    private PaletteEntry CurrentTool => _toolIndex < 0 || _toolIndex >= _palette.Count ? null : _palette[_toolIndex];
    private bool Erasing => CurrentTool != null && CurrentTool.Erase;

    private static string Pretty(string id)
    {
        string s = id.Replace('_', ' ');
        return s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);
    }

    private static string Money(long cents) => (cents < 0 ? "-$" : "$") + (Math.Abs(cents) / 100) + "." + (Math.Abs(cents) % 100).ToString("00");

    /// <summary>Where a building sits in the menu: belts first, then the farm in the order you build it, then machines, then the trading, then the M0 test buildings.</summary>
    private static int Rank(BuildingDef d, string name) => d.Kind switch
    {
        BuildingKind.Belt => 0,
        BuildingKind.Splitter => 1,
        BuildingKind.Plot => 2,
        BuildingKind.Well => 3,
        BuildingKind.Sprinkler => 4,
        BuildingKind.Planter => 5,
        BuildingKind.Harvester => 6,
        BuildingKind.Processor => name == "processor" ? 11 : 7,
        BuildingKind.Supplier => 8,
        BuildingKind.Dealer => 9,
        BuildingKind.Front => 9,
        BuildingKind.Source => 10,
        BuildingKind.Sink => 10,
        _ => 12,
    };

    private void BuildPalette()
    {
        _palette.Clear();
        var order = new List<(int Rank, int Id)>();
        for (int id = 1; id < _content.Buildings.Length; id++)
        {
            BuildingDef d = _content.Buildings[id];
            if (d.Id == 0) continue;
            order.Add((Rank(d, _content.BuildingNames[id]), id));
        }
        order.Sort((a, b) => a.Rank != b.Rank ? a.Rank.CompareTo(b.Rank) : a.Id.CompareTo(b.Id));
        foreach (var (_, id) in order)
            _palette.Add(new PaletteEntry { Name = Pretty(_content.BuildingNames[id]), Type = (ushort)id, Cost = _content.Buildings[id].Cost, Unlock = _content.Buildings[id].Unlock });
        _palette.Add(new PaletteEntry { Name = "Erase", Type = 0, Cost = 0 });
        _toolIndex = 0;
    }

    private static Label StyledLabel()
    {
        var l = new Label { MouseFilter = Control.MouseFilterEnum.Ignore };
        l.AddThemeColorOverride("font_color", Colors.White);
        l.AddThemeColorOverride("font_outline_color", Colors.Black);
        l.AddThemeConstantOverride("outline_size", 4);
        return l;
    }

    private void BuildEconomyUi(CanvasLayer layer)
    {
        // bottom: what is under the cursor, a hint, and the build menu
        var column = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", 4);
        layer.AddChild(column);
        column.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
        column.GrowVertical = Control.GrowDirection.Begin;
        _bottom = column;

        _hover = StyledLabel();
        _hint = StyledLabel();
        _hover.AutowrapMode = _hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _hint.AddThemeColorOverride("font_color", new Color(1f, 0.95f, 0.6f));
        column.AddChild(_hover);
        column.AddChild(_hint);

        var panel = new PanelContainer();
        column.AddChild(panel);
        var flow = new HFlowContainer();
        flow.AddThemeConstantOverride("h_separation", 4);
        flow.AddThemeConstantOverride("v_separation", 4);
        panel.AddChild(flow);

        var group = new ButtonGroup { AllowUnpress = true };
        for (int i = 0; i < _palette.Count; i++)
        {
            int index = i;
            PaletteEntry t = _palette[i];
            string key = t.Erase ? "X" : (i < 10 ? ((i + 1) % 10).ToString() : "");
            string text = (key.Length > 0 ? key + "  " : "") + t.Name + (t.Erase ? "" : "\n" + (t.Cost == 0 ? "free" : Money(t.Cost)));
            var b = new Button
            {
                Text = text, ToggleMode = true, ButtonGroup = group,
                FocusMode = Control.FocusModeEnum.None,        // so Space and Enter never press a button by accident
                CustomMinimumSize = new Vector2(88, 44),
            };
            t.BaseText = text;
            b.Pressed += () => SelectTool(index);
            flow.AddChild(b);
            _toolButtons.Add(b);
        }
        if (_toolButtons.Count > 0) _toolButtons[0].ButtonPressed = true;
        _bottom.Visible = false;

        // right: the market panel
        _marketPanel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        layer.AddChild(_marketPanel);
        _marketPanel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopRight);   // top, so it never sits on the build menu along the bottom
        _marketPanel.GrowHorizontal = Control.GrowDirection.Begin;
        _marketPanel.OffsetTop = 70;
        var margin = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        foreach (string side in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" }) margin.AddThemeConstantOverride(side, 12);
        _marketPanel.AddChild(margin);
        _marketLabel = new Label { MouseFilter = Control.MouseFilterEnum.Ignore };
        margin.AddChild(_marketLabel);
        _marketPanel.Visible = false;

        BuildCheatPanel(layer);
    }

    // ---- cheats (testing) -------------------------------------------------------------------------------------

    private PanelContainer _cheatPanel;
    private Button _speedButton;
    private bool _showCheats = true;
    private double _speed = 1;

    private void BuildCheatPanel(CanvasLayer layer)
    {
        _cheatPanel = new PanelContainer();
        layer.AddChild(_cheatPanel);
        _cheatPanel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterLeft);
        _cheatPanel.GrowVertical = Control.GrowDirection.Both;
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 4);
        _cheatPanel.AddChild(column);
        column.AddChild(new Label { Text = "CHEATS (F1 hides)" });
        AddCheat(column, "+ $200", () => Cheat(World.CheatCash, 20000));
        AddCheat(column, "+ $10,000", () => Cheat(World.CheatCash, 1000000));
        AddCheat(column, "Unlock everything", () => Cheat(World.CheatUnlockAll, 0));
        AddCheat(column, "Carry 40 flower bags", () => Give("flower_bag"));
        AddCheat(column, "Carry 40 gummy packs", () => Give("gummy_pack"));
        AddCheat(column, "Carry 40 pre-rolls", () => Give("pre_roll"));
        AddCheat(column, "Carry 40 wax jars", () => Give("wax_jar"));
        _speedButton = AddCheat(column, "Speed x1", CycleSpeed);
        _cheatPanel.Visible = false;
    }

    private Button AddCheat(Container parent, string text, Action action)
    {
        var b = new Button { Text = text, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(150, 32) };
        b.Pressed += action;
        parent.AddChild(b);
        return b;
    }

    private void Cheat(int kind, int amount)
    {
        if (!CanAct || !_client.IsJoined) { Flash("Not connected to a game yet."); return; }
        _client.Submit(CommandType.Cheat, kind, amount);
        Flash(kind == World.CheatCash ? "Cheat: +" + Money(amount) : "Cheat: everything unlocked");
    }

    /// <summary>Puts 40 of a product (top grade) on your carry stack. Walk to a dealer or front and press H over it to sell.</summary>
    private void Give(string item)
    {
        if (!CanAct || !_client.IsJoined) { Flash("Not connected to a game yet."); return; }
        int type = Array.IndexOf(_content.ItemNames, item);
        if (type <= 0) { Flash("This content has no " + item + "."); return; }
        _client.Submit(CommandType.Cheat, World.CheatGive, type, Item.MaxQuality, Avatars.MaxCarry);
        Flash("Cheat: carrying " + Avatars.MaxCarry + " " + Pretty(item) + ". Stand near a dealer or front and press H over it.");
    }

    private void CycleSpeed()
    {
        if (_mode != Mode.Offline) { Flash("Speed only changes in an offline game."); return; }
        _speed = _speed < 2 ? 4 : (_speed < 8 ? 10 : 1);
        _speedButton.Text = "Speed x" + _speed;
    }

    private void SelectTool(int index)
    {
        if (index < 0 || index >= _palette.Count) return;
        if (index == _toolIndex && !IsLocked(_palette[index])) { DeselectTool(); return; }   // one press of the active tool's key toggles it off
        if (IsLocked(_palette[index]))
        {
            // a locked building cannot be picked: say what it needs, and remember it so U buys it
            _pendingUnlock = _palette[index].Unlock;
            Flash(UnlockOffer(_pendingUnlock));
            if (_toolIndex >= 0 && _toolIndex < _toolButtons.Count) _toolButtons[_toolIndex].ButtonPressed = true;   // put the highlight back where it was
            return;
        }
        _toolIndex = index;
        _pendingUnlock = 0;   // U only buys what you last picked while it was locked
        if (index < _toolButtons.Count) _toolButtons[index].ButtonPressed = true;
    }

    /// <summary>No tool: left click does nothing (right click still removes). Any number key or button picks one again.</summary>
    private void DeselectTool()
    {
        if (_toolIndex >= 0 && _toolIndex < _toolButtons.Count) _toolButtons[_toolIndex].ButtonPressed = false;
        _toolIndex = -1;
        _pendingUnlock = 0;
        Flash("Tool off: left click does nothing. Press its key again to turn it back on.");
    }

    /// <summary>Keeps the K panel between the status text at the top and the build menu at the bottom, shrinking its text if it must.</summary>
    private void LayoutMarketPanel()
    {
        float top = _hud != null ? _hud.Position.Y + _hud.Size.Y + 8 : 70;
        float bottom = _bottom != null ? _bottom.GetGlobalRect().Position.Y - 8 : GetViewportRect().Size.Y - 120;
        _marketPanel.OffsetTop = top;
        float room = Math.Max(60, bottom - top);
        int size = _showMarket ? 21 : 18;   // as big as fits; the folded reminder a bit smaller
        _marketLabel.AddThemeFontSizeOverride("font_size", size);
        float need = _marketLabel.GetCombinedMinimumSize().Y + 24;
        while (need > room && size > 9)
        {
            size--;
            _marketLabel.AddThemeFontSizeOverride("font_size", size);
            need = _marketLabel.GetCombinedMinimumSize().Y + 24;
        }
    }

    // ---- unlocks (M2 spec step 2) ----------------------------------------------------------------------------

    private int _pendingUnlock;   // the unlock the player last looked at, which U buys

    private bool IsLocked(PaletteEntry e) => e.Unlock != 0 && _world != null && _client != null && _client.IsJoined && !_world.IsUnlocked(_client.Slot, e.Unlock);

    private string UnlockTitle(int id) => id > 0 && id < _content.UnlockTitles.Length ? _content.UnlockTitles[id] : "this";

    private string UnlockOffer(int id)
    {
        if (_world == null || !_world.TryGetUnlock(id, out var u)) return "";
        return "Locked: " + UnlockTitle(id) + " costs " + Money(u.Cost) + ". Press U to buy it.";
    }

    /// <summary>U: buy the unlock of the locked building you last picked. With nothing picked it does nothing.</summary>
    private void BuyUnlock()
    {
        if (!CanAct || !_client.IsJoined) { Flash("Not connected to a game yet."); return; }
        int id = _pendingUnlock;
        if (id == 0 || _world.IsUnlocked(_client.Slot, id)) { Flash("Nothing picked to buy. Click a greyed (locked) building first, then press U. K lists the unlocks."); return; }
        _world.TryGetUnlock(id, out var u);
        long have = _world.Balance(_client.Slot);
        if (have < u.Cost) { Flash(UnlockTitle(id) + " costs " + Money(u.Cost) + " and you have " + Money(have) + "."); return; }
        _client.Submit(CommandType.Unlock, id);
        _pendingUnlock = 0;
        Flash("Buying " + UnlockTitle(id) + " for " + Money(u.Cost) + ". Cash drops when the server confirms.");
    }

    // Greys out and relabels what the player has not unlocked yet. Runs every frame; only touches a button when it changes.
    private void RefreshLocks()
    {
        for (int i = 0; i < _palette.Count && i < _toolButtons.Count; i++)
        {
            PaletteEntry e = _palette[i];
            if (e.Unlock == 0) continue;
            bool locked = IsLocked(e);
            string text = locked ? e.BaseText.Substring(0, e.BaseText.LastIndexOf('\n') + 1) + "LOCKED  " + (_world.TryGetUnlock(e.Unlock, out var u) ? Money(u.Cost) : "") : e.BaseText;
            if (_toolButtons[i].Text != text) _toolButtons[i].Text = text;
            Color tint = locked ? new Color(0.55f, 0.55f, 0.6f) : Colors.White;
            if (_toolButtons[i].Modulate != tint) _toolButtons[i].Modulate = tint;
        }
    }

    private void ShowEconomyUi(bool playing)
    {
        if (_bottom != null) _bottom.Visible = playing;
        if (_marketPanel != null) _marketPanel.Visible = playing;
        if (_cheatPanel != null) _cheatPanel.Visible = playing && _showCheats;
    }

    private ushort ToolType() => CurrentTool != null ? CurrentTool.Type : _belt;

    /// <summary>Buildings that cannot be turned always go down at rotation 0, because the server refuses any other value for them.</summary>
    private int PlaceRot()
        => _world != null && _world.TryGetDef(ToolType(), out var d) && d.Rotatable ? _rot : 0;

    // ---- keys for the economy -------------------------------------------------------------------------------

    /// <summary>Handles the economy keys. Returns true when the key was one of them.</summary>
    private bool EconomyKey(Key k)
    {
        int digit = k switch
        {
            Key.Key1 => 0, Key.Key2 => 1, Key.Key3 => 2, Key.Key4 => 3, Key.Key5 => 4,
            Key.Key6 => 5, Key.Key7 => 6, Key.Key8 => 7, Key.Key9 => 8, Key.Key0 => 9,
            _ => -1,
        };
        if (digit >= 0)
        {
            if (digit < _palette.Count - 1) SelectTool(digit);   // the last entry is the eraser
            return true;
        }
        switch (k)
        {
            case Key.X: SelectTool(_palette.Count - 1); return true;
            case Key.U: BuyUnlock(); return true;
            case Key.O: _showWater = !_showWater; return true;
            case Key.M: ToggleMapMode(); return true;
            case Key.F1: _showCheats = !_showCheats; if (_cheatPanel != null) _cheatPanel.Visible = _showCheats; return true;
            case Key.K:
                _showMarket = !_showMarket;
                return true;
            case Key.F: case Key.G: case Key.H: case Key.C:
                HandAction(k);
                return true;
        }
        return false;
    }

    private void HandAction(Key k)
    {
        if (!CanAct) { Flash("Not connected to a game yet."); return; }
        var (tx, ty) = MouseTile();
        if (k != Key.C) Flash(DescribeHandAction(k, tx, ty));
        switch (k)
        {
            case Key.F: _client.Submit(CommandType.PlantSeed, tx, ty); break;
            case Key.G: _client.Submit(CommandType.Harvest, tx, ty); break;
            case Key.H: _client.Submit(CommandType.Deposit, tx, ty); break;
            case Key.C: CycleRecipe(tx, ty); break;
        }
    }

    // A short message under the hint line, so an action that the server will refuse never looks like nothing happened.
    private string _flash = "";
    private double _flashUntil;

    private void Flash(string text) { _flash = text; _flashUntil = Time.GetTicksMsec() / 1000.0 + 4.0; }

    /// <summary>Works out, from the world the client sees, what F, G or H will do at that tile, and says so (and why not).</summary>
    private string DescribeHandAction(Key k, int tx, int ty)
    {
        World w = _world;
        int me = _client.Slot;
        string verb = k == Key.F ? "Plant" : (k == Key.G ? "Harvest" : "Sell");
        double ax = w.Avatars.X[me].Raw / 65536.0, ay = w.Avatars.Y[me].Raw / 65536.0;
        string where = $"cursor tile ({tx},{ty}), you are at ({ax:F1},{ay:F1})";
        double reach = World.ReachTiles + 0.5;
        bool near = Math.Abs(ax - (tx + 0.5)) <= reach && Math.Abs(ay - (ty + 0.5)) <= reach;
        if (!near) return $"{verb}: too far. Walk within {World.ReachTiles} tiles with the arrow keys. {where}";
        if (k == Key.H)
            return w.Avatars.CarryCount[me] > 0 ? $"Sell: offering {w.Avatars.CarryCount[me]} {ItemName(w.Avatars.CarryItem[me])} to the building at {where}" : "Sell: you are not carrying anything (harvest with G first).";
        int e = w.EntityAt(tx, ty);
        if (e < 0 || !w.TryGetDef(w.Entities.TypeOf(e), out var d) || d.Kind != BuildingKind.Plot)
            return $"{verb}: there is no plot under the cursor. Put the mouse on a brown plot cell. {where}";
        PlantStage st = w.PlantAt(tx, ty);
        if (k == Key.F)
        {
            if (st != PlantStage.Empty) return $"Plant: this cell already holds a plant ({st}). Pick an empty cell.";
            long cash = w.Balance(me);
            if (cash < d.Crop.SeedCost) return $"Plant: a seed costs {Money(d.Crop.SeedCost)} and you have {Money(cash)}.";
            return $"Plant: sent for {Money(d.Crop.SeedCost)} at ({tx},{ty}). Cash drops when the server confirms.";
        }
        if (st == PlantStage.Ripe || st == PlantStage.Wilted) return $"Harvest: sent for ({tx},{ty}) ({st}).";
        return $"Harvest: this plant is not ripe yet ({st}, {w.PlantHoursAt(tx, ty)} of {d.Crop.GrowHours} hours).";
    }

    private void CycleRecipe(int tx, int ty)
    {
        int e = _world.EntityAt(tx, ty);
        if (e < 0) return;
        ushort type = _world.Entities.TypeOf(e);
        if (!_world.TryGetDef(type, out var def) || def.Kind != BuildingKind.Processor) return;
        var ids = new List<int>();
        for (int r = 1; r < _content.Recipes.Length; r++)
            if (_content.Recipes[r].Machine == type) ids.Add(r);
        if (ids.Count < 2) return;
        var open = ids.FindAll(r => _world.IsUnlocked(_client.Slot, _content.Recipes[r].Unlock));
        if (open.Count < ids.Count)
        {
            int locked = _content.Recipes[ids.Find(r => !open.Contains(r))].Unlock;
            _pendingUnlock = locked;
            if (open.Count < 2) { Flash("The other recipe is locked. " + UnlockOffer(locked)); return; }
        }
        ids = open;
        int cur = ids.IndexOf(_world.MachineRecipe(e));
        int next = ids[(cur + 1) % ids.Count];
        EntityId id = _world.Entities.IdOf(e);
        _client.Submit(CommandType.ConfigureMachine, id.Index, id.Generation, next);
    }

    // ---- the text the economy adds to the screen ---------------------------------------------------------------

    private string ItemName(int item)
    {
        int type = Item.TypeOf(item);
        string name = type > 0 && type < _content.ItemNames.Length ? Pretty(_content.ItemNames[type]) : "item";
        int g = Item.GradeOf(item);
        return g > 0 ? name + " (grade " + g + ")" : name;
    }

    private void EconomyHudLine(StringBuilder sb, World world)
    {
        if (!_client.IsJoined) return;
        int me = _client.Slot;
        sb.Append("cash ").Append(Money(world.Balance(me)));
        int carry = world.Avatars.CarryCount[me];
        if (carry > 0) sb.Append("   carrying ").Append(carry).Append(" x ").Append(ItemName(world.Avatars.CarryItem[me]));
        sb.Append("   markets have paid ").Append(Money(world.MarketRevenue()));
        sb.Append('\n');
    }

    private void UpdateEconomyUi(World world)
    {
        RefreshWet(world);
        RefreshLocks();
        UpdateBlueprints();
        if (_hover != null) _hover.Text = HoverText(world);
        if (_hint != null)
        {
            string h = Hint(world);
            string text = h.Length > 0 ? "Hint: " + h : "";
            if (_flash.Length > 0 && Time.GetTicksMsec() / 1000.0 < _flashUntil) text = _flash + (text.Length > 0 ? "\n" + text : "");
            _hint.Text = text;
        }
        if (_marketLabel != null) { _marketLabel.Text = _showMarket ? MarketText(world) : "Press K: market and unlocks"; LayoutMarketPanel(); }
    }

    private string MarketText(World w)
    {
        var sb = new StringBuilder("MARKET AND UNLOCKS   (K hides)\n");
        bool any = false;
        for (int item = 1; item < _content.ItemNames.Length; item++)
        {
            if (!w.HasMarket(item)) continue;
            any = true;
            sb.Append('\n').Append(Pretty(_content.ItemNames[item])).Append("   demand ").Append(w.MarketDemand(0, item) / 100).Append("%\n");
            sb.Append("  price, grade 1 to 5:");
            for (int g = 1; g <= 5; g++) sb.Append(' ').Append(Money(w.MarketPrice(0, Item.Make(item, g))));
            sb.Append("\n  sold ").Append(w.MarketSold(0, item)).Append(", paid ").Append(Money(w.MarketPaid(0, item))).Append('\n');
        }
        if (!any) sb.Append("\nno dealer buys anything here");
        sb.Append("\nEvery sale lowers the price;\nit recovers over the game day.");
        if (w.UnlockCount > 0 && _client != null && _client.IsJoined)
        {
            sb.Append("\n\nUNLOCKS   (U buys the next one,\nor the one you last tried to use)\n");
            for (int id = 1; id <= w.UnlockCount; id++)
            {
                if (!w.TryGetUnlock(id, out var u)) continue;
                sb.Append('\n').Append(UnlockTitle(id)).Append("   ").Append(w.IsUnlocked(_client.Slot, id) ? "owned" : Money(u.Cost));
            }
        }
        return sb.ToString();
    }

    private string HoverText(World w)
    {
        var (tx, ty) = MouseTile();
        if (!w.InBounds(tx, ty)) return "";
        int e = w.EntityAt(tx, ty);
        if (e < 0) return "tile " + tx + ", " + ty;
        if (!w.TryGetDef(w.Entities.TypeOf(e), out var def)) return "";

        var sb = new StringBuilder(Pretty(_content.BuildingNames[def.Id]));
        sb.Append("   (player ").Append(w.Entities.OwnerOf(e)).Append(')');
        switch (def.Kind)
        {
            case BuildingKind.Plot:
            {
                PlantStage stage = w.PlantAt(tx, ty);
                CropDef crop = def.Crop;
                if (stage == PlantStage.Empty) sb.Append("   empty cell: F plants it for ").Append(Money(crop.SeedCost));
                else if (stage == PlantStage.Ripe) sb.Append("   ripe: G harvests it by hand");
                else if (stage == PlantStage.Wilted) sb.Append("   wilted: G clears it");
                else sb.Append("   ").Append(stage).Append(", ").Append(w.PlantHoursAt(tx, ty)).Append(" of ").Append(crop.GrowHours).Append(" hours");
                if ((stage == PlantStage.Seed || stage == PlantStage.Growing) && !_wet.Contains(ty * w.Width + tx)) sb.Append("   NOT WATERED");
                break;
            }
            case BuildingKind.Processor:
            {
                if (w.TryGetRecipe(w.MachineRecipe(e), out var rec) && rec.Id < _content.RecipeNames.Length)
                    sb.Append("   recipe ").Append(Pretty(_content.RecipeNames[rec.Id]));
                sb.Append("   ").Append(w.GetMachineStatus(e));
                int recipes = 0;
                for (int r = 1; r < _content.Recipes.Length; r++) if (_content.Recipes[r].Machine == def.Id) recipes++;
                if (recipes > 1) sb.Append("   (C changes the recipe)");
                break;
            }
            case BuildingKind.Harvester:
                sb.Append("   reach ").Append(def.Param).Append(" tiles, holding ").Append(w.HarvesterItems(e));
                break;
            case BuildingKind.Planter:
                sb.Append("   reach ").Append(def.Param).Append(" tiles, plants empty cells at the owner's cost");
                break;
            case BuildingKind.Well:
                sb.Append("   feeds sprinklers within ").Append(def.Param).Append(" tiles");
                break;
            case BuildingKind.Sprinkler:
                sb.Append("   waters ").Append(def.Param).Append(" tiles around it");
                break;
            case BuildingKind.Front:
                sb.Append("   buys ").Append(ItemName(def.Param)).Append(" at ").Append(def.RetailBp / 100).Append("% of the dealer price, up to ").Append(def.Capacity).Append(" an hour; shares the dealer's market");
                break;
            case BuildingKind.Supplier:
                sb.Append("   sells ").Append(ItemName(def.Param)).Append(" at ").Append(Money(def.Price)).Append(" each, one per ").Append(def.Interval / 60.0).Append(" s");
                break;
            case BuildingKind.Dealer:
                if (def.Market != null)
                {
                    int item = def.Market.Item;
                    sb.Append("   buys ").Append(Pretty(_content.ItemNames[item]))
                      .Append(", pays ").Append(Money(w.MarketPrice(0, Item.Make(item, 3)))).Append(" for grade 3 now")
                      .Append(", sold ").Append(w.DealerSold(e)).Append(" for ").Append(Money(w.DealerPaid(e)));
                }
                break;
        }
        return sb.ToString();
    }

    private string Hint(World w)
    {
        if (!CanAct) return "";
        if (_scene != Scene.None && _sceneNote.Length > 0 && Time.GetTicksMsec() / 1000.0 < _sceneNoteUntil) return _sceneNote;
        int me = _client.Slot;
        int plots = 0, wells = 0, sprinklers = 0, planters = 0, harvesters = 0, dealers = 0, dryCells = 0, emptyCells = 0, ripeCells = 0;
        for (int e = 0; e < w.Entities.HighWater; e++)
        {
            if (!w.Entities.IsAlive(e) || w.Entities.OwnerOf(e) != me) continue;
            if (!w.TryGetDef(w.Entities.TypeOf(e), out var d)) continue;
            switch (d.Kind)
            {
                case BuildingKind.Plot:
                {
                    plots++;
                    int x = w.Entities.XOf(e), y = w.Entities.YOf(e);
                    int cells = Math.Min(d.Width * d.Height, World.MaxCells);
                    for (int i = 0; i < cells; i++)
                    {
                        int tx = x + i % d.Width, ty = y + i / d.Width;
                        PlantStage s = w.PlantAt(tx, ty);
                        if (s == PlantStage.Empty) emptyCells++;
                        else if (s == PlantStage.Ripe) ripeCells++;
                        else if ((s == PlantStage.Seed || s == PlantStage.Growing) && !_wet.Contains(ty * w.Width + tx)) dryCells++;
                    }
                    break;
                }
                case BuildingKind.Well: wells++; break;
                case BuildingKind.Sprinkler: sprinklers++; break;
                case BuildingKind.Planter: planters++; break;
                case BuildingKind.Harvester: harvesters++; break;
                case BuildingKind.Dealer: dealers++; break;
            }
        }

        bool carrying = w.Avatars.CarryCount[me] > 0;
        string HotkeyText(BuildingKind kind)
        {
            for (int i = 0; i < _palette.Count - 1; i++)
                if (w.TryGetDef(_palette[i].Type, out var d) && d.Kind == kind) return i < 10 ? " (key " + ((i + 1) % 10) + ")" : "";
            return "";
        }

        if (plots == 0) return "start with a plot" + HotkeyText(BuildingKind.Plot) + " on open ground. It is where plants grow. You begin with " + Money(w.Balance(me)) + ".";
        if (wells == 0 || sprinklers == 0) return "plants need water: build a well" + HotkeyText(BuildingKind.Well) + " and a sprinkler" + HotkeyText(BuildingKind.Sprinkler) + " near the plot. Press O to see what is watered.";
        if (dryCells > 0) return dryCells + " plants are not being watered. Put a sprinkler" + HotkeyText(BuildingKind.Sprinkler) + " closer (a well must be within its reach). O shows the watered tiles.";
        if (carrying && dealers == 0) return "you are carrying harvest. Build a dealer" + HotkeyText(BuildingKind.Dealer) + " and press H over it to sell what you carry.";
        if (carrying) return "press H with the cursor over a dealer (stand within " + World.ReachTiles + " tiles) to sell what you carry.";
        if (emptyCells > 0 && planters == 0) return "plant seeds by hand: stand within " + World.ReachTiles + " tiles with the arrow keys, point at a cell and press F. Or build a planter" + HotkeyText(BuildingKind.Planter) + " to do it for you.";
        if (ripeCells > 0 && harvesters == 0) return "plants are ripe: point at one and press G to harvest it, or build a harvester" + HotkeyText(BuildingKind.Harvester) + " and belt its output to a dealer.";
        if (dealers == 0) return "a dealer" + HotkeyText(BuildingKind.Dealer) + " pays for what you deliver to it. The corner dealer buys fresh flowers; feed it with a belt or by hand (H).";
        if (w.MarketRevenue() == 0) return "nothing sold yet. Belt a harvester's output into a dealer, or carry harvest there by hand.";
        return "every sale lowers that product's price and it recovers over the game day. The market panel (M) shows it. Drying, trimming and bagging flowers sells for far more.";
    }

    // ---- water ---------------------------------------------------------------------------------------------------

    /// <summary>Which tiles a running sprinkler waters, worked out from the world the same way the simulation does (whole tiles, squared distance).</summary>
    private void RefreshWet(World w)
    {
        _wet.Clear();
        var wells = new List<(int X, int Y, int R)>();
        for (int e = 0; e < w.Entities.HighWater; e++)
        {
            if (!w.Entities.IsAlive(e) || !w.TryGetDef(w.Entities.TypeOf(e), out var d) || d.Kind != BuildingKind.Well) continue;
            wells.Add((w.Entities.XOf(e), w.Entities.YOf(e), d.Param));
        }
        if (wells.Count == 0) return;
        for (int e = 0; e < w.Entities.HighWater; e++)
        {
            if (!w.Entities.IsAlive(e) || !w.TryGetDef(w.Entities.TypeOf(e), out var d) || d.Kind != BuildingKind.Sprinkler) continue;
            int sx = w.Entities.XOf(e), sy = w.Entities.YOf(e), r = d.Param;
            bool fed = false;
            foreach (var well in wells)
            {
                int dx = well.X - sx, dy = well.Y - sy;
                if (dx * dx + dy * dy <= well.R * well.R) { fed = true; break; }
            }
            if (!fed) continue;
            for (int ty = Math.Max(0, sy - r); ty <= Math.Min(w.Height - 1, sy + r); ty++)
                for (int tx = Math.Max(0, sx - r); tx <= Math.Min(w.Width - 1, sx + r); tx++)
                {
                    int dx = tx - sx, dy = ty - sy;
                    if (dx * dx + dy * dy <= r * r) _wet.Add(ty * w.Width + tx);
                }
        }
    }

    private void DrawWaterOverlay(World world, int x0, int y0, int x1, int y1)
    {
        foreach (int key in _wet)
        {
            int x = key % world.Width, y = key / world.Width;
            if (x < x0 || x > x1 || y < y0 || y > y1) continue;
            DrawRect(new Rect2(x * Tile, y * Tile, Tile, Tile), new Color(0.25f, 0.55f, 1f, 0.28f));
        }
        for (int e = 0; e < world.Entities.HighWater; e++)
        {
            if (!world.Entities.IsAlive(e) || !world.TryGetDef(world.Entities.TypeOf(e), out var d) || d.Kind != BuildingKind.Well) continue;
            Vector2 c = new((world.Entities.XOf(e) + 0.5f) * Tile, (world.Entities.YOf(e) + 0.5f) * Tile);
            DrawArc(c, (d.Param + 0.5f) * Tile, 0, Mathf.Tau, 64, new Color(0.4f, 0.8f, 1f, 0.6f), 2);
        }
    }

    // ---- drawing the buildings of the economy ------------------------------------------------------------------

    private void DrawEconomyBuilding(World world, int e, BuildingDef def, int x, int y, int rot)
    {
        World.Footprint(def, rot, out int w, out int h);
        Rect2 body = new(x * Tile + 2, y * Tile + 2, w * Tile - 4, h * Tile - 4);
        switch (def.Kind)
        {
            case BuildingKind.Plot:
                DrawPlot(world, def, x, y);
                break;
            case BuildingKind.Well:
                DrawRect(body, new Color(0.18f, 0.22f, 0.3f));
                DrawCircle(body.GetCenter(), Tile * 0.32f, new Color(0.25f, 0.55f, 0.95f));
                break;
            case BuildingKind.Sprinkler:
                DrawCircle(body.GetCenter(), Tile * 0.3f, new Color(0.2f, 0.3f, 0.4f));
                DrawArc(body.GetCenter(), Tile * 0.3f, 0, Mathf.Tau, 20, new Color(0.5f, 0.85f, 1f), 2);
                break;
            case BuildingKind.Harvester:
                DrawRect(body, new Color(0.6f, 0.4f, 0.15f));
                DrawArrow(body.GetCenter(), rot, new Color(1f, 0.9f, 0.6f));
                if (world.HarvesterItems(e) > 0)
                    DrawString(ThemeDB.FallbackFont, new Vector2(x * Tile + 3, y * Tile + 12), world.HarvesterItems(e).ToString(), HorizontalAlignment.Left, Tile - 4, 10, Colors.White);
                break;
            case BuildingKind.Planter:
                DrawRect(body, new Color(0.2f, 0.45f, 0.2f));
                DrawString(ThemeDB.FallbackFont, new Vector2(x * Tile + 9, y * Tile + 21), "P", HorizontalAlignment.Left, Tile, 14, new Color(0.85f, 1f, 0.8f));
                break;
            case BuildingKind.Supplier:
                DrawRect(body, new Color(0.35f, 0.3f, 0.5f));
                DrawArrow(body.GetCenter(), rot, new Color(0.9f, 0.85f, 1f));
                break;
            case BuildingKind.Front:
                DrawRect(body, new Color(0.2f, 0.4f, 0.4f));
                DrawRect(body, new Color(0.5f, 1f, 0.9f), false, 2);
                DrawString(ThemeDB.FallbackFont, new Vector2(x * Tile + 6, y * Tile + 24), "$$", HorizontalAlignment.Left, Tile, 20, new Color(0.7f, 1f, 0.95f));
                DrawString(ThemeDB.FallbackFont, new Vector2(x * Tile + 6, (y + h) * Tile - 8), world.FrontUsed(e) + "/" + def.Capacity, HorizontalAlignment.Left, w * Tile - 8, 12, Colors.White);
                break;
            case BuildingKind.Dealer:
                DrawRect(body, new Color(0.45f, 0.35f, 0.1f));
                DrawRect(body, new Color(1f, 0.85f, 0.3f), false, 2);
                DrawString(ThemeDB.FallbackFont, new Vector2(x * Tile + 6, y * Tile + 24), "$", HorizontalAlignment.Left, Tile, 22, new Color(1f, 0.9f, 0.4f));
                DrawString(ThemeDB.FallbackFont, new Vector2(x * Tile + 6, (y + h) * Tile - 8), world.DealerSold(e).ToString(), HorizontalAlignment.Left, w * Tile - 8, 12, Colors.White);
                break;
            default:
                DrawRect(body, new Color(0.3f, 0.3f, 0.3f));
                break;
        }
    }

    private void DrawPlot(World world, BuildingDef def, int x, int y)
    {
        int cells = Math.Min(def.Width * def.Height, World.MaxCells);
        for (int i = 0; i < cells; i++)
        {
            int tx = x + i % def.Width, ty = y + i / def.Width;
            PlantStage stage = world.PlantAt(tx, ty);
            float grown = def.Crop.GrowHours > 0 ? Mathf.Clamp(world.PlantHoursAt(tx, ty) / (float)def.Crop.GrowHours, 0f, 1f) : 0f;
            Color c = stage switch
            {
                PlantStage.Empty => new Color(0.27f, 0.2f, 0.14f),
                PlantStage.Seed => new Color(0.36f, 0.28f, 0.16f),
                PlantStage.Growing => new Color(0.16f + 0.1f * grown, 0.4f + 0.3f * grown, 0.18f),
                PlantStage.Ripe => new Color(0.82f, 0.9f, 0.3f),
                _ => new Color(0.38f, 0.33f, 0.3f),
            };
            DrawRect(new Rect2(tx * Tile + 1, ty * Tile + 1, Tile - 2, Tile - 2), c);
            if (stage == PlantStage.Wilted)
            {
                DrawLine(new Vector2(tx * Tile + 8, ty * Tile + 8), new Vector2(tx * Tile + Tile - 8, ty * Tile + Tile - 8), new Color(0.7f, 0.6f, 0.5f), 2);
                DrawLine(new Vector2(tx * Tile + Tile - 8, ty * Tile + 8), new Vector2(tx * Tile + 8, ty * Tile + Tile - 8), new Color(0.7f, 0.6f, 0.5f), 2);
            }
            else if ((stage == PlantStage.Seed || stage == PlantStage.Growing) && !_wet.Contains(ty * world.Width + tx))
                DrawCircle(new Vector2(tx * Tile + Tile - 7, ty * Tile + 7), 3, new Color(1f, 0.35f, 0.3f));   // a red dot: this plant is not watered
            else if (stage == PlantStage.Growing)
                DrawRect(new Rect2(tx * Tile + 5, ty * Tile + Tile - 8, (Tile - 10) * grown, 3), new Color(0.9f, 1f, 0.7f));
        }
        DrawRect(new Rect2(x * Tile, y * Tile, def.Width * Tile, def.Height * Tile), new Color(0.7f, 0.55f, 0.3f), false, 2);
    }

    private static Color ItemColor(int item)
    {
        int type = Item.TypeOf(item);
        if (type == Item.Product) return new Color(1f, 0.92f, 0.45f);
        if (type == Item.Raw) return Variant[Item.VariantOf(item) & 3];
        Color c = Color.FromHsv((type * 0.137f) % 1f, 0.65f, 0.95f);
        int g = Item.GradeOf(item);
        float shade = g == 0 ? 0.8f : 0.6f + 0.1f * g;   // a better grade is brighter
        return new Color(c.R * shade, c.G * shade, c.B * shade);
    }

    private void DrawGhost(World world)
    {
        if (DrawBlueprintOverlay(world)) return;
        PaletteEntry tool = CurrentTool;
        if (tool == null || tool.Erase) return;
        var (mx, my) = MouseTile();
        if (!world.InBounds(mx, my)) return;
        world.TryGetDef(tool.Type, out var gdef);
        int rot = gdef.Rotatable ? _rot : 0;
        World.Footprint(gdef, rot, out int gw, out int gh);
        bool fits = _client.IsJoined ? world.CanPlace(_client.Slot, tool.Type, mx, my, rot) : world.CanPlace(tool.Type, mx, my, rot);
        bool afford = !_client.IsJoined || world.Balance(_client.Slot) >= gdef.Cost;

        bool reach = gdef.Kind == BuildingKind.Well || gdef.Kind == BuildingKind.Sprinkler || gdef.Kind == BuildingKind.Harvester || gdef.Kind == BuildingKind.Planter;
        if (reach && gdef.Param > 0)
        {
            int r = gdef.Param;
            for (int ty = Math.Max(0, my - r); ty <= Math.Min(world.Height - 1, my + r); ty++)
                for (int tx = Math.Max(0, mx - r); tx <= Math.Min(world.Width - 1, mx + r); tx++)
                {
                    int dx = tx - mx, dy = ty - my;
                    if (dx * dx + dy * dy <= r * r) DrawRect(new Rect2(tx * Tile, ty * Tile, Tile, Tile), new Color(1f, 1f, 1f, 0.1f));
                }
        }

        Color gc = fits && afford ? new Color(0.4f, 0.8f, 1f, 0.45f) : (fits ? new Color(1f, 0.8f, 0.2f, 0.45f) : new Color(1f, 0.3f, 0.3f, 0.45f));
        DrawRect(new Rect2(mx * Tile, my * Tile, gw * Tile, gh * Tile), gc);
        if (gdef.Rotatable) DrawArrow(new Vector2(mx * Tile + gw * Tile / 2f, my * Tile + gh * Tile / 2f), rot, Colors.White);
        string label = gdef.Cost == 0 ? "free" : Money(gdef.Cost) + (afford ? "" : "  (not enough cash)");
        DrawString(ThemeDB.FallbackFont, new Vector2(mx * Tile, my * Tile - 6), label, HorizontalAlignment.Left, -1, 13, Colors.White);
    }
}
