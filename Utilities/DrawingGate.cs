using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Grasshopper.Kernel;

namespace hopperdraw
{
    internal static class DrawingGate
    {
        // No GH_Document construction needed: use the same decision for canvases and tests.
        internal static bool Enabled(IEnumerable<IGH_DocumentObject> objects) =>
            objects != null && objects.OfType<HopperDrawComponent>().Any(c => !c.Locked);
        internal static bool Enabled(GH_Document document) => Enabled(document?.Objects);
        internal static bool CanEdit(GH_Document document) =>
            Environment.OSVersion.Platform == PlatformID.Win32NT && Enabled(document);
    }

    // Per-canvas UI state, deliberately independent of GH and HWNDs.
    internal sealed class DrawingActivation
    {
        private int? _lastD;
        internal bool Open { get; private set; }
        internal int LastTool { get; private set; } = 2; // Rectangle
        internal void Remember(int tool) { if (tool >= 0) LastTool = tool; }
        internal void ResetGesture() { _lastD = null; }
        internal void Close() { Open = false; ResetGesture(); }
        // Called only for fresh physical presses by CanvasDrawingShortcut.
        internal bool Route(Keys data, bool enabled, int tick, int doubleClickTime, Action<int> change, Action<int> activate = null)
        {
            if (!enabled) { Close(); return false; }
            if (data == Keys.D)
            {
                bool twice = _lastD.HasValue && unchecked((uint)(tick - _lastD.Value)) <= (uint)doubleClickTime;
                _lastD = twice ? (int?)null : tick;
                if (twice) { Open = true; (activate ?? change)(LastTool); }
                return true;
            }
            ResetGesture();
            return Open && ToolShortcut.Route(data, change);
        }
        internal bool EscapeSelect()
        {
            if (!Open) return false;
            Close(); return true;
        }
    }
}
