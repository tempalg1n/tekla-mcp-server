using System;
using System.Collections.Generic;
using System.ComponentModel;
using ModelContextProtocol.Server;
using TeklaMcp.Core;
using TeklaMcp.Core.Models;

namespace TeklaMcp.Server.Tools;

/// <summary>
/// Higher-level analysis tools composed from the basic service calls. These show the
/// intended pattern for future analytics: read via <see cref="ITeklaModelService"/>,
/// then shape the result into something directly useful to the user/LLM.
/// </summary>
[McpServerToolType]
[Toolset(ToolExposure.Analytics)]
public static class ModelAnalysisTools
{
    [McpServerTool(Name = "tekla_analyze_by_material", ReadOnly = true, OpenWorld = false)]
    [Description("Bill-of-material style breakdown by material grade: object count and total " +
                 "weight (kg) per material, sorted by weight descending.")]
    public static IReadOnlyList<MaterialBreakdownRow> AnalyzeByMaterial(ITeklaModelService model)
    {
        var summary = model.GetModelSummary();
        var rows = new List<MaterialBreakdownRow>();

        foreach (var kv in summary.CountByMaterial)
        {
            summary.WeightByMaterialKg.TryGetValue(kv.Key, out var weight);
            rows.Add(new MaterialBreakdownRow
            {
                Material = kv.Key,
                Count = kv.Value,
                TotalWeightKg = Math.Round(weight, 1),
            });
        }

        rows.Sort((a, b) => b.TotalWeightKg.CompareTo(a.TotalWeightKg));
        return rows;
    }

    [McpServerTool(Name = "tekla_rebar_schedule", ReadOnly = true, OpenWorld = false)]
    [Description("Steel reinforcement take-off (ведомость/спецификация арматуры) grouped by grade " +
                 "and diameter (optionally class and name): bar counts, total length (m), and total " +
                 "weight (kg). Scope via partGuids, useSelection=true, or bbox/phase filters (issue #51).")]
    public static RebarScheduleResult RebarSchedule(
        ITeklaModelService model,
        [Description("Optional explicit host part GUIDs (comma/semicolon separated).")] string? partGuids = null,
        [Description("Limit to currently selected parts. Default false.")] bool useSelection = false,
        [Description("Optional Tekla phase number filter.")] int? phase = null,
        [Description("Optional bounding-box minimum 'x,y,z' (mm).")] string? bboxMin = null,
        [Description("Optional bounding-box maximum 'x,y,z' (mm).")] string? bboxMax = null,
        [Description("Split schedule rows by reinforcement name. Default false.")] bool groupByName = false,
        [Description("Split schedule rows by reinforcement class. Default false.")] bool groupByClass = false,
        [Description("Maximum reinforcement objects to scan. Default 5000.")] int limit = 5000)
    {
        var query = ToolHelpers.BuildQuery(
            useSelection: useSelection,
            bboxMin: bboxMin,
            bboxMax: bboxMax,
            phase: phase);
        return model.GetRebarSchedule(query, ToolHelpers.ParseList(partGuids), groupByName, groupByClass, limit);
    }
}
