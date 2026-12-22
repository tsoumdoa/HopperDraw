using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using GH_IO.Serialization;
using Grasshopper;
using Grasshopper.GUI;
using Grasshopper.GUI.Canvas;
using Grasshopper.Kernel;
using System.Windows.Forms;

namespace hopperdraw
{
    /// <summary>One annotation document object. GH owns identity, selection, movement and grouping.</summary>
    public sealed class NativeShapeObject : GH_DocumentObject, IGH_InstanceGuidDependent
    {
        public static readonly Guid TypeId = new Guid("96eaac68-5b6c-45a2-a21d-8d20720b58ed");
        private DrawShape _reference;
        private PointF _referencePivot, _appliedPivot;
        private DrawShape _shape;
        private bool _onTop;
        public bool OnTop
        {
            get => _onTop;
            set { if (_onTop == value) return; _onTop = value; OnObjectChanged("Annotation"); }
        }
        public Color BaseColor => Color.Black;
        public float BaseWidth => 8;
        // Geometry is owned by this object; editing it in place is intentionally outside this spike.
        internal DrawShape Shape => _shape;
        public override Guid ComponentGuid => TypeId;
        public override GH_Exposure Exposure => GH_Exposure.hidden;

        // Public empty constructor is required by GH's compiled-object loader.
        public NativeShapeObject() : base("HopperDraw annotation", "NativeShape", "Canvas annotation", "Params", "Util")
        {
            CreateAttributes();
            SetShape(new FrameShape(), PointF.Empty);
        }

        internal NativeShapeObject(DrawShape shape, Color baseColor, float baseWidth, bool onTop = false) : this()
        {
            // Stroke and text inherit the base independently. Fill/hatch inks are stored
            // on the leaf already; folding both inks also preserves HasPaint/ghost decisions.
            if (!shape.OverrideColor.HasValue && baseColor.ToArgb() != Color.Black.ToArgb()) shape.OverrideColor = baseColor;
            if (shape is TextShape styledText && !styledText.TextColorOverride.HasValue && baseColor.ToArgb() != Color.Black.ToArgb())
                styledText.TextColorOverride = baseColor;
            shape.ThicknessMultiplier *= StyleValidation.Width(baseWidth) / 8;
            OnTop = onTop;
            var pivot = shape is TextShape text ? new PointF((float)text.Anchor.X, (float)text.Anchor.Y) : shape.LayoutBounds.Location;
            SetShape(shape, pivot);
        }

        public override bool AppendMenuItems(ToolStripDropDown menu)
        {
            var canvas = Instances.IsDocumentEditor ? Instances.ActiveCanvas : null;
            if (IsOpaque) { menu.Items.Add(new ToolStripMenuItem(Diagnostic) { Enabled=false }); return true; }
            if (canvas == null || !ReferenceEquals(canvas.Document,OnPingDocument())) return true;
            var controller=CanvasAnnotationController.Attach(canvas);
            if (!controller.Session.Eligible) return true;
            var selected=controller.Selected;
            if(!selected.Contains(this)) selected=new[]{this};
            AnnotationMenuBuilder.Selection(menu.Items,selected,controller.Session);
            AnnotationMenuKeys.Apply(menu.Items);
            return true;
        }

        public void InstanceGuidsChanged(SortedDictionary<Guid,Guid> map)
        {
            if(IsOpaque) return; // Its uninterpreted payload must remain byte-for-byte recoverable.
            Attributes.PerformLayout();
            var copy=ShapeSnapshot.Clone(Shape); copy.PersistentId=InstanceGuid;
            ReplaceShape(copy);
        }

        public override void CreateAttributes() => m_attributes = new NativeShapeAttributes(this);

        private GH_LooseChunk _opaquePayload;
        private GH_LooseChunk _payloadExtensions, _shapeListExtensions;
        internal bool IsOpaque => _opaquePayload != null;
        internal string Diagnostic { get; private set; }
        internal static event Action<NativeShapeObject> SelectionChanged;
        internal static void NotifySelection(NativeShapeObject shape) => SelectionChanged?.Invoke(shape);

