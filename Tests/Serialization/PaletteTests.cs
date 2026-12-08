using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using hopperdraw;

internal static class PaletteTests
{
    private sealed class Target : StyleTarget
    {
        private readonly DrawShape[] _shapes;
        internal Target(params DrawShape[] shapes) : base(null) { _shapes = shapes; }
        internal override Color Basis => Color.Black;
        internal override DrawShape[] Shapes => _shapes;
        protected override void Apply(string name, Action<DrawShape> change, bool fill = false, bool cloud = false)
        { foreach (var shape in cloud ? CloudShapes : fill ? FillShapes : Shapes) change(shape); }
        protected override void ApplyText(string name, Action<TextShape> change)
        { foreach (var text in Texts) change(text); }
    }

    internal static void Run()
    {
        Program.Test("palette has the exact eleven ordered inks, matching tints and nine keys", () =>
        {
            string[] names = { "Black", "Red", "Magenta", "Blue", "Green", "Orange", "Yellow", "Cyan", "Purple", "Grey", "White" };
            int[] inks = { 0x111111, 0xE5171F, 0xD800C0, 0x0B5FFF, 0x00912E, 0xF26B00, 0xFFD400, 0x00A0C6, 0x7B3FF2, 0x6B7280, 0xFFFFFF };
            int[] tints = { 0xFFFFFF, 0xFFC9C9, 0xFFC4F4, 0xC4DAFF, 0xBDEFC8, 0xFFD9B0, 0xFFF3A3, 0xB8ECF7, 0xDDD0FF, 0xE6E8EB, 0xF5F5F5 };
            Program.Check(AnnotationPalette.Entries.Count == names.Length, "palette count");
            for (int i = 0; i < names.Length; i++)
            {
                var entry = AnnotationPalette.Entries[i];
                Program.Check(entry.Name == names[i] && entry.Ink.ToArgb() == (unchecked((int)0xFF000000) | inks[i]) &&
                    entry.Tint.ToArgb() == (unchecked((int)0xFF000000) | tints[i]), "wrong entry " + i);
                Program.Check(entry.Key == (i < 9 ? (int?)(i + 1) : null), "wrong key " + entry.Name);
            }
            Program.Check(StyleKeys.Colors == 9 && StyleKeys.Digits == "1–9", "shortcut range");
        });
        Program.Test("palette shortcut modifiers are exact on the canvas and while typing", () =>
        {
            foreach (bool typing in new[] { false, true })
                for (int bits = 0; bits < 8; bits++)
                    for (int digit = 0; digit <= 9; digit++)
                    {
                        Keys mods = ((bits & 1) != 0 ? Keys.Shift : Keys.None) | ((bits & 2) != 0 ? Keys.Control : Keys.None) |
                            ((bits & 4) != 0 ? Keys.Alt : Keys.None);
                        bool expected = (mods & ~Keys.Shift) == (typing ? Keys.Control : Keys.None);
                        bool matched = StyleKeys.Match((Keys)((int)Keys.D0 + digit) | mods, typing, out var key);
                        Program.Check(matched == expected, "modifier acceptance: " + typing + "/" + mods + "/" + digit);
                        if (matched) Program.Check(key.Row == StyleKeyRow.Number && key.Index == digit && key.Fill == ((bits & 1) != 0), "wrong command");
                    }
            Program.Check(!StyleKeys.Match(Keys.NumPad1, false, out _) && !StyleKeys.Match(Keys.A, false, out _), "unrelated key captured");
        });
        Program.Test("palette commands set strokes, text and tints; zero aliases explicit black or no fill", () =>
        {
            var frame = new FrameShape(); var text = new TextShape();
            var stroke = new Target(frame); var glyph = new Target(text);
            Program.Check(!frame.OverrideColor.HasValue && !text.TextColorOverride.HasValue, "defaults changed on construction");
            for (int digit = 0; digit <= 9; digit++)
            {
                var entry = AnnotationPalette.ForKey(digit);
                Program.Check(stroke.Run(new StyleKey(StyleKeyRow.Number, digit)) == "Color: " + entry.Name && frame.OverrideColor == entry.Ink, "stroke key " + digit);
                Program.Check(glyph.Run(new StyleKey(StyleKeyRow.Number, digit)) == "Text color: " + entry.Name && text.TextColorOverride == entry.Ink, "text key " + digit);
                foreach (var target in new[] { stroke, glyph })
                {
                    target.Run(new StyleKey(StyleKeyRow.Number, digit, true));
                    Program.Check(target.Shapes[0].FillColor == (digit == 0 ? (Color?)null : entry.Tint), "fill key " + digit);
                }
            }
            Program.Check(stroke.Run(new StyleKey(StyleKeyRow.Number, 10)) == null && glyph.Run(new StyleKey(StyleKeyRow.Number, -1)) == null, "unkeyed colour addressable");
            var line = new Target(new LineShape());
            Program.Check(line.Run(new StyleKey(StyleKeyRow.Number, 9, true)) == null, "open line got fill");
        });
        Program.Test("menu palettes retain ordered swatches and unique mnemonics in every submenu", () =>
        {
            using (var canvas = new Grasshopper.GUI.Canvas.GH_Canvas())
            using (var menu = new ContextMenuStrip())
            {
                var controller = CanvasAnnotationController.Attach(canvas, () => false);
                try
                {
                    var frame = new NativeShapeObject(new FrameShape(), Color.Black, 8);
                    var text = new NativeShapeObject(new TextShape(), Color.Black, 8);
                    AnnotationMenuBuilder.Selection(menu.Items, new[] { frame, text }, new DrawingSession(canvas, controller, new CurrentStyle(null)));
                    CheckMnemonics(menu.Items);
                    var stroke = menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Name == "Stroke");
                    var colors = stroke.DropDownItems.OfType<ToolStripMenuItem>().Single(i => i.Name == "Color");
                    Program.Check(colors.DropDownItems.OfType<ToolStripMenuItem>().Take(11).Select(i => i.Name).SequenceEqual(AnnotationPalette.Entries.Select(e => e.Name)), "menu ink order");
                    Program.Check(!AllItems(menu.Items).Any(i => i.Name.IndexOf("default black", StringComparison.OrdinalIgnoreCase) >= 0), "duplicate black in menu");
                    var fill = menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Name == "Fill");
                    Program.Check(fill.DropDownItems.OfType<ToolStripMenuItem>().Skip(1).Take(22).Select(i => i.Name).SequenceEqual(
                        AnnotationPalette.Entries.Select(e => e.TintName).Concat(AnnotationPalette.Entries.Select(e => e.Name))), "menu tint/ink order");
                    Program.Check(!frame.Shape.OverrideColor.HasValue && !((TextShape)text.Shape).TextColorOverride.HasValue, "opening menu rewrote default black");
                }
                finally { AnnotationMenuBuilder.Release(menu); controller.Dispose(); }
            }
        });
        Program.Test("flyouts have one black, eleven tints, hatch inks, recent/custom colours and separate digit bounds", () =>
        {
            var savedStyle = CurrentStyle.Shared;
            try
            {
                CurrentStyle.Shared = new CurrentStyle(null);
                AnnotationMenuBuilder.Remember(Color.FromArgb(17, 34, 51));
                AnnotationMenuBuilder.Remember(AnnotationPalette.Entries[0].Ink);
                using (var host = new Control { Size = new Size(640, 800) })
                using (var bar = new StyleBar())
                {
                    var shape = new FrameShape(); var state = new StyleBarState { Target = new Target(shape) };
                    bar.Attach(host); bar.Source = () => state; bar.Sync();
                    foreach (var part in new[] { StyleBar.Part.Stroke, StyleBar.Part.Fill })
                    {
                        CurrentStyle.Shared = new CurrentStyle(null);
                        AnnotationMenuBuilder.Remember(Color.FromArgb(17, 34, 51));
                        AnnotationMenuBuilder.Remember(AnnotationPalette.Entries[0].Ink);
                        bar.CloseFlyout(); bar.Activate(bar.Items.Single(i => i.Part == part));
                        var cells = bar.Flyout.Cells;
                        bool fill = part == StyleBar.Part.Fill;
                        var swatches = cells.Where(c => AnnotationPalette.Entries.Any(e => c.Tip == (fill ? e.TintName : e.Name))).ToArray();
                        Program.Check(swatches.Length == 11, "swatch count");
                        for (int i = 0; i < 11; i++)
                        {
                            var entry = AnnotationPalette.Entries[i]; var cell = swatches[i];
                            Program.Check(cell.Legend == (entry.Key?.ToString() ?? ""), "digit missing or extra");
                            Program.Check((cell.Key != null) == entry.Key.HasValue, "shortcut missing or extra");
                            Program.Check(cell.BodyBounds(bar.S).Bottom <= cell.LegendBounds(bar.S).Top && cell.LegendBounds(bar.S).Height == 14 * bar.S, "digit overlaps colour");
                            cell.Click();
                            Program.Check((fill ? shape.FillColor : shape.OverrideColor) == (fill ? entry.Tint : entry.Ink), "wrong swatch action");
                        }
                        Program.Check(cells.Count(c => c.Tip == "None") == 1 && cells.Count(c => c.Tip == "Custom…") == 1, "none/custom missing");
                        Program.Check(cells.Count(c => c.Tip != null && c.Tip.StartsWith("Recent #")) == 1, "recent palette duplicate");
                        Program.Check(!cells.Any(c => c.Tip == "Default black"), "duplicate default black");
                        Program.Check(cells.Count(c => c.Tip != null && c.Tip.EndsWith(" as ink")) == (fill ? 6 : 0), "hatch inks missing");
                        CheckBounds(cells, bar.Flyout.Width);
                        if (fill) Program.Check(cells.Single(c => c.Tip == "None").Key == "Shift+0", "no-fill shortcut missing");
                        else Program.Check(swatches[0].Key == "1 / 0", "black alias missing");
                        cells.Single(c => c.Tip != null && c.Tip.StartsWith("Recent #")).Click();
                        Program.Check((fill ? shape.FillColor : shape.OverrideColor) == Color.FromArgb(17, 34, 51), "recent action");
                        bar.PickColor = initial => Color.Coral;
                        cells.Single(c => c.Tip == "Custom…").Click();
                        Program.Check((fill ? shape.FillColor : shape.OverrideColor) == Color.Coral, "custom action");
                    }
                    bar.CloseFlyout(); host.Size = new Size(160, 230); bar.Sync();
                    bar.Activate(bar.Items.Single(i => i.Part == StyleBar.Part.Fill));
                    Program.Check(bar.Flyout.Bounds.Left >= 0 && bar.Flyout.Bounds.Right <= host.Width && bar.Flyout.Bounds.Bottom <= host.Height, "narrow flyout outside canvas");
                    CheckBounds(bar.Flyout.Cells, bar.Flyout.Width);
                    bar.Flyout.ScrollBy(int.MaxValue);
                    Program.Check(bar.Flyout.ScrollOffset > 0 && bar.Flyout.Cells.Max(c => c.Bounds.Bottom) - bar.Flyout.ScrollOffset <= bar.Flyout.ViewportHeight, "cannot scroll to final row");
                    bar.Flyout.ScrollBy(-int.MaxValue);
                    Program.Check(bar.Flyout.ScrollOffset == 0, "cannot return to first row");
                    bar.CloseFlyout(); host.Size = new Size(640, 800);
                    var text = new TextShape(); state = new StyleBarState { Target = new Target(text), Typing = true }; bar.Sync();
                    bar.Activate(bar.Items.Single(i => i.Part == StyleBar.Part.TextColor));
                    var purple = bar.Flyout.Cells.Single(c => c.Tip == "Purple");
                    Program.Check(purple.Key == "Ctrl+9" && purple.Legend == "9", "typing colour shortcut");
                    bar.Choose(purple);
                    Program.Check(text.TextColorOverride == AnnotationPalette.Entries[8].Ink && !bar.FlyoutOpen, "text swatch action");
                    Program.Check(!new FrameShape().OverrideColor.HasValue, "default black was normalized");
                }
            }
            finally { CurrentStyle.Shared = savedStyle; }
        });
        Program.Test("swatch legends stay below colour bounds at 100, 150, 200 and 250 percent DPI", () =>
        {
            foreach (float scale in new[] { 1f, 1.5f, 2f, 2.5f })
                foreach (float inner in new[] { 192f, 144f, 96f })
                {
                    var layout = new FlyoutLayout(scale, inner);
                    int columns = Math.Max(1, Math.Min(6, (int)((inner + FlyoutLayout.Gap) / 28)));
                    layout.Heading("Color");
                    foreach (var entry in AnnotationPalette.Entries)
                    {
                        var cell = layout.Add(layout.Share(columns), 38); cell.Legend = entry.Key?.ToString() ?? "";
                        Program.Check(cell.Bounds.Contains(cell.BodyBounds(scale)) && cell.Bounds.Contains(cell.LegendBounds(scale)), "content outside cell");
                        Program.Check(cell.BodyBounds(scale).Height == 24 * scale && cell.LegendBounds(scale).Top >= cell.BodyBounds(scale).Bottom, "scaled legend overlaps");
                    }
                    CheckBounds(layout.Cells, layout.Size.Width);
                }
        });
    }

    private static IEnumerable<ToolStripMenuItem> AllItems(ToolStripItemCollection items) => items.OfType<ToolStripMenuItem>()
        .SelectMany(i => new[] { i }.Concat(AllItems(i.DropDownItems)));
    private static void CheckMnemonics(ToolStripItemCollection items)
    {
        var used = new HashSet<char>();
        foreach (var item in items.OfType<ToolStripMenuItem>())
        {
            char key = AnnotationMenuKeys.Mnemonic(item.Text);
            Program.Check(key != '\0' && used.Add(key), "missing/duplicate mnemonic: " + item.Text);
            CheckMnemonics(item.DropDownItems);
        }
    }
    private static void CheckBounds(IReadOnlyList<FlyoutCell> cells, int width)
    {
        foreach (var cell in cells)
        {
            Program.Check(cell.Bounds.Left >= 0 && cell.Bounds.Right <= width + .01f, "cell outside panel: " + cell.Tip);
            foreach (var other in cells.Where(c => !ReferenceEquals(c, cell)))
                Program.Check(!cell.Bounds.IntersectsWith(other.Bounds), "overlapping cells: " + cell.Tip + "/" + other.Tip);
        }
    }
}
