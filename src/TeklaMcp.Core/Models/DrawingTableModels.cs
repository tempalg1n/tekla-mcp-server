using System.Collections.Generic;

namespace TeklaMcp.Core.Models;

/// <summary>Specification for a composite drawing table built from lines and fixed texts (issue #60 B2).</summary>
public sealed class DrawingTableSpec
{
    /// <summary>Top-left corner of the table in <see cref="CoordinateSpace"/>.</summary>
    public Point3D Origin { get; set; } = new Point3D();
    public int? ViewId { get; set; }
    public int? ViewId2 { get; set; }
    public int ViewIndex { get; set; } = -1;
    public string CoordinateSpace { get; set; } = "sheet";
    public List<double> ColWidths { get; set; } = new List<double>();
    public List<double> RowHeights { get; set; } = new List<double>();
    public double DefaultRowHeight { get; set; } = 8.0;
    public double HeaderHeight { get; set; } = 10.0;
    public List<string> Headers { get; set; } = new List<string>();
    public List<List<string>> Rows { get; set; } = new List<List<string>>();
    /// <summary>Per-column alignment: left, center, or right.</summary>
    public List<string> Alignments { get; set; } = new List<string>();
    public double PaddingMm { get; set; } = 1.5;
    public string? FontName { get; set; }
    public double? FontHeight { get; set; }
    public bool HeaderFontBold { get; set; } = true;
    public string LineAttributeFile { get; set; } = "";
    public string TextAttributeFile { get; set; } = "";
}
