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

public class Release092Tests : IDisposable
{
    private readonly string _tempDir;

    public Release092Tests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "tekla-mcp-092-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Fact]
    public void Drawing_udas_preview_apply_clear_and_active_only_work()
    {
        var model = new MockTeklaModelService();
        var initialStatus = model.GetDrawingStatus(new[] { "DR_TITLE_BLOCK", "ru_list" });
        Assert.NotNull(initialStatus.ActiveDrawing?.Udas);
        Assert.Equal("STD", initialStatus.ActiveDrawing!.Udas!["DR_TITLE_BLOCK"]);

        var activeQuery = new DrawingQuery { ActiveOnly = true };
        var preview = model.ModifyDrawings(
            activeQuery,
            new DrawingModification
            {
                UdaUpdates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["ru_shifr_dop"] = "TEST-01",
                    ["ru_list"] = "5",
                },
            },
            apply: false);
        Assert.Equal(1, preview.PlannedCount);
        var previewRow = Assert.Single(preview.DrawingPreview);
        Assert.Equal("TEST-01", previewRow.Udas!["ru_shifr_dop"]);
        Assert.Equal("5", previewRow.Udas["ru_list"]);
        Assert.Equal("1", model.GetDrawingStatus(new[] { "ru_list" }).ActiveDrawing!.Udas!["ru_list"]);

        var applied = model.ModifyDrawings(
            activeQuery,
            new DrawingModification
            {
                UdaUpdates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["ru_shifr_dop"] = "TEST-01",
                    ["ru_list"] = "5",
                },
            },
            apply: true);
        Assert.Equal(1, applied.ModifiedCount);
        Assert.Equal(false, applied.DrawingSaved);
        Assert.Equal("TEST-01", Assert.Single(applied.DrawingPreview).Udas!["ru_shifr_dop"]);

        var readBack = Assert.Single(model.FindDrawings(new DrawingQuery
        {
            ActiveOnly = true,
            UdaNames = new List<string> { "ru_shifr_dop", "ru_list" },
        }));
        Assert.Equal("TEST-01", readBack.Udas!["ru_shifr_dop"]);
        Assert.Equal("5", readBack.Udas["ru_list"]);

        var cleared = model.ModifyDrawings(
            activeQuery,
            new DrawingModification
            {
                UdaUpdates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["ru_shifr_dop"] = "",
                },
            },
            apply: true);
        Assert.Equal(1, cleared.ModifiedCount);
        Assert.Equal("", model.GetDrawingStatus(new[] { "ru_shifr_dop" }).ActiveDrawing!.Udas!["ru_shifr_dop"]);
    }

    [Fact]
    public void Numbering_audit_export_fields_emit_expected_columns_and_values()
    {
        var model = new MockTeklaModelService
        {
            FilePolicyOverride = new FilePathPolicy(new[] { _tempDir }),
        };
        var outPath = Path.Combine(_tempDir, "numbering-audit.jsonl");
        var fields = new[]
        {
            "guid", "id", "type", "partPos", "partPrefix", "partStartNumber",
            "assemblyPrefix", "assemblyStartNumber", "phase",
            "ownerAssemblyGuid", "ownerAssemblyId", "mainPartGuid", "parentAssemblyGuid",
        };

        var result = model.ExportObjectsToFile(
            new ObjectQuery(),
            new ExportRequest { Path = outPath, Format = "jsonl", Fields = fields.ToList() });

        Assert.True(result.Written > 0);
        Assert.Equal(fields, result.Fields);
        var firstLine = File.ReadLines(outPath).First();
        Assert.Contains("\"partPrefix\":\"P\"", firstLine);
        Assert.Contains("\"partStartNumber\":1", firstLine);
        Assert.Contains("\"assemblyStartNumber\":1", firstLine);
        Assert.Contains("\"phase\":1", firstLine);
        Assert.Contains("\"ownerAssemblyGuid\"", firstLine);
        Assert.Contains("\"mainPartGuid\"", firstLine);
    }

    [Fact]
    public void Model_fingerprint_reads_existing_db1_and_handles_missing_files()
    {
        var dbPath = Path.Combine(_tempDir, "playground.db1");
        File.WriteAllText(dbPath, "synthetic-db");

        Assert.True(ModelPaths.TryReadModelFingerprint(
            _tempDir, "playground.db1", out var fp, out var savedUtc, out var size));
        Assert.False(string.IsNullOrWhiteSpace(fp));
        Assert.False(string.IsNullOrWhiteSpace(savedUtc));
        Assert.Equal(new FileInfo(dbPath).Length, size);

        Assert.False(ModelPaths.TryReadModelFingerprint(
            _tempDir, "missing.db1", out var missingFp, out _, out _));
        Assert.Null(missingFp);

        var conn = new MockTeklaModelService().GetConnectionInfo();
        Assert.False(string.IsNullOrWhiteSpace(conn.ModelFingerprint));
        Assert.False(string.IsNullOrWhiteSpace(conn.ModelLastSavedUtc));
        Assert.NotNull(conn.ModelDbSizeBytes);
    }

    [Fact]
    public void Mock_capture_view_supports_ids_external_guids_and_activate()
    {
        var model = new MockTeklaModelService();
        var beam = model.GetAllObjects().First(o => o.Type == "Beam");

        var capture = model.CaptureView(new ViewCaptureRequest
        {
            Ids = new List<int> { beam.Id, 999999 },
            ExternalGuids = new List<string> { "2X_m0ckRef000", "MISSING_EXT" },
            Activate = true,
            Zoom = true,
            Highlight = true,
        });

        Assert.True(capture.Captured);
        Assert.Equal(4, capture.TargetsRequested);
        Assert.Equal(2, capture.TargetsFound);
        Assert.Equal(new[] { 999999 }, capture.MissingIds);
        Assert.Equal(new[] { "MISSING_EXT" }, capture.MissingExternalGuids);
        Assert.Contains(capture.Legend, e => e.Id == beam.Id);
        Assert.Contains(capture.Legend, e => e.Type == "ReferenceModelObject" && e.Guid == "2X_m0ckRef000");
    }
}