        // Rebase all edits at the current pivot so later GH movement never restores stale geometry.
        internal void ReplaceShape(DrawShape shape, bool markModified = true)
        {
            if (IsOpaque) throw new InvalidOperationException("Unreadable annotation geometry cannot be edited.");
            SetShape(shape, Attributes.Pivot);
            var document = OnPingDocument();
            if (markModified && document != null) document.IsModified = true;
            Instances.ActiveCanvas?.Invalidate();
            NotifySelection(this);
            OnObjectChanged("Annotation");
        }

        private void SetShape(DrawShape shape, PointF pivot)
        {
            if (shape == null || shape is OpaqueShape)
                throw new ArgumentException("A native annotation needs one readable, non-group shape.", nameof(shape));
            _reference = ShapeSnapshot.Clone(shape);
            _shape = ShapeSnapshot.Clone(shape);
            _referencePivot = _appliedPivot = pivot;
            Attributes.Pivot = pivot;
            Attributes.ExpireLayout();
            Attributes.PerformLayout();
        }

        internal void LayoutShape(PointF pivot)
        {
            // The instance is the paint cache's version of the shape: an unmoved shape keeps it through saves and layouts.
            if (_reference == null || IsOpaque || pivot == _appliedPivot) return;
            // Always rebuild from an unchanged reference, never accumulate floating-point deltas.
            // GH_PivotAction restores only Pivot, then expires and performs this layout.
            _shape = ShapeSnapshot.Clone(_reference);
            _shape.Move((double)pivot.X - _referencePivot.X, (double)pivot.Y - _referencePivot.Y);
            _appliedPivot = pivot;
        }

        public override bool Write(GH_IWriter writer)
        {
            LayoutShape(Attributes.Pivot);
            var payload = writer.CreateChunk("Annotation");
            if (IsOpaque) ShapeSerializer.CopyChunk(_opaquePayload, payload);
            else
            {
                if (_payloadExtensions != null) ShapeSerializer.CopyChunk(_payloadExtensions, payload);
                payload.SetInt32("FormatVersion", ShapeSerializer.CurrentFormat);
                payload.SetBoolean("OnTop", OnTop);
                ShapeSerializer.WriteShapeList(payload, "Shape", new[] { _shape }, _shapeListExtensions);
            }
            return base.Write(writer);
        }

        public override bool Read(GH_IReader reader)
        {
            _opaquePayload = null;
            if (!base.Read(reader)) return false;
            var payload = reader.FindChunk("Annotation");
            _opaquePayload = null;
            Diagnostic = null;
            Description = "Canvas annotation";
            _payloadExtensions = _shapeListExtensions = null;
            try
            {
                if (payload == null || payload.GetInt32("FormatVersion") != ShapeSerializer.CurrentFormat)
                    throw new FormatException("Unsupported native annotation format.");
                var shapes = ShapeSerializer.ReadShapeList(payload, "Shape", out var diagnostics, out _shapeListExtensions);
                if (shapes.Count != 1 || diagnostics.Count != 0 || shapes[0] is OpaqueShape || shapes[0].LoadDiagnostics.Count != 0)
                    throw new FormatException("Unreadable native shape or style.");
                _payloadExtensions = ShapeSerializer.Residual(payload, new[] { "FormatVersion", "OnTop", "BaseColor", "BaseWidth" }, "Shape");
                OnTop = payload.GetBoolean("OnTop");
                var model = shapes[0];
                int baseColor = Color.Black.ToArgb(); float baseWidth = 8;
                payload.TryGetInt32("BaseColor",ref baseColor); payload.TryGetSingle("BaseWidth",ref baseWidth);
                if (!model.OverrideColor.HasValue && baseColor != Color.Black.ToArgb()) model.OverrideColor = Color.FromArgb(baseColor);
                if (model is TextShape text && !text.TextColorOverride.HasValue && baseColor != Color.Black.ToArgb())
                    text.TextColorOverride = Color.FromArgb(baseColor);
                model.ThicknessMultiplier *= StyleValidation.Width(baseWidth) / 8;
                SetShape(shapes[0], Attributes.Pivot);
            }
            catch (Exception ex)
            {
                // Preserve the whole subtree, including unknown envelope fields. Identity stays GH's.
                _opaquePayload = ShapeSerializer.Capture(payload);
                Diagnostic = "Unreadable annotation; geometry and movement are disabled. " + ex.Message;
                Attributes.ExpireLayout(); Attributes.PerformLayout();
            }
            OnObjectChanged("Annotation");
            return true;
        }
    }

