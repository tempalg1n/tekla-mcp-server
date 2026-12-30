using System.Collections.Generic;

namespace TeklaMcp.Core.Models;

/// <summary>
/// A plugin, custom component or system component to insert with explicit input (backlog §5).
/// Unlike <see cref="ConnectionSpec"/> (primary + secondaries), components take an ORDERED list of
/// objects, points and polygons — the order the component's input definition expects.
/// </summary>
public sealed class ComponentSpec
{
    /// <summary>Plugin / custom component name as in the catalog (tekla_list_catalog kind=components).</summary>
    public string Name { get; set; } = "";

    /// <summary>"plugin" (default), "custom" or "system" (then <see cref="Number"/> is required).</summary>
    public string? Kind { get; set; }

    /// <summary>System components only: the component number (&gt; 0).</summary>
    public int? Number { get; set; }

    /// <summary>The input, in the order the component expects it.</summary>
    public List<ComponentInputSpec> Inputs { get; set; } = new List<ComponentInputSpec>();

    /// <summary>Saved attributes file to load first (name without extension, as in the dialog).</summary>
    public string? AttributesFile { get; set; }

    /// <summary>Attribute values set after the file, so they override it.</summary>
    public List<ComponentAttributeSpec> Attributes { get; set; } = new List<ComponentAttributeSpec>();
}

/// <summary>One input item: an object, one point, a point pair, or a polygon (GLOBAL mm).</summary>
public sealed class ComponentInputSpec
{
    /// <summary>"object", "object_group", "point", "two_points" or "polygon".</summary>
    public string Type { get; set; } = "";

    /// <summary>type=object: the model object's GUID.</summary>
    public string? Guid { get; set; }

    /// <summary>type=object_group: grouped collection of model object GUIDs (issue #25 §1).</summary>
    public List<string> Guids { get; set; } = new List<string>();

    /// <summary>type=point: 1 point; two_points: 2; polygon: 3 or more.</summary>
    public List<Point3D> Points { get; set; } = new List<Point3D>();
}

/// <summary>Inspection result for <c>tekla_get_component</c> (issue #25 §1).</summary>
public sealed class ComponentInspectResult
{
    public bool Found { get; set; }
    public string Guid { get; set; } = "";
    public int Id { get; set; }
    public string Type { get; set; } = "";
    public string Name { get; set; } = "";
    public int Number { get; set; }
    public string PrimaryGuid { get; set; } = "";
    public List<string> SecondaryGuids { get; set; } = new List<string>();
    public Dictionary<string, string> Attributes { get; set; } = new Dictionary<string, string>();
    public int ChildrenTotal { get; set; }
    public List<ModelObjectInfo> Children { get; set; } = new List<ModelObjectInfo>();
    public bool Truncated { get; set; }
    public string Backend { get; set; } = "";
    public string? Message { get; set; }
}

/// <summary>Preview/apply result for <c>tekla_modify_component</c> (issue #25 §1).</summary>
public sealed class ComponentModifyResult
{
    public string Operation { get; set; } = "modify_component";
    public bool Applied { get; set; }
    public string Outcome { get; set; } = "";
    public WriteTarget? Target { get; set; }
    public string Guid { get; set; } = "";
    public string Name { get; set; } = "";
    public int Number { get; set; }
    public int ChildCountBefore { get; set; }
    public int ChildCountAfter { get; set; }
    public List<string> AttributesApplied { get; set; } = new List<string>();
    public List<string> Errors { get; set; } = new List<string>();
    public List<string> Warnings { get; set; } = new List<string>();
    public string Backend { get; set; } = "";
    public string? Message { get; set; }
}

public sealed class ComponentAttributeSpec
{
    public string Name { get; set; } = "";
    public string Value { get; set; } = "";

    /// <summary>"string" (default), "int" or "double" — must match the attribute's type in the component.</summary>
    public string? Type { get; set; }
}
