using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using Grasshopper.Kernel;

namespace hopperdraw
{
    internal static class DrawingGate
    {
        // No GH_Document construction needed: use the same decision for canvases and tests.
        internal static bool Enabled(IEnumerable<IGH_DocumentObject> objects) =>
            objects != null && objects.OfType<HopperDrawComponent>().Any(c => !c.Locked);
        private static readonly ConditionalWeakTable<GH_Document, DocumentState> Documents = new ConditionalWeakTable<GH_Document, DocumentState>();
        internal static DocumentState Observe(GH_Document document) => document == null ? null : Documents.GetValue(document, d => new DocumentState(d));
        internal static bool Enabled(GH_Document document) => Observe(document)?.Enabled == true;
        internal static bool CanEdit(GH_Document document) =>
            Environment.OSVersion.Platform == PlatformID.Win32NT && Enabled(document);

        // Reads never enumerate, including the disabled case. Refresh is only for document
        // lifecycle events; the source seam also lets headless tests count enumerations.
        internal sealed class Snapshot
        {
            private readonly Func<IEnumerable<IGH_DocumentObject>> _objects;
            internal HopperDrawComponent[] Components { get; private set; } = Array.Empty<HopperDrawComponent>();
            internal bool Enabled { get; private set; }
            internal Snapshot(Func<IEnumerable<IGH_DocumentObject>> objects) { _objects = objects; }
            internal void Refresh()
            {
                Components = _objects()?.OfType<HopperDrawComponent>().ToArray() ?? Array.Empty<HopperDrawComponent>();
                Enabled = DrawingGate.Enabled(Components);
            }
        }

        // Owned by the document, independently of how many canvases (including zero)
        // display it. CWT allows the document/event-handler cycle to be collected.
        internal sealed class DocumentState
        {
            private readonly Snapshot _snapshot;
            internal bool Enabled => _snapshot.Enabled;
            internal event Action Changed;
            internal DocumentState(GH_Document document)
            {
                _snapshot = new Snapshot(() => document.Objects);
                document.ObjectsAdded += ObjectsChanged;
                document.ObjectsDeleted += ObjectsChanged;
                document.UndoStateChanged += UndoChanged;
                document.ContextChanged += ContextChanged;
                Refresh();
            }
            private void ObjectsChanged(object sender, GH_DocObjectEventArgs e)
            {
                if (e.Objects.Any(obj => obj is HopperDrawComponent)) Refresh();
            }
            private void UndoChanged(object sender, GH_DocUndoEventArgs e)
            {
                // History replay can restore Locked silently. Simply recording an
                // edit does not require another scan of the entire document.
                if (e.Operation == GH_UndoOperation.Undo || e.Operation == GH_UndoOperation.Redo) Refresh();
            }
            private void ContextChanged(object sender, GH_DocContextEventArgs e) => Refresh();
            private void ObjectChanged(IGH_DocumentObject sender, GH_ObjectChangedEventArgs e)
            {
                if (e.Type == GH_ObjectEventType.Enabled) Refresh(); // Locked raises Enabled.
            }
            internal void Refresh()
            {
                foreach (var component in _snapshot.Components) component.ObjectChanged -= ObjectChanged;
                _snapshot.Refresh();
                foreach (var component in _snapshot.Components) component.ObjectChanged += ObjectChanged;
                Changed?.Invoke();
                foreach (var component in _snapshot.Components) component.UpdateRemarks();
            }
        }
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
        internal bool Activate(bool enabled, Action<int> change)
        {
            if (!enabled) return false;
            ResetGesture(); Open = true; change(LastTool); return true;
        }
        // Called only for fresh physical presses by CanvasDrawingShortcut.
        internal bool Route(Keys data, bool enabled, int tick, int doubleClickTime, Action<int> change, Action<int> activate = null)
        {
            if (!enabled) { Close(); return false; }
            if (data == Keys.D)
            {
                bool twice = _lastD.HasValue && unchecked((uint)(tick - _lastD.Value)) <= (uint)doubleClickTime;
                _lastD = twice ? (int?)null : tick;
                if (twice) Activate(enabled, activate ?? change);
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
