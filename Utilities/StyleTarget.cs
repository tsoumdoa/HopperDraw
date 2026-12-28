using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;

namespace hopperdraw
{
    // What the style bar edits: the session pen, the selected annotations, or the text being typed.
    // Shapes are read for display; every write is one named change, so each target keeps its own
    // transaction rule (current style, one undo record per command, or the uncommitted edit buffer).
    internal abstract class StyleTarget
    {
        internal static readonly float[] Widths = { .25f, .5f, 1f, 2f };
        internal static readonly string[] WidthNames = { "S", "M", "L", "XL" };
        internal readonly CurrentStyle Current;
        protected StyleTarget(CurrentStyle current) { Current = current ?? CurrentStyle.Shared; }
        internal virtual void ResetStyle() => Current.Reset();
        internal static readonly double[] Sizes = { .5, .75, 1, 1.5, 2, 3, 4 };
        internal static readonly double[] Opacities = { .1, .25, .5, .75, 1 };
        internal static readonly double[] Clouds = { 0, 24, 48, 96 };
        internal static readonly string[] CloudNames = { "Off", "Small", "Medium", "Large" };

        internal abstract Color Basis { get; }
        internal abstract DrawShape[] Shapes { get; }
        internal virtual DrawShape[] FillShapes => Shapes.Where(s => s.SupportsFill).ToArray();
        internal virtual DrawShape[] CloudShapes => Shapes.Where(s => s.SupportsCloud).ToArray();
        internal virtual TextShape[] Texts => Shapes.OfType<TextShape>().ToArray();
        // fill: the change belongs to the fill layer and only reaches shapes that can be filled.
        protected abstract void Apply(string name, Action<DrawShape> change, bool fill = false, bool cloud = false);
        protected abstract void ApplyText(string name, Action<TextShape> change);

        // True when every shape agrees; value is the first shape's either way (shown as the preview).
        internal static bool Uniform<TShape, T>(TShape[] shapes, Func<TShape, T> get, out T value)
        {
            value = shapes.Length == 0 ? default(T) : get(shapes[0]);
            var first = value;
            return shapes.Length > 0 && shapes.All(s => EqualityComparer<T>.Default.Equals(get(s), first));
        }

