# Live checks

## PR-A: native objects

- Use the tool strip or V/R/L/C/P/T keys to draw each tool including text; verify each new object is GH-selected.
- Ctrl+G immediately after a freehand stroke. Repeat after point selection, a generous window, and crossing selection for a horizontal two-point curve and a smoothed open stroke.
- Move/nudge/group/copy/paste/delete; undo/redo; save/reopen. Check frame and stroke IDs resolve in GH groups after paste.
- Behind wires: empty interiors allow GH window selection; a crossing box wholly inside the outline misses. Components and grips win picks.
- Check On top and all shape styles. Open a future-format payload, save again and confirm its dashed placeholder survives unchanged.
- Repeat native display/selection/move/group checks on Mac; drawing is unavailable.

## PR-B: no component

- Open GH with the plugin loaded, including an empty document; the tool strip and V/R/L/C/P/T keys should draw without adding a component. Hide/show GH, create a second canvas and reopen documents: one session/strip per canvas.
- Switch documents while drawing, dragging a handle or editing text. Old drafts/editors must cancel. Undo/redo, deletion and changes in native selection must refresh the style bar.
- GH body move/nudge/Delete/group/copy/paste should work alone and mixed with components. A selected GH group alone must not become a style target.
- Drag frame/curve/polyline/line handles and text-width handles; Shift snaps; Escape/focus loss rolls back. Undo/redo should never restore old pre-move positions or expire solutions.
- Style mixed selections through the bar, keys and context menu; verify one undo record, preserved per-shape values and no-op suppression. Try all ten hatches, cloud edges and text fill/border.
- Double-click text outlines; use Edit text for borderless Behind wires text; commit/cancel, blank placement, blank existing text deletion and undo.
- Confirm old format-1 component annotations convert automatically to Behind wires native objects, with styles, positions, order and GH groups kept. Save/reopen to keep the conversion. Confirm future payload placeholders survive save and cannot move. Repeat native operations on Mac; drawing is explicitly unavailable.

## Legacy import (permanent compatibility shim)

- Open a real 0.3.5-beta GH/GHX containing line, frame, polyline, curve/freehand and styled text. Include override/default colors, width multipliers, dash styles, hidden strokes, fills/opacity, all hatches/scale/background and clouds. Confirm one native object per leaf, original paint order/coordinates and Behind wires even when old DrawOrder was Above.
- Include a Show=false/locked old component, wired inputs and persistent data. All its saved shapes must convert using the saved payload color/width. The old component and its incoming wires disappear only after conversion. Ordinary source objects remain.
- Put the component into multiple GH groups alongside unrelated objects. Every annotation must join all those groups; the old component ID must disappear; other members remain. Nested legacy drawing containers flatten in paint order.
- Repeat with file merge/import and paste, including pasting a legacy component twice into a document with already converted text. Edit either copied text: identities must be independent. The shim must be absent from the ribbon and search.
- Open another file while the active canvas shows a different document; also disable the GH solver. After UI idle, that file must still convert and become modified. Check one unobtrusive command-line conversion notice per imported component and save/reopen: no shim, no repeat conversion.
- Delete/close a document before its first idle and check no delayed conversion/error. Undo conversion first, then paste/merge, and redo both with an idle between each step. Check the restored shim waits while conversion redo is pending, no annotations duplicate, and all groups restore. Repeat after file open (conversion is the first undo record). Save with conversion undone and reopen: it imports once. Undo conversion then discard redo with another edit: it imports once again, and that new conversion record sits above the edit, so the next Ctrl+Z undoes the conversion rather than the edit (expected).
- Open malformed, unsupported-version and missing-payload components. Confirm warning, no deletions/additions and unchanged payload after save/reopen. An unresolved legacy component must remain recoverable with a compatible plugin.
- Repeat open/merge/paste, inactive-document, disabled-solver, group and save checks on Rhino 8 Mac. Conversion uses Rhino UI idle and GH objects without Windows APIs; interactive drawing remains unavailable.

## PR-C: tool strip and one-shot tools

- Top strip is present on empty and populated documents. Click each icon; canvas focus must stay put. Hide/show it in View, restart GH, and check the preference plus DPI scaling and canvas resize.
- V/R/L/C/P/T switch tools from Select. Hold a key: no lock change or repeated action. Press the current key again: lock toggles. Draw each tool unlocked and locked; only unlocked tools return to Select, with one new GH-selected object.
- Line: first drag creates one segment; click-click-click then Enter creates an open polyline; endpoint click finishes; first-point click closes. Repeat double-click finish at zoom 25% and 200%; exactly one shape, no extra vertex/search, selection only after mouse-up.
- A double-click on empty canvas in Select or with a one-point Line/Curve draft opens GH search. With a multi-point draft, it finishes and consumes both clicks. Escape cancels and selects, including while mouse is held.
- Text click/drag opens the editor; Ctrl+Enter commits and returns to Select unless locked. Escape commits and returns to Select; blank new text creates nothing. Copy/paste two texts and edit the copy: the original must remain visible and unchanged.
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
crossing picking. Headless tests check point/window/crossing pick regions for
horizontal and smoothed open strokes. Real GH group/clipboard checks run when
the Rhino runtime is available; standalone tests skip those checks explicitly.
