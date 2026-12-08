using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;

namespace hopperdraw
{
    // Explicit attributes keep selection-dependent effects (reveal, hatch ink, box fitting)
    // out of the remembered style. Cloud decoration and placement are absent; the
    // separate CloudArc setting remembers only the Cloud tool's preferred arc size.
    internal enum StyleAttribute
    {
        StrokeColor, Width, Dash, StrokeVisible, FillColor, FillOpacity, Hatch, HatchScale,
        HatchBackground, TextColor, Preset, Size, Bold, Italic
    }

    internal abstract class CurrentStyleSettings
    {
        internal abstract string Read(string key);
        internal abstract void Write(string key, string value);
        internal virtual void Flush() { }
    }

    internal sealed class GrasshopperCurrentStyleSettings : CurrentStyleSettings
    {
        internal override string Read(string key) => Grasshopper.Instances.Settings.GetValue(key, "");
        internal override void Write(string key, string value) => Grasshopper.Instances.Settings.SetValue(key, value);
        internal override void Flush() => Grasshopper.Instances.Settings.WritePersistentSettings();
    }

    internal sealed class CurrentStyle
    {
        private static readonly Lazy<CurrentStyle> ProcessStyle = new Lazy<CurrentStyle>(() => new CurrentStyle(new GrasshopperCurrentStyleSettings()));
        private static CurrentStyle _shared;
        internal static CurrentStyle Shared { get => _shared ?? ProcessStyle.Value; set => _shared = value; }
        private const string Prefix = "HopperDraw.CurrentStyle.";
        private readonly CurrentStyleSettings _settings;
        private FrameShape _geometry;
        private TextShape _text;
        private readonly List<Color> _recent = new List<Color>();
        internal IReadOnlyList<Color> Recent => _recent;
        internal event Action Changed;
        internal double LastCloudSize { get; private set; } = 48;
        internal void RememberCloud(double size)
        {
            if (size != 24 && size != 48 && size != 96) return;
            LastCloudSize = size; Save(); Changed?.Invoke();
        }

        internal CurrentStyle(CurrentStyleSettings settings)
        {
            _settings = settings;
            Defaults();
            foreach (StyleAttribute attribute in Enum.GetValues(typeof(StyleAttribute)))
            {
                Load(attribute, false);
                if (attribute != StyleAttribute.TextColor) Load(attribute, true);
            }
            if (double.TryParse(Read("CloudArc"), NumberStyles.Float, CultureInfo.InvariantCulture, out double arc) && (arc == 24 || arc == 48 || arc == 96)) LastCloudSize = arc;
            // The geometric stroke and text glyph use the same ink; the text border is separate.
            _text.TextColorOverride = _geometry.OverrideColor;
            foreach (var token in Read("Recent").Split(','))
                if (int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out int argb) &&
                    _recent.All(c => c.ToArgb() != argb) && _recent.Count < 5) _recent.Add(Color.FromArgb(argb));
        }

        private void Defaults()
        {
            _geometry = new FrameShape { ThicknessMultiplier = .5f };
            _text = new TextShape { ThicknessMultiplier = .5f };
            LastCloudSize = 48; // Reset returns the Cloud tool to its default M arc too
        }
        internal void Reset() { Defaults(); Save(); Changed?.Invoke(); }
        internal DrawShape GeometrySample() { var shape = new FrameShape(); Apply(shape); return shape; }
        internal TextShape TextSample() { var shape = new TextShape(); Apply(shape); return shape; }
        internal void Apply(DrawShape shape)
        {
            if (shape is TextShape text) { _text.CopyStyleTo(text); _text.CopyTextStyleTo(text); }
            else _geometry.CopyStyleTo(shape);
            shape.CloudSize = 0;
            if (!shape.SupportsFill) { shape.FillColor = null; shape.HatchBackground = null; }
        }

        internal void SetTextSize(TextStylePreset preset, double multiplier)
        {
            _text.StylePreset = preset; _text.SizeMultiplier = multiplier;
            Save(); Changed?.Invoke();
        }
        internal void Update(StyleAttribute attribute, object value, bool geometry, bool text)
        {
            if (!geometry && !text) return;
            if (attribute == StyleAttribute.TextColor || attribute == StyleAttribute.StrokeColor && geometry)
            {
                _geometry.OverrideColor = (Color?)value;
                _text.TextColorOverride = (Color?)value;
            }
            if (geometry) Set(_geometry, attribute, value);
            if (text) Set(_text, attribute, value);
            // Choosing a hatch needs ink to draw; same rule as applying a hatch to a shape.
            // Only on an edit: loading keeps a stored "no fill" as it is.
            if (attribute == StyleAttribute.Hatch)
                foreach (var shape in new DrawShape[] { geometry ? _geometry : null, text ? _text : null })
                    if (shape != null && shape.Hatch != HatchPattern.None && !shape.FillColor.HasValue) shape.FillColor = AnnotationPalette.Entries[0].Ink;
            // Choosing a stroke property means the next shape should show a stroke, even if
            // stroke-off was remembered earlier from a selection edit.
            if (geometry && (attribute == StyleAttribute.StrokeColor || attribute == StyleAttribute.Width || attribute == StyleAttribute.Dash))
                _geometry.StrokeVisible = true;
            Save(); Changed?.Invoke();
        }

