using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace hopperdraw
{
    internal static class AnnotationMenuBuilder
    {
        // The palette and persisted recent custom colours are shared with the style bar.
        internal static IReadOnlyList<Color> Recent => CurrentStyle.Shared.Recent;

        internal static readonly string[] DashNames = { "Solid", "Dash", "Dot", "Dash-dot", "Dash-dot-dot" };
        private static ToolStripMenuItem Item(ToolStripItemCollection items, string text, Action action, bool enabled = true, bool check = false, Image image = null)
        {
            var item = new ToolStripMenuItem(text, image, (s, e) => action?.Invoke()) { Name = text, Enabled = enabled, Checked = check }; items.Add(item); return item;
        }
        private static ToolStripMenuItem Sub(ToolStripItemCollection items, string text)
        {
            var item = new ToolStripMenuItem(text)
            {
                Name = text
            };
            items.Add(item);
            return item;
        }
        // Dispose a context menu and the preview bitmaps HopperDraw created for it.
        internal static void Release(ToolStrip menu)
        {
            if (menu == null || menu.IsDisposed) return;
            var images = new List<Image>();
            void Collect(ToolStripItemCollection items)
            {
                foreach (ToolStripItem item in items)
                {
                    if (item.Image != null) images.Add(item.Image);
                    if (item is ToolStripDropDownItem drop && drop.HasDropDownItems) Collect(drop.DropDownItems);
                }
            }
            Collect(menu.Items);
            menu.Dispose();
            foreach (var image in images) if (!Shared.Contains(image)) image.Dispose();
        }
        // Preview bitmaps are stateless and shared by every menu instance (GH's component menu is never released
        // through Release), so they are cached for the session and never disposed with a menu.
        private static readonly Dictionary<string, Bitmap> PreviewCache = new Dictionary<string, Bitmap>();
        private static readonly HashSet<Image> Shared = new HashSet<Image>();
        private static Bitmap Cached(string key, Func<Bitmap> create)
        {
            if (PreviewCache.TryGetValue(key, out var bitmap)) return bitmap;
            bitmap = create(); PreviewCache[key] = bitmap; Shared.Add(bitmap); return bitmap;
        }
        // Only the finite palette (named swatches, light grey, black stroke previews) is cached for the session.
        // Arbitrary custom/recent colours get a per-menu bitmap that Release disposes, so the cache stays bounded.
        private static bool Palette(Color color) => color.ToArgb() == Color.LightGray.ToArgb() || AnnotationPalette.Contains(color);
        private static Bitmap Preview(Color color, float width, DashStyle dash, bool swatch = false) => !Palette(color) ? CreatePreview(color, width, dash, swatch) :
            Cached("p:" + color.ToArgb() + ":" + width.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + (int)dash + ":" + swatch,
                () => CreatePreview(color, width, dash, swatch));
        private static Bitmap CreatePreview(Color color, float width, DashStyle dash, bool swatch)
        {
            var bitmap = new Bitmap(48, 18);
            using (var g = Graphics.FromImage(bitmap))
            using (var pen = new Pen(color, Math.Min(8, Math.Max(.5f, width))))
            using (var brush = new SolidBrush(color))
            {
                g.Clear(Color.FromArgb(245, 245, 245));
                if (swatch) { g.FillRectangle(brush, 4, 2, 40, 14); g.DrawRectangle(Pens.Gray, 4, 2, 40, 14); }
                else { pen.DashStyle = dash; g.DrawLine(pen, 2, 9, 46, 9); }
            }
            return bitmap;
        }
        internal static void Styles(ToolStripItemCollection items, Color? color, bool uniform, float? width, DashStyle? dash,
            Action<Color?> setColor, Action<float> setWidth, Action<DashStyle> setDash)
        {
            Action<Color?> choose = setColor;
            var colors = Sub(items, "Color");
            Palette(colors.DropDownItems, color, uniform, choose, false);
            var thickness = Sub(items, "Thickness");
            for (int i = 0; i < StyleTarget.Widths.Length; i++)
            {
                float value = StyleTarget.Widths[i];
                Item(thickness.DropDownItems, StyleTarget.WidthNames[i] + " (" + (8 * value).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " units)",
                    () => setWidth(value), true, width == value, Preview(Color.Black, value, DashStyle.Solid));
            }
            var line = Sub(items, "Line type");
            for (int i = 0; i < 5; i++)
            {
                var value = (DashStyle)i;
                Item(line.DropDownItems, DashNames[i], () => setDash(value), true, dash == value, Preview(Color.Black, 2, value));
            }
        }
        internal static void Remember(Color? color, CurrentStyle current = null)
        {
            if (!color.HasValue || AnnotationPalette.Contains(color.Value)) return;
            (current ?? CurrentStyle.Shared).Remember(color.Value);
        }
        // fill: the soft fills first, then the inks (a hatch is drawn in the fill colour and wants a strong one).
        private static void Palette(ToolStripItemCollection items, Color? color, bool uniform, Action<Color?> choose, bool none, bool fill = false)
        {
            if (none) Item(items, "None", () => choose(null), true, uniform && !color.HasValue);
            void Swatches(bool tint)
            {
                foreach (var entry in AnnotationPalette.Entries)
                {
                    var c = tint ? entry.Tint : entry.Ink;
                    Item(items, tint ? entry.TintName : entry.Name, () => choose(c), true,
                        uniform && color?.ToArgb() == c.ToArgb(), Preview(c, 1, DashStyle.Solid, true));
                }
            }
            if (fill) Swatches(true);
            Swatches(false);
            var recent = Sub(items, "Recent colors"); recent.Enabled = Recent.Count > 0;
            int recentIndex = 0;
            foreach (var c in Recent.ToArray()) Item(recent.DropDownItems, (++recentIndex).ToString() + " #" + c.ToArgb().ToString("X8"),
                () => choose(c), true, uniform && color?.ToArgb() == c.ToArgb(), Preview(c, 1, DashStyle.Solid, true));
            Item(items, "Custom…", () =>
            {
                using (var dialog = new ColorDialog { Color = color ?? Color.Black, FullOpen = true }) if (dialog.ShowDialog() == DialogResult.OK) choose(dialog.Color);
            });
        }
        // Hatch scale and background have no dock control yet; keep them reachable here.
        private static void HatchOptions(ToolStripItemCollection items, StyleTarget target)
        {
            // Same set the StyleTarget setters write, so a check mark means every affected shape matches.
            var eligible = target.FillShapes;
            bool Same<T>(Func<DrawShape, T> get) => eligible.Length > 0 && eligible.Select(get).Distinct().Count() == 1;
            var scale = Sub(items, "Hatch scale"); scale.Enabled = eligible.Length > 0;
            foreach (double value in new[] { .5, 1, 2, 4 }) Item(scale.DropDownItems, value.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "x",
                () => target.HatchScale(value), true, Same(l => l.HatchScale) && eligible[0].HatchScale == value);
            var background = Sub(items, "Hatch background"); background.Enabled = eligible.Length > 0;
            Item(background.DropDownItems, "Light grey", () => target.HatchBackground(Color.LightGray),
                true, Same(l => l.HatchBackground?.ToArgb()) && eligible[0].HatchBackground?.ToArgb() == Color.LightGray.ToArgb(),
                Preview(Color.LightGray, 1, DashStyle.Solid, true));
            Palette(background.DropDownItems, eligible.FirstOrDefault()?.HatchBackground, Same(l => l.HatchBackground?.ToArgb()),
                target.HatchBackground, true, true);
        }
        internal static void Selection(ToolStripItemCollection items, NativeShapeObject[] selected, DrawingSession session)
        {
            var target = new SelectionTarget(selected, session.CurrentStyle); var leaves = target.Shapes;
            if (selected.Length == 1 && selected[0].Shape is TextShape text)
                Item(items, "Edit text…", () => session.EditText(text));
            Item(items, "Behind wires", () => AnnotationCommands.Layer(selected, false), leaves.Length > 0, selected.All(o => !o.OnTop));
            Item(items, "On top", () => AnnotationCommands.Layer(selected, true), leaves.Length > 0, selected.All(o => o.OnTop));
            if (target.FillShapes.Any(l => l.Hatch != HatchPattern.None)) HatchOptions(items, target);
            Item(items, "Reset style", target.ResetStyle);
            AnnotationMenuKeys.Apply(items);
        }

    }
}
