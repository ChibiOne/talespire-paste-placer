# Changelog

## 0.2.1

- Fails safely if a TaleSpire update changes something it uses: it stops once, with a note and the reason in the
  BepInEx log, instead of failing every frame.
- A paste that stops partway always lets go (it no longer ignores every later Ctrl+Shift+B) and says how many slabs
  went in. A mini that can't be read or placed counts as a failed mini; the rest still come.

## 0.2.0

- Minis in the document (`minis` on an entry) are placed after the slabs, moved by the same offset. Needs GM mode;
  the note says how many will come.

## 0.1.0

- Ctrl+Shift+B places a multi-slab document with the mouse: a wire box per slab, the paste resting on the ground under
  the mouse, left-click to paste, right-click to cancel.
