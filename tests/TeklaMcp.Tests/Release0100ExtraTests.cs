using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using TeklaMcp.Core;
using TeklaMcp.Core.FileExchange;
using TeklaMcp.Core.Ifc;
using TeklaMcp.Core.Models;
using TeklaMcp.Core.Organizer;
using TeklaMcp.Mock;
using Xunit;

namespace TeklaMcp.Tests;

public sealed class Release0100ExtraTests
{
    [Fact]
    public void OperationTracker_AllowsConcurrentReads_BlocksOverlappingWrites()
    {
        OperationTracker.ResetForTests();
        Assert.True(OperationTracker.TryBegin("read1", false, out var r1, out var b1));
        Assert.Null(b1);
        Assert.True(OperationTracker.TryBegin("read2", false, out var r2, out var b2));
        Assert.Null(b2);
        Assert.True(OperationTracker.TryBegin("write1", true, out var w1, out var b3));
        Assert.Null(b3);
        Assert.False(OperationTracker.TryBegin("write2", true, out var w2, out var b4));
        Assert.Null(w2);
        Assert.NotNull(b4);
        Assert.Equal("write1", b4!.ToolName);
        Assert.Equal(3, OperationTracker.Snapshot().Count);

        OperationTracker.End(w1);
        Assert.True(OperationTracker.TryBegin("write2", true, out var w3, out _));
        OperationTracker.End(w3);
        OperationTracker.End(r1);
        OperationTracker.End(r2);
        Assert.Empty(OperationTracker.Snapshot());
    }

    [Fact]
    public void RemotingChannelNames_TryFindSingleChangedModelChannel_HandlesRestartAndAmbiguity()
    {
        var single = new[] { "Tekla.Structures.Model-Console:2021.0.0.0", "Tekla.Structures-Console:2021.0.0.0" };
        Assert.True(RemotingChannelNames.TryFindSingleChangedModelChannel(
            single, 2021, "Tekla.Structures.Model-:2021.0.0.0", out var found, out var note));
        Assert.Equal("Tekla.Structures.Model-Console:2021.0.0.0", found);
        Assert.Contains("changed", note ?? "", StringComparison.OrdinalIgnoreCase);

        var two = new[] { "Tekla.Structures.Model-Console:2021.0.0.0", "Tekla.Structures.Model-Console-9999:2021.0.0.0" };
        Assert.False(RemotingChannelNames.TryFindSingleChangedModelChannel(
            two, 2021, "Tekla.Structures.Model-:2021.0.0.0", out var amb, out var ambNote));
        Assert.Null(amb);
        Assert.Contains("multiple", ambNote ?? "", StringComparison.OrdinalIgnoreCase);

        // 2024+ never switches via named pipes
        Assert.False(RemotingChannelNames.TryFindSingleChangedModelChannel(single, 2026, "old", out _, out _));
    }

