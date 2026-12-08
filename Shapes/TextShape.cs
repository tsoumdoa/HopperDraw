using System;
using System.Drawing;
using Rhino.Geometry;

namespace hopperdraw
{
    public enum TextStylePreset { Title, Subtitle, Body }

    public sealed class TextShape : DrawShape
    {
        private string _text = "";
        internal static string NormalizeNewlines(string text) => (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
        public string Text { get => _text; set => _text = NormalizeNewlines(value); }
        public Point3d Anchor { get; set; }
        public double? BoxWidth { get; set; }
        public TextStylePreset StylePreset { get; set; } = TextStylePreset.Body;
        public double SizeMultiplier { get; set; } = 1;
        public bool Bold { get; set; }
        public bool Italic { get; set; }
        public Color? TextColorOverride { get; set; }
        internal TextLayout Layout => TextLayoutService.Get(this);
        public TextShape() { StrokeVisible = false; }
        protected override int ShapeType => 5;
        internal static bool ValidSize(double value) => !double.IsNaN(value) && value > .1 && value <= 20;
        internal void SetPreset(TextStylePreset preset)
        { StylePreset = preset; SizeMultiplier = 1; Bold = preset == TextStylePreset.Title; Italic = false; }
        internal void CopyTextStyleTo(TextShape other)
        {
            other.StylePreset = StylePreset; other.SizeMultiplier = SizeMultiplier;
            other.Bold = Bold; other.Italic = Italic; other.TextColorOverride = TextColorOverride;
        }
        internal bool SameTextStyle(TextShape other) => StylePreset == other.StylePreset && SizeMultiplier == other.SizeMultiplier &&
            Bold == other.Bold && Italic == other.Italic && TextColorOverride?.ToArgb() == other.TextColorOverride?.ToArgb();
        internal bool SameText(TextShape other) => Text == other.Text && Anchor == other.Anchor && BoxWidth == other.BoxWidth && SameTextStyle(other);
        public override PointF[] GetPoints() => new[] { Anchor.ToPointF() };
        internal override RectangleF LayoutBounds => Layout.Bounds;
        // Clockwise corners, then right/left wrap handles. Height always follows the text.
        internal override PointF[] EditHandles => BoxHandles(Layout.Bounds);
        internal static PointF[] BoxHandles(RectangleF b) => new[] {
            new PointF(b.Left,b.Top), new PointF(b.Right,b.Top), new PointF(b.Right,b.Bottom), new PointF(b.Left,b.Bottom),
            new PointF(b.Right,b.Top+b.Height/2), new PointF(b.Left,b.Top+b.Height/2) };
        internal static bool IsSideHandle(int handle) => handle == 4 || handle == 5;
        internal void AutoWidth(int handle) { if (IsSideHandle(handle)) BoxWidth = null; }
        // Only gestures quantise. Do not round archived sizes or sizes chosen by the style bar.
        internal static double QuantiseSize(double size) => Math.Max(.15, Math.Min(20, Math.Round(size * 20, MidpointRounding.AwayFromZero) / 20));
        public override void Move(double dx, double dy) { Anchor = new Point3d(Anchor.X + dx, Anchor.Y + dy, 0); }
        // A box must fit its padding plus at least one em of content, or glyphs are clipped away entirely.
        internal double MinBoxWidth => 1.8 * TextLayoutService.Em(this);
        internal const double MaxBoxWidth = 1000000;
        internal static bool ValidBox(double anchorX, double width) =>
            !double.IsNaN(width) && !double.IsInfinity(width) && width > 0 && width <= MaxBoxWidth && ShapeSerializer.ValidCoordinate(anchorX + width);
        internal double ClampBoxWidth(double width)
        {
            double max = Math.Min(MaxBoxWidth, 10000000 - Anchor.X);
            return Math.Max(Math.Min(MinBoxWidth, max), Math.Min(max, width));
        }
        public override void MovePoint(int pointIndex, Point3d newPos)
        {
            if (!ShapeSerializer.ValidCoordinate(newPos.X) || !ShapeSerializer.ValidCoordinate(newPos.Y)) return;
            var bounds = Layout.Bounds;
            if (IsSideHandle(pointIndex))
            {
                if (pointIndex == 4) BoxWidth = ClampBoxWidth(newPos.X - Anchor.X);
                else
                {
                    double right = Anchor.X + bounds.Width;
                    double width = Math.Max(MinBoxWidth, Math.Min(MaxBoxWidth, right - newPos.X));
                    double left = right - width;
                    if (!ShapeSerializer.ValidCoordinate(left)) return;
                    Anchor = new Point3d(left, Anchor.Y, 0); BoxWidth = width;
                }
                return;
            }
            if (pointIndex < 0 || pointIndex > 3) return;
            if (GeometryUtilities.Distance(newPos.ToPointF(), EditHandles[pointIndex]) < .0001) return;
            bool fromLeft = pointIndex == 0 || pointIndex == 3, fromTop = pointIndex == 0 || pointIndex == 1;
            // Keep the model anchor's double precision on every axis, including those not moved.
            var fixedPoint = new Point3d(fromLeft ? Anchor.X + bounds.Width : Anchor.X, fromTop ? Anchor.Y + bounds.Height : Anchor.Y, 0);
            double diagonal = Math.Sqrt(bounds.Width * bounds.Width + bounds.Height * bounds.Height);
            if (diagonal <= 0) return;
            double dx = newPos.X - fixedPoint.X, dy = newPos.Y - fixedPoint.Y;
            // Project onto the original diagonal so dragging past the fixed corner clamps at the
            // minimum size instead of growing again on the wrong side.
            double ux = fromLeft ? -bounds.Width : bounds.Width, uy = fromTop ? -bounds.Height : bounds.Height;
            double along = Math.Max(0, (dx * ux + dy * uy) / diagonal);
            double size = QuantiseSize(SizeMultiplier * along / diagonal);
            if (size == SizeMultiplier) return;
            double ratio = size / SizeMultiplier;
            // Preserve even a legacy box narrower than today's minimum, so its line breaks hold.
            if (BoxWidth.HasValue) BoxWidth *= ratio;
            SizeMultiplier = size;
            var resized = Layout.Bounds;
            Anchor = new Point3d(fromLeft ? fixedPoint.X - resized.Width : fixedPoint.X,
                fromTop ? fixedPoint.Y - resized.Height : fixedPoint.Y, 0);
        }
        public override (bool hit, int pointIndex) HitTest(PointF pt, float tolerance, float thickness) =>
            (AnnotationGeometry.HitLeaf(this, pt, tolerance, thickness), -1);
        public override void Render(Graphics g, Pen pen, float thickness) => ShapeRenderer.Render(g, this, pen.Color, thickness);
        public override DrawShape Clone()
        {
            var copy = new TextShape { Id = NextId(), Text = Text, Anchor = Anchor, BoxWidth = BoxWidth };
            CopyTextStyleTo(copy); CopyStyleTo(copy); CopyArchiveStateTo(copy); return copy;
        }
    }
}
