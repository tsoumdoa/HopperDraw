using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Grasshopper;
using Grasshopper.GUI;
using Grasshopper.GUI.Canvas;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Attributes;

namespace hopperdraw
{
    /// <summary>Explicit, document-local opt-in to the drawing UI.</summary>
    public sealed class HopperDrawComponent : GH_Component
    {
        public static readonly Guid TypeId = new Guid("9a4f78bf-e17c-4911-91b5-ae3be0b93ef6");
        private readonly AnnotationDocumentBinding<GH_Document> _observation;
        internal GH_Document ObservedDocument => _observation.Document;
        private GH_Document _document => ObservedDocument;
        private AnnotationRefreshQueue _refresh;
        private readonly ComponentPlacement _placement = new ComponentPlacement();
        private readonly HashSet<NativeShapeObject> _annotations = new HashSet<NativeShapeObject>();

        public HopperDrawComponent() : base("Hopper Draw", "Hopper Draw",
            "Place this component to open drawing tools. Double-click it, choose Open drawing tools (D D), or press D D on the canvas to reopen. Requires an enabled, unlocked component on Windows. Accept follows the lock; Esc steps back, keeping valid lines and committing text.", "Params", "Util")
        {
            Message = "D D to draw"; IconDisplayMode = GH_IconDisplayMode.name;
            _observation = new AnnotationDocumentBinding<GH_Document>(StartObservingAnnotations, StopObservingAnnotations);
        }
        public override Guid ComponentGuid => TypeId;
        public override void CreateAttributes() { m_attributes = new HopperDrawComponentAttributes(this); }
        internal bool CanOpenDrawingTools => !Locked && DrawingGate.CanEdit(OnPingDocument());
        internal void SuppressAutomaticEntry() => _placement.Invalidate();
        internal bool OpenDrawingTools(GH_Canvas canvas) => CanvasAnnotationController.OpenFromComponent(canvas, this);
        protected override void AppendAdditionalComponentMenuItems(ToolStripDropDown menu)
        {
            base.AppendAdditionalComponentMenuItems(menu);
            Menu_AppendSeparator(menu);
            var item = Menu_AppendItem(menu, "Open drawing tools (D D)", (s, e) => OpenDrawingTools(Instances.ActiveCanvas), CanOpenDrawingTools);
            item.Name = "Open drawing tools (D D)";
            AnnotationMenuKeys.Track(menu);
        }
        protected override void RegisterInputParams(GH_InputParamManager p) { }
        protected override void RegisterOutputParams(GH_OutputParamManager p)
        {
            p.AddIntegerParameter("Count", "N", "Total native annotations in this document, including unreadable placeholders.", GH_ParamAccess.item);
            p.AddTextParameter("Shapes", "S", "Nonzero counts by kind: Rectangle, Ellipse, Line, Polyline, Curve (including freehand), Text, Unreadable.", GH_ParamAccess.list);
            p.AddTextParameter("Text", "T", "Contents of each readable text annotation in document order; empty when there are none.", GH_ParamAccess.list);
            p.AddTextParameter("Layers", "L", "Readable annotation counts: Behind wires and On top. Unreadable placeholders are excluded because their layer is unknown.", GH_ParamAccess.list);
        }
        public override void AddedToDocument(GH_Document document)
        {
            base.AddedToDocument(document);
            ObserveAnnotations(document);
            // GH file read adds objects without ObjectsAdded. Start observing even
            // before any canvas exists; Context.Open refreshes the completed read.
            DrawingGate.Observe(document)?.Refresh();
            bool fresh = _placement.TakeFresh();
            var canvas = Instances.IsDocumentEditor ? Instances.ActiveCanvas : null;
            // Defer until GH has finished its placement interaction. Never queue for
            // background reads, merged documents, or the compatibility importer.
            if (fresh && canvas != null && !canvas.IsDisposed && canvas.IsHandleCreated &&
                ReferenceEquals(canvas.Document, document) && document.Context == GH_DocumentContext.Loaded)
            {
                int version = _placement.Version;
                canvas.BeginInvoke(new Action(() =>
                {
                    if (_placement.Version == version && ReferenceEquals(canvas.Document, document)) OpenDrawingTools(canvas);
                }));
            }
        }
        public override void MovedBetweenDocuments(GH_Document oldDocument, GH_Document newDocument)
        {
            _placement.Invalidate();
            base.MovedBetweenDocuments(oldDocument, newDocument);
            ObserveAnnotations(newDocument);
            DrawingGate.Observe(newDocument)?.Refresh();
        }
        public override bool Read(GH_IO.Serialization.GH_IReader reader)
        {
            _placement.Invalidate();
            // 0.4.1 wrote no parameter chunks. Let GH read the original zero-parameter
            // contract, then restore the new outputs, avoiding its missing-chunk errors.
            bool legacy = !reader.ChunkExists("param_output", 0) &&
                !reader.ChunkExists("param_input", 0) && !reader.ChunkExists("ParameterData");
            var outputs = legacy ? Params.Output.ToArray() : Array.Empty<IGH_Param>();
            foreach (var output in outputs) Params.UnregisterOutputParameter(output, false);
            bool read;
            try { read = base.Read(reader); }
            finally
            {
                foreach (var output in outputs) Params.RegisterOutputParam(output);
                if (legacy) Params.OnParametersChanged();
            }
            if (legacy)
            {
                if (NickName == "HD") NickName = "Hopper Draw";
                IconDisplayMode = GH_IconDisplayMode.name;
            }
            _refresh?.Request();
            // Undo can restore Locked directly without raising ObjectChanged.
            DrawingGate.Observe(OnPingDocument())?.Refresh();
            return read;
        }
        public override void RemovedFromDocument(GH_Document document)
        {
            _placement.Invalidate();
            _observation.Unbind(document);
            base.RemovedFromDocument(document);
        }

