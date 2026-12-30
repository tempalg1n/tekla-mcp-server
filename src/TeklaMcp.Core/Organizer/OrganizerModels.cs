using System.Collections.Generic;

namespace TeklaMcp.Core.Organizer;

/// <summary>One column parsed from a Tekla Object Browser <c>.propertytemplate</c> XML (issue #24).</summary>
public sealed class OrganizerTemplateColumn
{
    public string Name { get; set; } = "";
    public List<string> PropertyNames { get; set; } = new List<string>();
    public string PropertyType { get; set; } = "";
    public string ValueType { get; set; } = "";
    public string UnitType { get; set; } = "";
    public bool GroupBy { get; set; }
    public int GroupByIndex { get; set; } = -1;
    public bool Supported { get; set; } = true;
    public string? UnsupportedReason { get; set; }
}

/// <summary>Parsed <c>.propertytemplate</c> metadata.</summary>
public sealed class OrganizerTemplateInfo
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public string Source { get; set; } = "exported-xml";
    public List<OrganizerTemplateColumn> Columns { get; set; } = new List<OrganizerTemplateColumn>();
    public List<string> Warnings { get; set; } = new List<string>();
}

/// <summary>One node from an exported Organizer <c>.category</c> XML tree (issue #24).</summary>
public sealed class OrganizerCategoryNode
{
    public string Name { get; set; } = "";
    public string Identifier { get; set; } = "";
    public string CategoryType { get; set; } = "";
    public string TemplateName { get; set; } = "";
    public bool HasOnlyAssemblies { get; set; }
    public bool HasRules { get; set; }
    public bool HasExplicitMembership { get; set; }
    public List<string> ExplicitGuids { get; set; } = new List<string>();
    public List<OrganizerCategoryNode> Children { get; set; } = new List<OrganizerCategoryNode>();
}

/// <summary>Parsed <c>.category</c> tree result.</summary>
public sealed class OrganizerCategoryTreeResult
{
    public string Path { get; set; } = "";
    public string Source { get; set; } = "exported-xml";
    public int TotalCategories { get; set; }
    public int TotalExplicitGuids { get; set; }
    public List<OrganizerCategoryNode> Roots { get; set; } = new List<OrganizerCategoryNode>();
    public List<string> Warnings { get; set; } = new List<string>();
}

/// <summary>Request for <c>tekla_analyze_organizer_scope</c>.</summary>
public sealed class OrganizerAnalysisRequest
{
    public string TemplatePath { get; set; } = "";
    public string? CategoryPath { get; set; }
    public string? CategoryName { get; set; }
    public List<string> Guids { get; set; } = new List<string>();
    public bool UseSelection { get; set; }
    public int Limit { get; set; } = 500;
}

public sealed class OrganizerGroupRow
{
    public string Key { get; set; } = "";
    public int Count { get; set; }
    public Dictionary<string, double> Sums { get; set; } = new Dictionary<string, double>();
}

/// <summary>Result of reconstructing an Organizer template report via the live Model API.</summary>
public sealed class OrganizerAnalysisResult
{
    public string Source { get; set; } = "model-api-via-template";
    public string Freshness { get; set; } = "live-model-read";
    public string? ModelFingerprint { get; set; }
    public string TemplateName { get; set; } = "";
    public int ScopeCount { get; set; }
    public int MatchedObjects { get; set; }
    public List<string> GroupByColumns { get; set; } = new List<string>();
    public List<string> UnsupportedColumns { get; set; } = new List<string>();
    public Dictionary<string, double> Totals { get; set; } = new Dictionary<string, double>();
    public List<OrganizerGroupRow> Groups { get; set; } = new List<OrganizerGroupRow>();
    public List<Dictionary<string, string>> Rows { get; set; } = new List<Dictionary<string, string>>();
    public bool Truncated { get; set; }
    public List<string> Warnings { get; set; } = new List<string>();
    public string Backend { get; set; } = "";
    public string? Message { get; set; }
}