        private void Edit(string name, StyleAttribute attribute, object value, Action<DrawShape> change, bool fill = false)
        {
            var eligible = fill ? FillShapes : Shapes;
            if (eligible.Length == 0) return;
            Apply(name, change, fill);
            Current.Update(attribute, value, eligible.Any(s => !(s is TextShape)), eligible.Any(s => s is TextShape));
        }
        private void EditText(string name, StyleAttribute attribute, object value, Action<TextShape> change)
        {
            if (Texts.Length == 0) return;
            ApplyText(name, change);
            Current.Update(attribute, value, false, true);
        }
        // Revealing a selected stroke is local to that selection; remembering width or colour
        // must not reveal a different pen's stroke or text border.
        private void Stroke(string name, StyleAttribute attribute, object value, Action<DrawShape> change)
        {
            var shapes = Shapes;
            bool reveal = shapes.Length > 0 && shapes.All(s => !s.StrokeVisible);
            Edit(name, attribute, value, s => { change(s); if (reveal) s.StrokeVisible = true; });
        }
        internal void StrokeColor(Color? color)
        {
            AnnotationMenuBuilder.Remember(color, Current);
            Stroke("Change color", StyleAttribute.StrokeColor, color, s => s.OverrideColor = color);
        }
        internal void StrokeNone() => Edit("Change stroke visibility", StyleAttribute.StrokeVisible, false, s => s.StrokeVisible = false);
        internal void StrokeWidth(float width) => Stroke("Change thickness", StyleAttribute.Width, width, s => s.ThicknessMultiplier = width);
        internal void StrokeDash(DashStyle dash) => Stroke("Change line type", StyleAttribute.Dash, dash, s => s.LineType = dash);
        internal virtual bool LineEdges => Shapes.Length > 0 && Shapes.All(s => s.SupportsHeads);
        internal virtual bool? Round => LineEdges && Uniform(Shapes,s=>s is CurveShape,out bool round) ? (bool?)round : null;
        internal virtual void SetRound(bool round) { }
        internal virtual (bool start, bool end)? Heads => LineEdges && Uniform(Shapes,s=>(s.StartHead,s.EndHead),out var heads) ? heads : ((bool,bool)?)null;
        internal virtual void SetHeads(bool start, bool end) { }
        internal static DrawShape WithRound(DrawShape shape, bool round)
        {
            if (!(shape is LineShape || shape is PolylineShape || shape is CurveShape)) return shape;
            if (round == (shape is CurveShape)) return shape;
            var points=shape is CurveShape c ? c.Points.ToList() : shape is PolylineShape p ? p.Points.ToList() : new System.Collections.Generic.List<Rhino.Geometry.Point3d> { ((LineShape)shape).Start, ((LineShape)shape).End };
            bool closed=shape is PolylineShape poly && poly.Closed || shape is CurveShape curve && curve.Closed;
            DrawShape result=round ? (DrawShape)new CurveShape(points,closed) : points.Count==2 && !closed ? (DrawShape)new LineShape(points[0],points[1]) : new PolylineShape(points,closed);
            shape.CopyStyleTo(result); shape.CopyArchiveStateTo(result); result.Id=shape.Id; result.PersistentId=shape.PersistentId;
            return result;
        }
        internal void Cloud(double size)
        {
            var eligible = CloudShapes;
            if (eligible.Length == 0) return;
            bool reveal = size > 0 && eligible.All(s => !s.StrokeVisible);
            if (size > 0) Current.RememberCloud(size);
            Apply("Change revision cloud", s => { s.CloudSize = size; if (reveal) s.StrokeVisible = true; }, cloud: true);
        }
        internal void FillColor(Color? color)
        {
            AnnotationMenuBuilder.Remember(color, Current);
            Edit("Change fill color", StyleAttribute.FillColor, color, s => s.FillColor = color, true);
        }
        internal void FillOpacity(double opacity) => Edit("Change fill opacity", StyleAttribute.FillOpacity, opacity, s => s.FillOpacity = opacity, true);
        // Revealing a hatch's ink is local; only the chosen pattern is remembered.
        internal void Hatch(HatchPattern pattern) => Edit("Change hatch", StyleAttribute.Hatch, pattern, s =>
        {
            s.Hatch = pattern;
            if (pattern != HatchPattern.None && !s.FillColor.HasValue) s.FillColor = AnnotationPalette.Entries[0].Ink;
        }, true);
        internal void HatchScale(double scale) => Edit("Change hatch scale", StyleAttribute.HatchScale, scale, s => s.HatchScale = scale, true);
        internal void HatchBackground(Color? color)
        {
            AnnotationMenuBuilder.Remember(color, Current);
            Edit("Change hatch background", StyleAttribute.HatchBackground, color, s => s.HatchBackground = color, true);
        }

        private static void FitBox(TextShape text) { if (text.BoxWidth.HasValue) text.BoxWidth = text.ClampBoxWidth(text.BoxWidth.Value); }
        internal void Preset(TextStylePreset preset) => EditText("Change text style", StyleAttribute.Preset, preset, t => { t.SetPreset(preset); FitBox(t); });
        internal void Size(double size) => EditText("Change text size", StyleAttribute.Size, size, t => { t.SizeMultiplier = size; FitBox(t); });
        internal static readonly double[] TextSizes = { 16, 28, 48, 72 };
        internal void TextSize(int index)
        {
            var preset = index == 0 ? TextStylePreset.Body : index == 1 ? TextStylePreset.Subtitle : TextStylePreset.Title;
            double multiplier = index == 3 ? 1.5 : 1;
            if (Texts.Length == 0) return;
            ApplyText("Change text size", t => { t.StylePreset = preset; t.SizeMultiplier = multiplier; FitBox(t); });
            Current.SetTextSize(preset, multiplier);
        }
        internal virtual bool? OnTop => null;
        internal virtual void ToggleLayer() { }
        // Steps through the preset sizes from the first text's size; a no-op at either end.
        internal void StepSize(int direction)
        {
            var texts = Texts;
            if (texts.Length == 0) return;
            double current = texts[0].SizeMultiplier;
            var next = direction > 0 ? Sizes.Where(s => s > current + 1e-9).Cast<double?>().FirstOrDefault()
                : Sizes.Where(s => s < current - 1e-9).Cast<double?>().LastOrDefault();
            if (next.HasValue) Size(next.Value);
        }
        internal void ToggleBold()
        {
            bool on = !(Uniform(Texts, t => t.Bold, out bool bold) && bold);
            EditText("Change text bold", StyleAttribute.Bold, on, t => t.Bold = on);
        }
        internal void ToggleItalic()
        {
            bool on = !(Uniform(Texts, t => t.Italic, out bool italic) && italic);
            EditText("Change text italic", StyleAttribute.Italic, on, t => t.Italic = on);
        }
        internal void TextColor(Color? color)
        {
            AnnotationMenuBuilder.Remember(color, Current);
            EditText("Change text color", StyleAttribute.TextColor, color, t => t.TextColorOverride = color);
        }

