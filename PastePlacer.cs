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
//
// An entry may also carry "minis": {"blueprints": {"key": "talespire://creature-blueprint/..."}, "creatures": [{"bp":
// "key", "x", "y", "z", "rot", "name", "hidden"}]} -- minis in the same frame as the slabs' positions (the forge puts an
// overland board's burgs there). They are placed right after the slabs, moved by the same offset, so they stand where
// they were built to. Placing minis takes GM mode. The spawning follows Zak Carroll's Crowd Placer (MIT).
using System;
using System.Collections;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using Bounce.Mathematics;
using Bounce.Unmanaged;
using DataModel;
using ModP.B64;
using Newtonsoft.Json;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

[BepInPlugin("chibione.talespire.pasteplacer", "Paste Placer", "0.2.1")]
public class PastePlacer : BaseUnityPlugin
{
    class Vec { public float x, y, z; }
    class Box { public float x0, y0, z0, x1, y1, z1; }
    class Mini { public string bp; public float x, y, z, rot; public string name; public bool hidden; }
    class Minis { public Dictionary<string, string> blueprints; public List<Mini> creatures; }
    class Entry { public Vec position; public string code; public Box box; public Minis minis; }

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
    bool _broken;
    string _note;
    float _noteUntil;
    GUIStyle _style;

    void Awake()
    {
        _key = Config.Bind("Hotkeys", "Place Multi-Paste", new KeyboardShortcut(KeyCode.B, KeyCode.LeftControl, KeyCode.LeftShift),
            "Pick up the Multi-Paste document on the clipboard and place it with the mouse");
        Logger.LogInfo("Paste Placer loaded");
    }

    // Every frame's work goes through here: whatever a TaleSpire update breaks in it -- including a game method that is
    // gone, which fails as Tick is first run, before any try inside it -- stops Paste Placer once, with a note, instead
    // of failing every frame.
    void Update()
    {
        if (_broken) return;
        try
        {
            Tick();
        }
        catch (Exception e)
        {
            _broken = true;
            try { End(); } catch (Exception) { /* the boxes stay hidden or gone */ }
            Logger.LogError($"Paste Placer stopped (this TaleSpire version may have changed something it uses): {e}");
            Say("Paste Placer stopped: this TaleSpire version changed something it uses (see the BepInEx log)", 10f);
        }
    }

    void Tick()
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
        int minis = MiniCount(doc);
        string with = minis == 0 ? "" : InGmMode() ? $" and {minis} minis" : $" ({minis} minis need GM mode: they won't be placed)";
        Say($"Paste Placer: {doc.Count} slabs{with}, {_x1 - _x0:0}×{_z1 - _z0:0} tiles. Left-click to paste, right-click to cancel", 8f);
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
    // Whatever stops a paste partway, Paste Placer is never left "pasting" (which would ignore every later Ctrl+Shift+B):
    // the finally lets it go and says how far it got.
    IEnumerator Paste(List<Entry> doc, float3 offset)
    {
        _pasting = true;
        int ok = 0;
        bool finished = false;
        try
        {
            foreach (var d in doc)
            {
                if (PasteOne(d, offset))
                {
                    ok++;
                    yield return new WaitForSeconds(PASTE_DELAY);
                }
            }
            string slabs = $"pasted {ok} of {doc.Count} slabs";
            if (MiniCount(doc) > 0 && InGmMode())
            {
                Say($"Paste Placer: {slabs}; placing minis...", 30f);
                int placed = 0, failed = 0;
                foreach (var d in doc)
                {
                    if (d.minis?.creatures == null) continue;
                    // stepped here rather than as a nested coroutine: Unity ends a parent coroutine without its finally
                    // when a nested one throws, which would leave Paste Placer "pasting" for good
                    var minisStep = PlaceMinis(d.minis, offset, (p, f) => { placed += p; failed += f; });
                    while (true)
                    {
                        bool more;
                        try
                        {
                            more = minisStep.MoveNext();
                        }
                        catch (Exception e)
                        {
                            Logger.LogError($"placing minis stopped: {e}");
                            failed += d.minis.creatures.Count;
                            break;
                        }
                        if (!more) break;
                        yield return minisStep.Current;
                    }
                }
                slabs += $", {placed} minis" + (failed > 0 ? $" ({failed} failed: see the BepInEx log)" : "");
            }
            Say($"Paste Placer: {slabs}, moved {offset.x:0},{offset.y:0.##},{offset.z:0} tiles");
            finished = true;
        }
        finally
        {
            _pasting = false;
            if (!finished) Say($"Paste Placer: the paste stopped after {ok} of {doc.Count} slabs (see the BepInEx log)", 10f);
        }
    }

