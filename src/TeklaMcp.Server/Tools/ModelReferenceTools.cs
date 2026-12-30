using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using ModelContextProtocol.Server;
using TeklaMcp.Core;
using TeklaMcp.Core.Models;

namespace TeklaMcp.Server.Tools;

/// <summary>Semantic and geometric inspection of IFC/reference-model objects.</summary>
[McpServerToolType]
[Toolset(ToolExposure.Model)]
public static class ModelReferenceTools
{
    [McpServerTool(Name = "tekla_get_reference_geometry", ReadOnly = true, OpenWorld = false)]
    [Description(
        "Get semantic metadata and WORLD geometry for IFC/reference-model objects: external IFC " +
        "GUID, entity (e.g. IFCWINDOW), OverallWidth/Height, world AABB, placement (origin + " +
        "X/Y/Z axes in GLOBAL mm, honoring ReferenceModel.Position, Scale and Rotation3D/Rotation), " +
        "overlayTransform and capped face polygons. When faces are unavailable, Tekla's " +
        "BOUNDING_BOX_* report properties (aabbSource='tekla-report-bbox') and the reference IFC " +
        "file on disk (placementSource='ifc-file'; aabbSource='ifc-placement-estimate') fill in. " +
        "Address objects by integer id, by IFC GlobalId via externalGuids, or set useSelection=true. " +
        "Best-effort across IFC exporters.")]
    public static IReadOnlyList<ReferenceGeometryInfo> GetReferenceGeometry(
        ITeklaModelService model,
        [Description("Comma/semicolon/newline-separated Tekla integer IDs. Ignored with useSelection=true.")]
        string? ids = null,
        [Description("Comma/semicolon/newline-separated IFC GlobalIds (22-char, e.g. '0VZkpIecn7$9mG$7iL8u45'). " +
                     "Takes precedence over ids/useSelection.")]
        string? externalGuids = null,
        [Description("Read currently selected ReferenceModelObject instances. Default true.")]
        bool useSelection = true,
        [Description("Maximum reference objects (default 20, max 100).")]
        int maxObjects = 20,
        [Description("Maximum face polygons returned per object (default 100, max 1000; 0 = metadata only).")]
        int maxFacesPerObject = 100,
        [Description("Maximum face polygons across the whole response (default 1000, max 5000).")]
        int maxTotalFaces = 1000,
        [Description("Maximum face vertices across the whole response (default 20000, max 100000).")]
        int maxTotalPoints = 20000)
    {
        var parsedIds = ToolHelpers.ParseList(ids)
            .Select(s => int.TryParse(s, out var id) ? (int?)id : null)
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .Distinct()
            .ToList();
        return model.GetReferenceGeometry(
            parsedIds,
            useSelection,
            maxObjects < 0 ? 0 : (maxObjects > 100 ? 100 : maxObjects),
            maxFacesPerObject < 0 ? 0 : (maxFacesPerObject > 1000 ? 1000 : maxFacesPerObject),
            maxTotalFaces < 0 ? 0 : (maxTotalFaces > 5000 ? 5000 : maxTotalFaces),
            maxTotalPoints < 0 ? 0 : (maxTotalPoints > 100000 ? 100000 : maxTotalPoints),
            ToolHelpers.ParseList(externalGuids));
    }

    [McpServerTool(Name = "tekla_list_reference_models", ReadOnly = true, OpenWorld = false)]
    [Description("Inventory all attached reference models (IFC overlays) with source/active paths, " +
                 "file existence flags, position, scale, rotation, basePointGuid, visibility, and " +
                 "revision history (issue #25 §3).")]
    public static ReferenceModelInventoryResult ListReferenceModels(
        ITeklaModelService model,
        [Description("Maximum reference models to return (max 500). Default 200.")] int limit = 200)
        => model.ListReferenceModels(limit);

    [McpServerTool(Name = "tekla_convert_reference_objects", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Bulk-convert IFC reference-model objects to native Tekla beams, columns, or plates " +
                 "using explicit mapping rules (entity/name/objectType -> kind/profile/material/class). " +
                 "Computes centrelines and right-handed rotationOffset (inverting sign when start→end " +
                 "opposes IFC local X). Preview by default (apply=false) (issue #54).")]
    public static ReferenceConvertResult ConvertReferenceObjects(
        ITeklaModelService model,
        [Description("Mapping rules matching entity/nameContains/objectTypeContains to native parts.")] List<ReferenceMappingRule> mappingRules,
        [Description("Use currently selected ReferenceModelObjects. Default false.")] bool useSelection = false,
        [Description("Optional comma/semicolon separated reference object integer IDs.")] string? ids = null,
        [Description("Optional comma/semicolon separated IFC GlobalIds.")] string? externalGuids = null,
        [Description("Optional reference model title filter.")] string? referenceModelTitle = null,
        [Description("Optional object name substring filter.")] string? nameContains = null,
        [Description("Maximum objects to scan/convert (max 200). Default 50.")] int limit = 50,
        [Description("Set true to insert native parts. Default false = preview.")] bool apply = false,
        [Description(ToolHelpers.ExpectedModelPathDescription)] string? expectedModelPath = null)
    {
        var parsedIds = ToolHelpers.ParseList(ids)
            .Select(s => int.TryParse(s, out var id) ? (int?)id : null)
            .Where(x => x.HasValue)
            .Select(x => x!.Value)
            .Distinct()
            .ToList();
        return ToolHelpers.Write(model, expectedModelPath, () => model.ConvertReferenceObjects(new ReferenceConvertRequest
        {
            UseSelection = useSelection,
            Ids = parsedIds,
            ExternalGuids = ToolHelpers.ParseList(externalGuids),
            ReferenceModelTitle = referenceModelTitle,
            NameContains = nameContains,
            MappingRules = mappingRules ?? new List<ReferenceMappingRule>(),
            Limit = limit < 1 ? 1 : (limit > 200 ? 200 : limit),
        }, apply));
    }
}