        // Number colors target glyphs when only text is selected.
        internal bool AllText { get { var shapes = Shapes; return shapes.Length > 0 && shapes.All(s => s is TextShape); } }
        internal static readonly HatchPattern[] Hatches = (HatchPattern[])Enum.GetValues(typeof(HatchPattern));
        internal static readonly TextStylePreset[] Presets = (TextStylePreset[])Enum.GetValues(typeof(TextStylePreset));
        private static string Times(double value) => value.ToString("0.##", CultureInfo.InvariantCulture) + "x";
        private string Bold() { ToggleBold(); return Texts[0].Bold ? "Bold" : "Bold off"; }
        private string Italic() { ToggleItalic(); return Texts[0].Italic ? "Italic" : "Italic off"; }

        // Returns a short palette/formatting result, or null when the target cannot apply it.
        internal string Run(StyleKey key)
        {
            if (Shapes.Length == 0) return null;
            var fills = FillShapes; bool text = AllText; int i = key.Index;
            switch (key.Row)
            {
                case StyleKeyRow.Number:
                    var entry = AnnotationPalette.ForKey(i);
                    if (entry == null) return null;
                    if (key.Fill)
                    {
                        if (fills.Length == 0) return null;
                        if (i == 0) { FillColor(null); return "Fill: none"; }
                        FillColor(entry.Tint); return "Fill: " + entry.TintName;
                    }
                    Color color = entry.Ink;
                    string name = entry.Name;
                    if (text) { TextColor(color); return "Text color: " + name; }
                    StrokeColor(color); return "Color: " + name;
                case StyleKeyRow.Bold: return Texts.Length == 0 ? null : Bold();
                case StyleKeyRow.Italic: return Texts.Length == 0 ? null : Italic();
                case StyleKeyRow.Smaller:
                case StyleKeyRow.Larger:
                    if (Texts.Length == 0) return null;
                    StepSize(key.Row == StyleKeyRow.Larger ? 1 : -1); return "Text size " + Times(Texts[0].SizeMultiplier);
                default: throw new ArgumentOutOfRangeException(nameof(key));
            }
        }
    }

    // Samples always read the process-wide style. Only a pending cloud belongs to the canvas.
    internal sealed class PenTarget : StyleTarget
    {
        private readonly DrawingSession _owner;
        internal DrawingSession Owner => _owner;
        private readonly bool _text;
        internal PenTarget(DrawingSession owner, bool? text = null) : base(owner.CurrentStyle) { _owner = owner; _text = text ?? owner.DrawMode == 5; }
        internal override bool LineEdges => DrawingTool.LineLike(_owner.DrawMode) && !_text;
        internal override bool? Round => LineEdges ? (bool?)_owner.RoundLine : null;
        internal override void SetRound(bool round) { if(LineEdges) { _owner.RoundLine=round; _owner.Redraw(); } }
        internal override (bool start, bool end)? Heads => LineEdges ? (_owner.StartHead,_owner.EndHead) : ((bool,bool)?)null;
        internal override void SetHeads(bool start, bool end) { if(LineEdges) { _owner.StartHead=start; _owner.EndHead=end; _owner.Redraw(); } }
        internal override bool? OnTop => _owner.OnTop;
        internal override void ToggleLayer() { _owner.OnTop = !_owner.OnTop; _owner.Redraw(); }
        // The pen also drops its one-shape edge override, so the next cloud uses the reset default arc.
        internal override void ResetStyle() { _owner.ResetPen(); _owner.Redraw(); }
        private DrawShape Sample()