    public sealed class NativeShapeAttributes : GH_Attributes<NativeShapeObject>
    {
        private float _scale = 1;
        public NativeShapeAttributes(NativeShapeObject owner) : base(owner) { }
        public override PointF Pivot
        {
            get => base.Pivot;
            set
            {
                if (Owner.IsOpaque || base.Pivot == value) return;
                base.Pivot = value;
                // Position does not affect component outputs. GH owns movement/layout;
                // notifying here would request a statistics refresh on every drag frame.
            }
        }
        public override bool Selected
        {
            get => base.Selected;
            set { if (base.Selected == value) return; base.Selected = value; NativeShapeObject.NotifySelection(Owner); }
        }
        public override bool HasInputGrip => false;
        public override bool HasOutputGrip => false;

        public override bool Write(GH_IWriter writer)
        {
            bool result = base.Write(writer);
            // GH_Attributes omits Pivot when it equals Bounds.Location, but GH's missing-plugin
            // component placeholder requires that key. Keep filled, borderless frames recoverable.
            if (Bounds.Location == Pivot) writer.SetDrawingPointF("Pivot", Pivot);
            return result;
        }

        protected override void Layout()
        {
            if (Owner.IsOpaque) { Bounds = new RectangleF(Pivot.X, Pivot.Y, 28, 20); return; }
            Owner.LayoutShape(Pivot);
            // GDI+ can reject finite degenerate geometry; a throwing Layout would stop GH painting the channel.
            RectangleF bounds = AnnotationGeometry.BoundaryBounds(Owner.Shape);
            float half = Owner.Shape.StrokeVisible ? StyleValidation.EffectiveWidth(Owner.BaseWidth, Owner.Shape.ThicknessMultiplier) / 2 : 0;
            _paintBounds = ShapeRenderer.PaintBounds(Owner.Shape, bounds, half);
            bounds.Inflate(half, half);
            Bounds = bounds;
        }

        private float PickScale
        {
            get
            {
                var canvas = Instances.IsDocumentEditor ? Instances.ActiveCanvas : null;
                return canvas != null && canvas.Document == Owner.OnPingDocument() ? SelectionChrome.Scale(canvas.Viewport.Zoom, canvas.DeviceDpi) : _scale;
            }
        }

        internal int HandleAt(PointF point)
        {
            if (!Selected || Owner.IsOpaque || !DrawingGate.CanEdit(Owner.OnPingDocument())) return -1;
            PerformLayout();
            return FindHandle(Owner.Shape, point, PickScale);
        }
        internal static int FindHandle(DrawShape shape, PointF point, float scale)
        {
            var points = SelectionChrome.Handles(shape,scale);
            int nearest=-1; double distance=SelectionChrome.HitRadius(scale);
            for(int i=0;i<points.Length;i++)
            {
                double candidate=GeometryUtilities.Distance(point,points[i]);
                if(candidate<=distance) { nearest=i; distance=candidate; }
            }
            return nearest;
        }
        public override GH_ObjectResponse RespondToMouseDoubleClick(GH_Canvas sender,GH_CanvasMouseEvent e)
        {
            if(DrawingGate.CanEdit(sender.Document) && e.Button==MouseButtons.Left && Owner.Shape is TextShape && !Owner.IsOpaque)
            {
                if (TextShape.IsSideHandle(HandleAt(e.CanvasLocation)))
                    AnnotationCommands.Apply(new[]{Owner},"Auto text width",s=>((TextShape)s).AutoWidth(HandleAt(e.CanvasLocation)));
                else CanvasAnnotationController.EditNative(sender,Owner);
                return GH_ObjectResponse.Handled;
            }
            return GH_ObjectResponse.Ignore;
        }
        // Behind-wires shapes pick by outline only, so a window selection can start inside a frame drawn around
        // components. Text is the exception: its box is the object, so anywhere inside it grabs, drags and edits it.
        private bool SolidPick => Owner.OnTop || Owner.Shape is TextShape;
        private bool Hit(PointF point)
        {
            PerformLayout();
            if (Owner.IsOpaque) return Bounds.Contains(point);
            if (HandleAt(point)<0 && !AnnotationGeometry.Hit(Owner.Shape, point, 4 * PickScale, Owner.BaseWidth, SolidPick)) return false;
            // FindAttribute and RelevantObjectAtPoint walk the attribute table backwards, and shapes are appended
            // (like paste and add-undo redo) to keep stacking stable. Yield explicitly so both components AND
            // their parameter attributes win, regardless of document ordering.
            var document = Owner.OnPingDocument();
            return document == null || !ComponentWins(document.Attributes, point);
        }

