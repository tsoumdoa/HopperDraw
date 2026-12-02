using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using GH_IO.Serialization;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Special;
using Rhino;

namespace hopperdraw
{
    /// <summary>Permanent, hidden loader for the pre-native component GUID. Never draws.</summary>
    public sealed class LegacyHopperDrawComponent : GH_Component, IGH_InstanceGuidDependent
    {
        public static readonly Guid TypeId = new Guid("D2E3F4A5-B6C7-8901-2345-67890ABCDEF0");
        private GH_LooseChunk _originalPayload;
        private LegacyPayload _payload;
        private string _warning;
        private bool _waiting, _conversionAttempted;
        internal LegacyPayload Payload => _payload;
        internal string ImportWarning => _warning;
        public override Guid ComponentGuid => TypeId;
        public override GH_Exposure Exposure => GH_Exposure.hidden;

        public LegacyHopperDrawComponent() : base("Hopper Draw", "HopperDraw", "Imports older HopperDraw annotations", "Display", "Canvas")
        {
            CreateAttributes();
        }

        protected override void RegisterInputParams(GH_InputParamManager p)
        {
            // Same order, types, names and defaults as 0.3.5-beta. GH_Component.Read owns
            // parameter archives, persistent data and source-wire restoration.
            p.AddBooleanParameter("Active", "A", "Enable annotation editing", GH_ParamAccess.item, true);
            p.AddBooleanParameter("Show", "S", "Show annotations", GH_ParamAccess.item, true);
            p.AddIntegerParameter("DrawMode", "M", "Drawing mode", GH_ParamAccess.item, 0);
            p.AddColourParameter("Color", "C", "Default annotation color", GH_ParamAccess.item, Color.Black);
            p.AddNumberParameter("Thickness", "T", "Base annotation thickness", GH_ParamAccess.item, 8.0);
            p.AddIntegerParameter("LineType", "L", "Annotation line type", GH_ParamAccess.item, 0);
            p.AddIntegerParameter("DrawOrder", "O", "Annotation order", GH_ParamAccess.item, 1);
        }

        protected override void RegisterOutputParams(GH_OutputParamManager p) { }
        protected override void SolveInstance(IGH_DataAccess data) => ReportWarning();

        public void InstanceGuidsChanged(SortedDictionary<Guid, Guid> map)
        {
            // GH remaps component/group IDs during paste/merge, before idle. Keep copied text
            // identities distinct from annotations already converted in the destination.
            if (_payload != null) ShapeSerializer.RegenerateIds(_payload.Shapes);
        }

        private void ReportWarning()
        {
            if (_warning != null) AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, _warning);
        }

        public override bool Read(GH_IReader reader)
        {
            if (!base.Read(reader)) return false;
            _payload = null;
            _warning = null;
            ClearRuntimeMessages();
            var original = reader.FindChunk("HopperDraw");
            _originalPayload = original == null ? null : ShapeSerializer.Capture(original);
            try { _payload = LegacyPayload.Read(original); }
            catch (Exception ex)
            {
                _warning = "HopperDraw: automatic conversion skipped; original annotation data preserved. " + ex.Message;
                ReportWarning();
            }
            // No document mutation or conversion here, including when GH reads an undo archive.
            // In particular, never reset _conversionAttempted on Read.
            return true;
        }

        public override bool Write(GH_IWriter writer)
        {
            if (!base.Write(writer)) return false;
            if (_originalPayload != null) ShapeSerializer.CopyChunk(_originalPayload, writer.CreateChunk("HopperDraw"));
            return true;
        }

        public override void AddedToDocument(GH_Document document)
        {
            base.AddedToDocument(document);
            if (!_waiting && !_conversionAttempted)
            {
                _waiting = true;
                RhinoApp.Idle += ImportOnIdle;
            }
        }

        public override void RemovedFromDocument(GH_Document document)
        {
            StopWaiting();
            base.RemovedFromDocument(document);
        }

        public override void DocumentContextChanged(GH_Document document, GH_DocumentContext context)
        {
            // Close releases the static idle subscription. Unloaded only means another
            // document is on the canvas, and must not cancel background conversion.
            if (context == GH_DocumentContext.Close) StopWaiting();
            base.DocumentContextChanged(document, context);
        }

        private void StopWaiting()
        {
            if (!_waiting) return;
            RhinoApp.Idle -= ImportOnIdle;
            _waiting = false;
        }

        internal void ImportOnIdle(object sender, EventArgs args)
        {
            // Rhino's UI idle runs after synchronous file read/merge/paste and ID remapping.
            // Unlike ScheduleSolution it does not require this document to be active/enabled,
            // and another solution cannot erase the pending callback. Never use ActiveCanvas.
            var document = OnPingDocument();
            if (document == null || !document.Objects.Contains(this)) { StopWaiting(); return; }
            if (document.SolutionDepth != 0 || document.SolutionState == GH_ProcessStep.Process) return;
            StopWaiting();
            if (_conversionAttempted || _payload == null) return;
            _conversionAttempted = true; // Set before any events/reentrancy; no conversion undo is recorded.
            try
            {
                var plan = new LegacyImportPlan(_payload, InstanceGuid, document.Objects.OfType<GH_Group>());
                plan.Apply(document, this);
                RhinoApp.WriteLine("HopperDraw: converted " + plan.Objects.Count + " annotations from an older version. Save the file to keep them.");
            }
            catch (Exception ex)
            {
                _warning = "HopperDraw: automatic conversion failed; original annotation data preserved. " + ex.Message;
                ReportWarning();
            }
        }
    }
}
