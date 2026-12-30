using System.Collections.Generic;

namespace TeklaMcp.Core.Models;

/// <summary>Rule mapping IFC reference-model objects to native Tekla parts (issue #54).</summary>
public sealed class ReferenceMappingRule
{
    public string? Entity { get; set; }
    public string? NameContains { get; set; }
    public string? ObjectTypeContains { get; set; }
    /// <summary>beam (default), column, or plate.</summary>
    public string Kind { get; set; } = "beam";
    public string Profile { get; set; } = "";
    public string Material { get; set; } = "";
    public string Class { get; set; } = "";
    public string? Name { get; set; }
    public string? Depth { get; set; }
    public double RotationOffsetDelta { get; set; }
}

/// <summary>Request for <c>tekla_convert_reference_objects</c> (issue #54).</summary>
public sealed class ReferenceConvertRequest
{
    public bool UseSelection { get; set; }
    public List<int> Ids { get; set; } = new List<int>();
    public List<string> ExternalGuids { get; set; } = new List<string>();
    public string? ReferenceModelTitle { get; set; }
    public string? NameContains { get; set; }
    public List<ReferenceMappingRule> MappingRules { get; set; } = new List<ReferenceMappingRule>();
    public int Limit { get; set; } = 50;
}

public sealed class ReferenceConvertItem
{
    public int SourceId { get; set; }
    public string ExternalGuid { get; set; } = "";
    public string SourceEntity { get; set; } = "";
    public string SourceName { get; set; } = "";
    public string? MatchedRule { get; set; }
    public string Kind { get; set; } = "";
    public string Profile { get; set; } = "";
    public string Material { get; set; } = "";
    public string Class { get; set; } = "";
    public Point3D? Start { get; set; }
    public Point3D? End { get; set; }
    public List<Point3D> Contour { get; set; } = new List<Point3D>();
    public double RotationOffset { get; set; }
    public string? CreatedGuid { get; set; }
    public string? SkippedReason { get; set; }
    public List<string> Warnings { get; set; } = new List<string>();
}

/// <summary>Preview/apply result for <c>tekla_convert_reference_objects</c>.</summary>
public sealed class ReferenceConvertResult
{
    public string Operation { get; set; } = "convert_reference_objects";
    public bool Applied { get; set; }
    public string Outcome { get; set; } = "";
    public WriteTarget? Target { get; set; }
    public int ScannedCount { get; set; }
    public int MatchedCount { get; set; }
    public int CreatedCount { get; set; }
    public int SkippedCount { get; set; }
    public List<ReferenceConvertItem> Items { get; set; } = new List<ReferenceConvertItem>();
    public List<string> Errors { get; set; } = new List<string>();
    public List<string> Warnings { get; set; } = new List<string>();
    public string Backend { get; set; } = "";
    public string? Message { get; set; }
}