        internal static bool ComponentWins(IEnumerable<IGH_Attributes> attributes, PointF point) => attributes.Any(a =>
                (a.DocObject is IGH_Component || a.DocObject is IGH_Param) &&
                (a.IsPickRegion(point) || a.IsMenuRegion(point) ||
                 a.HasInputGrip && GeometryUtilities.Distance(point, a.InputGrip) < 12 ||
                 a.HasOutputGrip && GeometryUtilities.Distance(point, a.OutputGrip) < 12));

        public override bool IsPickRegion(PointF point)
        {
            try { return Hit(point); }
            catch (Exception) { return false; }
        }
        public override bool IsMenuRegion(PointF point) => IsPickRegion(point);
        public override bool IsPickRegion(RectangleF box, GH_PickBox method)
        {
            try
            {
                PerformLayout();
                if (Owner.IsOpaque) return method == GH_PickBox.Window ? box.Contains(Bounds) : box.IntersectsWith(Bounds);
                return AnnotationGeometry.InRectangle(Owner.Shape, box, method == GH_PickBox.Crossing, Owner.BaseWidth, SolidPick);
            }
            catch (Exception) { return false; }
        }

        protected override void Render(GH_Canvas canvas, Graphics graphics, GH_CanvasChannel channel) =>
            Draw(graphics, channel, canvas?.Viewport.Zoom ?? 1, Selected && channel == GH_CanvasChannel.Overlay && DrawingGate.CanEdit(canvas?.Document));

        // Everything this shape can paint at this zoom, wider than the pickable Bounds: the one box for culling and
        // caching. Two device pixels cover antialiasing and the minimum pen width. Valid after layout.
        private RectangleF _paintBounds;
        internal RectangleF PaintBounds(float zoom) => RectangleF.Inflate(_paintBounds, 2 / zoom, 2 / zoom);

        // Whether this shape belongs to the behind-wires pass, laid out and ready to paint at this scale.
        internal bool ReadyBehindWires(float scale)
        {
            if (Owner.OnTop || Owner.IsOpaque) return false;
            PerformLayout();
            _scale = scale;
            return true;
        }

        internal void DrawBehindWires(Graphics graphics, float zoom)
        {
            // Graphics carries the current canvas or export-tile transform and clip.
            if (ReadyBehindWires(SelectionChrome.Scale(zoom, graphics.DpiX)) && graphics.IsVisible(PaintBounds(zoom)))
                ShapeRenderer.Render(graphics, Owner.Shape, Owner.BaseColor, Owner.BaseWidth);
        }

        internal void Draw(Graphics graphics, GH_CanvasChannel channel, float zoom, bool editingEnabled = false)
        {
            if (channel != GH_CanvasChannel.Overlay || !Owner.OnTop && !Selected && !Owner.IsOpaque) return;
            PerformLayout();
            _scale = SelectionChrome.Scale(zoom, graphics.DpiX);
            if (Owner.IsOpaque)
            {
                using (var marker = new Pen(Selected ? SelectionChrome.Blue : Color.DarkOrange, (Selected ? 1 : 2) * _scale) { DashStyle = Selected ? DashStyle.Solid : DashStyle.Dash })
                    graphics.DrawRectangle(marker, Bounds.X, Bounds.Y, Bounds.Width, Bounds.Height);
                return;
            }
            if (Owner.OnTop && graphics.IsVisible(PaintBounds(zoom)))
                ShapeRenderer.Render(graphics, Owner.Shape, Owner.BaseColor, Owner.BaseWidth);
            float reach = SelectionChrome.Reach(_scale);
            if (!Selected || !graphics.IsVisible(RectangleF.Inflate(Bounds, reach, reach))) return;
            if (editingEnabled) ShapeRenderer.Handles(graphics, Owner.Shape, _scale);
            else ShapeRenderer.Outline(graphics, Owner.Shape, _scale);
        }
    }
}