    [Fact]
    public void ViewAttributesCodec_PreservesUtf8XmlBytes_AndRoundTripsCp1251Filters()
    {
        var utf8XmlLine = Encoding.UTF8.GetBytes("ViewLabelMarkA1.ContentString \"<?xml version=\\\"1.0\\\" encoding=\\\"UTF-8\\\"?><Label>План КМ</Label>\"\r\n");
        var header = ViewAttributesCodec.EncodeCp1251("encoding 1251\r\nview_scale 50.000000\r\nStyleName \"Монорельс\"\r\n");
        var raw = header.Concat(utf8XmlLine).ToArray();

        var patched = ViewAttributesCodec.PatchViBytes(raw, new Dictionary<string, string>
        {
            ["view_scale"] = "100.000000",
            ["vnpm.create"] = "1",
        });

        var patchedTextUtf8 = Encoding.UTF8.GetString(patched);
        Assert.Contains("План КМ", patchedTextUtf8); // UTF-8 XML bytes kept intact!
        var settings = ViewAttributesCodec.ParseViSettings(patched);
        Assert.Equal("100.000000", settings["view_scale"]);
        Assert.Equal("1", settings["vnpm.create"]);
        Assert.Equal("Монорельс", settings["StyleName"]); // CP1251 Cyrillic decoded!

        var rules = new List<ViewFilterRule>
        {
            new() { OpenParens = 2, Property = "name", Operator = "==", Value = "Лист", CloseParens = 1, Logic = "&&" },
            new() { Property = "class", Operator = "==", Value = "3", CloseParens = 1, Logic = "||" },
        };
        var fltBytes = ViewAttributesCodec.SerializeFilterRules(rules, out var warnings);
        Assert.Contains(warnings, w => w.Contains("Nested parentheses"));
        var parsed = ViewAttributesCodec.ParseFilterRules(fltBytes);
        Assert.Equal(2, parsed.Count);
        Assert.True(parsed[0].Enabled);
        Assert.Equal("co_part", parsed[0].Category);
        Assert.Equal("proNAME", parsed[0].Property);
        Assert.Equal("Лист", parsed[0].Value);
        Assert.Equal("proCLASS", parsed[1].Property);
        Assert.Equal("3", parsed[1].Value);
    }

    [Fact]
    public void WireframeBuilder_MergesNodesWithinTolerance_AndSerializesJson()
    {
        var wb = new WireframeBuilder(5.0);
        wb.AddMember("g1", 1, "Beam", "B1", "HEA300", "S355", "1", 10, "B-1",
            new Point3D(0, 0, 0), new Point3D(6000, 0, 0), 0);
        wb.AddMember("g2", 2, "Beam", "B2", "HEA300", "S355", "1", 10, "B-2",
            new Point3D(6002, 1, 0), new Point3D(6000, 4000, 0), 90);

        Assert.Equal(3, wb.NodeCount); // shared corner merged!
        Assert.Equal(2, wb.MemberCount);
        var json = wb.ToJson("test.db1");
        Assert.Contains("\"modelName\": \"test.db1\"", json);
        Assert.Contains("\"HEA300\"", json);
    }

    [Fact]
    public void OrganizerXmlParser_ParsesTemplatesAndFlagsMissingMembershipAndFormulas()
    {
        const string tplXml = """
            <?xml version="1.0" encoding="utf-8"?>
            <ObjectBrowseTable>
              <Name>Steel BOM</Name>
              <ColumnsArray>
                <ObjectBrowseColumn>
                  <GroupBy>true</GroupBy>
                  <GroupByIndex>0</GroupByIndex>
                  <PropertyDefinitionsList>
                    <ModelObjectPropertyDefinition>
                      <Name>NAME</Name>
                      <PresentationName>Name</PresentationName>
                      <PropertyType>ReportProperty</PropertyType>
                      <ValueType>String</ValueType>
                      <UnitType>Undefined</UnitType>
                    </ModelObjectPropertyDefinition>
                  </PropertyDefinitionsList>
                </ObjectBrowseColumn>
                <ObjectBrowseColumn>
                  <GroupBy>false</GroupBy>
                  <Formula>WEIGHT * 1.1</Formula>
                  <PropertyDefinitionsList>
                    <ModelObjectPropertyDefinition>
                      <Name>CALC_W</Name>
                      <PresentationName>Calc</PresentationName>
                      <PropertyType>ReportProperty</PropertyType>
                      <ValueType>Double</ValueType>
                      <UnitType>Weight</UnitType>
                    </ModelObjectPropertyDefinition>
                  </PropertyDefinitionsList>
                </ObjectBrowseColumn>
              </ColumnsArray>
            </ObjectBrowseTable>
            """;

        var tpl = OrganizerXmlParser.ParsePropertyTemplate(tplXml, "steel.propertytemplate");
        Assert.Equal("Steel BOM", tpl.Name);
        Assert.Equal(2, tpl.Columns.Count);
        Assert.True(tpl.Columns[0].Supported);
        Assert.True(tpl.Columns[0].GroupBy);
        Assert.False(tpl.Columns[1].Supported);
        Assert.Contains("Formula", tpl.Columns[1].UnsupportedReason ?? "");

        const string catXml = """
            <?xml version="1.0" encoding="utf-8"?>
            <ArrayOfCategoryNodeSerialize>
              <CategoryNodeSerialize>
                <Name>Beams</Name>
                <Identifier>11111111-1111-1111-1111-111111111111</Identifier>
                <CategoryType>Custom</CategoryType>
                <ObjectBrowseTableName>Steel BOM</ObjectBrowseTableName>
                <Children />
              </CategoryNodeSerialize>
            </ArrayOfCategoryNodeSerialize>
            """;
        var cat = OrganizerXmlParser.ParseCategoryXml(catXml, "beams.category");
        Assert.Single(cat.Roots);
        Assert.False(cat.Roots[0].HasExplicitMembership);
        Assert.Contains(cat.Warnings, w => w.Contains("do not treat as an empty live category"));
    }

