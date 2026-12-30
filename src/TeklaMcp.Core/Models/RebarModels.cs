using System.Collections.Generic;

namespace TeklaMcp.Core.Models;

/// <summary>Hook geometry for rebar ends (issue #51).</summary>
public sealed class RebarHookSpec
{
    /// <summary>none | 90 | 135 | 180 | custom.</summary>
    public string Shape { get; set; } = "none";
    public double Angle { get; set; }
    public double Radius { get; set; }
    public double Length { get; set; }
}

/// <summary>Summary DTO for one reinforcement object.</summary>
public sealed class RebarInfo
{
    public string Guid { get; set; } = "";
    public int Id { get; set; }
    public string Type { get; set; } = "";
    public string FatherGuid { get; set; } = "";
    public string Name { get; set; } = "";
    public string Grade { get; set; } = "";
    public string Size { get; set; } = "";
    public int Class { get; set; }
    public string Prefix { get; set; } = "";
    public int StartNumber { get; set; }
    public int? NumberOfBars { get; set; }
    public double? LengthTotalMm { get; set; }
    public double? WeightTotalKg { get; set; }
    public string SpacingType { get; set; } = "";
    public List<double> Spacings { get; set; } = new List<double>();
    public double? FromPlaneOffset { get; set; }
    public List<double> OnPlaneOffsets { get; set; } = new List<double>();
    public string LongitudinalSize { get; set; } = "";
    public string CrossSize { get; set; } = "";
    public List<double> LongitudinalDistances { get; set; } = new List<double>();
    public List<double> CrossDistances { get; set; } = new List<double>();
    public string CatalogName { get; set; } = "";
    public RebarHookSpec? StartHook { get; set; }
    public RebarHookSpec? EndHook { get; set; }
}

/// <summary>Result of <c>tekla_list_rebars</c>.</summary>
public sealed class RebarListResult
{
    public int PartsScanned { get; set; }
    public List<RebarInfo> Rebars { get; set; } = new List<RebarInfo>();
    public bool Truncated { get; set; }
    public string Backend { get; set; } = "";
    public string? Message { get; set; }
}

/// <summary>One grouped row in <c>tekla_rebar_schedule</c>.</summary>
public sealed class RebarScheduleRow
{
    public string Grade { get; set; } = "";
    public string Size { get; set; } = "";
    public int? Class { get; set; }
    public string? Name { get; set; }
    public int GroupCount { get; set; }
    public int BarCount { get; set; }
    public double TotalLengthM { get; set; }
    public double TotalWeightKg { get; set; }
}

/// <summary>Result of <c>tekla_rebar_schedule</c>.</summary>
public sealed class RebarScheduleResult
{
    public int PartsScanned { get; set; }
    public int RebarObjectsScanned { get; set; }
    public int TotalBars { get; set; }
    public double TotalLengthM { get; set; }
    public double TotalWeightKg { get; set; }
    public List<RebarScheduleRow> Rows { get; set; } = new List<RebarScheduleRow>();
    public bool Truncated { get; set; }
    public string Backend { get; set; } = "";
    public string? Message { get; set; }
}

/// <summary>Input specification for <c>tekla_create_rebar_group</c>.</summary>
public sealed class RebarGroupSpec
{
    public string FatherGuid { get; set; } = "";
    public List<List<Point3D>> Polygons { get; set; } = new List<List<Point3D>>();
    public Point3D? StartPoint { get; set; }
    public Point3D? EndPoint { get; set; }
    public string Grade { get; set; } = "A500C";
    public string Size { get; set; } = "12";
    public string Name { get; set; } = "REBAR";
    public int Class { get; set; } = 3;
    public string Prefix { get; set; } = "";
    public int StartNumber { get; set; } = 1;
    public string SpacingType { get; set; } = "target_space";
    public List<double> Spacings { get; set; } = new List<double>();
    public double FromPlaneOffset { get; set; } = 25.0;
    public double StartFromPlaneOffset { get; set; } = 25.0;
    public double EndFromPlaneOffset { get; set; } = 25.0;
    public List<double> OnPlaneOffsets { get; set; } = new List<double>();
    public List<double> RadiusValues { get; set; } = new List<double>();
    public RebarHookSpec? StartHook { get; set; }
    public RebarHookSpec? EndHook { get; set; }
    public string StirrupType { get; set; } = "polygonal";
}

/// <summary>Input specification for <c>tekla_create_rebar_mesh</c>.</summary>
public sealed class RebarMeshSpec
{
    public string FatherGuid { get; set; } = "";
    public List<Point3D> Polygon { get; set; } = new List<Point3D>();
    public Point3D? StartPoint { get; set; }
    public Point3D? EndPoint { get; set; }
    public string Grade { get; set; } = "A500C";
    public string LongitudinalSize { get; set; } = "10";
    public string CrossSize { get; set; } = "10";
    public List<double> LongitudinalDistances { get; set; } = new List<double>();
    public List<double> CrossDistances { get; set; } = new List<double>();
    public double FromPlaneOffset { get; set; } = 25.0;
    public double StartFromPlaneOffset { get; set; } = 25.0;
    public double EndFromPlaneOffset { get; set; } = 25.0;
    public string Name { get; set; } = "MESH";
    public int Class { get; set; } = 3;
    public string Prefix { get; set; } = "";
    public int StartNumber { get; set; } = 1;
    public string CatalogName { get; set; } = "";
    public string MeshType { get; set; } = "polygon";
    public string CrossBarLocation { get; set; } = "above";
    public bool CutByFatherPartCuts { get; set; } = true;
}

/// <summary>Patch request for <c>tekla_modify_rebars</c>.</summary>
public sealed class RebarModification
{
    public string Guid { get; set; } = "";
    public string? Grade { get; set; }
    public string? Size { get; set; }
    public string? Name { get; set; }
    public int? Class { get; set; }
    public double? FromPlaneOffset { get; set; }
    public List<double>? Spacings { get; set; }
    public string? SpacingType { get; set; }
    public string? Prefix { get; set; }
    public int? StartNumber { get; set; }
}

/// <summary>Preview/apply result for rebar write tools.</summary>
public sealed class RebarWriteResult
{
    public string Operation { get; set; } = "";
    public bool Applied { get; set; }
    public string Outcome { get; set; } = "";
    public WriteTarget? Target { get; set; }
    public int PlannedCount { get; set; }
    public int CreatedCount { get; set; }
    public int ModifiedCount { get; set; }
    public List<RebarInfo> Rebars { get; set; } = new List<RebarInfo>();
    public List<string> Errors { get; set; } = new List<string>();
    public List<string> Warnings { get; set; } = new List<string>();
    public string Backend { get; set; } = "";
    public string? Message { get; set; }
}
