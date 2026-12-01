# Live checks

## PR-A: native objects

- Add the temporary component; D D, draw each tool including text; verify each new object is GH-selected.
- Ctrl+G immediately after a freehand stroke. Repeat after point selection, a generous window, and crossing selection for a horizontal two-point curve and a smoothed open stroke.
- Move/nudge/group/copy/paste/delete; undo/redo; save/reopen. Check frame and stroke IDs resolve in GH groups after paste.
- Behind wires: empty interiors allow GH window selection; a crossing box wholly inside the outline misses. Components and grips win picks.
- Check On top and all shape styles. Open a future-format payload, save again and confirm its dashed placeholder survives unchanged.
- Repeat native display/selection/move/group checks on Mac; drawing is unavailable.

## PR-B: no component

- Open GH with the plugin loaded, including an empty document; D D should draw without adding a component. Hide/show GH, create a second canvas and reopen documents: one session/strip per canvas.
- Switch documents while drawing, dragging a handle or editing text. Old drafts/editors must cancel. Undo/redo, deletion and changes in native selection must refresh the style bar.
- GH body move/nudge/Delete/group/copy/paste should work alone and mixed with components. A selected GH group alone must not become a style target.
- Drag frame/curve/polyline/line handles and text-width handles; Shift snaps; Escape/focus loss rolls back. Undo/redo should never restore old pre-move positions or expire solutions.
- Style mixed selections through the bar, keys and context menu; verify one undo record, preserved per-shape values and no-op suppression. Try all ten hatches, cloud edges and text fill/border.
- Double-click text outlines; use Edit text for borderless Behind wires text; commit/cancel, blank placement, blank existing text deletion and undo.
- Confirm old component annotations are unsupported. Confirm future payload placeholders survive save and cannot move. Repeat native operations on Mac; drawing is explicitly unavailable.

## PR-C: tool strip and one-shot tools

- Top strip is present on empty and populated documents. Click each icon; canvas focus must stay put. Hide/show it in View, restart GH, and check the preference plus DPI scaling and canvas resize.
- V/R/L/C/P/T switch tools from Select. Hold a key: no lock change or repeated action. Press the current key again: lock toggles. Draw each tool unlocked and locked; only unlocked tools return to Select, with one new GH-selected object.
- Line: first drag creates one segment; click-click-click then Enter creates an open polyline; endpoint click finishes; first-point click closes. Repeat double-click finish at zoom 25% and 200%; exactly one shape, no extra vertex/search, selection only after mouse-up.
- A double-click on empty canvas in Select or with a one-point Line/Curve draft opens GH search. With a multi-point draft, it finishes and consumes both clicks. Escape cancels and selects, including while mouse is held.
- Text click/drag opens the editor; Ctrl+Enter commits and returns to Select unless locked. Escape cancels; blank new text creates nothing. Copy/paste two texts and edit the copy: the original must remain visible and unchanged.
- While editing text or a menu, plain letters remain native. During a GH file drag, C still toggles cluster insertion. After all tool/number commands, no stray letters or key-ups reach Rhino.
- Verify number stroke/text colors, Shift-number fills and 0 resets on both pens and native selections. The positional style-key grid and duplicate bottom tool buttons are gone; all styles remain available in the bar/menus.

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