        public override void DocumentContextChanged(GH_Document document, GH_DocumentContext context)
        {
            base.DocumentContextChanged(document, context);
            if (context != GH_DocumentContext.Loaded) _placement.Invalidate();
            if (context == GH_DocumentContext.Close) _observation.Unbind(document);
            else if (context == GH_DocumentContext.Open || context == GH_DocumentContext.Loaded)
            {
                ObserveAnnotations(document);
                // File read can populate the object table without ObjectsAdded.
                SynchronizeAnnotations();
                _refresh?.Request();
            }
        }

        private void ObserveAnnotations(GH_Document document) => _observation.Bind(document);

        private void StopObservingAnnotations(GH_Document document)
        {
            document.ObjectsAdded -= AnnotationsAdded;
            document.ObjectsDeleted -= AnnotationsDeleted;
            document.UndoStateChanged -= AnnotationUndoChanged;
            foreach (var annotation in _annotations) annotation.ObjectChanged -= AnnotationChanged;
            _annotations.Clear();
            _refresh?.Dispose();
            _refresh = null;
        }

        private void StartObservingAnnotations(GH_Document document)
        {
            _refresh = new AnnotationRefreshQueue(
                () =>
                {
                    // Dispose sets Close directly without a context notification.
                    if (document.Context == GH_DocumentContext.Close) { ObserveAnnotations(null); return null; }
                    return AnnotationStatistics.Compute(document.Objects.OfType<NativeShapeObject>());
                },
                () =>
                {
                    // A UI timer can tick during a nested message loop. Never expire
                    // objects mid-solution.
                    if (document.SolutionState == GH_ProcessStep.Process) _refresh?.Request();
                    else
                    {
                        ExpireSolution(false);
                        // Mark outputs stale even with the solver disabled. GH solves
                        // expired objects when enabled again; no schedule callback or
                        // pending bit is left waiting on a disabled/disposed document.
                        if (GH_Document.EnableSolutions && document.Enabled) document.ScheduleSolution(1);
                    }
                });
            SynchronizeAnnotations();
            document.ObjectsAdded += AnnotationsAdded;
            document.ObjectsDeleted += AnnotationsDeleted;
            document.UndoStateChanged += AnnotationUndoChanged;
            _refresh.Request();
        }

