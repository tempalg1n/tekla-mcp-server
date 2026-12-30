using System.Collections.Generic;

namespace TeklaMcp.Core.Models;

/// <summary>Request for <c>tekla_export_wireframe</c> (issue #48 §6).</summary>
public sealed class WireframeExportRequest
{
    public string Path { get; set; } = "";
    public ObjectQuery Query { get; set; } = new ObjectQuery();
    public double NodeToleranceMm { get; set; } = 5.0;
    public bool IncludePlates { get; set; }
    public int MaxObjects { get; set; } = 10000;
}

public sealed class WireframeNode
{
    public int Id { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double Z { get; set; }
}

public sealed class WireframeMember
{
    public string Guid { get; set; } = "";
    public int Id { get; set; }
    public string Type { get; set; } = "";
    public string Name { get; set; } = "";
    public string Profile { get; set; } = "";
    public string Material { get; set; } = "";
    public string Class { get; set; } = "";
    public int? Phase { get; set; }
    public string AssemblyPos { get; set; } = "";
    public int StartNode { get; set; }
    public int EndNode { get; set; }
    public double LengthMm { get; set; }
    public double RotationOffset { get; set; }
}

public sealed class WireframeDocument
{
    public string ModelName { get; set; } = "";
    public string Units { get; set; } = "mm";
    public double NodeToleranceMm { get; set; }
    public List<WireframeNode> Nodes { get; set; } = new List<WireframeNode>();
    public List<WireframeMember> Members { get; set; } = new List<WireframeMember>();
}

/// <summary>Preview/apply result for <c>tekla_export_wireframe</c>.</summary>
public sealed class WireframeExportResult
{
    public string Operation { get; set; } = "export_wireframe";
    public bool Applied { get; set; }
    public string Outcome { get; set; } = "";
    public WriteTarget? Target { get; set; }
    public string Path { get; set; } = "";
    public int ScannedObjects { get; set; }
    public int NodeCount { get; set; }
    public int MemberCount { get; set; }
    public long? FileSizeBytes { get; set; }
    public string? Sha256 { get; set; }
    public bool Truncated { get; set; }
    public List<string> Errors { get; set; } = new List<string>();
    public string Backend { get; set; } = "";
    public string? Message { get; set; }
}
