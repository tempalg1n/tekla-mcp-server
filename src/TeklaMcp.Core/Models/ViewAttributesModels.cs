using System.Collections.Generic;

namespace TeklaMcp.Core.Models;

/// <summary>One filter row in a Tekla <c>.vi.filter</c> / <c>.vi.npfilter</c> file (issue #29).</summary>
public sealed class ViewFilterRule
{
    public int OpenParens { get; set; }
    public bool Enabled { get; set; } = true;
    /// <summary>co_part, co_assembly, TemplateCategory, etc.</summary>
    public string Category { get; set; } = "co_part";
    /// <summary>Friendly name ('name', 'class', 'profile', 'material', 'phase') or raw Tekla token ('proNAME').</summary>
    public string Property { get; set; } = "proNAME";
    public string PropertyLabel { get; set; } = "";
    /// <summary>==, !=, &lt;, &gt;, &lt;=, &gt;=, contains, not_contains, starts_with, ends_with.</summary>
    public string Operator { get; set; } = "==";
    public string OperatorLabel { get; set; } = "";
    public string Value { get; set; } = "";
    public int CloseParens { get; set; }
    /// <summary>&amp;&amp; (default) or ||.</summary>
    public string Logic { get; set; } = "&&";
}

/// <summary>Parsed <c>.vi</c>, <c>.vi.filter</c>, and <c>.vi.npfilter</c> bundle (issue #29).</summary>
public sealed class ViewAttributesInfo
{
    public string Name { get; set; } = "";
    public bool Found { get; set; }
    public string? ViPath { get; set; }
    public string? FilterPath { get; set; }
    public string? NeighbourFilterPath { get; set; }
    public string Encoding { get; set; } = "cp1251+utf8-xml-bytes";
    public Dictionary<string, string> Settings { get; set; } = new Dictionary<string, string>();
    public List<ViewFilterRule> FilterRules { get; set; } = new List<ViewFilterRule>();
    public List<ViewFilterRule> NeighbourFilterRules { get; set; } = new List<ViewFilterRule>();
    public List<string> Warnings { get; set; } = new List<string>();
    public string Backend { get; set; } = "";
    public string? Message { get; set; }
}

/// <summary>Request for <c>tekla_save_view_attributes</c>.</summary>
public sealed class ViewAttributesSaveRequest
{
    public string Name { get; set; } = "";
    public string BaseFile { get; set; } = "standard";
    public Dictionary<string, string> Overrides { get; set; } = new Dictionary<string, string>();
    public List<ViewFilterRule>? FilterRules { get; set; }
    public List<ViewFilterRule>? NeighbourFilterRules { get; set; }
    public bool OverwriteCached { get; set; }
}

/// <summary>Preview/apply result for <c>tekla_save_view_attributes</c>.</summary>
public sealed class ViewAttributesSaveResult
{
    public string Operation { get; set; } = "save_view_attributes";
    public bool Applied { get; set; }
    public string Outcome { get; set; } = "";
    public WriteTarget? Target { get; set; }
    public string Name { get; set; } = "";
    public string? SuggestedName { get; set; }
    public List<string> WrittenFiles { get; set; } = new List<string>();
    public List<string> Warnings { get; set; } = new List<string>();
    public List<string> Errors { get; set; } = new List<string>();
    public string Backend { get; set; } = "";
    public string? Message { get; set; }
}
