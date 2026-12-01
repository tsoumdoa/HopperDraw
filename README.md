# HopperDraw

Canvas annotations for Grasshopper in Rhino 8. Version 0.3.5-beta.

## Start drawing

Press **D D** over any document's canvas; no component is needed.
Choose Line (Z), Polyline (X), Rectangle (C), Curve (V), Pen (B), or Text (N).
Drag to draw; click to add polyline/curve vertices; Enter finishes. Shift snaps.
Escape cancels a draft, then exits drawing. Double-click empty canvas exits.

Each annotation is a native Grasshopper object, selected on creation. GH handles
selection, body dragging, nudge, Delete, grouping, clusters and copy/paste.
New annotations default to **Behind wires**, with outline-only picking so a
selection rectangle can start inside a backdrop. Choose Behind wires / On top
in the annotation's context menu. Components, parameters and grips win picks.

Select annotations to edit their vertices/endpoints or text-width handles.
Double-click a text outline or choose **Edit text** from its context menu.
The bottom style bar, context menus and number/Q/A style rows edit selected
annotations; selected GH groups are not expanded into style targets. While
drawing they edit the session pen. **Use selection style for drawing** copies
an agreed selection style. Pens are session-only; defaults are black and 8 units.
Styles include architectural hatches, revision clouds and text borders/fills.
Each change has one GH undo record; cancelled handles restore the original.
Custom front/back commands were removed because GH arrangement has no undo.

## Compatibility

Native annotations use format 2. Unreadable native payloads survive saving intact
as dashed orange placeholders; their geometry and movement are disabled. Old
component-based annotations have no supported migration path.

Windows drawing is supported. Mac drawing is unavailable in this stage; native
objects can still display, select, move and group through Grasshopper (live Mac
verification pending). Align/Distribute is not supported.

## Development

`pwsh -NoProfile -File scripts/verify.ps1 -Quick` builds the current Windows target
and runs the essential tests. `-Full` builds every target in Release. Hooks verify
the staged tree. There is no hosted CI. See [live checks](docs/live-test-checklist.md).
