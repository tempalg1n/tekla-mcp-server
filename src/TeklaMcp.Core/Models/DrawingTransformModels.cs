using System.Collections.Generic;

namespace TeklaMcp.Core.Models;

/// <summary>Request to transform points between model, view and sheet coordinates (issue #60 B4).</summary>
public sealed class DrawingPointTransformRequest
{
    public int? ViewId { get; set; }
    public int? ViewId2 { get; set; }
    public int ViewIndex { get; set; } = -1;
    /// <summary>model | view | sheet.</summary>
    public string FromSpace { get; set; } = "model";
    /// <summary>model | view | sheet.</summary>
    public string ToSpace { get; set; } = "view";
    public List<Point3D> Points { get; set; } = new List<Point3D>();
}

/// <summary>Transformed points with view context metadata.</summary>
public sealed class DrawingPointTransformResult
{
    public bool Found { get; set; }
    public string FromSpace { get; set; } = "";
    public string ToSpace { get; set; } = "";
    public int ViewId { get; set; }
    public int ViewId2 { get; set; }
    public string ViewName { get; set; } = "";
    public double? ViewScale { get; set; }
    public List<Point3D> Points { get; set; } = new List<Point3D>();
    public List<string> Warnings { get; set; } = new List<string>();
    public string Backend { get; set; } = "";
    public string? Message { get; set; }
}
