<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/logo-dark.svg">
  <img src="docs/images/logo.svg" alt="HopperDraw logo: a hand-drawn box with a red arrow" width="72">
</picture>

# HopperDraw

Canvas annotations for Grasshopper in Rhino 8. Version 0.4.10-beta.

## Start drawing

Place the **Hopper Draw** component (Params / Util) to open the tool strip and
start drawing (Rectangle by default). Reopen it by double-clicking the component,
choosing **Open drawing tools (D D)** from its context menu, or pressing **D D**
on the canvas:
Select (V), Rectangle (R), Ellipse (O), Cloud (C), Arrow (A), Line (L), Pen (P), Text (T), and lock.
Each tool button shows its shortcut letter in the bottom-right corner.
Each entry resumes the last-used tool in this canvas session. Automatic opening
is for fresh placement only: opening files, pasting (one or many components),
merging and undo/redo do not open it automatically. Entry requires an unlocked Hopper
Draw component in the current document on Windows; a locked component cannot
open tools even when another component enables drawing. Escape steps back one level:
flyout → draft → armed tool → Select → strip closed. With an enabled component,
a bare D is consumed while waiting for the second D.

With both HopperDraw and HopperGroup updated, pressing Escape on the canvas
also cancels a pending GG destination. Starting a drawing shortcut clears that
destination before the next click. Mixed G and D taps interrupt each other.
While a drawing tool is armed, between points or while typing text, FF and GG do
nothing, also with older HopperFormat and HopperGroup versions. An older
HopperFormat may still show its "tap F again" hint.

The component always displays **Hopper Draw** on its body. Its read-only outputs
update with annotation edits, paste and undo: **Count** includes unreadable
placeholders; **Shapes** lists nonzero counts by kind (freehand is counted as
Curve); **Text** lists text contents in document order; **Layers** counts readable
annotations Behind wires and On top.

Tools return to Select after creating one shape, with the new annotation selected.
Click lock or press the active tool's key again to keep drawing with it. Escape
keeps a Line or Arrow (Sharp or Round) with two or more placed points as an open shape and keeps the
tool armed; a single point or held drag is dropped, with the tool still armed.
The next Escape returns to Select, and another closes the strip. Switching tools
(including V) also keeps valid lines and drops single points. Shift snaps lines, squares rectangles,
or makes ellipses circular. Drag rectangles, ellipses and clouds from corner to corner.

Line: drag for one segment, or click vertices. Enter, double-click, right-click
or clicking the last point finishes; clicking the first point closes a
three-vertex outline. Choose **Edges: Sharp / Round** in the Line style row;
Round uses the existing curve geometry and supports the same drag/click workflow.
Arrow works like Line, with a head at its end, and never closes on its start.
**Arrowheads** in the same Edges flyout puts heads on neither, either or both ends
of the next arrow or line, or of selected open lines and pen strokes. Heads scale
with the stroke and stay solid on dashed lines; they are not remembered as style.
Existing Curve annotations still load and edit. Cloud (C) draws a cloud box,
remembering its last lobe size S/M/L (default M), including across
Rhino sessions. Clouds round the corners of their box and vary their lobes, and
lobes grow with the cloud so that small and large ones keep the same look.
Rectangle always starts straight. Use **Edges: Straight / Cloud
S M L** to convert closed shapes or text boxes. Backspace or exact Ctrl+Z
removes the last draft point; with no draft Ctrl+Z remains Grasshopper undo.
Right-click drops a single point; with no draft it opens Grasshopper's normal
menu and keeps the tool armed. Right-drag pans with the draft kept.
Pen draws while held; smoothing is in its Stroke style flyout. Drag release and
all other accept routes follow the lock. Text: click or drag a box, then type;
Ctrl+Enter, Escape or clicking outside commits. New text follows the lock;
editing existing text returns to Select. Blank new text creates nothing.
While typing, Ctrl+Z remains editor undo. Double-click with an armed tool and
fewer than two points does nothing; with two or more points it accepts. In Select,
double-click on empty canvas opens GH search.

Remove or disable all Hopper Draw components to turn off drawing, shortcuts and
annotation editing. Existing annotations remain visible native GH objects.

Each annotation is a native Grasshopper object, selected on creation. GH handles
selection, body dragging, nudge, Delete, grouping, clusters and copy/paste.
New annotations default to **Behind wires**, with outline-only picking so a
selection rectangle can start inside a backdrop. Choose Behind wires / On top
in the annotation's context menu. Components, parameters and grips win picks.

With an enabled Hopper Draw component present, select annotations to edit their
vertices/endpoints or text handles, even while the strip is closed. Text has four
corner handles that scale its font and wrapped box about the opposite corner,
plus left/right handles that change wrap width without changing the font.
Double-click either side handle to restore auto width. Corner sizes use 0.05
multiplier steps; saved typography keeps its original precision.
Selections have a thin blue box; white/blue handles and their hit targets scale
with display DPI. Corners show diagonal resize cursors, text sides horizontal.
Double-click a text outline or choose **Edit text** from its context menu.
The fixed-width bottom dock has styles above tools, with a caption naming the
current target. Styles stay visible in Select; with the strip closed, selecting
annotations shows just the style row in the same place. Flyouts open upward and
scroll when needed. Inline S/M/L/XL chips set stroke widths to 2/4/8/16 units;
text size chips set 16/28/48/72 units, alongside Bold, Italic and box border/fill.
The layer chip switches selected annotations or the next shape between Behind
wires and On top. A dot marks the locked tool. Hints stay above the dock while
a draft is in progress. Selected GH groups are not expanded into style targets.

The selection context menu contains only actions: **Edit text…** for a single
text, **Behind wires**, **On top**, hatch scale/background when a hatch is
selected, and **Reset style**. Stroke, fill and text formatting live in the dock.

Style changes also update the current style for the next shape, persisted per
user across sessions. Selecting an older annotation does not change it. Ink is
shared by geometry and text; text formatting and box styles stay specific to
text. Number keys 1–9 / 0 set stroke or text color; Shift sets fill. These keys
also restyle selected annotations with the strip closed. Default stroke is M,
4 units. Reset style restores defaults without altering selected annotations.
Styles include architectural hatches, revision clouds and text borders/fills.
Each change has one GH undo record; each handle drag records once on release.
Escape or focus loss during a handle drag restores the original without an undo record.
Custom front/back commands were removed because GH arrangement has no undo.

## Compatibility

Native annotations use format 2. Unreadable native payloads survive saving intact
as dashed orange placeholders; their geometry and movement are disabled. Older
component-based format-1 annotations convert automatically once when opened,
merged or pasted. Converted annotations use Behind wires and keep their styles,
canvas positions, drawing order and GH group membership, including drawings
previously hidden by Show. Conversion adds one Hopper Draw component at the old
pivot unless one already exists. Save the file to keep the conversion. Unreadable or
unsupported legacy payloads remain in a hidden legacy component with a warning,
and survive saving unchanged. Conversion has its own undo record: undo restores the
legacy component, then a second undo can reverse paste/merge. Redo restores the
same annotations and groups. Saving with conversion undone and reopening imports
the original payload again.

Windows drawing is supported. Mac drawing is unavailable in this stage; native
objects can still display, select, move and group through Grasshopper (live Mac
verification pending). Automatic legacy conversion also works without drawing
on Mac (live verification pending). Align/Distribute is not supported.

## Development

`pwsh -NoProfile -File scripts/verify.ps1 -Quick` builds the current Windows target
and runs the essential tests. `-Full` builds every target in Release. Hooks verify
the staged tree. There is no hosted CI. See [live checks](docs/live-test-checklist.md).
