# Build the complete 744baf6 source tree in a temporary folder outside the repo.
# The real old HopperDraw component writes both the envelope and shape records.
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
$taskTempRoot = Join-Path ([IO.Path]::GetTempPath()) ('hopperdraw-v1-fixtures-' + [guid]::NewGuid())
New-Item -ItemType Directory -Path $taskTempRoot | Out-Null
Push-Location $repo
try {
    $archive = Join-Path $taskTempRoot 'source.zip'
    git archive --format=zip --output=$archive 744baf6
    if ($LASTEXITCODE -ne 0) { throw 'Cannot archive the full v1 tree' }
    $oldRoot = Join-Path $taskTempRoot 'v1'
    Expand-Archive -LiteralPath $archive -DestinationPath $oldRoot
    # Compile all old production files unchanged, in the same assembly as the harness.
    # Only deterministic fixture inputs are shared with today's tests, never model code.
    $tests = Get-Content (Join-Path $repo 'Tests/Serialization/LegacyImportTests.cs') -Raw
    $start = $tests.IndexOf('    internal static List<DrawShape> SourceShapes()')
    $end = $tests.IndexOf('    internal static GH_Archive Fixture(', $start)
    $inputs = 'using System; using System.Collections.Generic; using System.Drawing; using System.Drawing.Drawing2D; using System.Linq; using hopperdraw; using Rhino.Geometry; internal static class FixtureInputs {' + $tests.Substring($start, $end - $start) + '}'
    Set-Content (Join-Path $taskTempRoot 'FixtureInputs.cs') $inputs
    $project = @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><EnableDefaultCompileItems>false</EnableDefaultCompileItems><OutputType>Exe</OutputType><TargetFramework>net48</TargetFramework><UseWindowsForms>true</UseWindowsForms><LangVersion>latest</LangVersion><StartupObject>LegacyFixtureGenerator</StartupObject><ShouldRemoveRhinoReferences>false</ShouldRemoveRhinoReferences></PropertyGroup>
  <ItemGroup>
    <Compile Include="Generator.cs" /><Compile Include="FixtureInputs.cs" />
    <Compile Include="$oldRoot/*.cs" />
    <Compile Include="$oldRoot/Enums/*.cs" /><Compile Include="$oldRoot/Shapes/*.cs" />
    <Compile Include="$oldRoot/Utilities/*.cs" />
    <EmbeddedResource Include="$oldRoot/icon.png" />
    <PackageReference Include="Grasshopper" Version="8.0.23304.9001" />
    <PackageReference Include="System.Resources.Extensions" Version="4.6.0" />
  </ItemGroup>
</Project>
"@
    Set-Content (Join-Path $taskTempRoot 'Generator.csproj') $project
    Set-Content (Join-Path $taskTempRoot 'Generator.cs') @'
using System;
using System.IO;
using System.Collections.Generic;
using System.Drawing;
using GH_IO;
using GH_IO.Serialization;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Parameters;
using Grasshopper.Kernel.Types;
using hopperdraw;

internal static class LegacyFixtureGenerator
{
    private sealed class RawArchiveObject : GH_ISerializable
    {
        internal GH_LooseChunk Raw;
        public bool Write(GH_IWriter writer) { ShapeSerializer.CopyChunk(Raw, writer); return true; }
        public bool Read(GH_IReader reader) => false;
    }
    [STAThread] private static void Main(string[] args)
    {
        foreach (string name in new[] { "v1-all-shapes", "v1-nested-groups", "v1-malformed", "unsupported-version", "missing-payload" })
        {
            var component = new HopperDraw { BorderColor = Color.DarkSlateBlue, LineThickness = 12, DrawOrder = 1, Visible = false };
            ((Param_Boolean)component.Params.Input[0]).PersistentData.Clear(); ((Param_Boolean)component.Params.Input[0]).SetPersistentData(new GH_Boolean(false));
            ((Param_Boolean)component.Params.Input[1]).PersistentData.Clear(); ((Param_Boolean)component.Params.Input[1]).SetPersistentData(new GH_Boolean(false));
            ((Param_Integer)component.Params.Input[2]).PersistentData.Clear(); ((Param_Integer)component.Params.Input[2]).SetPersistentData(new GH_Integer(3));
            ((Param_Colour)component.Params.Input[3]).PersistentData.Clear(); ((Param_Colour)component.Params.Input[3]).SetPersistentData(new GH_Colour(Color.Coral));
            ((Param_Number)component.Params.Input[4]).PersistentData.Clear(); ((Param_Number)component.Params.Input[4]).SetPersistentData(new GH_Number(12.5));
            ((Param_Integer)component.Params.Input[5]).PersistentData.Clear(); ((Param_Integer)component.Params.Input[5]).SetPersistentData(new GH_Integer(4));
            ((Param_Integer)component.Params.Input[6]).PersistentData.Clear(); ((Param_Integer)component.Params.Input[6]).SetPersistentData(new GH_Integer(1));
            var source = new Param_Boolean(); source.CreateAttributes();
            source.Attributes.NewInstanceGuid(new Guid("20000000-0000-0000-0000-000000000001"));
            component.Params.Input[0].AddSource(source);
            var shapes = FixtureInputs.SourceShapes();
            if (name == "v1-nested-groups")
            {
                var inner = new DrawShapeGroup { PersistentId = new Guid("30000000-0000-0000-0000-000000000001") };
                inner.Children.AddRange(shapes.GetRange(2, shapes.Count - 2));
                var outer = new DrawShapeGroup { PersistentId = new Guid("30000000-0000-0000-0000-000000000002") };
                outer.Children.Add(shapes[1]); outer.Children.Add(inner);
                shapes = new List<DrawShape> { shapes[0], outer };
            }
            component.Shapes = shapes;
            var raw = new GH_LooseChunk("Component"); component.Write(raw);
            var payload = (GH_Chunk)raw.FindChunk("HopperDraw");
            if (name == "missing-payload") raw.RemoveChunk(payload);
            else
            {
                if (name == "unsupported-version") { payload.RemoveItem("FormatVersion"); payload.SetInt32("FormatVersion", 77); }
                if (name == "v1-malformed") ((GH_IWriter)((GH_IReader)payload).FindChunk("Shapes").FindChunk("Shape", 1)).RemoveItem("X");
                if (name == "v1-malformed" || name == "unsupported-version")
                {
                    payload.SetString("FutureEnvelope", "retain this exactly");
                    payload.CreateChunk("Unknown", 9).SetByteArray("Bytes", new byte[] { 0, 12, 255 });
                }
            }
            var archive = new GH_Archive(); archive.AppendObject(new RawArchiveObject { Raw = raw }, "Legacy");
            File.WriteAllText(Path.Combine(args[0], name + ".xml"), archive.Serialize_Xml());
            Console.WriteLine("Generated " + name);
        }
    }
}
'@
    dotnet run --project (Join-Path $taskTempRoot 'Generator.csproj') -c Release -- $PSScriptRoot
    if ($LASTEXITCODE -ne 0) { throw 'Fixture generation failed' }
    Write-Host "Generator sources retained at $taskTempRoot"
} finally { Pop-Location }