        private void SynchronizeAnnotations()
        {
            if (_document == null) return;
            var current = new HashSet<NativeShapeObject>(_document.Objects.OfType<NativeShapeObject>());
            foreach (var removed in _annotations.Where(a => !current.Contains(a)).ToArray())
            {
                removed.ObjectChanged -= AnnotationChanged;
                _annotations.Remove(removed);
            }
            foreach (var annotation in current) Watch(annotation);
        }

        private void Watch(NativeShapeObject annotation)
        {
            if (_annotations.Add(annotation)) annotation.ObjectChanged += AnnotationChanged;
        }

        private void AnnotationsAdded(object sender, GH_DocObjectEventArgs e)
        {
            bool changed = false;
            foreach (var annotation in e.Objects.OfType<NativeShapeObject>()) { Watch(annotation); changed = true; }
            if (changed) _refresh?.Request();
        }

        private void AnnotationsDeleted(object sender, GH_DocObjectEventArgs e)
        {
            bool changed = false;
            foreach (var annotation in e.Objects.OfType<NativeShapeObject>())
            {
                annotation.ObjectChanged -= AnnotationChanged;
                changed |= _annotations.Remove(annotation);
            }
            if (changed) _refresh?.Request();
        }

        private void AnnotationChanged(IGH_DocumentObject sender, GH_ObjectChangedEventArgs e) => _refresh?.Request();
        private void AnnotationUndoChanged(object sender, GH_DocUndoEventArgs e) => _refresh?.Request();

        protected override void SolveInstance(IGH_DataAccess da)
        {
            var stats = AnnotationStatistics.Compute(OnPingDocument()?.Objects.OfType<NativeShapeObject>() ?? Enumerable.Empty<NativeShapeObject>());
            da.SetData(0, stats.Count);
            da.SetDataList(1, stats.Shapes);
            da.SetDataList(2, stats.Text);
            da.SetDataList(3, stats.Layers);
            _refresh?.SetOutputs(stats);
            UpdateRemarks();
        }
        internal void UpdateRemarks()
        {
            ClearRuntimeMessages();
            if (Environment.OSVersion.Platform != PlatformID.Win32NT)
                AddRuntimeMessage(GH_RuntimeMessageLevel.Remark, "Drawing is unavailable on Mac. Existing annotations remain native Grasshopper objects.");
            var components = OnPingDocument()?.Objects.OfType<HopperDrawComponent>().ToArray();
            if (components != null && components.Length > 1)
                AddRuntimeMessage(GH_RuntimeMessageLevel.Remark, "One enabled Hopper Draw component is enough for this document.");
        }
        protected override Bitmap Icon
        {
            get
            {
                var assembly = typeof(HopperDrawComponent).Assembly;
                var resource = assembly.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(".icon.png", StringComparison.OrdinalIgnoreCase));
                if (resource == null) return null;
                using (var stream = assembly.GetManifestResourceStream(resource))
                using (var image = new Bitmap(stream)) return new Bitmap(image, 24, 24);
            }
        }
    }

    internal sealed class HopperDrawComponentAttributes : GH_ComponentAttributes
    {
        internal HopperDrawComponentAttributes(HopperDrawComponent owner) : base(owner) { }
        public override GH_ObjectResponse RespondToMouseDoubleClick(GH_Canvas sender, GH_CanvasMouseEvent e)
        {
            if (e.Button != MouseButtons.Left) return GH_ObjectResponse.Ignore;
            ((HopperDrawComponent)Owner).OpenDrawingTools(sender);
            // Also consume when gated off: never invoke GH's default editor action.
            return GH_ObjectResponse.Handled;
        }
    }
}
