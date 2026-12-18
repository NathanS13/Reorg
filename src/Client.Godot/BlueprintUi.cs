using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Reorg.Net;
using Reorg.Sim;

namespace Reorg.Client;

// Blueprint controls (M2 step 3). All the rules live in Net.Lockstep/Blueprint.cs; this file only handles keys, the mouse and drawing.
//
//   Ctrl+X   the same, but the buildings are removed (refunded) as they are copied, so you can put them down somewhere else
//   Ctrl+C   then hold left click and drag a rectangle; on release every building of yours fully inside is copied, and paste mode starts
//   Ctrl+V   paste: a ghost follows the mouse, R turns it, left click builds it, right click or Esc stops
//   Ctrl+S   save the copy to a file in your user data folder     Ctrl+O   load the next saved blueprint
public partial class Main
{
    private enum BlueprintMode { None, SelectFirst, SelectSecond, Paste }

    private BlueprintMode _bpMode = BlueprintMode.None;
    private (int X, int Y) _bpCorner;
    private bool _bpCut;   // Ctrl+X: the drag copies and then removes what it took
    private Blueprint _blueprint;
    private BlueprintNames _bpNames;
    private BlueprintPaster _paster;
    private PastePlan _pasteReport;
    private int _bpFileIndex = -1;

    private BlueprintNames BpNames => _bpNames ??= new BlueprintNames(_content.BuildingNames, _content.RecipeNames);

