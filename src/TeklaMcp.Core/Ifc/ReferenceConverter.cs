using System;
using System.Collections.Generic;
using System.Linq;
using TeklaMcp.Core.Models;

namespace TeklaMcp.Core.Ifc;

/// <summary>
/// Pure geometry/mapping helper converting <see cref="ReferenceGeometryInfo"/> entries into native
/// <see cref="PartSpec"/> drafts (issue #54). Computes beam/column centrelines, right-handed
/// <c>rotationOffset</c> (inverting sign when <c>start→end</c> opposes IFC local X), and plate contours.
/// </summary>
public static class ReferenceConverter
{
    public static ReferenceMappingRule? MatchRule(
        ReferenceGeometryInfo info,
        IReadOnlyList<ReferenceMappingRule> rules)
    {
        if (rules == null) return null;
        foreach (var rule in rules)
        {
            if (rule == null || string.IsNullOrWhiteSpace(rule.Profile)) continue;
            if (!string.IsNullOrWhiteSpace(rule.Entity) &&
                info.Entity.IndexOf(rule.Entity!.Trim(), StringComparison.OrdinalIgnoreCase) < 0)
                continue;
            if (!string.IsNullOrWhiteSpace(rule.NameContains) &&
                info.Name.IndexOf(rule.NameContains!.Trim(), StringComparison.OrdinalIgnoreCase) < 0)
                continue;
            if (!string.IsNullOrWhiteSpace(rule.ObjectTypeContains) &&
                info.ObjectType.IndexOf(rule.ObjectTypeContains!.Trim(), StringComparison.OrdinalIgnoreCase) < 0)
                continue;
            return rule;
        }
        return null;
    }

    public static bool TryBuildSpec(
        ReferenceGeometryInfo info,
        ReferenceMappingRule rule,
        out PartSpec? spec,
        out ReferenceConvertItem item)
    {
        spec = null;
        var kind = (rule.Kind ?? "beam").Trim().ToLowerInvariant();
        item = new ReferenceConvertItem
        {
            SourceId = info.Id,
            ExternalGuid = info.ExternalGuid,
            SourceEntity = info.Entity,
            SourceName = info.Name,
            MatchedRule = $"{rule.Entity ?? "*"}:{rule.Profile}",
            Kind = kind,
            Profile = rule.Profile,
            Material = rule.Material ?? "",
            Class = rule.Class ?? "",
        };

        if (!info.MinX.HasValue || !info.MaxX.HasValue || !info.MinY.HasValue ||
            !info.MaxY.HasValue || !info.MinZ.HasValue || !info.MaxZ.HasValue)
        {
            item.SkippedReason = $"No bounding box available (geometryStatus='{info.GeometryStatus}').";
            return false;
        }

        var cx = (info.MinX.Value + info.MaxX.Value) * 0.5;
        var cy = (info.MinY.Value + info.MaxY.Value) * 0.5;
        var cz = (info.MinZ.Value + info.MaxZ.Value) * 0.5;
        var ex = info.MaxX.Value - info.MinX.Value;
        var ey = info.MaxY.Value - info.MinY.Value;
        var ez = info.MaxZ.Value - info.MinZ.Value;
        var partName = !string.IsNullOrWhiteSpace(rule.Name) ? rule.Name! : info.Name;

        if (kind == "plate")
        {
            List<Point3D> contour;
            if (ex <= ey && ex <= ez)
            {
                contour = new List<Point3D>
                {
                    new Point3D(cx, info.MinY.Value, info.MinZ.Value),
                    new Point3D(cx, info.MaxY.Value, info.MinZ.Value),
                    new Point3D(cx, info.MaxY.Value, info.MaxZ.Value),
                    new Point3D(cx, info.MinY.Value, info.MaxZ.Value),
                };
            }
            else if (ey <= ex && ey <= ez)
            {
                contour = new List<Point3D>
                {
                    new Point3D(info.MinX.Value, cy, info.MinZ.Value),
                    new Point3D(info.MaxX.Value, cy, info.MinZ.Value),
                    new Point3D(info.MaxX.Value, cy, info.MaxZ.Value),
                    new Point3D(info.MinX.Value, cy, info.MaxZ.Value),
                };
            }
            else
            {
                contour = new List<Point3D>
                {
                    new Point3D(info.MinX.Value, info.MinY.Value, cz),
                    new Point3D(info.MaxX.Value, info.MinY.Value, cz),
                    new Point3D(info.MaxX.Value, info.MaxY.Value, cz),
                    new Point3D(info.MinX.Value, info.MaxY.Value, cz),
                };
            }
            item.Contour = contour;
            spec = new PartSpec
            {
                Kind = "plate",
                Contour = contour,
                Profile = rule.Profile,
                Material = rule.Material ?? "",
                Class = rule.Class ?? "",
                Name = partName,
                Position = string.IsNullOrWhiteSpace(rule.Depth)
                    ? new PartPosition { Depth = "MIDDLE" }
                    : new PartPosition { Depth = rule.Depth! },
            };
            return true;
        }

        Point3D axis;
        double span;
        if (kind == "column")
        {
            axis = new Point3D(0, 0, 1);
            span = ez;
        }
        else if (info.PlacementXAxis != null && Length(info.PlacementXAxis) > 1e-6)
        {
            axis = Normalize(info.PlacementXAxis);
            span = Math.Abs(axis.X) * ex + Math.Abs(axis.Y) * ey + Math.Abs(axis.Z) * ez;
        }
        else if (ex >= ey && ex >= ez)
        {
            axis = new Point3D(1, 0, 0);
            span = ex;
        }
        else if (ey >= ex && ey >= ez)
        {
            axis = new Point3D(0, 1, 0);
            span = ey;
        }
        else
        {
            axis = new Point3D(0, 0, 1);
            span = ez;
        }

        if (span < 1.0)
        {
            item.SkippedReason = "Degenerate member length (< 1 mm).";
            return false;
        }

        var half = span * 0.5;
        var start = new Point3D(
            Math.Round(cx - axis.X * half, 2),
            Math.Round(cy - axis.Y * half, 2),
            Math.Round(cz - axis.Z * half, 2));
        var end = new Point3D(
            Math.Round(cx + axis.X * half, 2),
            Math.Round(cy + axis.Y * half, 2),
            Math.Round(cz + axis.Z * half, 2));

        var twist = ComputeRotationOffset(start, end, info.PlacementXAxis, info.PlacementZAxis) + rule.RotationOffsetDelta;
        twist = Math.Round(twist, 2);

        item.Start = start;
        item.End = end;
        item.RotationOffset = twist;

        spec = new PartSpec
        {
            Kind = kind == "column" ? "column" : "beam",
            Start = start,
            End = end,
            Profile = rule.Profile,
            Material = rule.Material ?? "",
            Class = rule.Class ?? "",
            Name = partName,
            Position = new PartPosition
            {
                Plane = "MIDDLE",
                Rotation = "TOP",
                RotationOffset = twist,
                Depth = string.IsNullOrWhiteSpace(rule.Depth) ? "MIDDLE" : rule.Depth!,
            },
        };
        return true;
    }

