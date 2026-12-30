using System;
using System.Collections.Generic;
using System.Linq;
using TeklaMcp.Core.Models;

namespace TeklaMcp.Mock;

/// <summary>Mock implementations of v0.10.0 read tools (#60 B3/B4).</summary>
public sealed partial class MockTeklaModelService
{
    public ProjectInfoDto GetProjectInfo(IReadOnlyList<string>? udaNames = null)
    {
        var dto = new ProjectInfoDto
        {
            ProjectNumber = "MOCK-2026-01",
            Name = "Mock Steel Frame",
            Builder = "Mock Builder LLC",
            Designer = "Mock Engineer",
            Description = "Synthetic structural steel model for offline MCP testing.",
            Object = "Main Building",
            Location = "Grid A-D / 1-3",
            Address = "100 Sample St",
            Town = "Mock City",
            Country = "Testland",
            StartDate = "2026-01-01",
            EndDate = "2026-12-31",
            Info1 = "Stage KMD",
            Info2 = "Rev 0",
            Guid = "00000000-0000-0000-0000-000000000001",
            Backend = BackendName,
        };
        if (udaNames != null && udaNames.Count > 0)
        {
            dto.Udas = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in udaNames)
            {
                if (string.IsNullOrWhiteSpace(name)) continue;
                dto.Udas[name.Trim()] = name.Trim().Equals("PRJ_STAGE", StringComparison.OrdinalIgnoreCase) ? "KMD" : "";
            }
        }
        return dto;
    }

    public DrawingPointTransformResult TransformDrawingPoints(DrawingPointTransformRequest request)
    {
        request = request ?? new DrawingPointTransformRequest();
        var from = (request.FromSpace ?? "model").Trim().ToLowerInvariant();
        var to = (request.ToSpace ?? "view").Trim().ToLowerInvariant();
        var result = new DrawingPointTransformResult
        {
            FromSpace = from,
            ToSpace = to,
            Backend = BackendName,
        };

        var views = GetActiveMockDrawingViews();
        var view = FindTransformView(views, request.ViewId, request.ViewId2, request.ViewIndex);
        if (view == null)
        {
            result.Message = "View not found on the active mock drawing.";
            return result;
        }
        var scale = view.Scale.HasValue && view.Scale.Value > 0 ? view.Scale.Value : 1.0;
        var origin = view.Origin ?? new Point3D();
        var cs = view.DisplayCoordinateSystem ?? new CoordinateSystemInfo
        {
            Origin = new Point3D(),
            AxisX = new Point3D(1, 0, 0),
            AxisY = new Point3D(0, 1, 0),
        };
        var ax = NormalizeVec(cs.AxisX, new Point3D(1, 0, 0));
        var ay = NormalizeVec(cs.AxisY, new Point3D(0, 1, 0));
        var az = CrossVec(ax, ay);

        result.Found = true;
        result.ViewId = view.ViewId;
        result.ViewId2 = view.ViewId2;
        result.ViewName = view.Name;
        result.ViewScale = scale;

        foreach (var p in request.Points ?? new List<Point3D>())
        {
            Point3D viewPt;
            if (from == "view")
                viewPt = new Point3D(p.X, p.Y, p.Z);
            else if (from == "sheet")
                viewPt = new Point3D((p.X - origin.X) * scale, (p.Y - origin.Y) * scale, p.Z * scale);
            else
            {
                var relX = p.X - cs.Origin.X;
                var relY = p.Y - cs.Origin.Y;
                var relZ = p.Z - cs.Origin.Z;
                viewPt = new Point3D(
                    relX * ax.X + relY * ax.Y + relZ * ax.Z,
                    relX * ay.X + relY * ay.Y + relZ * ay.Z,
                    relX * az.X + relY * az.Y + relZ * az.Z);
            }

            Point3D output;
            if (to == "view")
                output = viewPt;
            else if (to == "sheet")
                output = new Point3D(origin.X + viewPt.X / scale, origin.Y + viewPt.Y / scale, viewPt.Z / scale);
            else
                output = new Point3D(
                    cs.Origin.X + viewPt.X * ax.X + viewPt.Y * ay.X + viewPt.Z * az.X,
                    cs.Origin.Y + viewPt.X * ax.Y + viewPt.Y * ay.Y + viewPt.Z * az.Y,
                    cs.Origin.Z + viewPt.X * ax.Z + viewPt.Y * ay.Z + viewPt.Z * az.Z);

            result.Points.Add(new Point3D(
                Math.Round(output.X, 4),
                Math.Round(output.Y, 4),
                Math.Round(output.Z, 4)));
        }

        return result;
    }

    public DrawingViewBomResult GetDrawingViewBom(DrawingViewBomRequest request)
    {
        request = request ?? new DrawingViewBomRequest();
        var result = new DrawingViewBomResult { Backend = BackendName };
        var views = GetActiveMockDrawingViews();
        var view = FindTransformView(views, request.ViewId, request.ViewId2, request.ViewIndex);
        if (view == null)
        {
            result.Message = "View not found on the active mock drawing.";
            return result;
        }

        result.Found = true;
        result.ViewId = view.ViewId;
        result.ViewId2 = view.ViewId2;
        result.ViewName = view.Name;

        var objects = GetActiveMockDrawingObjects()
            .Where(o => (view.ViewId != 0 && o.ViewId == view.ViewId && o.ViewId2 == view.ViewId2) ||
                        o.ViewIndex == view.Index)
            .Where(o => Eq(o.Type, "Part") && !string.IsNullOrWhiteSpace(o.ModelGuid))
            .ToList();

        var seenGuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var cap = Math.Max(1, request.Limit);
        var matchedParts = new List<ModelObjectInfo>();
        foreach (var dObj in objects)
        {
            if (!seenGuids.Add(dObj.ModelGuid)) continue;
            var modelObj = GetObjectByGuid(dObj.ModelGuid);
            if (modelObj == null) continue;
            matchedParts.Add(modelObj);
        }

        result.PartCount = matchedParts.Count;
        if (matchedParts.Count > cap) result.Truncated = true;

        var partGuids = new HashSet<string>(matchedParts.Select(p => p.Guid), StringComparer.OrdinalIgnoreCase);
        foreach (var part in matchedParts.Take(cap))
        {
            var weight = part.WeightKg ?? 0;
            var boltCount = _bolts.Count(b =>
                Eq(b.PartToBoltToGuid, part.Guid) || Eq(b.PartToBeBoltedGuid, part.Guid) ||
                b.OtherPartsGuids.Any(g => Eq(g, part.Guid)));
            var weldCount = _welds.Count(w =>
                Eq(w.MainObjectGuid, part.Guid) || Eq(w.SecondaryObjectGuid, part.Guid));

            result.TotalWeightKg += weight;
            result.TotalNetWeightKg += weight;
            result.Parts.Add(new DrawingViewBomPart
            {
                Guid = part.Guid,
                Id = part.Id,
                Type = part.Type,
                Name = part.Name,
                Class = part.Class,
                Profile = part.Profile,
                Material = part.Material,
                Phase = part.Phase ?? 1,
                PartPos = string.IsNullOrWhiteSpace(part.AssemblyPos) ? "" : "P-" + part.Id,
                AssemblyPos = part.AssemblyPos ?? "",
                LengthMm = part.LengthMm,
                WeightKg = part.WeightKg,
                WeightNetKg = part.WeightKg,
                AreaM2 = part.LengthMm.HasValue ? Math.Round(part.LengthMm.Value / 1000.0 * 0.6, 3) : (double?)null,
                BoltCount = boltCount,
                WeldCount = weldCount,
            });
        }

        if (request.IncludeBolts)
        {
            result.Bolts.AddRange(_bolts
                .Where(b => partGuids.Contains(b.PartToBoltToGuid) ||
                            partGuids.Contains(b.PartToBeBoltedGuid) ||
                            b.OtherPartsGuids.Any(partGuids.Contains))
                .Select(CloneBolt));
        }
        if (request.IncludeWelds)
        {
            result.Welds.AddRange(_welds
                .Where(w => partGuids.Contains(w.MainObjectGuid) || partGuids.Contains(w.SecondaryObjectGuid))
                .Select(CloneWeld));
        }

        result.TotalWeightKg = Math.Round(result.TotalWeightKg, 3);
        result.TotalNetWeightKg = Math.Round(result.TotalNetWeightKg, 3);
        return result;
    }

    private static DrawingViewInfo? FindTransformView(
        List<DrawingViewInfo> views, int? viewId, int? viewId2, int viewIndex)
    {
        if (viewId.HasValue && viewId.Value != 0)
            return views.FirstOrDefault(v => v.ViewId == viewId.Value && (!viewId2.HasValue || v.ViewId2 == viewId2.Value));
        if (viewIndex >= 0 && viewIndex < views.Count)
            return views[viewIndex];
        return views.FirstOrDefault();
    }

    private static Point3D NormalizeVec(Point3D v, Point3D fallback)
    {
        var len = Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);
        return len < 1e-12 ? fallback : new Point3D(v.X / len, v.Y / len, v.Z / len);
    }

    private static Point3D CrossVec(Point3D a, Point3D b) =>
        new Point3D(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
}
