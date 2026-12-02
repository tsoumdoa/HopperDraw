# Rebuild fixture archives with the actual v1 serializer from 744baf6, in a temporary
# project outside the repository. The production reader is never used to write shapes.
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
$taskTempRoot = Join-Path ([IO.Path]::GetTempPath()) ('hopperdraw-v1-fixtures-' + [guid]::NewGuid())
New-Item -ItemType Directory -Path $taskTempRoot | Out-Null
Push-Location $repo
try {
    $old = (git show 744baf6:Shapes/ShapeSerializer.cs) -join "`n"
    if ($LASTEXITCODE -ne 0) { throw 'Cannot read v1 serializer' }
    Set-Content (Join-Path $taskTempRoot 'V1Serializer.cs') ($old.Replace('internal static class ShapeSerializer', 'internal static class FixtureV1Serializer'))
    git show 744baf6:Shapes/DrawShapeGroup.cs | Set-Content (Join-Path $taskTempRoot 'DrawShapeGroup.cs')
    $project = @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net48</TargetFramework><UseWindowsForms>true</UseWindowsForms><LangVersion>latest</LangVersion><StartupObject>LegacyFixtureGenerator</StartupObject><ShouldRemoveRhinoReferences>false</ShouldRemoveRhinoReferences></PropertyGroup>
  <ItemGroup>
    <Compile Include="$repo/Tests/Serialization/*.cs" />
    <Compile Include="$repo/AnnotationPriority.cs" />
    <Compile Include="$repo/Enums/*.cs" /><Compile Include="$repo/Shapes/*.cs" />
    <Compile Include="$repo/Utilities/*.cs" /><Compile Include="$repo/Legacy/*.cs" />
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

namespace hopperdraw { internal static class HopperDraw { internal static int GetNextId() => 1; } }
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
            var shim = new LegacyHopperDrawComponent();
            ((Param_Boolean)shim.Params.Input[0]).PersistentData.Clear(); ((Param_Boolean)shim.Params.Input[0]).SetPersistentData(new GH_Boolean(false));
            ((Param_Boolean)shim.Params.Input[1]).PersistentData.Clear(); ((Param_Boolean)shim.Params.Input[1]).SetPersistentData(new GH_Boolean(false));
            ((Param_Integer)shim.Params.Input[2]).PersistentData.Clear(); ((Param_Integer)shim.Params.Input[2]).SetPersistentData(new GH_Integer(3));
            ((Param_Colour)shim.Params.Input[3]).PersistentData.Clear(); ((Param_Colour)shim.Params.Input[3]).SetPersistentData(new GH_Colour(Color.Coral));
            ((Param_Number)shim.Params.Input[4]).PersistentData.Clear(); ((Param_Number)shim.Params.Input[4]).SetPersistentData(new GH_Number(12.5));
            ((Param_Integer)shim.Params.Input[5]).PersistentData.Clear(); ((Param_Integer)shim.Params.Input[5]).SetPersistentData(new GH_Integer(4));
            ((Param_Integer)shim.Params.Input[6]).PersistentData.Clear(); ((Param_Integer)shim.Params.Input[6]).SetPersistentData(new GH_Integer(1));
            var source = new Param_Boolean(); source.CreateAttributes();
            source.Attributes.NewInstanceGuid(new Guid("20000000-0000-0000-0000-000000000001"));
            shim.Params.Input[0].AddSource(source);
            var raw = new GH_LooseChunk("Component"); shim.Write(raw);
            if (name != "missing-payload")
            {
                var payload = raw.CreateChunk("HopperDraw");
                payload.SetInt32("FormatVersion", name == "unsupported-version" ? 77 : 1);
                payload.SetInt32("Color", Color.DarkSlateBlue.ToArgb());
                payload.SetDouble("Thickness", 12);
                payload.SetInt32("DrawOrder", 1);
                payload.SetBoolean("Visible", false);
                var shapes = LegacyImportTests.SourceShapes();
                if (name == "v1-nested-groups")
                {
                    var inner = new DrawShapeGroup { PersistentId = new Guid("30000000-0000-0000-0000-000000000001") };
                    inner.Children.AddRange(shapes.GetRange(2, 4));
                    var outer = new DrawShapeGroup { PersistentId = new Guid("30000000-0000-0000-0000-000000000002") };
                    outer.Children.Add(shapes[1]); outer.Children.Add(inner);
                    shapes = new List<DrawShape> { shapes[0], outer };
                }
                FixtureV1Serializer.WriteShapeList(payload, "Shapes", shapes);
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
