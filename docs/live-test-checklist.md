# Live checks

## Arrows

- Press A and drag an arrow; click three points for an elbow and finish with Enter, double-click, right-click and Esc in turn; repeat with Edges: Round. Clicking the start point again adds a vertex and does not close the arrow. The preview shows the head before release. Shift snaps the angle. The next press of L draws a plain line, the next A an arrow with an end head again.
- In the Edges flyout switch Arrowheads (none, end, start, both) on the armed tool, on one and several selected lines, elbows, curves and pen strokes: one undo record per change, exact undo and redo. Copy, paste, save, reopen and drag the endpoints: heads stay on the ends.
- Check heads with S/M/L/XL strokes and dashed lines, behind wires and on top, zoomed out and in, and while panning: no cut-off heads. A head picks and window-selects as part of its arrow.
- The dock has nine cells and keeps its width; separators sit after Select, Cloud, Pen and Text. With the strip open, A does not reach Grasshopper; with it closed it does.

## Clouds

- Press C and drag clouds from about 120 x 80 to 1500 x 900 units, with S, M and L edges, wide and very narrow. They look like clouds, not scalloped boxes, and keep their look while panning, zooming, dragging, saving and reopening. While a corner handle is dragged the lobes reflow without flicker. Try a thick, a dashed and a hatched one, and Edges: Cloud on a rectangle, ellipse and text box; no text is cut off.
- Click the outline of a behind-wires cloud in a rounded corner: it selects on the lobes, not on the empty corner of its box.

## Paint layer

Behind-wires annotations now paint from cached tiles while they and the zoom stay the same. The headless tests compare tiles with direct painting, but cannot run a real GH canvas.

- Text: at zoom 25%, 50%, 100% and 200%, and at in-between zooms, check auto-width, boxed, bold and italic text on light and dark fills. Edges are smooth grey with no colour fringes, still readable when small, and identical behind wires, on top, in the draft preview and in an exported image. Text must not change look between the first frame at a zoom and the next repaint.
- Pan and zoom a dense document (several hundred annotations, with hatches, clouds and pen strokes) by mouse, wheel and GH's zoom-to-selection. No seams, missing squares, slipping hatches or stale pixels, also while a solution runs and after resizing or maximising the GH window. Turn on widgets, drag wires and hover components, so that GH repaints only parts of the canvas.
- Drag one, several and all annotations over and under others, with groups and components between them. Nothing is left behind, order never changes, and nothing jumps on release. Repeat with handle drags, restyling, moving between Behind wires and On top, reordering, delete, paste, undo and redo.
- Edit a behind-wires text in place: the old text disappears while the editor is open and comes back on Esc, on commit and on cancelling by switching documents.
- Two documents: switch between them, and open a second canvas on one document. Each shows only its own annotations, and an edit made in one canvas shows in the other. Close a document and a canvas; GDI object count and memory in Task Manager stay level over many switches.
- Image export: Capture / Export Hi-Res Image at several zooms, straight after panning. The exported image shows every annotation without tile seams, and the canvas looks right afterwards. Check the document thumbnail too.
- At 100% and 200% DPI, and when moving GH between displays that differ, check sharpness, tile alignment and that nothing is scaled. Selection handles keep their size and look, now on whole pixels: select a long pen stroke and pan until part of it is off screen.

## PR 6: text handles and selection chrome

