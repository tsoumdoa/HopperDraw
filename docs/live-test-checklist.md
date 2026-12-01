# Live checks

## PR-A: native objects

- Add the temporary component; D D, draw each tool including text; verify each new object is GH-selected.
- Ctrl+G immediately after a freehand stroke. Repeat after point selection, a generous window, and crossing selection for a horizontal two-point curve and a smoothed open stroke.
- Move/nudge/group/copy/paste/delete; undo/redo; save/reopen. Check frame and stroke IDs resolve in GH groups after paste.
- Behind wires: empty interiors allow GH window selection; a crossing box wholly inside the outline misses. Components and grips win picks.
- Check On top and all shape styles. Open a future-format payload, save again and confirm its dashed placeholder survives unchanged.
- Repeat native display/selection/move/group checks on Mac; drawing is unavailable.

## Freehand diagnosis

The spike routes frames and freehands to the same NativeShapeObject GUID
(96eaac68-5b6c-45a2-a21d-8d20720b58ed). GH_DocumentEditor.MnuGroupSelectionClick
adds every object whose Attributes.Selected is true; it has no freehand/type
filter. The spike's Add helper did not select new objects. Window selection
requires the entire stroke-expanded geometry (including half the stroke width),
so a thin window around an open stroke can miss it.

The fix selects newly added objects, and retains geometry-aware point/window/
crossing picking. Regression traces print type/GUID, Selected before the exact
Ctrl+G membership criterion, and GH_Group.ObjectIDs for horizontal and smoothed
open strokes. All three selections include both strokes headless. This proves
the selection/membership primitives; the reported live failure still needs the
Rhino comparison above, since rhcommon_c is unavailable in standalone tests.
