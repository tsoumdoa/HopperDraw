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

namespace hopperdraw
{
    /// <summary>One annotation document object. GH owns identity, selection, movement and grouping.</summary>
    public sealed class NativeShapeObject : GH_DocumentObject
    {
        public static readonly Guid TypeId = new Guid("96eaac68-5b6c-45a2-a21d-8d20720b58ed");
        private DrawShape _reference;
        private PointF _referencePivot;
        private DrawShape _shape;
        public bool OnTop { get; set; } = false;
        public Color BaseColor { get; private set; } = Color.Black;
        public float BaseWidth { get; private set; } = 8;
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
            BaseColor = baseColor;
            BaseWidth = StyleValidation.Width(baseWidth);
            OnTop = onTop;
            SetShape(shape, shape.LayoutBounds.Location);
        }

        public override void CreateAttributes() => m_attributes = new NativeShapeAttributes(this);

        private GH_LooseChunk _opaquePayload;
        private GH_LooseChunk _payloadExtensions, _shapeListExtensions;
        internal bool IsOpaque => _opaquePayload != null;
        internal string Diagnostic { get; private set; }
        internal static event Action<NativeShapeObject> SelectionChanged;
        internal static void NotifySelection(NativeShapeObject shape) => SelectionChanged?.Invoke(shape);

        // Rebase all edits at the current pivot so later GH movement never restores stale geometry.
        internal void ReplaceShape(DrawShape shape)
        {
            if (IsOpaque) throw new InvalidOperationException("Unreadable annotation geometry cannot be edited.");
            SetShape(shape, Attributes.Pivot);
            var document = OnPingDocument();
            if (document != null) document.IsModified = true;
            Instances.ActiveCanvas?.Invalidate();
            NotifySelection(this);
        }

        private void SetShape(DrawShape shape, PointF pivot)
        {
            if (shape == null || shape is DrawShapeGroup || shape is OpaqueShape)
                throw new ArgumentException("A native annotation needs one readable, non-group shape.", nameof(shape));
            _reference = ShapeEditUndoAction.CloneForSnapshot(shape);
            _referencePivot = pivot;
            Attributes.Pivot = pivot;
            Attributes.ExpireLayout();
            Attributes.PerformLayout();
        }

        internal void LayoutShape(PointF pivot)
        {
            if (_reference == null || IsOpaque) return;
            // Always rebuild from an unchanged reference, never accumulate floating-point deltas.
            // GH_PivotAction restores only Pivot, then expires and performs this layout.
            _shape = ShapeEditUndoAction.CloneForSnapshot(_reference);
            _shape.Move((double)pivot.X - _referencePivot.X, (double)pivot.Y - _referencePivot.Y);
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
                payload.SetInt32("BaseColor", BaseColor.ToArgb());
                payload.SetSingle("BaseWidth", BaseWidth);
                ShapeSerializer.WriteShapeList(payload, "Shape", new[] { _shape }, _shapeListExtensions);
            }
            return base.Write(writer);
        }

        public override bool Read(GH_IReader reader)
        {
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
                if (shapes.Count != 1 || diagnostics.Count != 0 || shapes[0] is DrawShapeGroup || shapes[0] is OpaqueShape || shapes[0].LoadDiagnostics.Count != 0)
                    throw new FormatException("Unreadable native shape or style.");
                _payloadExtensions = ShapeSerializer.Residual(payload, new[] { "FormatVersion", "OnTop", "BaseColor", "BaseWidth" }, "Shape");
                OnTop = payload.GetBoolean("OnTop");
                BaseColor = Color.FromArgb(payload.GetInt32("BaseColor"));
                BaseWidth = StyleValidation.Width(payload.GetSingle("BaseWidth"));
                SetShape(shapes[0], Attributes.Pivot);
            }
            catch (Exception ex)
            {
                // Preserve the whole subtree, including unknown envelope fields. Identity stays GH's.
                _opaquePayload = ShapeSerializer.Capture(payload);
                Diagnostic = "Unreadable annotation; geometry and movement are disabled. " + ex.Message;
                Attributes.ExpireLayout(); Attributes.PerformLayout();
            }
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
            set { if (!Owner.IsOpaque) base.Pivot = value; }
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
            RectangleF bounds;
            // GDI+ can reject finite degenerate geometry; a throwing Layout would stop GH painting the channel.
            try { using (var path = AnnotationGeometry.Boundary(Owner.Shape)) bounds = path.PointCount == 0 ? Owner.Shape.LayoutBounds : path.GetBounds(); }
            catch (Exception) { bounds = Owner.Shape.LayoutBounds; }
            float half = Owner.Shape.StrokeVisible ? StyleValidation.EffectiveWidth(Owner.BaseWidth, Owner.Shape.ThicknessMultiplier) / 2 : 0;
            bounds.Inflate(half, half);
            Bounds = bounds;
        }

        private float PickScale
        {
            get
            {
                var canvas = Instances.ActiveCanvas;
                return canvas != null && canvas.Document == Owner.OnPingDocument() ? 1 / Math.Max(.01f, canvas.Viewport.Zoom) : _scale;
            }
        }

        private bool Hit(PointF point)
        {
            PerformLayout();
            if (Owner.IsOpaque) return Bounds.Contains(point);
            if (!AnnotationGeometry.Hit(Owner.Shape, point, 4 * PickScale, Owner.BaseWidth, Owner.OnTop)) return false;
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
                return AnnotationGeometry.InRectangle(Owner.Shape, box, method == GH_PickBox.Crossing, Owner.BaseWidth, Owner.OnTop);
            }
            catch (Exception) { return false; }
        }

        protected override void Render(GH_Canvas canvas, Graphics graphics, GH_CanvasChannel channel) =>
            Draw(graphics, channel, canvas?.Viewport.Zoom ?? 1);

        internal void Draw(Graphics graphics, GH_CanvasChannel channel, float zoom)
        {
            PerformLayout();
            _scale = 1 / Math.Max(.01f, zoom);
            if (Owner.IsOpaque)
            {
                if (channel == GH_CanvasChannel.Overlay)
                    using (var marker = new Pen(Selected ? Color.ForestGreen : Color.DarkOrange, 2 * _scale) { DashStyle = DashStyle.Dash })
                        graphics.DrawRectangle(marker, Bounds.X, Bounds.Y, Bounds.Width, Bounds.Height);
                return;
            }
            if (channel == (Owner.OnTop ? GH_CanvasChannel.Overlay : GH_CanvasChannel.Groups))
                ShapeRenderer.Render(graphics, Owner.Shape, Owner.BaseColor, Owner.BaseWidth);
            if (Selected && channel == GH_CanvasChannel.Overlay)
                using (var outline = new Pen(Color.ForestGreen, 2 * _scale) { DashStyle = DashStyle.Dash })
                    graphics.DrawRectangle(outline, Bounds.X, Bounds.Y, Bounds.Width, Bounds.Height);
        }
    }
}
