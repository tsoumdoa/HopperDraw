using System;
using System.Drawing;
using System.Linq;
using Grasshopper.Kernel;

namespace hopperdraw
{
    /// <summary>Explicit, document-local opt-in to the drawing UI.</summary>
    public sealed class HopperDrawComponent : GH_Component
    {
        public static readonly Guid TypeId = new Guid("9a4f78bf-e17c-4911-91b5-ae3be0b93ef6");
        public HopperDrawComponent() : base("Hopper Draw", "HD",
            "Place this component to enable drawing. Press D D on the canvas to draw; Esc returns to Select, then closes the strip.", "Params", "Util")
        { Message = "D D to draw"; }
        public override Guid ComponentGuid => TypeId;
        protected override void RegisterInputParams(GH_InputParamManager p) { }
        protected override void RegisterOutputParams(GH_OutputParamManager p) { }
        public override void AddedToDocument(GH_Document document)
        {
            base.AddedToDocument(document);
            // GH file read adds objects without ObjectsAdded. Start observing even
            // before any canvas exists; Context.Open refreshes the completed read.
            DrawingGate.Observe(document)?.Refresh();
        }
        public override bool Read(GH_IO.Serialization.GH_IReader reader)
        {
            bool read = base.Read(reader);
            // Undo can restore Locked directly without raising ObjectChanged.
            DrawingGate.Observe(OnPingDocument())?.Refresh();
            return read;
        }
        protected override void SolveInstance(IGH_DataAccess da) => UpdateRemarks();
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
}
