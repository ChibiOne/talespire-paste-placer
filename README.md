# Paste Placer

A BepInEx plugin for TaleSpire: place a whole multi-slab build with the mouse. A big map made of many slabs pastes
in one go, where you point, resting on the ground there.

## Features

- **Place it where you point.** Copy a multi-slab document (the JSON list LordAshes' MultiPasteSlabsPlugin reads),
  press **Ctrl+Shift+B** in a board, and an orange wire box for every slab follows the mouse, laid out as the paste
  will be. **Left-click** pastes them all; **right-click** cancels.
- **It lands on the ground.** The paste rests on whatever is under the mouse, so a dungeon or a house built at height
  0 lands on a hillside rather than inside it. Snapped to whole tiles, like a single pasted slab.
- **Minis come with it.** A document can carry minis (houses, castles, any creature blueprint) in the same frame as
  its slabs; they are placed right after the slabs, moved by the same offset, so each stands where it was built to.
  Placing minis needs GM mode.
- **No offset dialog.** No numbers to type in: you see where it will go before you click.

## Install

With r2modman (or another Thunderstore mod manager): install **PastePlacer**. BepInExPack for TaleSpire is installed
with it. Start TaleSpire with **Start modded**.

By hand: install BepInExPack for TaleSpire, then put `PastePlacer.dll` in `BepInEx/plugins/PastePlacer/`.

Only whoever pastes needs it; everyone else sees the slabs and minis as usual.

## Use

1. Copy a multi-slab document to the clipboard (a tool that makes one has a "copy all" button).
2. In TaleSpire, in a board, press **Ctrl+Shift+B**. A note at the top says how many slabs (and minis) it holds.
3. Move the mouse: the boxes show where every slab will go. **Left-click** to paste, **right-click** to cancel.
   (Escape is left alone: in TaleSpire it backs out to the menu.)

The hotkey can be changed in `BepInEx/config/chibione.talespire.pasteplacer.cfg`.

## The document

A JSON list, one entry per slab:

```json
[
  { "position": { "x": 0, "y": 0, "z": 0 }, "code": "<slab code>",
    "box": { "x0": 0, "y0": 0, "z0": 0, "x1": 96, "y1": 3, "z1": 96 } }
]
```

- `position`: where the slab is pasted (TaleSpire's own paste position), in tiles.
- `box` (optional): the whole tiles the slab covers, for its wire box; without it, a one-tile box at its position.
- `minis` (optional, on any entry): `{ "blueprints": { "key": "talespire://creature-blueprint/..." }, "creatures":
  [ { "bp": "key", "x": 0, "y": 0, "z": 0, "rot": 0, "name": "...", "hidden": false } ] }`. Positions are in the
  slabs' frame; `rot` is degrees from north; a copied mini (select it, Ctrl+C) gives its blueprint string.

LordAshes' MultiPasteSlabsPlugin reads the same list and ignores `box` and `minis`.

## Credits

The mini spawning is adapted from Zak Carroll's Crowd Placer (MIT). Released under the MIT license; see `LICENSE`.
