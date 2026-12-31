using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace hopperdraw
{
    // One hook per canvas, owned by the annotation session. The canvas HWND
    // receives the message before WinForms invokes the editor's KeyPreview handler.
    internal sealed class CanvasDrawingShortcut : NativeWindow, IMessageFilter
    {
        private const int KeyDownMessage = 0x100;
        private const int KeyUpMessage = 0x101;
        private const int CharacterMessage = 0x102;
        private const int SystemKeyDownMessage = 0x104;
        private const int SystemKeyUpMessage = 0x105;
        private const int SystemCharacterMessage = 0x106;
        // Peers on this canvas cannot otherwise see commands consumed by the
        // message filter. Mark claims separately from ordinary key observations.
        private const int ClaimedKeyDown = 0x10000 | KeyDownMessage;
        private static readonly int DrawingActive = Environment.OSVersion.Platform == PlatformID.Win32NT
            ? RegisterWindowMessage("Hopper.Grasshopper.CanvasShortcut.DrawingActive.v1") : 0;
        private static readonly int KeyObserved = Environment.OSVersion.Platform == PlatformID.Win32NT
            ? RegisterWindowMessage("Hopper.Grasshopper.CanvasShortcut.KeyObserved.v1") : 0;
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int RegisterWindowMessage(string name);
        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
        internal static void NotifyClaim(Control canvas, Keys key)
        {
            if (KeyObserved != 0 && canvas.IsHandleCreated && canvas.Focused)
                SendMessage(canvas.Handle, KeyObserved, new IntPtr((int)key),
                    new IntPtr(ClaimedKeyDown));
        }

        private const int KillFocusMessage = 0x8;
        private static readonly Dictionary<Control, CanvasDrawingShortcut> Hooks = new Dictionary<Control, CanvasDrawingShortcut>();
        // Each entry owns exactly one HWND hook and one Application message filter.
        internal static int RegistrationCount(Control canvas) => Hooks.TryGetValue(canvas, out var hook) ? hook._owners.Count : 0;
        [DllImport("user32.dll")] private static extern bool TranslateMessage(ref Message message);

        [StructLayout(LayoutKind.Sequential)]
        private struct GuiThreadInfo
        {
            internal int Size, Flags;
            internal IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
            internal System.Drawing.Rectangle CaretRect;
        }
        [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
        internal static bool MenuActive
        {
            get { var info = new GuiThreadInfo { Size = Marshal.SizeOf(typeof(GuiThreadInfo)) }; return AnnotationMenuKeys.Active || GetGUIThreadInfo(0, ref info) && (info.Flags & 0x1c) != 0; }
        }
        private readonly Control _canvas;
        private readonly List<Registration> _owners = new List<Registration>();
        private readonly Dictionary<int, int> _ownedCharacters = new Dictionary<int, int>();

        internal sealed class Registration : IDisposable
        {
            private CanvasDrawingShortcut _hook;
            internal Action<int, MouseEventArgs, bool> Mouse;
            internal Func<Keys, bool> Command;
            internal Action Lost, InterruptGesture;
            internal Func<bool> ContextMenu, Drawing;


            internal Registration(CanvasDrawingShortcut hook)
            {
                _hook = hook;
            }


            public void Dispose()
            {
                var hook = _hook;
                _hook = null;
                hook?.Remove(this);
            }
        }

        internal static Registration Register(Control canvas)
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return null;
            if (!Hooks.TryGetValue(canvas, out var hook))
            {
                hook = new CanvasDrawingShortcut(canvas);
                Hooks.Add(canvas, hook);
            }
            var registration = new Registration(hook);
            hook._owners.Add(registration);
            return registration;
        }

        private CanvasDrawingShortcut(Control canvas)
        {
            _canvas = canvas;
            Application.AddMessageFilter(this);
            canvas.HandleCreated += HandleCreated;
            canvas.HandleDestroyed += HandleDestroyed;
            canvas.Disposed += CanvasDisposed;
            canvas.PreviewKeyDown += PreviewKeyDown;
            if (canvas.IsHandleCreated) AssignHandle(canvas.Handle);
        }

        private void HandleCreated(object sender, EventArgs args) { AssignHandle(_canvas.Handle); }
        private void HandleDestroyed(object sender, EventArgs args)
        {
            _commandsDown.Clear();
            foreach (var owner in _owners.ToArray()) owner.Lost?.Invoke();
            _ownedCharacters.Clear();
            if (Handle != IntPtr.Zero) ReleaseHandle();
        }
        private void CanvasDisposed(object sender, EventArgs args) { Detach(); }

        private void PreviewKeyDown(object sender, PreviewKeyDownEventArgs args)
        {
            // Rhino's native loop can preprocess keys without running IMessageFilters.
            // GH_Canvas inherits Control's dialog-key classification, so Escape can be
            // consumed before WndProc; Ctrl+Z can likewise reach the host's undo menu first.
            // Claim only commands our handler owns, then send them to the HWND hook
            // (which swallows the already-claimed down). No-draft undo stays native.
            bool candidate = args.KeyCode == Keys.Escape || args.KeyCode == Keys.Z && Control.ModifierKeys == Keys.Control;
            if (candidate && RouteCommand(args.KeyCode)) args.IsInputKey = true;
        }

        private void Remove(Registration registration)
        {
            _owners.Remove(registration);
            if (_owners.Count == 0) Detach();
        }

        private void Detach()
        {
            if (_peerKey != Keys.None) NotifyClaim(_canvas, _peerKey); // its release will not be seen
            Application.RemoveMessageFilter(this);
            Hooks.Remove(_canvas);
            _canvas.HandleCreated -= HandleCreated;
            _canvas.HandleDestroyed -= HandleDestroyed;
            _canvas.Disposed -= CanvasDisposed;
            _canvas.PreviewKeyDown -= PreviewKeyDown;
            _owners.Clear();
            _ownedCharacters.Clear();
            if (Handle != IntPtr.Zero) ReleaseHandle();
        }

        private readonly HashSet<Keys> _commandsDown = new HashSet<Keys>();
        private bool RouteCommand(Keys key, bool repeat = false)
        {
            if (!_canvas.Focused || MenuActive) return false;
            if (_commandsDown.Contains(key)) return true;
            if (repeat) return false;
            foreach (var owner in _owners.ToArray())
                if (owner.Command?.Invoke(key | Control.ModifierKeys) == true)
                {
                    _commandsDown.Add(key);
                    NotifyClaim(_canvas, key);
                    return true;
                }
            return false;
        }
        private bool ReleaseCommand(Keys key)
        {
            if (!_commandsDown.Remove(key)) return false;
            return true;
        }
        // Only keys that are followed by a character message: a count left behind by a key without one
        // (Delete, arrows) would swallow a later character from the same scan code.
        internal static bool TypesCharacter(Keys key) => key >= Keys.A && key <= Keys.Z || key >= Keys.D0 && key <= Keys.D9 ||
            key >= Keys.OemSemicolon && key <= Keys.Oemtilde || key >= Keys.OemOpenBrackets && key <= Keys.OemQuotes || key == Keys.OemBackslash ||
            key == Keys.Back || key == Keys.Enter || key == Keys.Escape || key == Keys.Space;
        private void OwnCommandCharacter(Keys key, IntPtr flags)
        {
            if (!TypesCharacter(key)) return;
            int scan = (int)(flags.ToInt64() & 0xff0000);
            int count = Math.Max(1, (int)(flags.ToInt64() & 0xffff));
            _ownedCharacters.TryGetValue(scan, out int pending);
            _ownedCharacters[scan] = (int)Math.Min(int.MaxValue, (long)pending + count);
        }
        private bool ReleaseCharacter(Message message)
        {
            // 0x103: a dead key (an accent on some layouts) answers with WM_DEADCHAR instead of WM_CHAR.
            if (message.Msg != CharacterMessage && message.Msg != SystemCharacterMessage && message.Msg != 0x103) return false;
            int scan = (int)(message.LParam.ToInt64() & 0xff0000);
            if (!_ownedCharacters.TryGetValue(scan, out int pending)) return false;
            int count = Math.Max(1, (int)(message.LParam.ToInt64() & 0xffff));
            if (pending <= count) _ownedCharacters.Remove(scan); else _ownedCharacters[scan] = pending - count;
            return true;
        }
        public bool PreFilterMessage(ref Message m)
        {
            if (m.HWnd != Handle) return false;
            if (ReleaseCharacter(m)) return true; // Before dialog/mnemonic preprocessing, too.
            if (m.Msg == KeyDownMessage && RouteCommand((Keys)m.WParam.ToInt32(), (m.LParam.ToInt64() & (1L << 30)) != 0))
            {
                OwnCommandCharacter((Keys)m.WParam.ToInt32(), m.LParam);
                TranslateMessage(ref m); // Filtered downs otherwise never get their WM_CHAR from the loop.
                return true;
            }
            if (m.Msg == KeyUpMessage && ReleaseCommand((Keys)m.WParam.ToInt32())) return true;
            return false;
        }
        private Keys _peerKey; // announced by a peer while drawing and not released yet
        private bool Drawing => _owners.Exists(owner => owner.Drawing?.Invoke() == true);
        private void RouteMouse(int message, IntPtr location, bool after)
        {
            // RouteMessage only needs presses, the wheel and the completed right
            // release. Mouse movement already reaches the canvas Hover handler.
            if (after ? message != 0x205 :
                message != 0x201 && message != 0x203 && message != 0x204 && message != 0x20a) return;
            int packed = unchecked((int)location.ToInt64());
            var button = message >= 0x204 && message <= 0x206 ? MouseButtons.Right :
                message >= 0x201 && message <= 0x203 ? MouseButtons.Left : Control.MouseButtons;
            var args = new MouseEventArgs(button, message == 0x203 ? 2 : 1,
                (short)(packed & 0xffff), (short)((packed >> 16) & 0xffff), 0);
            foreach (var owner in _owners.ToArray()) owner.Mouse?.Invoke(message, args, after);
        }
        protected override void WndProc(ref Message message)
        {
            if (message.Msg == DrawingActive && DrawingActive != 0)
            {
                if (Drawing) { message.Result = new IntPtr(1); return; }
            }
            if (message.Msg == KeyObserved && KeyObserved != 0)
            {
                var key = (Keys)message.WParam.ToInt32();
                if (key != Keys.D) foreach (var owner in _owners.ToArray()) owner.InterruptGesture?.Invoke();
                // Released peers that never ask DrawingActive announce a key, then count it as a
                // tap. Claiming the press keeps their FF or GG from running while drawing; claiming
                // its release drops the tap they just counted, however drawing ends afterwards.
                // Claims have their own lParam, so they cannot answer themselves.
                long kind = message.LParam.ToInt64();
                if (kind == KeyDownMessage && Drawing) { _peerKey = key; NotifyClaim(_canvas, key); }
                // Any other key's press or claim already made peers drop the tap. Same key: still held.
                else if (kind != KeyUpMessage && key != _peerKey) _peerKey = Keys.None;
                else if (kind == KeyUpMessage && key == _peerKey) { _peerKey = Keys.None; NotifyClaim(_canvas, key); }
            }
            if (message.Msg == 0x7b)
                foreach (var owner in _owners.ToArray())
                    if (owner.ContextMenu?.Invoke() == true) { message.Result = IntPtr.Zero; return; }
            RouteMouse(message.Msg, message.LParam, false);
            if (message.Msg == KillFocusMessage || message.Msg == 0x215 || message.Msg == 0x1f)
            {
                if(message.Msg==KillFocusMessage) { _commandsDown.Clear(); _peerKey = Keys.None; }
                foreach (var registration in _owners.ToArray()) registration.Lost?.Invoke();
            }
            if (message.Msg == KeyDownMessage && RouteCommand((Keys)message.WParam.ToInt32(), (message.LParam.ToInt64() & (1L << 30)) != 0)) { OwnCommandCharacter((Keys)message.WParam.ToInt32(), message.LParam); message.Result = IntPtr.Zero; return; }
            if (message.Msg == KeyUpMessage && ReleaseCommand((Keys)message.WParam.ToInt32())) { message.Result = IntPtr.Zero; return; }
            if (ReleaseCharacter(message)) { message.Result=IntPtr.Zero; return; }
            base.WndProc(ref message);
            RouteMouse(message.Msg, message.LParam, true);
            if (message.Msg == KeyDownMessage || message.Msg == KeyUpMessage || message.Msg == SystemKeyDownMessage || message.Msg == SystemKeyUpMessage)
                foreach (var registration in _owners.ToArray()) registration.Mouse?.Invoke(message.Msg, null, true);
        }
    }

}
