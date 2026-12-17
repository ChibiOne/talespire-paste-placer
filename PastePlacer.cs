// Paste Placer: a whole Multi-Paste document (the JSON list LordAshes' MultiPasteSlabsPlugin reads from the
// clipboard: [{"position": {x, y, z}, "code": "<slab>", "box": {x0, y0, z0, x1, y1, z1}?}, ...]) pasted where you
// point.
//
// In a board, with the document on the clipboard, press the hotkey (default Ctrl+Shift+B): a wire box for every slab,
// laid out as the paste will be, follows the mouse -- the whole paste centred under it, on the ground there and
// snapped to whole tiles, the way a single pasted slab shows its box. Left-click pastes every slab moved by that many
// tiles; right-click cancels (Escape is left alone: in TaleSpire it backs out to the menu). The paste rests on what is
// under the mouse: its lowest point goes on the top of that (rounded to the quarter tile a paste snaps to), so a
// dungeon or a house built at height 0 lands on a hillside of a landscape board rather than in it. On bare board that
// is 0, so a board built in its own frame (an Azgaar map, a town) lands as built. A tree or a roof under the mouse
// lifts it too: the boxes show where it will go.
//
// Each box comes from its entry's "box" (DungeonSlabForge's forge writes it: the whole tiles the slab covers), or
// failing that a one-tile box at its position.
using System;
using System.Collections;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using DataModel;
using Newtonsoft.Json;
using Unity.Mathematics;
using UnityEngine;

[BepInPlugin("chibione.talespire.pasteplacer", "Paste Placer", "0.1.0")]
public class PastePlacer : BaseUnityPlugin
{
    class Vec { public float x, y, z; }
    class Box { public float x0, y0, z0, x1, y1, z1; }
    class Entry { public Vec position; public string code; public Box box; }

    // the outline: a little above the ground it rests on, so it isn't hidden in the tile tops
    const float LIFT = 0.08f;
    const float LINE_WIDTH = 0.15f;
    // seconds between slabs, as MultiPasteSlabsPlugin waits
    const float PASTE_DELAY = 0.1f;

    ConfigEntry<KeyboardShortcut> _key;
    List<Entry> _doc;
    List<Box> _boxes;
    float _x0, _y0, _z0, _x1, _z1, _ground;
    readonly List<LineRenderer> _lines = new List<LineRenderer>();
    Material _material;
    bool _pasting;
    string _note;
    float _noteUntil;
    GUIStyle _style;

    void Awake()
    {
        _key = Config.Bind("Hotkeys", "Place Multi-Paste", new KeyboardShortcut(KeyCode.B, KeyCode.LeftControl, KeyCode.LeftShift),
            "Pick up the Multi-Paste document on the clipboard and place it with the mouse");
        Logger.LogInfo("Paste Placer loaded");
    }

    void Update()
    {
        if (_pasting) return;
        if (_doc == null)
        {
            if (_key.Value.IsDown()) Begin();
            return;
        }
        if (!BoardSessionManager.InBoard) { End(); return; }
        if (Input.GetMouseButtonDown(1)) { End(); Say("Paste Placer: cancelled"); return; }
        if (!Aim(out var dx, out var dz)) { Hide(); return; }
        float dy = Lift();
        Draw(dx, dz);
        if (Input.GetMouseButtonDown(0))
        {
            var docs = _doc;
            End();
            StartCoroutine(Paste(docs, new float3(dx, dy, dz)));
        }
    }

    void Begin()
    {
        if (!BoardSessionManager.InBoard) { Say("Paste Placer: open a board first"); return; }
        List<Entry> doc = null;
        try { doc = JsonConvert.DeserializeObject<List<Entry>>(DirtyClipboardHelper.PullFromClipboard()); }
        catch (Exception e) { Logger.LogWarning(e.Message); }
        if (doc == null || doc.Count == 0 || doc.Exists(d => d.position == null || string.IsNullOrEmpty(d.code)))
        {
            Say("Paste Placer: no Multi-Paste list on the clipboard (Copy all for Multi-Paste first)");
            return;
        }
        _boxes = new List<Box>();
        _x0 = _y0 = _z0 = float.MaxValue; _x1 = _z1 = float.MinValue;
        foreach (var d in doc)
        {
            var p = d.position;
            var b = d.box ?? new Box { x0 = p.x, y0 = p.y, z0 = p.z, x1 = p.x + 1, y1 = p.y + 1, z1 = p.z + 1 };
            if (b.y1 <= b.y0) b.y1 = b.y0 + 1;
            _boxes.Add(b);
            _x0 = Math.Min(_x0, b.x0); _y0 = Math.Min(_y0, b.y0); _z0 = Math.Min(_z0, b.z0);
            _x1 = Math.Max(_x1, b.x1); _z1 = Math.Max(_z1, b.z1);
        }
        _doc = doc;
        _ground = 0f;
        _material ??= new Material(Shader.Find("Hidden/Internal-Colored"));
        while (_lines.Count < _boxes.Count)
        {
            var go = new GameObject("PastePlacerBox");
            DontDestroyOnLoad(go);
            var line = go.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.positionCount = 16;
            line.startWidth = line.endWidth = LINE_WIDTH;
            line.material = _material;
            line.startColor = line.endColor = new Color(1f, 0.6f, 0.1f, 1f);
            _lines.Add(line);
        }
        Say($"Paste Placer: {doc.Count} slabs, {_x1 - _x0:0}×{_z1 - _z0:0} tiles. Left-click to paste, right-click to cancel", 8f);
    }

