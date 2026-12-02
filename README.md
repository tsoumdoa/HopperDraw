# HopperDraw

Canvas annotations for Grasshopper in Rhino 8. Version 0.3.5-beta.

## Start drawing

Add **Hopper Draw** from Params / Util, then press **D D** over the canvas.
Choose Line (Z), Polyline (X), Rectangle (C), Curve (V), Pen (B), or Text (N).
Drag to draw; click to add polyline/curve vertices; Enter finishes. Shift snaps.
The bottom style bar edits the session pen. Pens are session-only.

Each new annotation is a separate native Grasshopper object, selected immediately
on creation. Use GH selection, dragging, arrow-key nudge, Delete, Ctrl+G and
copy/paste. Save/load and native add/move undo retain annotations independently
of the temporary Hopper Draw component.

New annotations default to **Behind wires**, with outline-only picking so a
selection rectangle can start inside a backdrop. The temporary DrawOrder input
can choose On top. Components, parameters and grips have pick precedence.
All shape styles, revision clouds, architectural hatches and text borders/fills
remain in the model. Native handle/style/text editing follows in the next branch;
the temporary component's old list editor does not edit native objects.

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
