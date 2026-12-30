using System.Collections.Generic;

namespace TeklaMcp.Core.Models;

/// <summary>One revision entry on a Tekla <c>ReferenceModel</c> (issue #25 §3).</summary>
public sealed class ReferenceModelRevisionInfo
{
    public int Id { get; set; }
    public string FileName { get; set; } = "";
    public string Hash { get; set; } = "";
    public string Time { get; set; } = "";
    public bool IsCurrentRevision { get; set; }
}

/// <summary>Inventory row for one attached reference model (issue #25 §3).</summary>
public sealed class ReferenceModelInventoryItem
{
    public int Id { get; set; }
    public string Guid { get; set; } = "";
    public string Title { get; set; } = "";
    public string Filename { get; set; } = "";
    public string ActiveFilePath { get; set; } = "";
    public bool SourceFileExists { get; set; }
    public bool ActiveFileExists { get; set; }
    public bool Visibility { get; set; }
    public Point3D? Position { get; set; }
    public double Scale { get; set; } = 1.0;
    public double Rotation { get; set; }
    public string BasePointGuid { get; set; } = "";
    public List<ReferenceModelRevisionInfo> Revisions { get; set; } = new List<ReferenceModelRevisionInfo>();
}

/// <summary>Result of <c>tekla_list_reference_models</c>.</summary>
public sealed class ReferenceModelInventoryResult
{
    public int TotalCount { get; set; }
    public List<ReferenceModelInventoryItem> Models { get; set; } = new List<ReferenceModelInventoryItem>();
    public bool Truncated { get; set; }
    public string Backend { get; set; } = "";
    public string? Message { get; set; }
}

/// <summary>One resolved numeric Tekla ID entry (issue #25 §3).</summary>
public sealed class ResolvedIdItem
{
    public int Id { get; set; }
    public bool Found { get; set; }
    public string Guid { get; set; } = "";
    public string Type { get; set; } = "";
    public string Name { get; set; } = "";
}

/// <summary>Result of <c>tekla_resolve_ids</c>.</summary>
public sealed class IdResolutionResult
{
    public int RequestedCount { get; set; }
    public int ResolvedCount { get; set; }
    public List<ResolvedIdItem> Items { get; set; } = new List<ResolvedIdItem>();
    public string Backend { get; set; } = "";
    public string? Message { get; set; }
}
