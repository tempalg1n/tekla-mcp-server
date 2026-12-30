using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TeklaMcp.Core;
using TeklaMcp.Core.FileExchange;
using TeklaMcp.Core.Models;
using TeklaMcp.Mock;
using Xunit;

namespace TeklaMcp.Tests;

public sealed class Release0100Tests
{
    [Fact]
    public void DrawingMarkContent_ParsesNewlinesAndSymbols_AndPreservesMalformed()
    {
        var elements = DrawingMarkContent.Parse("M1\r\n{{symbol:gostsym@0}}20x2\n{{bad}}");
        Assert.Collection(elements,
            e => { Assert.Equal("text", e.Kind); Assert.Equal("M1", e.Text); },
            e => Assert.Equal("newline", e.Kind),
            e => { Assert.Equal("symbol", e.Kind); Assert.Equal("gostsym", e.SymbolFile); Assert.Equal(0, e.SymbolIndex); },
            e => { Assert.Equal("text", e.Kind); Assert.Equal("20x2", e.Text); },
            e => Assert.Equal("newline", e.Kind),
            e => { Assert.Equal("text", e.Kind); Assert.Equal("{{bad}}", e.Text); });
    }

    [Theory]
    [InlineData("top_left", 10, 20, 10, 14)]
    [InlineData("middle_left", 10, 20, 10, 17)]
    [InlineData("bottom_left", 10, 20, 10, 20)]
    [InlineData("center", 10, 20, 5, 17)]
    [InlineData("top_center", 10, 20, 5, 14)]
    [InlineData("bottom_center", 10, 20, 5, 20)]
    [InlineData("top_right", 10, 20, 0, 14)]
    [InlineData("middle_right", 10, 20, 0, 17)]
    [InlineData("bottom_right", 10, 20, 0, 20)]
    public void DrawingTextAnchor_ComputesShiftForAllNineAnchors(
        string anchor, double targetX, double targetY, double expectedDx, double expectedDy)
    {
        var shift = DrawingTextAnchor.ComputeShift(
            new Point3D(targetX, targetY, 0),
            new Point3D(0, 0, 0),
            new Point3D(10, 6, 0),
            anchor);
        Assert.Equal(expectedDx, shift.X, 4);
        Assert.Equal(expectedDy, shift.Y, 4);
    }