    // one slab onto TaleSpire's clipboard and pasted at its place: false (and logged) if it couldn't be
    bool PasteOne(Entry d, float3 offset)
    {
        try
        {
            if ((int)BoardSessionManager.Board.PushStringToTsClipboard(d.code, out Copied _) != 0
                || BoardSessionManager.Board.GetMostRecentCopied_LocalOnly() == null)
            {
                Logger.LogWarning("couldn't read a slab code");
                return false;
            }
            BoardSessionManager.Board.PasteCopied(new float3(d.position.x, d.position.y, d.position.z) + offset, 0, 0uL);
            return true;
        }
        catch (Exception e)
        {
            Logger.LogError($"couldn't paste a slab: {e.Message}");
            return false;
        }
    }

    bool InGmMode()
    {
        try { return LocalClient.IsInGmMode; }
        catch (Exception) { return false; }
    }

    static int MiniCount(List<Entry> doc)
    {
        int n = 0;
        foreach (var d in doc) n += d.minis?.creatures?.Count ?? 0;
        return n;
    }

    // each mini from its blueprint, at its place moved by the paste's offset, turned to its rot (degrees from +z)
    IEnumerator PlaceMinis(Minis minis, float3 offset, Action<int, int> done)
    {
        var data = new Dictionary<string, CreatureDataV4>();
        foreach (var kv in minis.blueprints ?? new Dictionary<string, string>())
        {
            if (TryDecodeSafe(kv.Value, out var d)) data[kv.Key] = d;
            else Logger.LogError("Bad blueprint " + kv.Key);
        }
        int ok = 0, failed = 0;
        foreach (var c in minis.creatures)
        {
            if (!data.TryGetValue(c.bp ?? "", out var d)) { failed++; continue; }
            if (!string.IsNullOrEmpty(c.name)) d.Alias = c.name;
            d.CreatureId = default;                                   // a fresh id for every copy
            // a copied blueprint keeps the source mini's own Rotation, which the game uses over the rot argument
            d.Rotation = bam3.FromEulerDegrees(new float3(0f, c.rot, 0f));
            var pos = new float3(c.x, c.y, c.z) + offset;
            var rot = quaternion.EulerXYZ(0f, math.radians(c.rot), 0f);
            string result = "not ready";
            bool placed = false;
            for (int tries = 0; tries < 300; tries++)                // the model may still be loading the first time
            {
                placed = TryCreate(d, pos, rot, c, out bool notReady, out result);
                if (!notReady) break;
                yield return null;
            }
            if (placed) ok++;
            else { failed++; Logger.LogWarning($"{c.name ?? c.bp} at {pos}: {result}"); }
            if (ok % 5 == 0) yield return null;                       // spread the work over frames
        }
        done(ok, failed);
    }

    // one mini placed: true if it was; notReady while its model is still loading (try again next frame); an error counts
    // as a failed mini, never as a stopped paste
    bool TryCreate(CreatureDataV4 d, float3 pos, quaternion rot, Mini c, out bool notReady, out string result)
    {
        notReady = false;
        try
        {
            var r = CreatureManager.TryCreateAndAddNewCreature(d, pos, rot, false, c.hidden, !string.IsNullOrEmpty(c.name));
            notReady = r == CreatureManager.CreateAndAddNewCreatureResult.MorphDataNotReady;
            result = r.ToString();
            return r == CreatureManager.CreateAndAddNewCreatureResult.Success;
        }
        catch (Exception e)
        {
            result = e.Message;
            return false;
        }
    }

    static bool TryDecodeSafe(string url, out CreatureDataV4 data)
    {
        try { return TryDecode(url, out data); }
        catch (Exception) { data = default; return false; }
    }

    // TaleSpire's creature-blueprint string (versions 2 and 3), as CreatureManager.TryProcessCreatureBlueprintString
    // reads it, minus the paste tool
    static bool TryDecode(string url, out CreatureDataV4 data)
    {
        data = default;
        const string prefix = "talespire://creature-blueprint/";   // the data may itself hold '/': never cut at the last
        var b64 = (url.StartsWith(prefix) ? url.Substring(prefix.Length) : url).Replace('_', '/');
        using var bytes = new NativeList<byte>(1024, Allocator.Temp);
        if (!Base64.TryDecodeInto(b64, bytes)) return false;
        var reader = new BrSerialize.Reader();
        reader.Reset(bytes, 0);
        reader.Read<ushort>(out var version);
        if (version == 2) data = CreatureBlueprintDataV1.Deserialize(reader).ToCreatureDataV4InterningPackUris();
        else if (version == 3) data = CreatureBlueprintDataV2.Deserialize(reader).ToCreatureDataV4InterningPackUris();
        else return false;
        return true;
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
