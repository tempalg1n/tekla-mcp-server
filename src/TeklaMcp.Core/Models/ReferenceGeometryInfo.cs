using System.Collections.Generic;

namespace TeklaMcp.Core.Models;

/// <summary>
/// Geometry and semantic metadata for one selected/reference-model object. Reference objects
/// often have an empty Tekla GUID, so <see cref="Id"/> is the primary address inside a session.
/// </summary>
public sealed class ReferenceGeometryInfo
{
    public int Id { get; set; }
    public string Guid { get; set; } = "";
    public string ExternalGuid { get; set; } = "";
    public string Entity { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string ObjectType { get; set; } = "";
    public string ReferenceModelTitle { get; set; } = "";
    public string ReferenceModelFile { get; set; } = "";
    public double? OverallWidth { get; set; }
    public double? OverallHeight { get; set; }
    public double? MinX { get; set; }
    public double? MinY { get; set; }
    public double? MinZ { get; set; }
    public double? MaxX { get; set; }
    public double? MaxY { get; set; }
    public double? MaxZ { get; set; }

    /// <summary>
    /// Where the AABB came from: "tekla-faces" (exact, from Open API face polygons),
    /// "tekla-report-bbox" (Tekla's BOUNDING_BOX_* report properties on the reference object), or
    /// "ifc-placement-estimate" (rectangle spanned by placement + OverallWidth/Height —
    /// correct position/extent in the wall plane, zero thickness). Empty when no AABB.
    /// </summary>
    public string AabbSource { get; set; } = "";

    /// <summary>Explicit diagnostic status: faces | report-bbox-only | ifc-placement-estimate | empty (issue #54).</summary>
    public string GeometryStatus { get; set; } = "";

    /// <summary>World placement origin (GLOBAL model mm), when resolvable.</summary>
    public Point3D? PlacementOrigin { get; set; }
    /// <summary>World placement axes (unit vectors in GLOBAL model coordinates).</summary>
    public Point3D? PlacementXAxis { get; set; }
    public Point3D? PlacementYAxis { get; set; }
    public Point3D? PlacementZAxis { get; set; }
    /// <summary>"ifc-file" when the placement was parsed from the reference IFC on disk.</summary>
    public string PlacementSource { get; set; } = "";

    /// <summary>Insertion transform of the parent ReferenceModel (Position, Scale, Rotation, Rotation3D axes).</summary>
    public ReferenceOverlayTransformInfo? OverlayTransform { get; set; }

    public List<ReferenceFaceInfo> Faces { get; set; } = new List<ReferenceFaceInfo>();
    public Dictionary<string, string> Attributes { get; set; } =
        new Dictionary<string, string>();
    public bool Truncated { get; set; }
    public string? Message { get; set; }
}

/// <summary>Parent reference-model insertion transform applied to IFC placements (issue #44).</summary>
public sealed class ReferenceOverlayTransformInfo
{
    public Point3D? Position { get; set; }
    public double Scale { get; set; } = 1.0;
    public double RotationDegrees { get; set; }
    public Point3D? AxisX { get; set; }
    public Point3D? AxisY { get; set; }
    public Point3D? AxisZ { get; set; }
    /// <summary>"rotation3d", "rotation" or "identity".</summary>
    public string Source { get; set; } = "";
}

/// <summary>A capped face polygon from a reference object, expressed in global model mm.</summary>
public sealed class ReferenceFaceInfo
{
    public List<Point3D> Points { get; set; } = new List<Point3D>();
}