    [Fact]
    public void ChamferParser_ValidatesAndParses()
    {
        Assert.True(ChamferParser.TryParse("0:line:20:15; 2:rounding:10", 4, out var list, out var error));
        Assert.Null(error);
        Assert.Equal(2, list.Count);
        Assert.Equal("line", list[0].Type);
        Assert.Equal(20, list[0].X);
        Assert.Equal(15, list[0].Y);
        Assert.Equal(2, list[1].Index);
        Assert.Equal(10, list[1].Y);

        Assert.False(ChamferParser.TryParse("5:line:10", 4, out _, out var err1));
        Assert.Contains("index", err1, StringComparison.OrdinalIgnoreCase);
        Assert.False(ChamferParser.TryParse("0:bogus:10", 4, out _, out var err2));
        Assert.Contains("type", err2, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DrawingTableBuilder_EmitsBordersAndFixedAnchoredCells()
    {
        var spec = new DrawingTableSpec
        {
            Origin = new Point3D(10, 100, 0),
            ColWidths = new List<double> { 20, 30 },
            Headers = new List<string> { "Pos", "Profile" },
            Rows = new List<List<string>> { new List<string> { "B1", "IPE300" } },
            Alignments = new List<string> { "center", "left" },
            FontName = "GOST type A Tekla",
            FontHeight = 2.5,
        };
        Assert.True(DrawingTableBuilder.TryBuild(spec, out var objects, out var error));
        Assert.Null(error);
        // 3 horizontal + 3 vertical lines + 4 texts = 10 objects
        Assert.Equal(10, objects.Count);
        Assert.Equal(6, objects.Count(o => o.Kind == "line"));
        var texts = objects.Where(o => o.Kind == "text").ToList();
        Assert.Equal(4, texts.Count);
        Assert.All(texts, t => Assert.Equal("fixed", t.Placing));
        Assert.Equal("center", texts[0].Anchor);
        Assert.Equal("middle_left", texts[3].Anchor);
        Assert.True(texts[0].FontBold);
    }

    [Fact]
    public void DrawingTableBuilder_RejectsOversizedTable()
    {
        var rows = Enumerable.Range(0, 120)
            .Select(i => new List<string> { "A" + i, "B" + i, "C" + i, "D" + i })
            .ToList();
        var spec = new DrawingTableSpec
        {
            ColWidths = new List<double> { 10, 10, 10, 10 },
            Rows = rows,
        };
        Assert.False(DrawingTableBuilder.TryBuild(spec, out _, out var error));
        Assert.Contains("limit", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ToolExposure_CompactModeHelpers()
    {
        Assert.True(ToolExposure.ParseCompact("1", out var w1));
        Assert.Null(w1);
        Assert.False(ToolExposure.ParseCompact("0", out var w2));
        Assert.Null(w2);
        Assert.False(ToolExposure.ParseCompact("weird", out var w3));
        Assert.NotNull(w3);

        Assert.Equal("First sentence.", ToolExposure.CompactDescription("First sentence. Second sentence with details."));
        var longText = ToolExposure.CompactDescription(new string('a', 200), 40);
        Assert.Equal(40, longText.Length);
        Assert.EndsWith("...", longText);
        Assert.Contains("COMPACT MODE", ToolExposure.DescribeMode(false, null, compact: true));
    }

    [Fact]
    public void FilePathPolicy_IfcExtensionsAllowIfcAndRejectDataOrExe()
    {
        var temp = Path.Combine(Path.GetTempPath(), "tekla-mcp-ifc-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var policy = new FilePathPolicy(new[] { temp });
            Assert.True(policy.TryResolveForWrite(Path.Combine(temp, "model.ifc"), FilePathPolicy.IfcExtensions, out var resolved, out var err));
            Assert.Equal("", err);
            Assert.EndsWith(".ifc", resolved, StringComparison.OrdinalIgnoreCase);
            Assert.False(policy.TryResolveForWrite(Path.Combine(temp, "model.exe"), FilePathPolicy.IfcExtensions, out _, out _));
            Assert.False(policy.TryResolveForWrite(Path.Combine(temp, "model.csv"), FilePathPolicy.IfcExtensions, out _, out _));
        }
        finally
        {
            if (Directory.Exists(temp)) Directory.Delete(temp, true);
        }
    }

    [Fact]
    public void Mock_BboxPhase_Series_Fasteners_ProjectInfo_Transform_Bom_ExportIfc()
    {
        var temp = Path.Combine(Path.GetTempPath(), "tekla-mcp-mock-0100-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var mock = new MockTeklaModelService { FilePolicyOverride = new FilePathPolicy(new[] { temp }) };

            // Project info
            var pi = mock.GetProjectInfo(new[] { "PRJ_STAGE" });
            Assert.Equal("MOCK-2026-01", pi.ProjectNumber);
            Assert.Equal("KMD", pi.Udas!["PRJ_STAGE"]);

            // Create parts with phase and numbering series, then modify & verify
            var created = mock.CreateParts(new[]
            {
                new PartSpec
                {
                    Kind = "beam",
                    Start = new Point3D(50000, 50000, 0),
                    End = new Point3D(52000, 50000, 0),
                    Profile = "IPE200",
                    Phase = 42,
                    PartPrefix = "BP",
                    PartStartNumber = 10,
                    AssemblyPrefix = "BA",
                    AssemblyStartNumber = 5,
                },
                new PartSpec
                {
                    Kind = "plate",
                    Contour = new List<Point3D>
                    {
                        new Point3D(50000, 50000, 100),
                        new Point3D(50500, 50000, 100),
                        new Point3D(50500, 50300, 100),
                        new Point3D(50000, 50300, 100),
                    },
                    Profile = "PL10",
                    Phase = 42,
                    Chamfers = new List<ContourChamferSpec> { new ContourChamferSpec { Index = 0, Type = "line", X = 15, Y = 15 } },
                },
            }, apply: true);
            Assert.Equal(2, created.CreatedCount);
            var beamGuid = created.CreatedGuids[0];
            var plateGuid = created.CreatedGuids[1];

            var bboxHits = mock.FindObjects(new ObjectQuery
            {
                BboxMin = new Point3D(49900, 49900, -100),
                BboxMax = new Point3D(53000, 51000, 500),
                Phase = 42,
            });
            Assert.Equal(2, bboxHits.Count);
            Assert.Equal(2, mock.CountObjects(new ObjectQuery
            {
                BboxMin = new Point3D(49900, 49900, -100),
                BboxMax = new Point3D(53000, 51000, 500),
                Phase = 42,
            }));

            var modRes = mock.ModifyParts(new[]
            {
                new PartModification { Guid = beamGuid, Phase = 99, PartPrefix = "PX", PartStartNumber = 7 },
            }, apply: true);
            Assert.Equal("verified", modRes.Verification!.Status);
            Assert.Equal(99, mock.GetObjectByGuid(beamGuid)!.Phase);
            Assert.Equal("PX", mock.GetObjectByGuid(beamGuid)!.PartPrefix);

            // Fasteners: bolts (slotted, holes-only) + dx replace + weld
            var boltCreate = mock.CreateBoltGroup(new BoltGroupSpec
            {
                PartToBoltToGuid = beamGuid,
                PartToBeBoltedGuid = plateGuid,
                FirstPosition = new Point3D(50100, 50100, 100),
                SecondPosition = new Point3D(50300, 50100, 100),
                BoltDistX = new List<double> { 100, 100 },
                BoltDistY = new List<double> { 0 },
                Bolt = false,
                HoleType = "slotted",
                SlottedHoleX = 80,
            }, apply: true);
            Assert.Equal(WriteOutcome.Committed, boltCreate.Outcome);
            Assert.False(boltCreate.BoltGroup!.Bolt);
            Assert.Equal(3, boltCreate.BoltGroup.BoltPositions.Count);

            var boltMod = mock.ModifyBoltGroup(new BoltGroupModification
            {
                Guid = boltCreate.BoltGroup.Guid,
                BoltDistX = new List<double> { 350 },
            }, apply: true);
            Assert.Equal(new List<double> { 350 }, boltMod.BoltGroup!.BoltDistX);

            var weldCreate = mock.CreateWeld(new WeldSpec
            {
                MainObjectGuid = beamGuid,
                SecondaryObjectGuid = plateGuid,
                ShopWeld = true,
                SizeAbove = 6,
            }, apply: true);
            Assert.True(weldCreate.Weld!.ShopWeld);
            var weldMod = mock.ModifyWeld(new WeldModification
            {
                Guid = weldCreate.Weld.Guid,
                ShopWeld = false,
                SizeAbove = 8,
            }, apply: true);
            Assert.False(weldMod.Weld!.ShopWeld);
            Assert.Equal(8, weldMod.Weld.SizeAbove);

            var fasteners = mock.GetFasteners(new[] { beamGuid }, false, true, true, 50);
            Assert.Single(fasteners.Bolts);
            Assert.Single(fasteners.Welds);

            // Transform drawing points round-trip (model -> view -> model, view -> sheet -> view)
            var toView = mock.TransformDrawingPoints(new DrawingPointTransformRequest
            {
                FromSpace = "model",
                ToSpace = "view",
                Points = new List<Point3D> { new Point3D(1000, 2000, 300) },
            });
            Assert.True(toView.Found);
            var backModel = mock.TransformDrawingPoints(new DrawingPointTransformRequest
            {
                ViewId = toView.ViewId,
                ViewId2 = toView.ViewId2,
                FromSpace = "view",
                ToSpace = "model",
                Points = toView.Points,
            });
            Assert.Equal(1000, backModel.Points[0].X, 2);
            Assert.Equal(2000, backModel.Points[0].Y, 2);

            // View BOM
            var bom = mock.GetDrawingViewBom(new DrawingViewBomRequest { ViewId = toView.ViewId, ViewId2 = toView.ViewId2 });
            Assert.True(bom.Found);
            Assert.True(bom.PartCount >= 0);

            // Drawing object MarkName, ContentText symbols/newlines, Font override
            var sec = mock.CreateDrawingObjects(new[]
            {
                new DrawingObjectSpec
                {
                    Kind = "section_mark",
                    ViewId = toView.ViewId,
                    ViewId2 = toView.ViewId2,
                    Points = new List<Point3D> { new Point3D(0, 0, 0), new Point3D(100, 0, 0) },
                    Text = "1",
                },
            }, apply: true);
            var secId = sec.ObjectPreview[0].ObjectId + ":" + sec.ObjectPreview[0].ObjectId2;
            var rename = mock.ModifyDrawingObjects(
                new DrawingObjectQuery { ObjectIds = new List<TeklaIdentifierInfo> { new TeklaIdentifierInfo { Id = sec.ObjectPreview[0].ObjectId, Id2 = sec.ObjectPreview[0].ObjectId2 } } },
                new DrawingObjectModification { MarkName = "A-A", FontName = "GOST type A Tekla", FontHeight = 3.5 },
                apply: true);
            Assert.Equal(1, rename.ModifiedCount);
            Assert.Equal("A-A", mock.FindDrawingObjects(new DrawingObjectQuery()).First(o => o.ObjectId + ":" + o.ObjectId2 == secId).Text);

            // IFC export
            var ifcPath = Path.Combine(temp, "out.ifc");
            var ifcRes = mock.ExportIfc(new IfcExportRequest { Path = ifcPath, Scope = "all" }, apply: true);
            Assert.Equal(WriteOutcome.Committed, ifcRes.Outcome);
            Assert.True(File.Exists(ifcPath));
            Assert.True(ifcRes.FileSizeBytes > 0);
            Assert.False(string.IsNullOrWhiteSpace(ifcRes.Sha256));
        }
        finally
        {
            if (Directory.Exists(temp)) Directory.Delete(temp, true);
        }
    }
}
