using System.Collections.Generic;

namespace TeklaMcp.Core.Models;

/// <summary>Request for IFC4 export via Tekla Open API (issue #48 §3; Tekla 2022+).</summary>
public sealed class IfcExportRequest
{
    public string Path { get; set; } = "";
    /// <summary>all | selection | guids.</summary>
    public string Scope { get; set; } = "all";
    public List<string> Guids { get; set; } = new List<string>();
    public bool IncludeAssemblies { get; set; }
    /// <summary>reference_view | design_transfer_view | precast_view | bridge_view.</summary>
    public string ViewType { get; set; } = "reference_view";
    /// <summary>global | work_plane | base_point.</summary>
    public string BasePoint { get; set; } = "global";
    public string BasePointGuid { get; set; } = "";
    public List<string> PropertySets { get; set; } = new List<string>();
    public bool ExportBolts { get; set; } = true;
    public bool ExportWelds { get; set; }
    public bool ExportGrids { get; set; }
    public bool ExportRebars { get; set; } = true;
    public bool ExportAssemblies { get; set; } = true;
}

/// <summary>Preview/apply result for <c>tekla_export_ifc</c>.</summary>
public sealed class IfcExportResult
{
    public string Operation { get; set; } = "export_ifc";
    public bool Applied { get; set; }
    public string Outcome { get; set; } = "";
    public WriteTarget? Target { get; set; }
    public string Path { get; set; } = "";
    public string Scope { get; set; } = "";
    public int? ExportedCount { get; set; }
    public long? FileSizeBytes { get; set; }
    public string? Sha256 { get; set; }
    public bool? ModelHasUnsavedChanges { get; set; }
    public List<string> Errors { get; set; } = new List<string>();
    public List<string> Warnings { get; set; } = new List<string>();
    public string Backend { get; set; } = "";
    public string? Message { get; set; }
}
