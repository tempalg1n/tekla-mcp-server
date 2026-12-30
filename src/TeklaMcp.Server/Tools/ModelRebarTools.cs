using System.Collections.Generic;
using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using TeklaMcp.Core;
using TeklaMcp.Core.Models;

namespace TeklaMcp.Server.Tools;

/// <summary>Reinforcement (КЖ) read/create/modify tools (issue #51).</summary>
[McpServerToolType]
[Toolset(ToolExposure.Model)]
public static class ModelRebarTools
{
    [McpServerTool(Name = "tekla_list_rebars", ReadOnly = true, OpenWorld = false)]
    [Description("List reinforcement objects (RebarGroup, RebarMesh, SingleRebar, RebarSet) attached " +
                 "to explicit host part GUIDs or the current UI selection.")]
    public static RebarListResult ListRebars(
        ITeklaModelService model,
        [Description("Host part GUIDs (comma/semicolon/newline separated).")] string? partGuids = null,
        [Description("Read reinforcement on currently selected parts. Default false.")] bool useSelection = false,
        [Description("Maximum reinforcement items to return. Default 200.")] int limit = 200)
        => model.GetRebars(ToolHelpers.ParseList(partGuids), useSelection, limit);

    [McpServerTool(Name = "tekla_create_rebar_group", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Create a RebarGroup hosted by a concrete part (GLOBAL mm). Supply one or more " +
                 "shape polygons (JSON list of point lists), distribution startPoint/endPoint, " +
                 "spacings, diameter/grade, cover offsets, and optional hooks. Preview unless apply=true.")]
    public static RebarWriteResult CreateRebarGroup(
        ITeklaModelService model,
        [Description("Host concrete part GUID.")] string fatherGuid,
        [Description("Rebar shape polygon(s): list of polygons, each a list of {x,y,z} points.")] List<List<Point3D>> polygons,
        [Description("Distribution start point 'x,y,z'.")] string startPoint,
        [Description("Distribution end point 'x,y,z'.")] string endPoint,
        [Description("Comma/semicolon separated spacings (mm) or count for exact_number.")] string spacings = "200",
        [Description("Spacing type: target_space (default), exact_spacings, exact_number, exact_space_flex_at_start/end/both/middle.")] string spacingType = "target_space",
        [Description("Steel grade (e.g. 'A500C', 'B500B').")] string grade = "A500C",
        [Description("Nominal bar diameter string (e.g. '12').")] string size = "12",
        [Description("Object name.")] string name = "REBAR",
        [Description("Tekla class integer. Default 3.")] int @class = 3,
        [Description("Numbering prefix.")] string prefix = "",
        [Description("Numbering start number. Default 1.")] int startNumber = 1,
        [Description("From-plane cover offset (mm). Default 25.")] double fromPlaneOffset = 25.0,
        [Description("Start-from-plane offset (mm). Default 25.")] double startFromPlaneOffset = 25.0,
        [Description("End-from-plane offset (mm). Default 25.")] double endFromPlaneOffset = 25.0,
        [Description("Optional comma-separated on-plane offsets (mm).")] string? onPlaneOffsets = null,
        [Description("Optional comma-separated bend radii (mm).")] string? radiusValues = null,
        [Description("Start hook shape: none (default), 90, 135, 180, custom.")] string startHook = "none",
        [Description("End hook shape: none (default), 90, 135, 180, custom.")] string endHook = "none",
        [Description("Stirrup type: polygonal (default), spiral, tapered_curved.")] string stirrupType = "polygonal",
        [Description("Set true to commit. Default false = preview.")] bool apply = false,
        [Description(ToolHelpers.ExpectedModelPathDescription)] string? expectedModelPath = null)
    {
        var p1 = ToolHelpers.ParsePoint(startPoint) ?? throw new McpException("startPoint must use 'x,y,z'.");
        var p2 = ToolHelpers.ParsePoint(endPoint) ?? throw new McpException("endPoint must use 'x,y,z'.");
        var sp = ToolHelpers.ParseNums(spacings);
        if (sp.Count == 0) throw new McpException("Provide at least one spacing value.");
        return ToolHelpers.Write(model, expectedModelPath, () => model.CreateRebarGroup(new RebarGroupSpec
        {
            FatherGuid = fatherGuid,
            Polygons = polygons ?? new List<List<Point3D>>(),
            StartPoint = p1,
            EndPoint = p2,
            Spacings = sp,
            SpacingType = spacingType,
            Grade = grade,
            Size = size,
            Name = name,
            Class = @class,
            Prefix = prefix,
            StartNumber = startNumber,
            FromPlaneOffset = fromPlaneOffset,
            StartFromPlaneOffset = startFromPlaneOffset,
            EndFromPlaneOffset = endFromPlaneOffset,
            OnPlaneOffsets = ToolHelpers.ParseNums(onPlaneOffsets),
            RadiusValues = ToolHelpers.ParseNums(radiusValues),
            StartHook = new RebarHookSpec { Shape = startHook },
            EndHook = new RebarHookSpec { Shape = endHook },
            StirrupType = stirrupType,
        }, apply));
    }