- Select auto-width and wrapped text with single/multiple paragraphs, bold/italic, each preset and a non-preset size. Drag all four corners larger and smaller: font and wrapped width scale together, line breaks hold, the opposite corner stays fixed, and the anchor follows left/top resizing. Reopen Edit text immediately after each corner drag: editor placement and font must follow the new anchor and size.
- Drag the left/right side handles: only wrap width changes, with the opposite side fixed and no font-size change. The left side moves the anchor. Check the minimum width and auto-width text becoming wrapped. Double-click either side to restore auto width without opening the editor; text-body double-click still edits. No top/bottom handles appear.
- Check continuous corner sizes with the dock's S/M/L/XL text chips: in-between sizes check no chip; choosing a chip still sets its exact size. Open old GH/GHX texts with fractional sizes: font, anchor, wrap width, line breaks and paint remain unchanged until edited.
- For all six text handles and frame/ellipse/line/curve/polyline handles, drag through several mouse moves then release: exactly one undo record, with exact undo/redo of font, box and anchor. A click with no drag adds no undo. During a drag, Escape and Alt+Tab/focus loss restore everything and add no record; a later mouse-up does nothing. Repeat side double-click auto width and undo/redo. Save/reopen after resizing.
- At 100%, 150%, 200% and 250% Windows DPI, with canvas zoom 25%, 100% and 200%, check 8-logical-pixel handles and hit radii, a 1-logical-pixel blue (#0078D7) box outside painted bounds, white slightly rounded handles with blue borders, and no white halo/green selection dashes. Test a thick stroke, green shape, hidden stroke, text border/fill, cloud, ellipse, horizontal line and offscreen/cropped selection. Move GH between displays with different DPI while selected.
- Corners show matching diagonal resize cursors, text sides horizontal; line/curve vertices show a crosshair and body dragging keeps GH's move behavior. Box/text handles sit on the blue box; vertex-based line/curve/polyline handles remain on their editable vertices.
- GH window/crossing selection, body movement, group selection and component/grip priority remain unchanged. Repeat with the strip closed and with no enabler (blue selection box, no edit handles), Behind wires and On top, and GH image capture/export.

## PR 7: component entry and selection menus

- Drag a fresh Hopper Draw from Params / Util onto an empty canvas and onto an existing document. After placement finishes, the strip opens and Rectangle starts (or the last-used tool resumes). Repeat with search placement. Confirm the placement click/release does not create an annotation, steal focus, or leave GH's placement interaction/cursor stuck.
- Close the strip, save/reopen a file containing an enabler, paste one component, paste several objects containing enablers, merge a document, and undo/redo component additions/deletions. The strip must stay closed. Repeat legacy import: the automatically created enabler must not open tools. Remove the component or switch documents before the deferred placement callback runs: no tools may open in the wrong document.
- Double-click the component with the strip closed and open; choose **Open drawing tools (D D)** from its context menu; repeat D D. All resume the remembered tool and preserve lock. Double-click must never invoke GH's default component editor/action. Also double-click the output labels (Count/Shapes/Text/Layers): GH may route that to the child parameter, so only the body/name opens the tools; note what happens. Check that the component tooltip describes all entry routes.
- Disable/lock the clicked component, including while another enabler remains unlocked. Its menu entry is disabled and double-click does not open tools or GH's default action. Remove/disable the last enabler: all entry paths stay gated. On Mac the menu entry is disabled and double-click does not start drawing.
- Right-click a rectangle, line, single text and mixed/multiple selections. Only direct actions appear: Edit text… for a single text; Behind wires, On top, Reset style. No Stroke/Fill/Text submenus or duplicate Edit text. Mnemonics must be visible and unique. Layer checks reflect the selection; changing layers uses one undo record. Edit text opens the intended text; Reset style changes the current style without changing selected annotations or adding undo.
- With those submenus removed, verify stroke, fill and text formatting through the style bar/flyouts, including with the strip closed and a selection present. GH's grouping, duplicate, delete and copy/paste remain usable through their native routes.

## PR 3: palette

- In the stroke, text-colour and fill flyouts, check all eleven swatches in order: Black, Red, Magenta, Blue, Green, Orange, Yellow, Cyan, Purple, Grey, White. Fill tints must match their ink hues; check the six strong "As ink" hatch choices too.
- On a pen and a native selection, try every digit 1–9 for stroke/text colour and Shift+1–9 for its fill tint. Grey and White have no key. Check 0 and 1 both set explicit #111111; Shift+0 clears fill. Open an old default-black annotation without editing and confirm its stored/default colour stays unchanged.
- While typing text, Ctrl+1–9 changes the glyph colour, Ctrl+0 sets #111111, Ctrl+Shift+1–9 changes the box fill and Ctrl+Shift+0 clears it. Plain digits and Shift+digits must still type normally; Ctrl+Alt (AltGr) must not restyle text.
- Confirm there is one Black ink swatch and no "Default black" choice. Digits sit below the colours, including on White and Yellow; Grey and White have no digit. Check unique, visible menu mnemonics with the full fill palette and recent colours.
- Choose custom stroke, text and fill colours, then choose them from Recent; palette colours must not duplicate themselves in the flyout's Recent section. Reopen the flyout and check selected swatches, no-fill and recent/custom actions.
- At 100%, 150%, 200% and 250% Windows scaling, resize GH to a narrow canvas and open stroke, text and fill flyouts. Check wrapping, legible digits, no overlapping swatches or clipped controls, panel placement inside the canvas, and Up/Down footer and wheel scrolling when the panel is taller than the canvas. Styling must keep canvas/editor focus and the text caret.

## PR-A: native objects

- Place Hopper Draw (Params / Util), press D D, then use the strip or V/R/O/C/A/L/P/T keys to draw each tool; verify each new object is GH-selected.
- Ctrl+G immediately after a freehand stroke. Repeat after point selection, a generous window, and crossing selection for a horizontal two-point curve and a smoothed open stroke.
- Move/nudge/group/copy/paste/delete; undo/redo; save/reopen. Check frame and stroke IDs resolve in GH groups after paste.
- Behind wires: empty interiors allow GH window selection; a crossing box wholly inside the outline misses. Components and grips win picks.
- Check On top and all shape styles. Open a future-format payload, save again and confirm its dashed placeholder survives unchanged.
- Repeat native display/selection/move/group checks on Mac; drawing is unavailable.

## Component gate and D D session

- Without a Hopper Draw component (also with only disabled/locked ones), the strip is hidden and D D / V/R/O/C/A/L/P/T pass to GH/Rhino. Existing annotations display/select/move/group/copy/paste/delete/undo normally, with selection outlines but no edit handles or in-place text editor.
- Place Hopper Draw (Params / Util): no inputs, Count/Shapes/Text/Layers outputs, Hopper Draw body and D D message. Fresh placement opens the strip and starts Rectangle. Close it and check D D reopens. One D or a held D must not open it; use the system double-click time. An intervening key, mouse action, focus loss or file drag breaks the gesture. Close and reopen: last-used tool is remembered in that canvas session.
- With an enabled component, a bare D is consumed while waiting for the second D. With the strip closed, digits and Shift+digits still restyle selected annotations (stroke/text and fill respectively).
- Escape steps back exactly one level: flyout → draft → armed tool → Select → strip closed. One physical Escape must resolve only one level through duplicate Rhino/WinForms delivery, in either delivery order. Rapid distinct presses (under 250 ms apart) must each step back; a held key must not repeat. Repeat with an open style flyout over a draft and over text.
- With a component present and the strip closed, selected native handles and text editing still work. Add several enablers: any unlocked one enables; extras show a one-is-enough remark. Delete/disable the last one while drawing/dragging/editing: draft cancels, text commits, handles and strip disappear, style flyouts close, and subsequent keys are native. Re-enable/undo/redo: gate follows, strip stays closed.
- Undo/redo away the final enabler while typing: verify the text editor aborts without recording another undo during undo/redo. Risk remains: this GH SDK exposes no public undo/redo-in-progress flag and sends UndoStateChanged after replay; an object-deletion event can close the gate earlier. Check undo/redo stacks and buffer behavior in Rhino.
- Switch between documents with/without enabled components while drawing, dragging or typing. Old drafts/editors cancel; no old handles, cursor, strip, message filters or Escape hooks remain. Hide/show GH, close/reopen documents and create a second canvas: one session per canvas. View has no HopperDraw strip toggle or persisted visibility preference.
- On Mac the component exists with a drawing-unavailable remark; native objects still display and support GH operations.
- GH body move/nudge/Delete/group/copy/paste should work alone and mixed with components. A selected GH group alone must not become a style target.
- Drag frame/curve/polyline/line handles and text-width handles; Shift snaps; Escape/focus loss rolls back. Undo/redo should never restore old pre-move positions or expire solutions.
- Style mixed selections through the bar and keys; change layers through the context menu. Verify one undo record, preserved per-shape values and no-op suppression. Try all ten hatches, cloud edges and text fill/border in the bar.
- Select a hatched closed shape: right-click → Hatch scale and Hatch background change it (no dock control yet); without a hatch they are absent.
- Double-click text outlines; use Edit text for borderless Behind wires text; commit with Esc, Ctrl+Enter and click outside, blank placement, blank existing text deletion and undo.
- Confirm old format-1 component annotations convert automatically to Behind wires native objects, with styles, positions, order and GH groups kept. Save/reopen to keep the conversion. Confirm future payload placeholders survive save and cannot move. Repeat native operations on Mac; drawing is explicitly unavailable.

## Legacy import (permanent compatibility shim)

- Open a real 0.3.5-beta GH/GHX containing line, frame, polyline, curve/freehand and styled text. Include override/default colors, width multipliers, dash styles, hidden strokes, fills/opacity, all hatches/scale/background and clouds. Confirm one native object per leaf, original paint order/coordinates and Behind wires even when old DrawOrder was Above.
- Include a Show=false/locked old component, wired inputs and persistent data. All its saved shapes must convert using the saved payload color/width. The old component and its incoming wires disappear only after conversion. Ordinary source objects remain.
- Put the component into multiple GH groups alongside unrelated objects. Every annotation and the new enabler must join all those groups; the old component ID must disappear; other members remain. Nested legacy drawing containers flatten in paint order.
- Confirm conversion adds one new Hopper Draw at the old pivot in the same undo record; an existing new enabler (even disabled) suppresses another. Undo/redo restores/removes that enabler with the annotations. Repeat with file merge/import and paste, including pasting a legacy component twice into a document with already converted text. Edit either copied text: identities must be independent. The shim must be absent from the ribbon and search.
- Open another file while the active canvas shows a different document; also disable the GH solver. After UI idle, that file must still convert and become modified. Check one unobtrusive command-line conversion notice per imported component and save/reopen: no shim, no repeat conversion.
- Delete/close a document before its first idle and check no delayed conversion/error. Undo conversion first, then paste/merge, and redo both with an idle between each step. Check the restored shim waits while conversion redo is pending, no annotations duplicate, and all groups restore. Repeat after file open (conversion is the first undo record). Save with conversion undone and reopen: it imports once. Undo conversion then discard redo with another edit: it imports once again, and that new conversion record sits above the edit, so the next Ctrl+Z undoes the conversion rather than the edit (expected).
- Open malformed, unsupported-version and missing-payload components. Confirm warning, no deletions/additions and unchanged payload after save/reopen. An unresolved legacy component must remain recoverable with a compatible plugin.
- Repeat open/merge/paste, inactive-document, disabled-solver, group and save checks on Rhino 8 Mac. Conversion uses Rhino UI idle and GH objects without Windows APIs; interactive drawing remains unavailable.

## PR-C: tool strip and one-shot tools

- Place Hopper Draw to open the strip on empty/populated documents. Click each icon; canvas focus must stay put. Close/reopen with Escape / D D, restart GH, and check DPI scaling and canvas resize.
- With the strip open, V/R/O/C/A/L/P/T switch tools from Select. Hold a key: no lock change or repeated action. Press the current key again: lock toggles. Draw each tool unlocked and locked; only unlocked tools return to Select, with one new GH-selected object.
- Line: first drag creates one segment; click-click-click then Enter creates an open polyline; endpoint click finishes; first-point click closes. Repeat double-click finish at zoom 25% and 200%; exactly one shape, no extra vertex/search, selection only after mouse-up.
- Double-click on empty canvas in Select opens GH search. With an armed tool and 0/1 points it is consumed and keeps the tool; with 2+ Line (Sharp/Round) points it accepts once, with no extra vertex or search. Check the first click adding point 2, clicking the last point, and double-clicking within the drag threshold at zoom 25% and 200%.
- Esc with 0 draft points returns to Select. With 1 point it drops only that point and keeps the tool. With 2+ Line (Sharp/Round) points it creates the exact open line and keeps the tool, regardless of lock. A second Esc selects, a third closes. Esc while holding a Line/Rectangle/Ellipse/Pen/Text drag drops the drag and keeps the tool; mouse-up afterwards must create nothing. Repeat on an already completed endpoint/first-point click before release: valid pending geometry survives.
- For both Sharp and Round Line, test every accept route: Enter, double-click, right-click, last-point click, first-point close (3+); also release a Line/Rectangle/Ellipse/Pen drag. Unlocked: one selected annotation and Select. Locked: one selected annotation and the same armed tool. Test Enter at 0/1 points (no creation), and right-click at 1 point (point dropped, tool kept). Confirm exactly one undo record per creation for every route, including Esc and tool switching; Ctrl+Z/redo removes/restores exactly that annotation.
- Right-click with no draft opens GH's normal menu and keeps the armed tool; no HopperDraw Drawing menu remains. With 2+ draft points only a release below the drag threshold accepts, and GH must not also show a menu. Right-drag with 0/1/2+ points always pans and preserves placed points; Ctrl+right-drag retains native zoom. Repeat over GH objects and with lock on/off.
- Switch via a tool key, strip button, V and Select button with 0/1/2+ Line (Sharp/Round) points: keep exact valid geometry as an open line, drop a lone point, arm the requested tool. The current tool key still only toggles lock and keeps the draft.
- Backspace and exact Ctrl+Z remove one draft point, including the final lone point, without undoing a document change. Held Ctrl+Z removes once; Ctrl+Shift+Z and Ctrl+Alt+Z retain native behavior. With no draft, GH undo works normally. During text editing, local undo remains native and must not touch document history.
- Text click/drag opens the editor. For new text with lock off/on, Esc, Ctrl+Enter and clicking outside commit and follow the lock (Select with text selected / Text stays armed). Existing-text Esc commits and selects even when lock is on. Blank new text creates nothing. Esc with a text style flyout first closes only the flyout; the next distinct press commits. Repeat rapid Esc after completion in both delivery orders. Copy/paste two texts and edit the copy: the original must remain visible and unchanged. Verify exactly one creation/edit undo record.
- Open the Pen Stroke flyout; set Low/Medium/High smoothing and draw a stroke after each. The choice remains reachable with the Drawing context menu removed. Verify draft/text hints, tool descriptions, and the component tooltip match the new finish and Esc rules.
- While editing text or a menu, plain letters remain native. During a GH file drag, C still toggles cluster insertion. After all tool/number commands, no stray letters or key-ups reach Rhino.
- Verify number stroke/text colors, Shift-number fills and 0 resets on both pens and native selections. The positional style-key grid and duplicate bottom tool buttons are gone; all styles remain available in the bar/menus.

## Group backgrounds and image export

- Draw filled and stroked annotations on Behind wires; create opaque GH groups before and after them, reorder/paste/undo both ways, and group the annotations themselves. Every shape must paint above all group backgrounds and below wires/components. On top remains above components. Behind-wires interior/outline picking is unchanged.
- Check selection outlines and gated handles in Overlay at 25%, 100% and 200% zoom, including panned/cropped edges, hatches, text and clouds.
- GH Capture / Export Hi-Res Image: include groups created after annotations, both layers, multiple export tiles and off-screen annotations. The exported image must retain annotations and their order; repeat without an enabler, with the strip closed, and on Mac. Check normal capture/screenshot too.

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

## PR 2: current style

- Starting from Reset style, new geometric strokes use M = 4 canvas units; S/M/L/XL are 2/4/8/16 in the bar. Open an older GH/GHX and confirm existing widths and styles are unchanged.
- Draw a rectangle, restyle it with the bar, then draw again. Repeat with a number key; each chosen attribute carries forward and unrelated attributes stay at their current values. Merely selecting an older shape changes no drawing style.
- Repeat on mixed selections, open lines, hidden strokes and text boxes. Fill reaches eligible shapes only; changing widths does not copy other selected properties or reveal the remembered text border. Each selection edit creates exactly one document undo record; undo/redo affects that selection and leaves current style intact.
- Change geometric ink, then place text; change text glyph ink (including while editing an existing text), then draw geometry. Ink is shared; text size/preset/bold/italic and box border/fill stay specific to text. Border colour stays independent of glyph ink. Placement position and wrap width are never remembered.
- Add a cloud to a selected shape, change another attribute, then draw a rectangle: it starts straight. Choose Cloud (C), change its arc size, and draw repeatedly with lock: Cloud retains the arc size. Switch to Rectangle: it starts straight.
- Switch GH documents and open a second canvas. Current style and recent custom colours are shared immediately; tool, lock and pending cloud remain local to each canvas. Closing a canvas must leave the other one working.
- Choose at least six custom colours, reuse one, restart Rhino and reopen GH. Current style and the five most recent unique custom colours survive, in most-recent-first order. Palette choices should not evict custom colours.
- Use Reset style in the stroke flyout and the selection context menu. New shapes use default ink, M width, and default text formatting/box styling; the selected objects stay unchanged, no document undo record is added, recent colours remain, and restarting Rhino keeps the reset defaults.

## PR 4: bottom dock

- At 100/150/200/250% display scaling, open D D on wide and narrow canvases. Confirm one 388-logical-pixel bottom dock (12 px inset), styles above tools, no clipped controls, and fixed tools position across all style states.
- Check Next shape, Next line, Next text, Rectangle, Text and mixed-selection captions. Selecting a drawing tool clears annotation selection; after locked creation the new selection is styled even though the tool stays armed. With the strip closed, select an annotation: only the style row appears at the same height. D D adds tools underneath it.
- Apply inline S/M/L/XL widths; text sizes must be 16/28/48/72 canvas units and retain Bold/Italic. An intermediate size must check no chip. Check box border/fill, disabled fill on open shapes, layer changes and undo/redo.
- Open each flyout; confirm upward placement, scrolling in short windows, outside-click and Escape dismissal, and preserved canvas/editor focus. GH Markov/cluster widgets still win clicks.
- Lock each tool and check its accent dot. Leave a multi-point draft idle beyond 3.5 seconds: the hint stays visible above the dock.

### PR 4 review regressions

- With the tools closed and an annotation selected, press D D: selection and caption must stay on that annotation. Pick a different drawing tool by key or strip click: selection clears. After locked creation, style the selected result; start another gesture and press 3: only the current pen/draft changes, with no style undo record or change to the previous result. Repeat with Rectangle, Line, Pen and Text, including multipoint continuation and cancelled gestures.
- With a locked tool idle, change annotation selection through GH (including deselecting everything). The style row, caption and number-key target must agree immediately, even if no HopperDraw selection event fires. In Select with nothing selected, Edges is disabled; select a text box or arm Text and confirm its border offers Cloud S/M/L.
- Select text together with geometry: both stroke and typography controls must remain visible in the fixed dock. Size/Bold/Italic/text colour affect only text members; number keys still target strokes. Open a text-only Box border flyout and exercise width, line type and cloud, including undo/redo and editing live text.
- Hover the disabled Fill chip on an open line: show "Fill applies to closed shapes and text boxes" and ignore clicks. Select an open line followed by a filled rectangle: the Fill swatch must show the rectangle's fill. Place new text on both Behind wires and On top and confirm the chosen layer is retained on commit.
- At 100/150/200/250% scaling, check full Next rectangle and Next freehand captions, mixed-selection control legibility, the lock tooltip's middle dot, and lock-dot separation from the glyph on a 240 px canvas. Open/close D D and resize repeatedly: styles and tools must appear, disappear and reposition together, with no frame showing a joined tools row alone.

## PR 5: Cloud tool and Line edges

- Check tools and shortcuts in order V R O C A L P T, including D D then the letter, current-tool lock toggling and cursor badges. Pen must look like a pencil, Line must show its two vertices, and Cloud must show a cloud.
- C: drag or click opposite corners, in each quadrant and with Shift. New shapes are FrameShape cloud boxes. Set Cloud S/M/L (24/48/96), finish with lock on/off, switch tools, switch documents, restart Rhino: the last arc size stays remembered. Rectangle always starts straight; Cloud never leaks into the general style.
- Line: choose Sharp/Round in Edges. Drag a segment or click multiple vertices; check Enter, double-click, right-click, Esc, tool switching and first/last-point completion. Round creates CurveShape; locked and unlocked disposition, ghost preview, snapping and undo match Sharp.
- Select old Line/Polyline/Curve annotations and change Sharp/Round; verify geometry vertices, style, identity, selection, layer, GH groups and undo/redo survive. Open existing curve documents, edit handles, save/reopen and copy/paste.
- For Rectangle, Ellipse, closed outlines and text boxes (including while typing), convert Straight / Cloud S M L from the style-row Edges chip. Test fill, hatch, hidden border reveal, mixed selections and undo. Open shapes have no Cloud option.
- Select a smoothed Pen stroke: the Edges control offers Sharp / Round (freehand and Round lines are both curves). Sharp follows every sample and looks jagged; Round restores it. Known; a freehand flag may come later.
- Set Stroke → None on a shape, then press C and drag: the cloud still draws its outline.

## FF and GG while drawing

- With HopperFormat and HopperGroup installed, select two components, start a Line, click two points and pause. FF and GG do nothing. Esc keeps the line drawn so far, Esc again leaves the tool; then FF and GG work on the first fresh double tap. Repeat with a text box open, after switching documents mid-draft, and with the plugins' components added in the opposite order.
