using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using hopperdraw;

// A real WinForms message loop deliberately emulates GH's form-level forwarding.
// PostMessage, not direct event callbacks, exercises preprocessing, TranslateMessage,
// NativeWindow dispatch, and KeyPreview in their production order. No Rhino needed.
internal static class Program
{
    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint key, uint mapType);
    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")]
    private static extern bool GetKeyboardState(byte[] state);
    [DllImport("user32.dll")]
    private static extern bool SetKeyboardState(byte[] state);

    private sealed class Canvas : Control
    {
        internal Canvas()
        {
            SetStyle(ControlStyles.StandardClick | ControlStyles.StandardDoubleClick | ControlStyles.Selectable, true);
            TabStop = true;
        }
        protected override bool IsInputKey(Keys keyData) { return true; }
    }

    // GH_Canvas uses Control's default dialog-key classification (unlike Canvas above).
    private sealed class HostCanvas : Control
    {
        internal HostCanvas() { SetStyle(ControlStyles.Selectable, true); TabStop = true; }
    }

    private static void HostKey(Control canvas, Keys key, bool up = false, bool repeat = false)
    {
        long flags = 1 | ((long)MapVirtualKey((uint)key, 0) << 16);
        if (repeat || up) flags |= 1L << 30;
        if (up) flags |= 1L << 31;
        var message = Message.Create(canvas.Handle, up ? 0x101 : 0x100, new IntPtr((int)key), new IntPtr(flags));
        // Rhino's native message pump can preprocess without Application's IMessageFilters.
        if (canvas.PreProcessControlMessage(ref message) != PreProcessControlState.MessageProcessed)
            SendMessage(message.HWnd, message.Msg, message.WParam, message.LParam);
    }

    // Keep real GH input/preprocessing; painting needs the native Rhino runtime.
    private sealed class DrawingCanvas : Grasshopper.GUI.Canvas.GH_Canvas
    {
        internal int ContextRequests;
        protected override void OnPaint(PaintEventArgs e) { }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x7b) { ContextRequests++; m.Result=IntPtr.Zero; return; }
            base.WndProc(ref m);
        }
        internal void BeginFileDrag() => OnDragEnter(new DragEventArgs(new DataObject(),0,0,0,DragDropEffects.Copy,DragDropEffects.None));
        internal void Recreate() => RecreateHandle();
        internal void EndFileDrag() => OnDragLeave(EventArgs.Empty);
    }
    private static Control _routingCanvas;
    private static int _failures;
    private static int _forwarded, _characters;

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void Down(Control canvas, Keys key, bool repeat = false)
    {
        long flags = 1 | ((long)MapVirtualKey((uint)key, 0) << 16);
        if (repeat) flags |= 1L << 30;
        Check(PostMessage(canvas.Handle, 0x100, new IntPtr((int)key), new IntPtr(flags)), "PostMessage down failed");
    }

    private static void Up(Control canvas, Keys key)
    {
        long flags = 1 | ((long)MapVirtualKey((uint)key, 0) << 16) | (3L << 30);
        Check(PostMessage(canvas.Handle, 0x101, new IntPtr((int)key), new IntPtr(flags)), "PostMessage up failed");
    }

    private static void Tap(Control canvas, Keys key) { Down(canvas, key); Up(canvas, key); Application.DoEvents(); }

    private static void Run(string name, Action action, CanvasDrawingShortcut.Registration registration = null)
    {
        _forwarded = _characters = 0; _running = name;
        try { action(); Console.WriteLine("PASS: " + name); }
        catch (Exception error) { _failures++; Console.WriteLine("FAIL: " + name + ": " + error.Message); }
        Application.DoEvents();
    }

    [STAThread]
    private static int Main(string[] args) => args.Length == 0 && TestDesktop.Run(out int result) ? result : RunAll();
    private static string _running = "startup";
    // A stuck test must end the run: its window is on a desktop nobody can see or close.
    private static void Watch() => new System.Threading.Thread(() =>
    {
        System.Threading.Thread.Sleep(90000);
        Console.WriteLine("FAIL: " + _running + ": still running after 90 seconds"); Environment.Exit(1);
    }) { IsBackground = true }.Start();
    private static int RunAll()
    {
        Watch();
        CurrentStyle.Shared = new CurrentStyle(null); // Keep routing tests out of user settings.

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        using (var form = new Form { KeyPreview = true, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-32000, -32000) })
        using (var canvas = new Canvas { Size = new Size(200, 150) })
        using (var text = new TextBox { Location = new Point(0, 160) })
        {
            form.Controls.Add(canvas); form.Controls.Add(text);
            form.KeyDown += (sender, e) =>
            {
                if ((_routingCanvas ?? canvas).Focused && e.KeyCode >= Keys.A && e.KeyCode <= Keys.Z)
                {
                    _forwarded++;
                    e.Handled = true; // GH's editor forwards letters before the canvas sees them.
                }
            };
            canvas.KeyPress += (sender, e) => { _characters++; };
            form.Shown += (sender, e) => form.BeginInvoke(new Action(() =>
            {
                try
                {
                    canvas.Focus();
                    Check(canvas.Focused, "Canvas could not acquire keyboard focus");
                    Run("native host preprocessing lets Escape cancel then exit drawing", () =>
                    {
                        using (var host = new HostCanvas { Size = new Size(100, 100) })
                        using (var cancel = new Button { Text = "Cancel" })
                        {
                            form.Controls.Add(host); form.Controls.Add(cancel); form.CancelButton = cancel;
                            int native = 0, layers = 0;
                            cancel.Click += (s, args) => native++;
                            using (var registration = CanvasDrawingShortcut.Register(host))
                            {
                                registration.Command = key => { if (key != Keys.Escape || layers == 2) return false; layers++; return true; };
                                host.Focus(); Check(host.Focused, "Host canvas cannot focus");
                                using (var menu = new ContextMenuStrip())
                                {
                                    menu.Items.Add("Tool"); AnnotationMenuKeys.Configure(menu);
                                    menu.Show(host, new Point(10, 10)); Application.DoEvents();
                                    HostKey(host, Keys.Escape); HostKey(host, Keys.Escape, up: true);
                                    Check(layers == 0, "Menu Escape cancelled drawing");
                                    menu.Close();
                                }
                                host.Focus(); native = 0;
                                HostKey(host, Keys.Escape); HostKey(host, Keys.Escape, repeat: true); HostKey(host, Keys.Escape, up: true);
                                Check(layers == 1 && native == 0, "Escape never reached draft cancellation or consumed two layers");
                                HostKey(host, Keys.Escape); HostKey(host, Keys.Escape, up: true);
                                Check(layers == 2 && native == 0, "Second Escape could not exit drawing");
                                HostKey(host, Keys.Escape); HostKey(host, Keys.Escape, up: true);
                                Check(native == 1, "Idle Escape did not return to native dialog handling");
                            }
                            form.CancelButton = null;
                            form.Controls.Remove(host); form.Controls.Remove(cancel);
                        }
                        canvas.Focus();
                    });
                    Run("production controller gate owns hooks, DD, rapid Escape, style keys and focus", () =>
                    {
                        using (var drawing = new DrawingCanvas { Size = new Size(200,150) })
                        {
                            bool enabled = false;
                            form.Controls.Add(drawing); drawing.BringToFront();
                            _routingCanvas = drawing;
                            drawing.KeyPress += (s, args) => _characters++;
                            var controller = CanvasAnnotationController.Attach(drawing, () => enabled);
                            var session = controller.Session;
                            try
                            {
                                drawing.Focus(); Check(drawing.Focused, "GH canvas cannot focus");
                                Check(CanvasDrawingShortcut.RegistrationCount(drawing)==0, "gate-off hook/filter installed");
                                foreach (var key in new[]{Keys.R,Keys.O,Keys.A,Keys.L,Keys.C,Keys.P,Keys.T,Keys.V,Keys.D,Keys.D}) Tap(drawing,key);
                                Check(!session.Activation.Open && _forwarded==10,"ungated letters or D intercepted (forwarded "+_forwarded+" of 10, canvas focused: "+drawing.Focused+")");
                                enabled=true; controller.RefreshGate();
                                Check(CanvasDrawingShortcut.RegistrationCount(drawing)==1,"gate-on hook/filter missing or duplicated");
                                controller.RefreshGate(); Check(CanvasDrawingShortcut.RegistrationCount(drawing)==1,"refresh duplicated registration");
                                _forwarded=_characters=0;
                                Tap(drawing,Keys.R); Check(_forwarded==1 && !session.HasTool,"closed strip intercepted tool letter");
                                _forwarded=_characters=0;
                                Down(drawing,Keys.D); Down(drawing,Keys.D,true); Up(drawing,Keys.D); Application.DoEvents();
                                Check(!session.Activation.Open && _forwarded==0,"bare/held D leaked or opened strip");
                                Tap(drawing,Keys.D); Check(session.Activation.Open && session.DrawMode==2,"DD did not start Rectangle");
                                Down(drawing,Keys.R); Down(drawing,Keys.R,true); Up(drawing,Keys.R); Application.DoEvents();
                                Check(session.Locked && _forwarded==0 && _characters==0,"tool repeat/leak");
                                Tap(drawing,Keys.R); Check(!session.Locked,"fresh press did not unlock");
                                foreach(var entry in new[]{(Keys.O,6),(Keys.C,7),(Keys.A,8),(Keys.L,0),(Keys.P,4),(Keys.T,5),(Keys.V,-1)})
                                { Tap(drawing,entry.Item1); Check(session.DrawMode==entry.Item2,"production tool key map wrong: "+entry.Item1); }
                                Check(session.DrawMode==-1,"tools did not route");
                                Tap(drawing,Keys.Escape); Check(!session.Activation.Open,"Escape in Select did not close strip");
                                Tap(drawing,Keys.D); Tap(drawing,Keys.D); Check(session.DrawMode==5,"DD forgot last tool");
                                // Two fresh HWND presses with no delay must leave Text then close the strip.
                                // Queue the Rhino delivery of this same press before HWND dispatch.
                                typeof(CanvasAnnotationController).GetMethod("RhinoEscape",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)
                                    .Invoke(controller,new object[]{null,EventArgs.Empty});
                                HostKey(drawing,Keys.Escape); HostKey(drawing,Keys.Escape,up:true); Application.DoEvents();
                                Check(session.DrawMode==-1 && session.Activation.Open,"first Escape did not select");
                                HostKey(drawing,Keys.Escape); HostKey(drawing,Keys.Escape,up:true);
                                Check(!session.Activation.Open,"rapid second Escape was swallowed");
                                Tap(drawing,Keys.D); Tap(drawing,Keys.D);
                                Tap(drawing,Keys.D1); Check(session.TextPen.TextColorOverride.HasValue,"production style key did not run");
                                drawing.BeginFileDrag(); _forwarded=0;
                                Tap(drawing,Keys.C); Tap(drawing,Keys.D); Tap(drawing,Keys.D);
                                Check(session.DrawMode==5 && _forwarded==3,"file drag keys intercepted"); drawing.EndFileDrag();
                                text.Focus(); Tap(text,Keys.O); Check(session.DrawMode==5,"text focus changed tool"); drawing.Focus();
                                // Missed notification: key must reach GH while the hook remains attached
                                // until the deferred refresh, even on the direct HWND path.
                                enabled=false; _forwarded=0;
                                HostKey(drawing,Keys.D);
                                Check(_forwarded==1 && CanvasDrawingShortcut.RegistrationCount(drawing)==1,"stale gate swallowed key or detached within WndProc");
                                HostKey(drawing,Keys.D,up:true); Application.DoEvents();
                                Check(CanvasDrawingShortcut.RegistrationCount(drawing)==0 && !session.Activation.Open,"gate-off hook/filter or strip retained");
                                _forwarded=0; Tap(drawing,Keys.R); Tap(drawing,Keys.D);
                                Check(_forwarded==2,"disabled gate intercepted letters/D");
                            }
                            finally
                            {
                                controller.Dispose();
                                Check(CanvasDrawingShortcut.RegistrationCount(drawing)==0,"dispose retained hook/filter");
                                _routingCanvas=null; form.Controls.Remove(drawing); canvas.Focus();
                            }
                        }
                    });
                    using (var a = CanvasDrawingShortcut.Register(canvas))
                    using (var b = CanvasDrawingShortcut.Register(canvas))
                    {
                        Run("idle mouse motion bypasses the drawing command router", () =>
                        {
                            int deliveries = 0;
                            a.Mouse = (msg, args, after) => deliveries++;
                            try
                            {
                                SendMessage(canvas.Handle, 0x200, IntPtr.Zero, IntPtr.Zero);
                                Check(deliveries == 0, "mouse movement delivered duplicate drawing callbacks");
                                SendMessage(canvas.Handle, 0x20a, IntPtr.Zero, IntPtr.Zero);
                                Check(deliveries == 1, "wheel interruption should reach the router once");
                            }
                            finally { a.Mouse = null; }
                        });
                        Run("inline editor bypasses hostile KeyPreview and menus while letters and editing stay native", () =>
                        {
                            int previews = 0, native = 0, commands = 0;
                            using (var editor = new TextEditorControl { Location = new Point(0, 40), Size = new Size(190, 80) })
                            using (var menu = new MenuStrip())
                            {
                                foreach (var shortcut in new[]{Keys.Delete,Keys.Control|Keys.A,Keys.Control|Keys.Z,
                                    Keys.Control|Keys.C,Keys.Control|Keys.V,Keys.Control|Keys.X,Keys.Control|Keys.T})
                                {
                                    var item = new ToolStripMenuItem("Native " + shortcut)
                                    {
                                        ShortcutKeys = shortcut
                                    };
                                    item.Click += (s, args) => native++;
                                    menu.Items.Add(item);
                                }
                                form.Controls.Add(menu); form.MainMenuStrip = menu; form.Controls.Add(editor); editor.BringToFront();
                                KeyEventHandler hostile = (s, args) => { if (editor.Focused) { previews++; args.Handled = true; } };
                                form.KeyDown += hostile;
                                a.Command = key => { commands++; return true; };
                                var state = new byte[256]; GetKeyboardState(state);
                                try
                                {
                                    editor.Focus(); Check(editor.Focused, "editor cannot focus");
                                    foreach (var key in new[] { Keys.T, Keys.D, Keys.D, Keys.L }) Tap(editor, key);
                                    Check(editor.Text == "tddl" && previews == 0 && native == 0 &&
                                         commands == 0, "editor letters reached parent/menu/commands: " + editor.Text);
                                    var modified = (byte[])state.Clone(); modified[(int)Keys.ControlKey] = 0x80; SetKeyboardState(modified);
                                    Tap(editor, Keys.A); Check(editor.SelectionLength == 4, "Ctrl+A not native");
                                    SetKeyboardState(state); Tap(editor, Keys.Delete); Check(editor.Text == "", "Delete not native");
                                    SetKeyboardState(modified); Tap(editor, Keys.Z); SetKeyboardState(state);
                                    Check(editor.Text == "tddl" && previews == 0 && native == 0, "local undo routed to parent");
                                    editor.SelectionStart = editor.TextLength;
                                    editor.SelectionLength = 0;
                                    Tap(editor, Keys.Back);
                                    Check(editor.Text == "tdd", "Backspace not native");
                                    Tap(editor, Keys.Enter); Tap(editor, Keys.T); Check(editor.Text.Replace("\r\n", "\n") == "tdd\nt", "Enter not newline");
                                }
                                finally
                                {
                                    SetKeyboardState(state);
                                    a.Command = null;
                                    form.KeyDown -= hostile;
                                    form.MainMenuStrip = null;
                                    form.Controls.Remove(menu);
                                    form.Controls.Remove(editor);
                                    canvas.Focus();
                                }
                            }
                        }, a);
                    }
                    Run("production Escape resolves one level in both Rhino/HWND orders, including rapid presses and flyouts", () =>
                    {
                        WithController(form, (drawing, controller) =>
                        {
                            var session = controller.Session;
                            foreach (bool rhinoFirst in new[] { false, true })
                            {
                                ResetEscapePair(controller);
                                session.SetTool(0);
                                session.Draft.Down(0, new Rhino.Geometry.Point3d(10,10,0), Point.Empty, 1, false, 1);
                                EscapePair(drawing, controller, rhinoFirst);
                                Check(!session.Draft.Active && session.DrawMode == 0 && session.Activation.Open, "paired Escape dropped two levels");
                                HostKey(drawing, Keys.Escape); HostKey(drawing, Keys.Escape, up:true);
                                Check(!session.HasTool && session.Activation.Open, "rapid next press did not Select");
                                HostKey(drawing, Keys.Escape); HostKey(drawing, Keys.Escape, up:true);
                                Check(!session.Activation.Open, "rapid third press did not close strip");
                                session.Activation.Route(Keys.D, true, 1000, 500, session.ToolKey, session.SetTool);
                                session.Activation.Route(Keys.D, true, 1100, 500, session.ToolKey, session.SetTool);
                                session.SetTool(0);
                                session.Draft.Down(0, new Rhino.Geometry.Point3d(10,10,0), Point.Empty, 1, false, 1);
                                controller.SyncBar();
                                controller.Bar.Activate(controller.Bar.Items.Single(i => i.Part == StyleBar.Part.Stroke));
                                Check(controller.Bar.FlyoutOpen, "flyout did not open");
                                ResetEscapePair(controller);
                                EscapePair(drawing, controller, rhinoFirst);
                                Check(!controller.Bar.FlyoutOpen && session.Draft.Active && session.HasTool, "flyout Escape ended draft");
                                Tap(drawing, Keys.Escape);
                                Check(!session.Draft.Active && session.HasTool, "next flyout Escape did not drop only point");
                            }
                        });
                    });
                    Run("inline editor follows the anchor and font after resizing from every text corner", () =>
                    {
                        WithController(form, (drawing, controller) =>
                        {
                            for(int corner=0;corner<4;corner++)
                            {
                                var shape=new TextShape { Text="Resized text",BoxWidth=180,Anchor=new Rhino.Geometry.Point3d(120,100,0) };
                                var fixedPoint=shape.EditHandles[(corner+2)%4]; var moving=shape.EditHandles[corner];
                                shape.MovePoint(corner,new Rhino.Geometry.Point3d(fixedPoint.X+1.5*(moving.X-fixedPoint.X),fixedPoint.Y+1.5*(moving.Y-fixedPoint.Y),0));
                                controller.BeginText(controller.Session,shape,true);
                                var editor=drawing.Controls.OfType<TextEditorControl>().Single(); var layout=shape.Layout;
                                var origin=drawing.Viewport.ProjectPoint(new PointF(layout.Bounds.Left+layout.Padding,layout.Bounds.Top+layout.Padding));
                                Check(editor.Left==(int)Math.Round(origin.X) && editor.Top==(int)Math.Round(origin.Y),"editor ignored resized anchor");
                                Check(Math.Abs(editor.Font.Size-TextLayoutService.Em(shape)*drawing.Viewport.Zoom)<.01,"editor ignored resized font");
                                controller.EndEditing(false);
                            }
                        });
                    });
                    Run("a clouded text being edited previews the cloud it commits", () =>
                    {
                        WithController(form, (drawing, controller) =>
                        {
                            drawing.Viewport.Zoom=2;
                            var shape=new TextShape { Text="Hello world Hello world Hello world",BoxWidth=80,CloudSize=48,StrokeVisible=true };
                            controller.BeginText(controller.Session,shape,true);
                            using(var bitmap=new Bitmap(400,400)) using(var g=Graphics.FromImage(bitmap)) controller.PaintEditorFrame(g);
                            using(var preview=AnnotationGeometry.Boundary((PolylineShape)Field(controller,"_frameSample")))
                            using(var committed=AnnotationGeometry.Boundary(shape))
                                Check(preview.PointCount==committed.PointCount,"preview "+preview.PointCount+" points, committed "+committed.PointCount);
                            controller.EndEditing(false);
                        });
                    });
                    Run("production text Escape shares all three routes and follows lock; existing edits select", () =>
                    {
                        WithController(form, (drawing, controller) =>
                        {
                            var session = controller.Session;
                            foreach (bool locked in new[] { false, true })
                            foreach (string route in new[] { "editor", "canvas", "rhino" })
                            foreach (bool isNew in new[] { true, false })
                            {
                                if (session.Locked != locked) session.ToggleLock();
                                session.SetTool(5); ResetEscapePair(controller);
                                controller.BeginText(session, new TextShape(), true);
                                var editor = drawing.Controls.OfType<TextEditorControl>().Single();
                                editor.Text = "Keep this buffer";
                                var edit = (TextEditSession)Field(controller, "_text");
                                if (!isNew)
                                {
                                    // Exercise existing-edit completion without GH_Document's native Rhino dependency.
                                    // An already-ended transaction cannot mutate a document; the controller must still select.
                                    edit = new TextEditSession(session, null, new TextShape(), false); edit.Abort();
                                    SetField(controller, "_text", edit);
                                }
                                if (route == "editor") Tap(editor, Keys.Escape);
                                else if (route == "canvas")
                                {
                                    typeof(CanvasAnnotationController).GetMethod("Command", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
                                        null, new[] { typeof(Keys), typeof(bool) }, null).Invoke(controller, new object[] { Keys.Escape, true });
                                }
                                else RhinoEscape(controller);
                                Check(edit.Ended && edit.Buffer == "Keep this buffer", "text route lost buffer: " + route);
                                Check(!drawing.Controls.OfType<TextEditorControl>().Any(), "editor remained: " + route);
                                Check(session.DrawMode == (isNew && locked ? 5 : -1), "text completion ignored lock/existing: " + route);
                                // The duplicate Rhino delivery after an HWND/editor completion must not leave Text/close the strip.
                                if (route != "rhino") RhinoEscape(controller);
                                else { HostKey(drawing, Keys.Escape); HostKey(drawing, Keys.Escape, up:true); }
                                Check(session.DrawMode == (isNew && locked ? 5 : -1) && session.Activation.Open, "paired text Escape consumed another level");
                                Tap(drawing, Keys.Escape);
                                Check(isNew && locked ? !session.HasTool && session.Activation.Open : !session.Activation.Open, "rapid text Escape swallowed");
                                OpenStrip(session);
                            }
                            // An editor flyout is its own level in either processing order.
                            foreach (bool rhinoFirst in new[] { false, true })
                            {
                                session.SetTool(5); controller.BeginText(session, new TextShape(), true);
                                var editor = drawing.Controls.OfType<TextEditorControl>().Single(); editor.Text = "still editing";
                                controller.SyncBar(); controller.Bar.Activate(controller.Bar.Items.Single(i => i.Part == StyleBar.Part.Stroke));
                                ResetEscapePair(controller);
                                if (rhinoFirst) RhinoEscape(controller);
                                Tap(editor, Keys.Escape);
                                if (!rhinoFirst) RhinoEscape(controller);
                                Check(!controller.Bar.FlyoutOpen && drawing.Controls.OfType<TextEditorControl>().Any(), "flyout text Escape committed");
                                Tap(editor, Keys.Escape);
                                Check(!drawing.Controls.OfType<TextEditorControl>().Any(), "next editor Escape failed");
                            }
                        });
                    });
                    Run("draft Ctrl+Z owns down/char/up before GH undo, exact modifiers only, no-draft fallthrough", () =>
                    {
                        WithController(form, (drawing, controller) =>
                        {
                            using (var menu = new MenuStrip())
                            {
                                int undo = 0, keyUps = 0;
                                var item = new ToolStripMenuItem("GH undo") { ShortcutKeys = Keys.Control | Keys.Z };
                                item.Click += (s,args) => undo++; menu.Items.Add(item);
                                form.Controls.Add(menu); form.MainMenuStrip = menu;
                                drawing.KeyUp += (s,args) => { if (args.KeyCode == Keys.Z) keyUps++; };
                                byte[] state = new byte[256]; GetKeyboardState(state);
                                try
                                {
                                    var ctrl = (byte[])state.Clone(); ctrl[(int)Keys.ControlKey] = 0x80;
                                    var session = controller.Session; session.SetTool(0); drawing.Focus();
                                    foreach (int x in new[] { 10, 50, 90 }) session.Draft.Down(0,new Rhino.Geometry.Point3d(x,10,0),new Point(x,10),1,false,1);
                                    SetKeyboardState(ctrl); _forwarded = _characters = 0;
                                    Down(drawing,Keys.Z); Down(drawing,Keys.Z,true); Up(drawing,Keys.Z); Application.DoEvents();
                                    Check(session.Draft.Points.Count == 2 && undo == 0 && _forwarded == 0 && _characters == 0 && keyUps == 0, "Ctrl+Z leaked or removed multiple points");
                                    HostKey(drawing,Keys.Z); HostKey(drawing,Keys.Z,repeat:true); HostKey(drawing,Keys.Z,up:true);
                                    Check(session.Draft.Points.Count == 1 && undo == 0 && _forwarded == 0 && keyUps == 0, "native preprocessing let GH undo win draft Ctrl+Z");
                                    var shiftCtrl = (byte[])ctrl.Clone(); shiftCtrl[(int)Keys.ShiftKey] = 0x80;
                                    SetKeyboardState(shiftCtrl); Tap(drawing,Keys.Z);
                                    Check(session.Draft.Points.Count == 1 && _forwarded == 1, "Ctrl+Shift+Z claimed draft");
                                    SetKeyboardState(ctrl); Tap(drawing,Keys.Z);
                                    Check(!session.Draft.Active && undo == 0, "last draft point undid document");
                                    Tap(drawing,Keys.Z); Check(undo == 1, "no-draft Ctrl+Z failed to reach GH menu");
                                    SetKeyboardState(state);
                                    session.Draft.Down(0,new Rhino.Geometry.Point3d(10,10,0),Point.Empty,1,false,1);
                                    Tap(drawing,Keys.Back); Check(!session.Draft.Active && session.HasTool, "Backspace did not own point");
                                }
                                finally { SetKeyboardState(state); form.MainMenuStrip = null; form.Controls.Remove(menu); }
                            }
                        });
                    });
                    Run("handled right release suppresses its GH context-menu request once", () =>
                    {
                        WithController(form, (drawing, controller) =>
                        {
                            SendMessage(drawing.Handle,0x7b,drawing.Handle,new IntPtr(-1));
                            Check(drawing.ContextRequests==1,"normal GH context menu was swallowed");
                            controller.SuppressContextMenu();
                            SendMessage(drawing.Handle,0x7b,drawing.Handle,new IntPtr(-1));
                            Check(drawing.ContextRequests==1,"handled release also opened GH menu");
                            SendMessage(drawing.Handle,0x7b,drawing.Handle,new IntPtr(-1));
                            Check(drawing.ContextRequests==2,"later native menu was swallowed");
                        });
                    });
                    Run("a suppressed right release swallows its own menu request and leaves no stale flag", () =>
                    {
                        WithController(form, (drawing, controller) =>
                        {
                            int before=drawing.ContextRequests;
                            controller.SuppressContextMenu(); // armed by the right press that captured a draft
                            // Real order: WM_CONTEXTMENU is generated while WM_RBUTTONUP is processed.
                            SendMessage(drawing.Handle,0x205,IntPtr.Zero,new IntPtr((20<<16)|20));
                            SendMessage(drawing.Handle,0x7b,drawing.Handle,new IntPtr(-1)); // e.g. Shift+F10 afterwards
                            Check(drawing.ContextRequests==before+1,"stale suppression swallowed a later keyboard menu request (requests: "+(drawing.ContextRequests-before)+")");
                            controller.SuppressContextMenu(); // a right gesture that is interrupted, never released here
                            SendMessage(drawing.Handle,0x1f,IntPtr.Zero,IntPtr.Zero); // WM_CANCELMODE
                            SendMessage(drawing.Handle,0x7b,drawing.Handle,new IntPtr(-1));
                            Check(drawing.ContextRequests==before+2,"interrupted right gesture left suppression armed");
                        });
                    });
                    Run("text Escape commits once after flyout dismissal and retains the buffer",()=>
                    {
                        using(var editor=new TextEditorControl { Text="Keep my edit",Size=new Size(200,80) })
                        {
                            int commits=0; bool flyout=true;
                            editor.Dismiss=()=> { bool wasOpen=flyout; flyout=false; return wasOpen; };
                            editor.EscapeCommit=()=> { commits++; Check(editor.Text=="Keep my edit","Escape changed buffer"); };
                            form.Controls.Add(editor); editor.Focus();
                            Tap(editor,Keys.Escape); Check(commits==0,"flyout dismissal committed text");
                            Down(editor,Keys.Escape); Down(editor,Keys.Escape,true); Up(editor,Keys.Escape); Application.DoEvents();
                            Check(commits==1,"Escape did not commit exactly once");
                            form.Controls.Remove(editor); canvas.Focus();
                        }
                    });
                    Run("peers never format or group during a multipoint pause, and work again after Escape", () =>
                    {
                        EachPeer(form, (drawing, controller, peer, key, tap) =>
                        {
                            var session = controller.Session;
                            tap(key); tap(key); Check(peer.Runs == 1, "idle double tap did not run");
                            tap(key); peer.Pending = true;
                            tap(Keys.D); tap(Keys.D);
                            Check(session.HasTool && !peer.Armed && !(peer.AsksDrawing && peer.Pending), "starting to draw left a peer gesture waiting");
                            session.SetTool(0);
                            foreach (int x in new[] { 10, 50, 90 })
                            {
                                session.Draft.Down(0, new Rhino.Geometry.Point3d(x,10,0), new Point(x,10), 1, false, 1);
                                Check(drawing.ActiveInteraction == null && ShortcutPeer.Drawing(drawing), "pause between points not reported");
                                tap(key); tap(key); tap(key);
                                Check(peer.Runs == 1, "double tap ran between points");
                            }
                            Check(session.Draft.Points.Count == 3, "peer keys changed the draft");
                            tap(key); tap(Keys.Back); tap(key);
                            Check(session.Draft.Points.Count == 2 && peer.Runs == 1, "removing a point let a double tap through");
                            tap(Keys.Escape); Check(!session.Draft.Active && ShortcutPeer.Drawing(drawing), "armed tool not reported");
                            tap(key); tap(key); Check(peer.Runs == 1, "double tap ran with a tool armed");
                            tap(Keys.Escape); Check(!ShortcutPeer.Drawing(drawing), "Select still reported as drawing");
                            tap(key); Check(peer.Runs == 1, "a tap made while drawing counted after it ended");
                            tap(key); Check(peer.Runs == 2, "fresh double tap did not run after drawing");
                        });
                    });
                    Run("a peer tap made while drawing does not count after an Escape only Rhino delivers", () =>
                    {
                        EachPeer(form, (drawing, controller, peer, key, tap) =>
                        {
                            foreach (bool held in new[] { false, true })
                            {
                                int runs = peer.Runs; controller.Session.SetTool(0); ResetEscapePair(controller);
                                if (held) HostKey(drawing, key); else tap(key);
                                RhinoEscape(controller); Check(!controller.Session.HasTool, "Rhino Escape did not leave the tool");
                                if (held) HostKey(drawing, key, up:true);
                                tap(key); Check(peer.Runs == runs, "one fresh tap ran the command (held: " + held + ")");
                                tap(key); Check(peer.Runs == runs + 1, "fresh double tap did not run (held: " + held + ")");
                            }
                        });
                    });
                    Run("a peer key held from drawing affects neither a newer gesture nor the next fresh taps", () =>
                    {
                        EachPeer(form, (drawing, controller, peer, key, tap) =>
                        {
                            void Fresh(string after)
                            {
                                int runs = peer.Runs;
                                tap(key); Check(peer.Runs == runs, "one tap ran the command after " + after);
                                tap(key); Check(peer.Runs == runs + 1, "fresh double tap failed after " + after);
                            }
                            void Hold() { controller.Session.SetTool(0); ResetEscapePair(controller); HostKey(drawing, key); }
                            Hold(); text.Focus(); HostKey(text, key, up:true); drawing.Focus();
                            RhinoEscape(controller); Fresh("a release in another control");
                            Hold(); drawing.Recreate(); drawing.Focus();
                            RhinoEscape(controller); Fresh("a release lost with the canvas handle");
                            Hold(); SendMessage(drawing.Handle, 0x104, new IntPtr((int)Keys.Menu), new IntPtr(1));
                            SendMessage(drawing.Handle, 0x105, new IntPtr((int)key), new IntPtr(1));
                            RhinoEscape(controller); Fresh("a release while Alt is down");
                            Hold(); RhinoEscape(controller); tap(Keys.H); peer.Pending = true;
                            HostKey(drawing, key, up:true); Check(peer.Pending, "a late release cancelled a newer gesture");
                            Hold(); _peerGate = false; controller.RefreshGate();
                            HostKey(drawing, key, up:true); Fresh("the gate closed with the key held");
                            _peerGate = true; controller.RefreshGate();
                            Hold(); controller.Dispose();
                            HostKey(drawing, key, up:true); Fresh("disposal with the key held");
                        });
                    });
                    Run("a peer key held while drawing ends does not start its command", () =>
                    {
                        EachPeer(form, (drawing, controller, peer, key, tap) =>
                        {
                            controller.Session.SetTool(0);
                            HostKey(drawing, key); HostKey(drawing, key, repeat:true);
                            tap(Keys.Escape); Check(!controller.Session.HasTool, "Escape did not leave the tool");
                            HostKey(drawing, key, repeat:true); HostKey(drawing, key, repeat:true); HostKey(drawing, key, up:true);
                            Check(peer.Runs == 0 && !peer.Armed, "held key armed or ran after drawing");
                            tap(key); tap(key); Check(peer.Runs == 1, "fresh double tap did not run");
                        });
                    });
                    Run("text editing is reported until it ends and never leaves a peer gesture waiting", () =>
                    {
                        EachPeer(form, (drawing, controller, peer, key, tap) =>
                        {
                            controller.Session.SetTool(5);
                            controller.BeginText(controller.Session, new TextShape(), true);
                            var editor = drawing.Controls.OfType<TextEditorControl>().Single();
                            Tap(editor, key); Tap(editor, key);
                            Check(ShortcutPeer.Drawing(drawing) && editor.TextLength == 2 && peer.Runs == 0 && !peer.Armed, "typing reached a peer");
                            controller.EndEditing(false); drawing.Focus();
                            Check(ShortcutPeer.Drawing(drawing), "armed Text tool not reported");
                            tap(key); tap(key); Check(peer.Runs == 0, "double tap ran with Text armed");
                            tap(Keys.Escape); tap(key); tap(key);
                            Check(!ShortcutPeer.Drawing(drawing) && peer.Runs == 1, "double tap did not run after text");
                        });
                    });
                    Run("the drawing answer ends with the gate and controller, and survives a new canvas handle", () =>
                    {
                        EachPeer(form, (drawing, controller, peer, key, tap) =>
                        {
                            controller.Session.SetTool(0);
                            drawing.Recreate(); drawing.Focus();
                            Check(ShortcutPeer.Drawing(drawing), "new handle lost the drawing answer");
                            tap(key); tap(key); Check(peer.Runs == 0, "double tap ran on the new handle");
                            tap(key); _peerGate = false;
                            Check(!ShortcutPeer.Drawing(drawing), "a gate closed without a notification still reported drawing");
                            controller.RefreshGate();
                            Check(!ShortcutPeer.Drawing(drawing), "closed gate still reported drawing");
                            tap(key); Check(peer.Runs == 0, "a tap made while drawing counted after the gate closed");
                            tap(key); Check(peer.Runs == 1, "peer lost its keys when the gate closed");
                            _peerGate = true; controller.RefreshGate(); controller.Session.SetTool(0);
                            Check(ShortcutPeer.Drawing(drawing), "reopened gate not reported");
                            tap(key); controller.Dispose();
                            Check(!ShortcutPeer.Drawing(drawing), "disposed controller still reported drawing");
                            tap(key); Check(peer.Runs == 1, "a tap made while drawing counted after disposal");
                            tap(key); Check(peer.Runs == 2, "peer lost its keys when drawing was disposed");
                        });
                        EachPeer(form, (drawing, controller, peer, key, tap) =>
                        {
                            controller.Session.SetTool(0); peer.Dispose();
                            Check(ShortcutPeer.Drawing(drawing), "removing the peer removed drawing");
                            tap(Keys.Escape); Check(!controller.Session.HasTool, "removing the peer removed drawing keys");
                        });
                    });
                    Run("last owner removal restores form preview", () =>
                    {
                        Tap(canvas, Keys.D); Check(_forwarded == 1, "Hook remained after removal");
                    });
                }
                catch (Exception error) { _failures++; Console.WriteLine("FAIL: harness: " + error); }
                finally { form.Close(); }
            }));
            Application.Run(form);
        }
        return Finish();
    }
    private static int Finish()
    {
        Console.WriteLine(_failures + " failure(s)");
        return _failures == 0 ? 0 : 1;
    }
    private static readonly System.Reflection.BindingFlags Private = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
    private static object Field(object target, string name) => target.GetType().GetField(name, Private).GetValue(target);
    private static void SetField(object target, string name, object value) => target.GetType().GetField(name, Private).SetValue(target, value);
    private static void ResetEscapePair(CanvasAnnotationController controller)
    {
        SetField(controller, "_lastEscapeTick", Environment.TickCount - 10000);
        SetField(controller, "_rhinoEscapeAwaitingHwnd", false);
    }
    private static void RhinoEscape(CanvasAnnotationController controller)
    {
        typeof(CanvasAnnotationController).GetMethod("RhinoEscape", Private).Invoke(controller, new object[] { null, EventArgs.Empty });
        Application.DoEvents();
    }
    private static void EscapePair(Control drawing, CanvasAnnotationController controller, bool rhinoFirst)
    {
        if (rhinoFirst) RhinoEscape(controller);
        HostKey(drawing, Keys.Escape); HostKey(drawing, Keys.Escape, up:true);
        if (!rhinoFirst) RhinoEscape(controller);
    }
    private static void OpenStrip(DrawingSession session)
    {
        if (session.Activation.Open) return;
        session.Activation.Route(Keys.D, true, 1000, 500, session.ToolKey, session.SetTool);
        session.Activation.Route(Keys.D, true, 1100, 500, session.ToolKey, session.SetTool);
    }
    private static bool _peerGate;
    // Both attachment orders, peers with and without the drawing query, and both the filtered
    // message loop and Rhino's native pump (which skips message filters). They share a canvas:
    // creating a GH_Canvas takes a second and 256 MB.
    private static void EachPeer(Form form, Action<DrawingCanvas, CanvasAnnotationController, ShortcutPeer, Keys, Action<Keys>> action)
    {
        using (var drawing = new DrawingCanvas { Size = new Size(600,350) })
        {
            form.Controls.Add(drawing); drawing.BringToFront(); _routingCanvas = drawing;
            try
            {
                foreach (bool peerFirst in new[] { false, true })
                foreach (bool asks in new[] { true, false })
                foreach (bool filtered in new[] { true, false })
                foreach (var key in new[] { Keys.F, Keys.G })
                {
                    _peerGate = !peerFirst;
                    var controller = CanvasAnnotationController.Attach(drawing, () => _peerGate);
                    using (var peer = new ShortcutPeer(drawing, key, asks))
                    try
                    {
                        _peerGate = true; controller.RefreshGate(); drawing.Focus();
                        action(drawing, controller, peer, key, k =>
                        {
                            if (filtered) Tap(drawing, k); else { HostKey(drawing, k); HostKey(drawing, k, up:true); }
                        });
                    }
                    catch (Exception error)
                    {
                        throw new Exception(error.Message + " [" + key + (asks ? ", asks" : ", never asks") + (peerFirst ? ", peer first" : ", drawing first")
                            + (filtered ? ", message loop" : ", native pump") + ", focused: " + drawing.Focused + "]");
                    }
                    finally { controller.Dispose(); }
                }
            }
            finally { _routingCanvas = null; form.Controls.Remove(drawing); }
        }
    }
    private static void WithController(Form form, Action<DrawingCanvas, CanvasAnnotationController> action)
    {
        using (var drawing = new DrawingCanvas { Size = new Size(600,350) })
        {
            form.Controls.Add(drawing); drawing.BringToFront(); _routingCanvas = drawing;
            drawing.KeyPress += (s,args) => _characters++;
            var controller = CanvasAnnotationController.Attach(drawing, () => true);
            try { drawing.Focus(); OpenStrip(controller.Session); action(drawing, controller); }
            finally { controller.Dispose(); _routingCanvas = null; form.Controls.Remove(drawing); }
        }
    }
}
