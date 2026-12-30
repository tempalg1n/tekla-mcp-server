using System.Collections.Generic;

namespace TeklaMcp.Core.Models;

/// <summary>Request for view-local part, bolt and weld BOM read (issue #60 B3).</summary>
public sealed class DrawingViewBomRequest
{
    public int? ViewId { get; set; }
    public int? ViewId2 { get; set; }
    public int ViewIndex { get; set; } = -1;
    public bool IncludeBolts { get; set; } = true;
    public bool IncludeWelds { get; set; } = true;
    public int Limit { get; set; } = 500;
}

/// <summary>One part represented in a drawing view.</summary>
public sealed class DrawingViewBomPart
{
    public string Guid { get; set; } = "";
    public int Id { get; set; }
    public string Type { get; set; } = "";
    public string Name { get; set; } = "";
    public string Class { get; set; } = "";
    public string Profile { get; set; } = "";
    public string Material { get; set; } = "";
    public int? Phase { get; set; }
    public string PartPos { get; set; } = "";
    public string AssemblyPos { get; set; } = "";
    public double? LengthMm { get; set; }
    public double? WeightKg { get; set; }
    public double? WeightNetKg { get; set; }
    public double? AreaM2 { get; set; }
    public int BoltCount { get; set; }
    public int WeldCount { get; set; }
}

/// <summary>View-scoped bill of materials without scanning the whole model.</summary>
public sealed class DrawingViewBomResult
{
    public bool Found { get; set; }
    public int ViewId { get; set; }
    public int ViewId2 { get; set; }
    public string ViewName { get; set; } = "";
    public int PartCount { get; set; }
    public double TotalWeightKg { get; set; }
    public double TotalNetWeightKg { get; set; }
    public bool Truncated { get; set; }
    public List<DrawingViewBomPart> Parts { get; set; } = new List<DrawingViewBomPart>();
    public List<BoltGroupInfo> Bolts { get; set; } = new List<BoltGroupInfo>();
    public List<WeldInfo> Welds { get; set; } = new List<WeldInfo>();
    public string Backend { get; set; } = "";
    public string? Message { get; set; }
}