    [McpServerTool(Name = "tekla_create_rebar_mesh", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Create a RebarMesh hosted by a concrete part (GLOBAL mm). Preview unless apply=true.")]
    public static RebarWriteResult CreateRebarMesh(
        ITeklaModelService model,
        [Description("Host concrete part GUID.")] string fatherGuid,
        [Description("Boundary polygon points 'x,y,z; x,y,z; ...' (>= 3).")] string polygon,
        [Description("Longitudinal spacing(s) (mm), e.g. '200'.")] string longitudinalDistances = "200",
        [Description("Cross spacing(s) (mm), e.g. '200'.")] string crossDistances = "200",
        [Description("Steel grade.")] string grade = "A500C",
        [Description("Longitudinal bar diameter string.")] string longitudinalSize = "10",
        [Description("Cross bar diameter string.")] string crossSize = "10",
        [Description("Optional start point 'x,y,z'.")] string? startPoint = null,
        [Description("Optional end point 'x,y,z'.")] string? endPoint = null,
        [Description("From-plane cover offset (mm). Default 25.")] double fromPlaneOffset = 25.0,
        [Description("Object name.")] string name = "MESH",
        [Description("Tekla class integer. Default 3.")] int @class = 3,
        [Description("Numbering prefix.")] string prefix = "",
        [Description("Numbering start number. Default 1.")] int startNumber = 1,
        [Description("Optional catalog mesh name.")] string catalogName = "",
        [Description("Mesh type: polygon (default) or rectangular.")] string meshType = "polygon",
        [Description("Cross bar location: above (default) or below.")] string crossBarLocation = "above",
        [Description("Cut by father part cuts. Default true.")] bool cutByFatherPartCuts = true,
        [Description("Set true to commit. Default false = preview.")] bool apply = false,
        [Description(ToolHelpers.ExpectedModelPathDescription)] string? expectedModelPath = null)
        => ToolHelpers.Write(model, expectedModelPath, () => model.CreateRebarMesh(new RebarMeshSpec
        {
            FatherGuid = fatherGuid,
            Polygon = ToolHelpers.ParsePoints(polygon),
            StartPoint = ToolHelpers.ParsePoint(startPoint),
            EndPoint = ToolHelpers.ParsePoint(endPoint),
            LongitudinalDistances = ToolHelpers.ParseNums(longitudinalDistances),
            CrossDistances = ToolHelpers.ParseNums(crossDistances),
            Grade = grade,
            LongitudinalSize = longitudinalSize,
            CrossSize = crossSize,
            FromPlaneOffset = fromPlaneOffset,
            StartFromPlaneOffset = fromPlaneOffset,
            EndFromPlaneOffset = fromPlaneOffset,
            Name = name,
            Class = @class,
            Prefix = prefix,
            StartNumber = startNumber,
            CatalogName = catalogName,
            MeshType = meshType,
            CrossBarLocation = crossBarLocation,
            CutByFatherPartCuts = cutByFatherPartCuts,
        }, apply));

    [McpServerTool(Name = "tekla_modify_rebars", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Batch-modify existing reinforcement objects (grade, size, name, class, cover, " +
                 "spacings, numbering series) by GUID. Preview unless apply=true.")]
    public static RebarWriteResult ModifyRebars(
        ITeklaModelService model,
        [Description("List of rebar modifications.")] List<RebarModification> modifications,
        [Description("Set true to commit. Default false = preview.")] bool apply = false,
        [Description(ToolHelpers.ExpectedModelPathDescription)] string? expectedModelPath = null)
        => ToolHelpers.Write(model, expectedModelPath, () =>
            model.ModifyRebars(modifications ?? new List<RebarModification>(), apply));
}