        private static void Set(DrawShape shape, StyleAttribute attribute, object value)
        {
            switch (attribute)
            {
                case StyleAttribute.StrokeColor: shape.OverrideColor = (Color?)value; break;
                case StyleAttribute.Width: shape.ThicknessMultiplier = (float)value; break;
                case StyleAttribute.Dash: shape.LineType = (DashStyle)value; break;
                case StyleAttribute.StrokeVisible: shape.StrokeVisible = (bool)value; break;
                case StyleAttribute.FillColor: shape.FillColor = (Color?)value; break;
                case StyleAttribute.FillOpacity: shape.FillOpacity = (double)value; break;
                case StyleAttribute.Hatch: shape.Hatch = (HatchPattern)value; break;
                case StyleAttribute.HatchScale: shape.HatchScale = (double)value; break;
                case StyleAttribute.HatchBackground: shape.HatchBackground = (Color?)value; break;
                default:
                    if (!(shape is TextShape t)) return;
                    switch (attribute)
                    {
                        case StyleAttribute.TextColor: t.TextColorOverride = (Color?)value; break;
                        // Choosing a preset intentionally supplies its typography defaults too.
                        case StyleAttribute.Preset: t.SetPreset((TextStylePreset)value); break;
                        case StyleAttribute.Size: t.SizeMultiplier = (double)value; break;
                        case StyleAttribute.Bold: t.Bold = (bool)value; break;
                        case StyleAttribute.Italic: t.Italic = (bool)value; break;
                    }
                    break;
            }
        }

        internal void Remember(Color color)
        {
            _recent.RemoveAll(c => c.ToArgb() == color.ToArgb()); _recent.Insert(0, color);
            if (_recent.Count > 5) _recent.RemoveAt(5);
            Save(); Changed?.Invoke();
        }

        private string Read(string key)
        {
            try { return _settings?.Read(Prefix + key) ?? ""; }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("HopperDraw style setting skipped: " + ex.Message); return ""; }
        }
        private void Load(StyleAttribute attribute, bool text)
        {
            string raw = Read((text ? "Text." : "Shape.") + attribute);
            if (raw.Length == 0) return;
            object value = null;
            switch (attribute)
            {
                case StyleAttribute.StrokeColor:
                case StyleAttribute.TextColor:
                case StyleAttribute.FillColor:
                case StyleAttribute.HatchBackground:
                    if (raw != "none") { if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int argb)) return; value = Color.FromArgb(argb); }
                    break;
                case StyleAttribute.StrokeVisible:
                case StyleAttribute.Bold:
                case StyleAttribute.Italic:
                    if (!bool.TryParse(raw, out bool flag)) return; value = flag; break;
                case StyleAttribute.Dash:
                case StyleAttribute.Hatch:
                case StyleAttribute.Preset:
                    if (!int.TryParse(raw, out int index)) return;
                    Type type = attribute == StyleAttribute.Dash ? typeof(DashStyle) : attribute == StyleAttribute.Hatch ? typeof(HatchPattern) : typeof(TextStylePreset);
                    if (!Enum.IsDefined(type, index) || attribute == StyleAttribute.Dash && (index < 0 || index > 4)) return;
                    value = Enum.ToObject(type, index); break;
                default:
                    if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) || !StyleValidation.Finite(number)) return;
                    if (attribute == StyleAttribute.Width) { if (!StyleValidation.ValidMultiplier(number)) return; value = (float)number; }
                    else
                    {
                        if (attribute == StyleAttribute.FillOpacity ? number < 0 || number > 1 : attribute == StyleAttribute.Size ? !TextShape.ValidSize(number) : number <= 0 || number > 1000) return;
                        value = number;
                    }
                    break;
            }
            // Loading a preset must not reset independently persisted size/bold/italic.
            if (attribute == StyleAttribute.Preset && text) _text.StylePreset = (TextStylePreset)value;
            else Set(text ? (DrawShape)_text : _geometry, attribute, value);
        }

        private void Save()
        {
            if (_settings == null) return;
            try
            {
                _settings.Write(Prefix + "CloudArc", LastCloudSize.ToString(CultureInfo.InvariantCulture));
                WriteShape("Shape.", _geometry); WriteShape("Text.", _text);
                _settings.Write(Prefix + "Recent", string.Join(",", _recent.Select(c => c.ToArgb().ToString(CultureInfo.InvariantCulture))));
                _settings.Flush();
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("HopperDraw style settings not saved: " + ex.Message); }
        }
        private void WriteShape(string prefix, DrawShape shape)
        {
            void Write(StyleAttribute attribute, object value) => _settings.Write(Prefix + prefix + attribute,
                value is Color color ? color.ToArgb().ToString(CultureInfo.InvariantCulture) : value == null ? "none" :
                value is Enum ? Convert.ToInt32(value).ToString(CultureInfo.InvariantCulture) : Convert.ToString(value, CultureInfo.InvariantCulture));
            Write(StyleAttribute.StrokeColor, shape.OverrideColor); Write(StyleAttribute.Width, shape.ThicknessMultiplier);
            Write(StyleAttribute.Dash, shape.LineType); Write(StyleAttribute.StrokeVisible, shape.StrokeVisible);
            Write(StyleAttribute.FillColor, shape.FillColor); Write(StyleAttribute.FillOpacity, shape.FillOpacity);
            Write(StyleAttribute.Hatch, shape.Hatch); Write(StyleAttribute.HatchScale, shape.HatchScale); Write(StyleAttribute.HatchBackground, shape.HatchBackground);
            if (shape is TextShape text)
            {
                Write(StyleAttribute.Preset, text.StylePreset); Write(StyleAttribute.Size, text.SizeMultiplier);
                Write(StyleAttribute.Bold, text.Bold); Write(StyleAttribute.Italic, text.Italic);
            }
        }
    }
}