    [Fact]
    public void ReferenceConverter_ComputesCenterlineAndInvertsTwistWhenReversed()
    {
        var info = new ReferenceGeometryInfo
        {
            Id = 42,
            ExternalGuid = "ext42",
            Entity = "IFCBEAM",
            Name = "B-REF",
            MinX = 0, MaxX = 4000,
            MinY = -100, MaxY = 100,
            MinZ = 2900, MaxZ = 3100,
            PlacementXAxis = new Point3D(1, 0, 0),
            PlacementZAxis = new Point3D(0, 1, 0), // rotated +90 deg or -90 deg about +X
            GeometryStatus = "faces",
        };
        var rule = new ReferenceMappingRule { Entity = "IFCBEAM", Kind = "beam", Profile = "HEA200", Material = "S355", Class = "2" };
        Assert.Same(rule, ReferenceConverter.MatchRule(info, new[] { rule }));
        Assert.True(ReferenceConverter.TryBuildSpec(info, rule, out var spec, out var item));
        Assert.NotNull(spec);
        Assert.Equal(0, item.Start!.X);
        Assert.Equal(4000, item.End!.X);

        var forward = ReferenceConverter.ComputeRotationOffset(
            new Point3D(0, 0, 0), new Point3D(1000, 0, 0),
            new Point3D(1, 0, 0), new Point3D(0, 1, 0));
        var reversed = ReferenceConverter.ComputeRotationOffset(
            new Point3D(1000, 0, 0), new Point3D(0, 0, 0),
            new Point3D(1, 0, 0), new Point3D(0, 1, 0));
        Assert.Equal(-90.0, Math.Round(forward, 1));
        Assert.Equal(90.0, Math.Round(reversed, 1)); // reversed start→end flips right-handed sign!
    }

    [Fact]
    public void ComponentSpecs_AcceptsObjectGroup()
    {
        var spec = new ComponentSpec
        {
            Name = "MyPlugin",
            Kind = "plugin",
            Inputs = new List<ComponentInputSpec>
            {
                new() { Type = "object_group", Guids = new List<string> { "g1", "g2" } },
            },
        };
        Assert.Empty(ComponentSpecs.Validate(spec));
    }