        {
            DrawShape sample = _text ? (DrawShape)Current.TextSample() : Current.GeometrySample();
            sample.CloudSize = _owner.DrawMode==7 && !_owner.PendingCloudEdited ? Current.LastCloudSize : _owner.PendingCloud;
            if (_owner.CloudStroke) sample.StrokeVisible = true;
            return sample;
        }
        internal override Color Basis => _owner.BorderColor;
        internal override DrawShape[] Shapes => new[] { Sample() };
        internal override DrawShape[] FillShapes => LineEdges ? new DrawShape[0] : Shapes;
        internal override DrawShape[] CloudShapes => _owner.DrawMode < 0 ? Array.Empty<DrawShape>() : FillShapes;
        protected override void Apply(string name, Action<DrawShape> change, bool fill = false, bool cloud = false)
        {
            var sample = Sample();
            bool visible = sample.StrokeVisible; int? fillColor = sample.FillColor?.ToArgb();
            change(sample);
            if (cloud) { _owner.PendingCloudEdited = true; _owner.PendingCloud = sample.CloudSize; _owner.PendingCloudStroke = sample.CloudSize > 0 && sample.StrokeVisible; }
            // This is the pen itself, so its local reveal/hatch-ink effects belong to current style.
            // Selection and editor targets never copy these incidental changes into another pen.
            if (!cloud && visible != sample.StrokeVisible)
            {
                _owner.PendingCloudStroke = false;
                Current.Update(StyleAttribute.StrokeVisible, sample.StrokeVisible, !_text, _text);
            }
            if (!cloud && fillColor != sample.FillColor?.ToArgb())
                Current.Update(StyleAttribute.FillColor, sample.FillColor, !_text, _text);
            _owner.Redraw();
        }
        protected override void ApplyText(string name, Action<TextShape> change) { _owner.Redraw(); }
    }

    // Only directly selected native annotations; constructing or reading the target changes no style.
    internal sealed class SelectionTarget : StyleTarget
    {
        private readonly NativeShapeObject[] _objects;
        internal SelectionTarget(IEnumerable<NativeShapeObject> objects, CurrentStyle current = null) : base(current) { _objects = objects.Where(o => !o.IsOpaque).ToArray(); }
        internal override void SetRound(bool round)
        { if(LineEdges) AnnotationCommands.Replace(_objects,"Change line edges",s=>WithRound(s,round)); }
        internal override void SetHeads(bool start, bool end)
        { if(LineEdges) AnnotationCommands.Apply(_objects,"Change arrowheads",s=>{ s.StartHead=start; s.EndHead=end; }); }
        internal override bool? OnTop => _objects.Length > 0 && _objects.All(o => o.OnTop == _objects[0].OnTop) ? (bool?)_objects[0].OnTop : null;
        internal override void ToggleLayer() => AnnotationCommands.Layer(_objects, OnTop != true);
        internal override Color Basis => Color.Black;
        internal override DrawShape[] Shapes => _objects.Select(o => { o.Attributes.PerformLayout(); return o.Shape; }).ToArray();
        protected override void Apply(string name, Action<DrawShape> change, bool fill = false, bool cloud = false) =>
            AnnotationCommands.Apply(_objects, name, s => { if ((!fill || s.SupportsFill) && (!cloud || s.SupportsCloud)) change(s); });
        protected override void ApplyText(string name, Action<TextShape> change) =>
            AnnotationCommands.Apply(_objects, name, s => { if (s is TextShape text) change(text); });
    }

    // Formatting either new or existing text writes the named attribute through; geometry stays in the buffer.
    internal sealed class TextEditTarget : StyleTarget
    {
        private readonly TextEditSession _session;
        private readonly Action _changed;
        internal TextEditTarget(TextEditSession session, CurrentStyle current, Action changed) : base(current) { _session = session; _changed = changed; }
        internal override Color Basis => _session.Owner.BorderColor;
        internal override DrawShape[] Shapes => new DrawShape[] { _session.Draft };
        protected override void Apply(string name, Action<DrawShape> change, bool fill = false, bool cloud = false)
        {
            change(_session.Draft);
            _session.StyleEdited = true; _changed();
        }
        protected override void ApplyText(string name, Action<TextShape> change)
        {
            change(_session.Draft);
            _session.StyleEdited = true; _changed();
        }
    }
}
