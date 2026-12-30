using System;
using System.Collections.Generic;
using System.Linq;
using TeklaMcp.Core;
using TeklaMcp.Core.Models;
using TS = Tekla.Structures;
using TSD = Tekla.Structures.Drawing;
using TSG = Tekla.Structures.Geometry3d;
using TSM = Tekla.Structures.Model;

namespace TeklaMcp.Tekla;

/// <summary>Live-Tekla implementations of <c>tekla_transform_drawing_points</c> and <c>tekla_get_drawing_view_bom</c> (issue #60 B3/B4).</summary>
public sealed partial class TeklaModelService
{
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

        var handler = GetDrawingHandler();
        var active = TryGetActiveDrawing(handler);
        if (active == null)
        {
            result.Message = "No active drawing.";
            return result;
        }
        var views = EnumerateViews(active);
        var view = ResolveView(views, request.ViewIndex, request.ViewId, request.ViewId2);
        if (view == null)
        {
            result.Message = "Target view not found on the active drawing.";
            return result;
        }

        var viewId = GetOwnViewIdentifier(view);
        var scale = view.Attributes?.Scale ?? 1.0;
        if (scale <= 0) scale = 1.0;
        var origin = view.Origin ?? new TSG.Point(0, 0, 0);

        result.Found = true;
        result.ViewId = viewId.ID;
        result.ViewId2 = viewId.ID2;
        result.ViewName = view.Name ?? "";
        result.ViewScale = scale;

        var model = GetConnectedModel();
        InGlobalWorkPlane(model, () =>
        {
            var global = new TSG.CoordinateSystem(
                new TSG.Point(0, 0, 0),
                new TSG.Vector(1, 0, 0),
                new TSG.Vector(0, 1, 0));
            var toView = TSG.MatrixFactory.ByCoordinateSystems(global, view.DisplayCoordinateSystem);
            var toModel = TSG.MatrixFactory.ByCoordinateSystems(view.DisplayCoordinateSystem, global);

            foreach (var raw in request.Points ?? new List<Point3D>())
            {
                var p = new TSG.Point(raw.X, raw.Y, raw.Z);
                TSG.Point viewPt;
                if (from == "view")
                    viewPt = p;
                else if (from == "sheet")
                    viewPt = new TSG.Point((p.X - origin.X) * scale, (p.Y - origin.Y) * scale, p.Z * scale);
                else
                    viewPt = toView.Transform(p);

                TSG.Point output;
                if (to == "view")
                    output = viewPt;
                else if (to == "sheet")
                    output = new TSG.Point(origin.X + viewPt.X / scale, origin.Y + viewPt.Y / scale, viewPt.Z / scale);
                else
                    output = toModel.Transform(viewPt);

                result.Points.Add(new Point3D(
                    Math.Round(output.X, 4),
                    Math.Round(output.Y, 4),
                    Math.Round(output.Z, 4)));
            }
            return 0;
        });

        return result;
    }

    public DrawingViewBomResult GetDrawingViewBom(DrawingViewBomRequest request)
    {
        request = request ?? new DrawingViewBomRequest();
        var result = new DrawingViewBomResult { Backend = BackendName };

        var handler = GetDrawingHandler();
        var active = TryGetActiveDrawing(handler);
        if (active == null)
        {
            result.Message = "No active drawing.";
            return result;
        }
        var views = EnumerateViews(active);
        var view = ResolveView(views, request.ViewIndex, request.ViewId, request.ViewId2);
        if (view == null)
        {
            result.Message = "Target view not found on the active drawing.";
            return result;
        }

        var viewId = GetOwnViewIdentifier(view);
        result.Found = true;
        result.ViewId = viewId.ID;
        result.ViewId2 = viewId.ID2;
        result.ViewName = view.Name ?? "";

        var model = GetConnectedModel();
        var cap = Math.Max(1, request.Limit);
        var seenParts = new HashSet<int>();
        var seenBolts = new HashSet<int>();
        var seenWelds = new HashSet<int>();

        InGlobalWorkPlane(model, () =>
        {
            var en = view.GetAllObjects(new[] { typeof(TSD.Part) });
            while (SafeMoveNext(en))
            {
                if (!(en.Current is TSD.Part dPart)) continue;
                var mid = dPart.ModelIdentifier;
                if (mid == null || mid.ID == 0 || !seenParts.Add(mid.ID)) continue;

                var modelPart = model.SelectModelObject(mid) as TSM.Part;
                if (modelPart == null) continue;

                result.PartCount++;
                var row = new DrawingViewBomPart
                {
                    Guid = ModelGuid(modelPart),
                    Id = modelPart.Identifier.ID,
                    Type = modelPart.GetType().Name,
                    Name = modelPart.Name ?? "",
                    Class = modelPart.Class ?? "",
                    Profile = modelPart.Profile?.ProfileString ?? "",
                    Material = modelPart.Material?.MaterialString ?? "",
                };
                if (modelPart.GetPhase(out var ph)) row.Phase = ph.PhaseNumber;
                var partPos = "";
                if (modelPart.GetReportProperty("PART_POS", ref partPos)) row.PartPos = partPos;
                var asmPos = "";
                if (modelPart.GetReportProperty("ASSEMBLY_POS", ref asmPos)) row.AssemblyPos = asmPos;
                double length = 0, weight = 0, weightNet = 0, area = 0;
                if (modelPart.GetReportProperty("LENGTH", ref length)) row.LengthMm = Math.Round(length, 1);
                if (modelPart.GetReportProperty("WEIGHT", ref weight))
                {
                    row.WeightKg = Math.Round(weight, 3);
                    result.TotalWeightKg += weight;
                }
                if (modelPart.GetReportProperty("WEIGHT_NET", ref weightNet))
                {
                    row.WeightNetKg = Math.Round(weightNet, 3);
                    result.TotalNetWeightKg += weightNet;
                }
                if (modelPart.GetReportProperty("AREA", ref area)) row.AreaM2 = Math.Round(area, 4);

                if (request.IncludeBolts)
                {
                    var bolts = modelPart.GetBolts();
                    while (bolts.MoveNext())
                    {
                        if (!(bolts.Current is TSM.BoltGroup bg)) continue;
                        row.BoltCount++;
                        if (seenBolts.Add(bg.Identifier.ID)) result.Bolts.Add(MapBoltGroup(bg));
                    }
                }
                if (request.IncludeWelds)
                {
                    var welds = modelPart.GetWelds();
                    while (welds.MoveNext())
                    {
                        if (!(welds.Current is TSM.BaseWeld w)) continue;
                        row.WeldCount++;
                        if (seenWelds.Add(w.Identifier.ID)) result.Welds.Add(MapWeld(w));
                    }
                }

                if (result.Parts.Count < cap) result.Parts.Add(row);
                else result.Truncated = true;
            }
            return 0;
        });

        result.TotalWeightKg = Math.Round(result.TotalWeightKg, 3);
        result.TotalNetWeightKg = Math.Round(result.TotalNetWeightKg, 3);
        return result;
    }
}