    private static string BlueprintDir()
    {
        string dir = System.IO.Path.Combine(OS.GetUserDataDir(), "blueprints");
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>Handles the Ctrl keys and Esc while a blueprint mode is on. Returns true when the key was used.</summary>
    private bool BlueprintKey(InputEventKey key)
    {
        if (key.Keycode == Key.Escape && _bpMode != BlueprintMode.None) { CancelBlueprintMode("Stopped."); return true; }
        if (key.Keycode == Key.Q && !key.IsCommandOrControlPressed())
        {
            if (_bpMode != BlueprintMode.None) CancelBlueprintMode("Stopped.");   // Q leaves copy and paste mode
            else if (CanAct && CurrentTool != null) DeselectTool();               // and otherwise puts the tool away
            return true;
        }
        if (key.Keycode == Key.R && _bpMode == BlueprintMode.Paste && !key.IsCommandOrControlPressed())
        {
            if (_blueprint != null && _world != null) _blueprint = Blueprints.Rotated(_blueprint, _world, BpNames);
            return true;
        }
        if (!key.IsCommandOrControlPressed()) return false;

        switch (key.Keycode)
        {
            case Key.C:
            case Key.X:
                if (!CanAct) { Flash("Not connected to a game yet."); return true; }
                _bpMode = BlueprintMode.SelectFirst;
                _bpCut = key.Keycode == Key.X;
                Flash((_bpCut ? "Cut" : "Copy") + ": hold left click and drag over what you want (touching a building takes all of it); letting go " + (_bpCut ? "cuts" : "copies") + " it. Right click, Q or Esc stops.");
                return true;
            case Key.V:
                if (_blueprint == null || _blueprint.IsEmpty) { Flash("Nothing copied yet. Ctrl+C copies, Ctrl+O loads a saved one."); return true; }
                _bpMode = _bpMode == BlueprintMode.Paste ? BlueprintMode.None : BlueprintMode.Paste;
                if (_bpMode == BlueprintMode.Paste) Flash("Paste: left click builds it, R turns it, right click or Esc stops.");
                return true;
            case Key.S:
                SaveBlueprint();
                return true;
            case Key.O:
                LoadNextBlueprint();
                return true;
        }
        return false;
    }

    private void CancelBlueprintMode(string message)
    {
        _bpMode = BlueprintMode.None;
        _bpCut = false;
        if (message.Length > 0) Flash(message);
    }

    /// <summary>Called when the left button goes down while a blueprint mode is on.</summary>
    private void BlueprintClick()
    {
        if (!CanAct) return;
        var (tx, ty) = MouseTile();
        switch (_bpMode)
        {
            case BlueprintMode.SelectFirst:
                _bpCorner = (tx, ty);   // the drag starts here
                _bpMode = BlueprintMode.SelectSecond;
                break;
            case BlueprintMode.Paste:
                PasteHere(tx, ty);
                break;
        }
    }

    /// <summary>Called when the left button comes up: finishes a drag selection.</summary>
    private void BlueprintRelease()
    {
        if (!CanAct) return;
        var (tx, ty) = MouseTile();
        switch (_bpMode)
        {
            case BlueprintMode.SelectSecond:
            {
                Blueprint bp = Blueprints.Capture(_world, _client.Slot, _bpCorner.X, _bpCorner.Y, tx, ty, BpNames, "blueprint");
                _bpMode = BlueprintMode.None;
                if (bp.IsEmpty) { _bpCut = false; Flash("None of your buildings are in that rectangle."); break; }
                _blueprint = bp;
                _bpMode = BlueprintMode.Paste;   // straight into paste mode, with the ghost on the mouse
                if (_bpCut)
                {
                    foreach (EntityId id in Blueprints.Touching(_world, _client.Slot, _bpCorner.X, _bpCorner.Y, tx, ty))
                        _client.Submit(CommandType.RemoveBuilding, id.Index, id.Generation);
                    _bpCut = false;
                    Flash("Cut " + bp.Pieces.Count + " buildings. Click to place them, R turns them, Q stops. (Removing refunds part of the cost; placing charges it again.)");
                }
                else Flash("Copied " + bp.Pieces.Count + " buildings. Click to paste, R turns it, Q stops. Ctrl+S saves.");
                break;
            }
        }
    }

    private void PasteHere(int tx, int ty)
    {
        if (_blueprint == null) return;
        if (_paster != null && !_paster.Done) { Flash("The last paste is still being built."); return; }
        PastePlan plan = Blueprints.Plan(_world, _client.Slot, _blueprint, tx, ty, BpNames);
        if (plan.Place.Count == 0) { Flash("Nothing can be pasted there: " + plan.Summary() + "."); return; }
        var paster = new BlueprintPaster(_client, plan);
        if (!paster.Start()) { Flash("Not connected to a game yet."); return; }
        _paster = paster;
        _pasteReport = plan;
        Flash("Pasting: " + plan.Summary() + ".");
    }

    // Called every frame: reports how a paste ended.
    private void UpdateBlueprints()
    {
        if (_paster == null) return;
        _paster.Update();
        if (!_paster.Done) return;
        string text = "Pasted " + _paster.Placed + " of " + _paster.Total + " buildings";
        if (_paster.Failed > 0) text += " (" + _paster.Failed + " were refused by the server)";
        if (_pasteReport != null && _pasteReport.Skipped > 0) text += "; skipped " + _pasteReport.Skipped + " (" + _pasteReport.Summary() + ")";
        if (_pasteReport != null && _pasteReport.MissingUnlocks.Count > 0)
            text += ". Needs: " + string.Join(", ", _pasteReport.MissingUnlocks.Select(UnlockTitle));
        Flash(text + ".");
        _paster = null;
        _pasteReport = null;
    }

    private void SaveBlueprint()
    {
        if (_blueprint == null || _blueprint.IsEmpty) { Flash("Nothing copied yet, so nothing to save."); return; }
        try
        {
            string name = "blueprint-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            _blueprint.Name = name;
            string path = System.IO.Path.Combine(BlueprintDir(), name + ".json");
            File.WriteAllText(path, Blueprints.ToJson(_blueprint));
            Flash("Saved " + _blueprint.Pieces.Count + " buildings to " + path);
        }
        catch (IOException e) { Flash("Could not save: " + e.Message); }
        catch (UnauthorizedAccessException e) { Flash("Could not save: " + e.Message); }
    }

    private void LoadNextBlueprint()
    {
        try
        {
            string[] files = Directory.GetFiles(BlueprintDir(), "*.json");
            Array.Sort(files, StringComparer.Ordinal);
            if (files.Length == 0) { Flash("No saved blueprints yet. Ctrl+S saves the copy."); return; }
            for (int tries = 0; tries < files.Length; tries++)
            {
                _bpFileIndex = (_bpFileIndex + 1) % files.Length;
                try
                {
                    Blueprint bp = Blueprints.FromJson(File.ReadAllText(files[_bpFileIndex]));
                    _blueprint = bp;
                    _bpMode = BlueprintMode.Paste;
                    Flash("Loaded " + System.IO.Path.GetFileName(files[_bpFileIndex]) + " (" + bp.Pieces.Count + " buildings). Click to paste, R turns it, Q stops.");
                    return;
                }
                catch (InvalidDataException) { /* skip a file that is not a blueprint */ }
            }
            Flash("None of the files in the blueprints folder could be read.");
        }
        catch (IOException e) { Flash("Could not load: " + e.Message); }
    }

    // ---- drawing --------------------------------------------------------------------------------------------

    /// <summary>Draws the selection rectangle or the paste ghost. Returns true when it drew something, so the normal ghost is skipped.</summary>
    private bool DrawBlueprintOverlay(World world)
    {
        if (_bpMode == BlueprintMode.None) return false;
        var (mx, my) = MouseTile();

        if (_bpMode == BlueprintMode.SelectFirst)
        {
            DrawRect(new Rect2(mx * Tile, my * Tile, Tile, Tile), new Color(1f, 0.9f, 0.3f, 0.4f));
            return true;
        }
        if (_bpMode == BlueprintMode.SelectSecond)
        {
            int x0 = Math.Min(_bpCorner.X, mx), y0 = Math.Min(_bpCorner.Y, my), x1 = Math.Max(_bpCorner.X, mx), y1 = Math.Max(_bpCorner.Y, my);
            var r = new Rect2(x0 * Tile, y0 * Tile, (x1 - x0 + 1) * Tile, (y1 - y0 + 1) * Tile);
            DrawRect(r, new Color(1f, 0.9f, 0.3f, 0.18f));
            DrawRect(r, new Color(1f, 0.9f, 0.3f, 0.9f), false, 2f);
            return true;
        }

        if (_blueprint == null || !_client.IsJoined) return true;
        PastePlan plan = Blueprints.Plan(world, _client.Slot, _blueprint, mx, my, BpNames);
        var ok = new HashSet<(int, int)>();
        foreach (PlannedPiece p in plan.Place) ok.Add((p.X, p.Y));

        foreach (BlueprintPiece p in _blueprint.Pieces)
        {
            int id = BpNames.BuildingId(p.Building);
            if (id == 0 || !world.TryGetDef(id, out BuildingDef def)) continue;
            World.Footprint(def, p.Rot, out int w, out int h);
            int x = mx + p.X, y = my + p.Y;
            Color c = ok.Contains((x, y)) ? new Color(0.4f, 0.8f, 1f, 0.45f) : new Color(1f, 0.3f, 0.3f, 0.5f);
            DrawRect(new Rect2(x * Tile, y * Tile, w * Tile, h * Tile), c);
            if (def.Rotatable) DrawArrow(new Vector2(x * Tile + w * Tile / 2f, y * Tile + h * Tile / 2f), p.Rot, Colors.White);
        }
        string label = plan.Summary();
        DrawString(ThemeDB.FallbackFont, new Vector2(mx * Tile, my * Tile - 8), label, HorizontalAlignment.Left, -1, 14, Colors.White);
        return true;
    }
}