    /// <summary>
    /// Computes signed right-handed twist angle (degrees) about <c>start→end</c> from global +Z
    /// (or +X for vertical members) toward <paramref name="ifcLocalZ"/>. Flips sign if
    /// <c>start→end</c> opposes <paramref name="ifcLocalX"/> (issue #54 note).
    /// </summary>
    public static double ComputeRotationOffset(
        Point3D start,
        Point3D end,
        Point3D? ifcLocalX,
        Point3D? ifcLocalZ)
    {
        if (ifcLocalZ == null || Length(ifcLocalZ) < 1e-6) return 0.0;
        var dir = Normalize(new Point3D(end.X - start.X, end.Y - start.Y, end.Z - start.Z));
        if (Length(dir) < 1e-6) return 0.0;

        var refUp = Math.Abs(dir.Z) > 0.99 ? new Point3D(1, 0, 0) : new Point3D(0, 0, 1);
        var uRef = ProjectPerpendicular(refUp, dir);
        var uIfc = ProjectPerpendicular(Normalize(ifcLocalZ), dir);
        if (Length(uRef) < 1e-6 || Length(uIfc) < 1e-6) return 0.0;
        uRef = Normalize(uRef);
        uIfc = Normalize(uIfc);

        var dot = Math.Max(-1.0, Math.Min(1.0, Dot(uRef, uIfc)));
        var sin = Dot(Cross(uRef, uIfc), dir);
        // Dot(Cross(uRef, uIfc), dir) is already signed right-handed about start→end, so reversing
        // the beam handles automatically inverts the twist sign relative to IFC local X.
        return Math.Atan2(sin, dot) * 180.0 / Math.PI;
    }

    private static double Length(Point3D v) => Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);
    private static double Dot(Point3D a, Point3D b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    private static Point3D Cross(Point3D a, Point3D b) => new Point3D(
        a.Y * b.Z - a.Z * b.Y,
        a.Z * b.X - a.X * b.Z,
        a.X * b.Y - a.Y * b.X);
    private static Point3D Normalize(Point3D v)
    {
        var l = Length(v);
        return l < 1e-9 ? new Point3D(0, 0, 0) : new Point3D(v.X / l, v.Y / l, v.Z / l);
    }
    private static Point3D ProjectPerpendicular(Point3D v, Point3D axis)
    {
        var d = Dot(v, axis);
        return new Point3D(v.X - axis.X * d, v.Y - axis.Y * d, v.Z - axis.Z * d);
    }
}