    [Fact]
    public void Mock_AllNewExtraToolsWorkEndToEnd()
    {
        var mock = new MockTeklaModelService();
        var conn = mock.GetConnectionInfo();
        Assert.True(conn.ApiConnected);
        Assert.True(conn.ModelReady);

        Assert.NotEmpty(mock.ListInstances().Instances);
        Assert.True(mock.SelectInstance(12345, null, null).Selected);
        Assert.NotEmpty(mock.ListBasePoints().BasePoints);
        Assert.NotEmpty(mock.ListReferenceModels(10).Models);

        var part = mock.GetAllObjects(1)[0];
        var resolved = mock.ResolveIds(new[] { part.Id, 999999 });
        Assert.Equal(1, resolved.ResolvedCount);

        var comp = mock.InspectComponent("cccccccc-0000-0000-0000-000000000001", new[] { "bolt_size" }, 0, 50);
        Assert.True(comp.Found);
        Assert.Equal("committed", mock.ModifyComponent(comp.Guid, null, new[] { new ComponentAttributeSpec { Name = "x", Value = "1" } }, true).Outcome);

        var rg = mock.CreateRebarGroup(new RebarGroupSpec
        {
            FatherGuid = part.Guid,
            Polygons = new List<List<Point3D>> { new() { new Point3D(0, 0, 0), new Point3D(0, 0, 500) } },
            StartPoint = new Point3D(0, 0, 0),
            EndPoint = new Point3D(1000, 0, 0),
            Spacings = new List<double> { 200 },
            Grade = "A500C",
            Size = "12",
        }, true);
        Assert.Equal("committed", rg.Outcome);
        var rm = mock.CreateRebarMesh(new RebarMeshSpec
        {
            FatherGuid = part.Guid,
            Polygon = new List<Point3D> { new Point3D(0, 0, 0), new Point3D(1000, 0, 0), new Point3D(1000, 1000, 0) },
            LongitudinalDistances = new List<double> { 200 },
            CrossDistances = new List<double> { 200 },
        }, true);
        Assert.Equal("committed", rm.Outcome);
        Assert.Equal(2, mock.GetRebars(new[] { part.Guid }, false, 100).Rebars.Count);
        Assert.Equal(2, mock.GetRebarSchedule(new ObjectQuery(), new[] { part.Guid }, false, false, 100).RebarObjectsScanned);
        Assert.Equal("committed", mock.ModifyRebars(new[] { new RebarModification { Guid = rg.Rebars[0].Guid, Size = "16" } }, true).Outcome);

        var vaSave = mock.SaveViewAttributes(new ViewAttributesSaveRequest
        {
            Name = "plan_test",
            Overrides = new Dictionary<string, string> { ["view_scale"] = "50" },
            FilterRules = new List<ViewFilterRule> { new() { Property = "name", Value = "Балка" } },
        }, true);
        Assert.Equal("committed", vaSave.Outcome);
        var vaRead = mock.GetViewAttributes("plan_test");
        Assert.True(vaRead.Found);
        Assert.Single(vaRead.FilterRules);
        Assert.Equal("Балка", vaRead.FilterRules[0].Value);

        // Cached name refused
        var refused = mock.SaveViewAttributes(new ViewAttributesSaveRequest { Name = "standard" }, true);
        Assert.Equal("not_written", refused.Outcome);
        Assert.Equal("standard_v2", refused.SuggestedName);

        var tempDir = Path.Combine(FilePathPolicy.DefaultExchangeRoot(), "extra-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var wfPath = Path.Combine(tempDir, "wf.json");
            var wf = mock.ExportWireframe(new WireframeExportRequest { Path = wfPath }, true);
            Assert.Equal("committed", wf.Outcome);
            Assert.True(File.Exists(wfPath));

            var tplPath = Path.Combine(tempDir, "t.propertytemplate");
            File.WriteAllText(tplPath, "<ObjectBrowseTable><Name>T</Name><ColumnsArray><ObjectBrowseColumn><GroupBy>true</GroupBy><PropertyDefinitionsList><ModelObjectPropertyDefinition><Name>NAME</Name><PresentationName>Name</PresentationName><PropertyType>ReportProperty</PropertyType><ValueType>String</ValueType><UnitType>Undefined</UnitType></ModelObjectPropertyDefinition></PropertyDefinitionsList></ObjectBrowseColumn></ColumnsArray></ObjectBrowseTable>");
            var analysis = mock.AnalyzeOrganizerScope(new OrganizerAnalysisRequest { TemplatePath = tplPath, Guids = new List<string> { part.Guid } });
            Assert.Equal(1, analysis.MatchedObjects);
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }
}