    void End()
    {
        _doc = null;
        Hide();
    }

    void Hide()
    {
        foreach (var l in _lines) l.enabled = false;
    }

    // whole tiles to move the document by, so its footprint is centred under the mouse
    bool Aim(out float dx, out float dz)
    {
        dx = dz = 0f;
        var cam = CameraController.GetCamera();
        if (cam == null) return false;
        // the ground under the mouse, where there is any; else the height it was last on
        if (PixelPickingManager.TryGetPickedPlaceable(out float3 hit, out _)) _ground = hit.y;
        var ray = cam.ScreenPointToRay(Input.mousePosition);
        if (Math.Abs(ray.direction.y) < 1e-4f) return false;
        float t = (_ground - ray.origin.y) / ray.direction.y;
        if (t <= 0f) return false;
        var p = ray.origin + ray.direction * t;
        dx = Mathf.Round(p.x - (_x0 + _x1) / 2f);
        dz = Mathf.Round(p.z - (_z0 + _z1) / 2f);
        return true;
    }

    // how far up the paste goes: its lowest point onto the ground under the mouse, on the quarter-tile lattice
    float Lift() => Mathf.Round((_ground - _y0) * 4f) / 4f;

    // a wire box per slab: its footprint moved under the mouse, its bottom on the ground there (the paste's lowest
    // point on it) and its own height above that, as one path round all twelve edges
    void Draw(float dx, float dz)
    {
        for (int i = 0; i < _lines.Count; i++)
        {
            var line = _lines[i];
            if (i >= _boxes.Count) { line.enabled = false; continue; }
            var b = _boxes[i];
            float a = b.x0 + dx, c = b.x1 + dx, e = b.z0 + dz, f = b.z1 + dz;
            float lift = Lift();
            float lo = b.y0 + lift + LIFT, hi = b.y1 + lift;
            Vector3 P(float x, float y, float z) => new Vector3(x, y, z);
            var path = new[] {
                P(a, lo, e), P(c, lo, e), P(c, lo, f), P(a, lo, f), P(a, lo, e),   // bottom
                P(a, hi, e), P(c, hi, e), P(c, hi, f), P(a, hi, f), P(a, hi, e),   // top
                P(c, hi, e), P(c, lo, e), P(c, lo, f), P(c, hi, f), P(a, hi, f), P(a, lo, f), // the other three uprights
            };
            line.SetPositions(path);
            line.enabled = true;
        }
    }

    // MultiPasteSlabsPlugin's own paste: each code onto TaleSpire's clipboard, then pasted at its position
    IEnumerator Paste(List<Entry> doc, float3 offset)
    {
        _pasting = true;
        int ok = 0;
        foreach (var d in doc)
        {
            if ((int)BoardSessionManager.Board.PushStringToTsClipboard(d.code, out Copied _) == 0
                && BoardSessionManager.Board.GetMostRecentCopied_LocalOnly() != null)
            {
                BoardSessionManager.Board.PasteCopied(new float3(d.position.x, d.position.y, d.position.z) + offset, 0, 0uL);
                ok++;
                yield return new WaitForSeconds(PASTE_DELAY);
            }
            else Logger.LogWarning("couldn't read a slab code");
        }
        Say($"Paste Placer: pasted {ok} of {doc.Count} slabs, moved {offset.x:0},{offset.y:0.##},{offset.z:0} tiles");
        _pasting = false;
    }

    void Say(string text, float seconds = 4f)
    {
        Logger.LogInfo(text);
        _note = text;
        _noteUntil = Time.realtimeSinceStartup + seconds;
    }

    void OnGUI()
    {
        if (_note == null || Time.realtimeSinceStartup > _noteUntil) return;
        _style ??= new GUIStyle(GUI.skin.box) { fontSize = 18, alignment = TextAnchor.MiddleCenter };
        GUI.Box(new Rect(Screen.width / 2f - 340f, 60f, 680f, 40f), _note, _style);
    }
}
