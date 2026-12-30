using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TeklaMcp.Core;
using TeklaMcp.Core.Models;
using TSM = Tekla.Structures.Model;
using TSMUI = Tekla.Structures.Model.UI;

namespace TeklaMcp.Tekla;

/// <summary>Live-Tekla implementation of reinforcement tools (issue #51).</summary>
public sealed partial class TeklaModelService
{
    public RebarListResult GetRebars(IReadOnlyList<string>? partGuids, bool useSelection, int limit)
    {
        var result = new RebarListResult { Backend = BackendName };
        var model = GetConnectedModel();
        RequireOpenModel();

        return InGlobalWorkPlane(model, () =>
        {
            var parts = CollectTargetParts(model, partGuids, useSelection);
            if (parts.Count == 0 && !useSelection && (partGuids == null || partGuids.Count == 0))
            {
                result.Message = "Provide partGuids or useSelection=true.";
                return result;
            }
            result.PartsScanned = parts.Count;
            var cap = Math.Max(1, limit);
            var seen = new HashSet<int>();

            foreach (var part in parts)
            {
                var en = part.GetReinforcements();
                while (en.MoveNext())
                {
                    if (!(en.Current is TSM.ModelObject mo) || !seen.Add(mo.Identifier.ID)) continue;
                    if (result.Rebars.Count >= cap) { result.Truncated = true; continue; }
                    result.Rebars.Add(MapRebar(mo));
                }
            }
            return result;
        });
    }

    public RebarScheduleResult GetRebarSchedule(
        ObjectQuery query, IReadOnlyList<string>? partGuids, bool groupByName, bool groupByClass, int limit)
    {
        var result = new RebarScheduleResult { Backend = BackendName };
        var model = GetConnectedModel();
        RequireOpenModel();
        query = query ?? new ObjectQuery();

        return InGlobalWorkPlane(model, () =>
        {
            IEnumerable<TSM.Part> parts;
            if (partGuids != null && partGuids.Count > 0)
                parts = CollectTargetParts(model, partGuids, false);
            else if (query.UseSelection)
                parts = CollectTargetParts(model, null, true);
            else
                parts = EnumerateSource(model, query, partsFallback: true).OfType<TSM.Part>();

            var cap = Math.Max(1, limit);
            var seenRebars = new HashSet<int>();
            var groups = new Dictionary<string, RebarScheduleRow>(StringComparer.OrdinalIgnoreCase);

            foreach (var part in parts)
            {
                if (partGuids == null && !query.UseSelection)
                {
                    var basic = MapBasic(part);
                    if (basic == null || !Matches(basic, query) || !MatchesUda(part, query)) continue;
                }
                result.PartsScanned++;

                var en = part.GetReinforcements();
                while (en.MoveNext())
                {
                    if (!(en.Current is TSM.ModelObject mo) || !seenRebars.Add(mo.Identifier.ID)) continue;
                    if (result.RebarObjectsScanned >= cap) { result.Truncated = true; continue; }
                    result.RebarObjectsScanned++;

                    var info = MapRebar(mo);
                    var key = $"{info.Grade}|{info.Size}|{(groupByClass ? info.Class.ToString(CultureInfo.InvariantCulture) : "")}|{(groupByName ? info.Name : "")}";
                    if (!groups.TryGetValue(key, out var row))
                    {
                        row = new RebarScheduleRow
                        {
                            Grade = info.Grade,
                            Size = info.Size,
                            Class = groupByClass ? info.Class : (int?)null,
                            Name = groupByName ? info.Name : null,
                        };
                        groups[key] = row;
                    }
                    row.GroupCount++;
                    var bars = info.NumberOfBars ?? 1;
                    row.BarCount += bars;
                    result.TotalBars += bars;
                    if (info.LengthTotalMm is double lenMm)
                    {
                        var lenM = lenMm / 1000.0;
                        row.TotalLengthM += lenM;
                        result.TotalLengthM += lenM;
                    }
                    if (info.WeightTotalKg is double w)
                    {
                        row.TotalWeightKg += w;
                        result.TotalWeightKg += w;
                    }
                }
            }

            result.Rows = groups.Values
                .OrderBy(r => r.Grade, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => ParseDiameter(r.Size))
                .ThenBy(r => r.Size, StringComparer.OrdinalIgnoreCase)
                .Select(r => new RebarScheduleRow
                {
                    Grade = r.Grade,
                    Size = r.Size,
                    Class = r.Class,
                    Name = r.Name,
                    GroupCount = r.GroupCount,
                    BarCount = r.BarCount,
                    TotalLengthM = Math.Round(r.TotalLengthM, 3),
                    TotalWeightKg = Math.Round(r.TotalWeightKg, 3),
                })
                .ToList();
            result.TotalLengthM = Math.Round(result.TotalLengthM, 3);
            result.TotalWeightKg = Math.Round(result.TotalWeightKg, 3);
            return result;
        });
    }

    public RebarWriteResult CreateRebarGroup(RebarGroupSpec spec, bool apply)
    {
        spec = spec ?? new RebarGroupSpec();
        var result = new RebarWriteResult
        {
            Operation = "create_rebar_group",
            Applied = apply,
            Backend = BackendName,
        };
        var progress = new WriteProgress();

        if (spec.Polygons == null || spec.Polygons.Count == 0 || spec.Polygons.Any(p => p == null || p.Count < 2))
        {
            result.Errors.Add("polygons must contain at least one polygon with >= 2 points.");
            result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
            return result;
        }
        if (spec.StartPoint == null || spec.EndPoint == null)
        {
            result.Errors.Add("startPoint and endPoint are required.");
            result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
            return result;
        }
        if (spec.Spacings == null || spec.Spacings.Count == 0)
        {
            result.Errors.Add("spacings must contain at least one value.");
            result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
            return result;
        }

        try
        {
            var model = GetConnectedModel();
            RequireOpenModel();
            return InGlobalWorkPlane(model, () =>
            {
                if (!(TrySelectObjectByGuid(model, spec.FatherGuid) is TSM.Part father))
                {
                    result.Errors.Add("Father part not found: " + spec.FatherGuid);
                    result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
                    return result;
                }

                result.PlannedCount = 1;
                if (!apply)
                {
                    result.Rebars.Add(new RebarInfo
                    {
                        Guid = "(preview)",
                        Type = "RebarGroup",
                        FatherGuid = spec.FatherGuid,
                        Name = spec.Name,
                        Grade = spec.Grade,
                        Size = spec.Size,
                        Class = spec.Class,
                        Prefix = spec.Prefix,
                        StartNumber = spec.StartNumber,
                        SpacingType = spec.SpacingType,
                        Spacings = spec.Spacings.ToList(),
                        FromPlaneOffset = spec.FromPlaneOffset,
                        StartHook = spec.StartHook,
                        EndHook = spec.EndHook,
                    });
                    result.Outcome = WriteOutcome.Planned;
                    return result;
                }

                var rg = new TSM.RebarGroup
                {
                    Father = father,
                    Name = spec.Name ?? "REBAR",
                    Grade = spec.Grade ?? "A500C",
                    Size = spec.Size ?? "12",
                    Class = spec.Class,
                    NumberingSeries = new TSM.NumberingSeries(spec.Prefix ?? "", spec.StartNumber),
                    StartPoint = ToPoint(spec.StartPoint),
                    EndPoint = ToPoint(spec.EndPoint),
                    FromPlaneOffset = spec.FromPlaneOffset,
                    StartFromPlaneOffset = spec.StartFromPlaneOffset,
                    EndFromPlaneOffset = spec.EndFromPlaneOffset,
                    StartPointOffsetType = TSM.Reinforcement.RebarOffsetTypeEnum.OFFSET_TYPE_COVER_THICKNESS,
                    EndPointOffsetType = TSM.Reinforcement.RebarOffsetTypeEnum.OFFSET_TYPE_COVER_THICKNESS,
                    SpacingType = ParseRebarSpacingType(spec.SpacingType),
                    StirrupType = ParseStirrupType(spec.StirrupType),
                };
                foreach (var polyPts in spec.Polygons)
                {
                    var poly = new TSM.Polygon();
                    foreach (var pt in polyPts) poly.Points.Add(ToPoint(pt));
                    rg.Polygons.Add(poly);
                }
                foreach (var sp in spec.Spacings) rg.Spacings.Add(Convert.ToDouble(sp));
                var radii = spec.RadiusValues != null && spec.RadiusValues.Count > 0
                    ? spec.RadiusValues
                    : new List<double> { Math.Max(20.0, ParseDiameter(spec.Size) * 4.0) };
                foreach (var r in radii) rg.RadiusValues.Add(Convert.ToDouble(r));
                var onPlane = spec.OnPlaneOffsets != null && spec.OnPlaneOffsets.Count > 0
                    ? spec.OnPlaneOffsets
                    : new List<double> { 25.0 };
                foreach (var op in onPlane) rg.OnPlaneOffsets.Add(Convert.ToDouble(op));
                ApplyHook(rg.StartHook, spec.StartHook);
                ApplyHook(rg.EndHook, spec.EndHook);

                progress.BeginWrite();
                if (!rg.Insert())
                    throw new InvalidOperationException("Tekla rejected RebarGroup.Insert().");
                result.CreatedCount = 1;
                rg.SetUserProperty("MCP_ORIGIN", OperationTracker.FormatOrigin("mcp:create_rebar_group"));
                ModelWriteGuard.CommitChecked(() => model.CommitChanges(), progress, result.Operation);

                var fresh = model.SelectModelObject(rg.Identifier) ?? rg;
                result.Rebars.Add(MapRebar(fresh));
                result.Outcome = progress.Outcome(result.Applied, result.CreatedCount, result.Errors.Count);
                return result;
            }, onRestoreFailed: msg => result.Message = AppendMessage(result.Message, msg));
        }
        catch (Exception ex)
        {
            progress.Fail(ex);
            result.Errors.Add(ErrorText.Flatten(ex));
            result.Outcome = progress.Outcome(result.Applied, result.CreatedCount, result.Errors.Count);
            return result;
        }
    }

    public RebarWriteResult CreateRebarMesh(RebarMeshSpec spec, bool apply)
    {
        spec = spec ?? new RebarMeshSpec();
        var result = new RebarWriteResult
        {
            Operation = "create_rebar_mesh",
            Applied = apply,
            Backend = BackendName,
        };
        var progress = new WriteProgress();

        if (spec.Polygon == null || spec.Polygon.Count < 3)
        {
            result.Errors.Add("polygon must contain at least 3 points.");
            result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
            return result;
        }
        if (spec.LongitudinalDistances == null || spec.LongitudinalDistances.Count == 0 ||
            spec.CrossDistances == null || spec.CrossDistances.Count == 0)
        {
            result.Errors.Add("longitudinalDistances and crossDistances must each contain at least one value.");
            result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
            return result;
        }

        try
        {
            var model = GetConnectedModel();
            RequireOpenModel();
            return InGlobalWorkPlane(model, () =>
            {
                if (!(TrySelectObjectByGuid(model, spec.FatherGuid) is TSM.Part father))
                {
                    result.Errors.Add("Father part not found: " + spec.FatherGuid);
                    result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
                    return result;
                }

                result.PlannedCount = 1;
                if (!apply)
                {
                    result.Rebars.Add(new RebarInfo
                    {
                        Guid = "(preview)",
                        Type = "RebarMesh",
                        FatherGuid = spec.FatherGuid,
                        Name = spec.Name,
                        Grade = spec.Grade,
                        LongitudinalSize = spec.LongitudinalSize,
                        CrossSize = spec.CrossSize,
                        LongitudinalDistances = spec.LongitudinalDistances.ToList(),
                        CrossDistances = spec.CrossDistances.ToList(),
                        Class = spec.Class,
                        Prefix = spec.Prefix,
                        StartNumber = spec.StartNumber,
                        FromPlaneOffset = spec.FromPlaneOffset,
                        CatalogName = spec.CatalogName,
                    });
                    result.Outcome = WriteOutcome.Planned;
                    return result;
                }

                var grade = string.IsNullOrWhiteSpace(spec.Grade) ? "A500C" : spec.Grade!.Trim();
                var longSize = string.IsNullOrWhiteSpace(spec.LongitudinalSize) ? "10" : spec.LongitudinalSize!.Trim();
                var crossSize = string.IsNullOrWhiteSpace(spec.CrossSize) ? "10" : spec.CrossSize!.Trim();
                var catalogName = string.IsNullOrWhiteSpace(spec.CatalogName) ? "CUSTOM" : spec.CatalogName!.Trim();
                var startPt = spec.StartPoint ?? spec.Polygon[0];
                var endPt = spec.EndPoint ?? spec.Polygon[1];
                var isRect = (spec.MeshType ?? "").Equals("rectangular", StringComparison.OrdinalIgnoreCase);

                var poly = new TSM.Polygon();
                foreach (var pt in spec.Polygon) poly.Points.Add(ToPoint(pt));

                var mesh = new TSM.RebarMesh
                {
                    Father = father,
                    Polygon = poly,
                    StartPoint = ToPoint(startPt),
                    EndPoint = ToPoint(endPt),
                    Name = spec.Name ?? "MESH",
                    Grade = grade,
                    Class = spec.Class,
                    NumberingSeries = new TSM.NumberingSeries(spec.Prefix ?? "", spec.StartNumber),
                    LongitudinalSize = longSize,
                    CrossSize = crossSize,
                    FromPlaneOffset = spec.FromPlaneOffset,
                    StartFromPlaneOffset = spec.StartFromPlaneOffset,
                    EndFromPlaneOffset = spec.EndFromPlaneOffset,
                    StartPointOffsetType = TSM.Reinforcement.RebarOffsetTypeEnum.OFFSET_TYPE_COVER_THICKNESS,
                    EndPointOffsetType = TSM.Reinforcement.RebarOffsetTypeEnum.OFFSET_TYPE_COVER_THICKNESS,
                    CutByFatherPartCuts = spec.CutByFatherPartCuts,
                    CatalogName = catalogName,
                    MeshType = isRect
                        ? TSM.RebarMesh.RebarMeshTypeEnum.RECTANGULAR_MESH
                        : TSM.RebarMesh.RebarMeshTypeEnum.POLYGON_MESH,
                    LongitudinalSpacingMethod = spec.LongitudinalDistances.Count > 1
                        ? TSM.RebarMesh.RebarMeshSpacingMethodEnum.SPACING_TYPE_MULTIPLE_VARYING_DISTANCES
                        : TSM.RebarMesh.RebarMeshSpacingMethodEnum.SPACING_TYPE_SAME_DISTANCE,
                    CrossBarLocation = (spec.CrossBarLocation ?? "").Equals("below", StringComparison.OrdinalIgnoreCase)
                        ? TSM.RebarMesh.RebarMeshCrossBarLocationEnum.LOCATION_TYPE_BELOW
                        : TSM.RebarMesh.RebarMeshCrossBarLocationEnum.LOCATION_TYPE_ABOVE,
                    StartHook = new TSM.RebarHookData { Shape = TSM.RebarHookData.RebarHookShapeEnum.NO_HOOK },
                    EndHook = new TSM.RebarHookData { Shape = TSM.RebarHookData.RebarHookShapeEnum.NO_HOOK },
                };
                if (isRect)
                {
                    var len = Math.Sqrt(
                        Math.Pow(endPt.X - startPt.X, 2) +
                        Math.Pow(endPt.Y - startPt.Y, 2) +
                        Math.Pow(endPt.Z - startPt.Z, 2));
                    double width = 0;
                    if (spec.Polygon.Count >= 3)
                    {
                        var dx = endPt.X - startPt.X;
                        var dy = endPt.Y - startPt.Y;
                        var dz = endPt.Z - startPt.Z;
                        var dLen = len > 1e-6 ? len : 1.0;
                        foreach (var pt in spec.Polygon)
                        {
                            var vx = pt.X - startPt.X;
                            var vy = pt.Y - startPt.Y;
                            var vz = pt.Z - startPt.Z;
                            var cx = vy * dz - vz * dy;
                            var cy = vz * dx - vx * dz;
                            var cz = vx * dy - vy * dx;
                            var perp = Math.Sqrt(cx * cx + cy * cy + cz * cz) / dLen;
                            if (perp > width) width = perp;
                        }
                    }
                    mesh.Length = len > 1e-6 ? len : 1000.0;
                    mesh.Width = width > 1e-6 ? width : Math.Max(100.0, mesh.Length);
                }
                mesh.OnPlaneOffsets.Add(spec.FromPlaneOffset);
                foreach (var d in spec.LongitudinalDistances) mesh.LongitudinalDistances.Add(Convert.ToDouble(d));
                foreach (var d in spec.CrossDistances) mesh.CrossDistances.Add(Convert.ToDouble(d));

                // Validate required parameters before marking write started so client-side ArgumentException
                // does not degrade outcome to 'unknown'.
                if (string.IsNullOrWhiteSpace(mesh.Grade) ||
                    string.IsNullOrWhiteSpace(mesh.LongitudinalSize) ||
                    string.IsNullOrWhiteSpace(mesh.CrossSize) ||
                    string.IsNullOrWhiteSpace(mesh.CatalogName))
                {
                    throw new InvalidOperationException("RebarMesh requires non-empty grade, longitudinalSize, crossSize, and catalogName.");
                }

                progress.BeginWrite();
                if (!mesh.Insert())
                    throw new InvalidOperationException("Tekla rejected RebarMesh.Insert().");
                result.CreatedCount = 1;
                mesh.SetUserProperty("MCP_ORIGIN", OperationTracker.FormatOrigin("mcp:create_rebar_mesh"));
                ModelWriteGuard.CommitChecked(() => model.CommitChanges(), progress, result.Operation);

                var fresh = model.SelectModelObject(mesh.Identifier) ?? mesh;
                result.Rebars.Add(MapRebar(fresh));
                result.Outcome = progress.Outcome(result.Applied, result.CreatedCount, result.Errors.Count);
                return result;
            }, onRestoreFailed: msg => result.Message = AppendMessage(result.Message, msg));
        }
        catch (Exception ex)
        {
            progress.Fail(ex);
            result.Errors.Add(ErrorText.Flatten(ex));
            result.Outcome = progress.Outcome(result.Applied, result.CreatedCount, result.Errors.Count);
            return result;
        }
    }

    public RebarWriteResult ModifyRebars(IReadOnlyList<RebarModification> mods, bool apply)
    {
        var result = new RebarWriteResult
        {
            Operation = "modify_rebars",
            Applied = apply,
            Backend = BackendName,
        };
        var progress = new WriteProgress();
        if (mods == null || mods.Count == 0)
        {
            result.Message = "No rebar modifications provided.";
            result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
            return result;
        }

        try
        {
            var model = GetConnectedModel();
            RequireOpenModel();
            return InGlobalWorkPlane(model, () =>
            {
                var modified = new List<TSM.ModelObject>();
                foreach (var mod in mods)
                {
                    result.PlannedCount++;
                    try
                    {
                        if (!(TrySelectObjectByGuid(model, mod.Guid) is TSM.Reinforcement rebar))
                            throw new InvalidOperationException("Reinforcement not found: " + mod.Guid);

                        if (!apply)
                        {
                            result.Rebars.Add(MapRebar(rebar));
                            continue;
                        }

                        if (!string.IsNullOrWhiteSpace(mod.Grade)) rebar.Grade = mod.Grade!;
                        if (!string.IsNullOrWhiteSpace(mod.Name)) rebar.Name = mod.Name!;
                        if (mod.Class.HasValue) rebar.Class = mod.Class.Value;
                        if (mod.FromPlaneOffset.HasValue) rebar.FromPlaneOffset = mod.FromPlaneOffset.Value;
                        if (mod.Prefix != null || mod.StartNumber.HasValue)
                        {
                            rebar.NumberingSeries = new TSM.NumberingSeries(
                                mod.Prefix ?? rebar.NumberingSeries?.Prefix ?? "",
                                mod.StartNumber ?? rebar.NumberingSeries?.StartNumber ?? 1);
                        }
                        if (!string.IsNullOrWhiteSpace(mod.Size))
                        {
                            if (rebar is TSM.BaseRebarGroup brg) brg.Size = mod.Size!;
                            else if (rebar is TSM.SingleRebar sr) sr.Size = mod.Size!;
                        }
                        if (rebar is TSM.BaseRebarGroup bg)
                        {
                            if (!string.IsNullOrWhiteSpace(mod.SpacingType))
                                bg.SpacingType = ParseRebarSpacingType(mod.SpacingType!);
                            if (mod.Spacings != null)
                            {
                                bg.Spacings.Clear();
                                foreach (var sp in mod.Spacings) bg.Spacings.Add(Convert.ToDouble(sp));
                            }
                        }

                        progress.BeginWrite();
                        if (!rebar.Modify())
                            throw new InvalidOperationException("Tekla rejected Reinforcement.Modify() for " + mod.Guid);
                        result.ModifiedCount++;
                        rebar.SetUserProperty("MCP_ORIGIN", OperationTracker.FormatOrigin("mcp:modify_rebars"));
                        modified.Add(rebar);
                    }
                    catch (Exception exItem)
                    {
                        progress.ItemFailed(exItem);
                        result.Errors.Add(mod.Guid + ": " + ErrorText.Flatten(exItem));
                    }
                }

                if (apply && modified.Count > 0)
                {
                    ModelWriteGuard.CommitChecked(() => model.CommitChanges(), progress, result.Operation);
                    foreach (var mo in modified)
                    {
                        var fresh = model.SelectModelObject(mo.Identifier) ?? mo;
                        result.Rebars.Add(MapRebar(fresh));
                    }
                }
                result.Outcome = progress.Outcome(result.Applied, result.ModifiedCount, result.Errors.Count);
                return result;
            }, onRestoreFailed: msg => result.Message = AppendMessage(result.Message, msg));
        }
        catch (Exception ex)
        {
            progress.Fail(ex);
            result.Errors.Add(ErrorText.Flatten(ex));
            result.Outcome = progress.Outcome(result.Applied, result.ModifiedCount, result.Errors.Count);
            return result;
        }
    }

    private static List<TSM.Part> CollectTargetParts(
        TSM.Model model, IReadOnlyList<string>? partGuids, bool useSelection)
    {
        var parts = new List<TSM.Part>();
        var seen = new HashSet<int>();
        if (useSelection)
        {
            var en = new TSMUI.ModelObjectSelector().GetSelectedObjects();
            while (en.MoveNext())
                if (en.Current is TSM.Part p && seen.Add(p.Identifier.ID)) parts.Add(p);
        }
        else if (partGuids != null)
        {
            foreach (var guid in partGuids.Distinct(StringComparer.OrdinalIgnoreCase))
                if (TrySelectObjectByGuid(model, guid) is TSM.Part p && seen.Add(p.Identifier.ID)) parts.Add(p);
        }
        return parts;
    }

    private static RebarInfo MapRebar(TSM.ModelObject mo)
    {
        var info = new RebarInfo
        {
            Guid = ModelGuid(mo),
            Id = mo.Identifier.ID,
            Type = mo.GetType().Name,
        };
        if (mo is TSM.Reinforcement r)
        {
            info.FatherGuid = r.Father != null ? ModelGuid(r.Father) : "";
            info.Name = r.Name ?? "";
            info.Grade = r.Grade ?? "";
            info.Class = r.Class;
            info.Prefix = r.NumberingSeries?.Prefix ?? "";
            info.StartNumber = r.NumberingSeries?.StartNumber ?? 0;
            info.FromPlaneOffset = r.FromPlaneOffset;
            if (r.OnPlaneOffsets != null)
                foreach (var v in r.OnPlaneOffsets)
                    if (TryToDouble(v, out var d)) info.OnPlaneOffsets.Add(d);
        }
        if (mo is TSM.BaseRebarGroup bg)
        {
            info.Size = bg.Size ?? "";
            info.SpacingType = bg.SpacingType.ToString();
            if (bg.Spacings != null)
                foreach (var v in bg.Spacings)
                    if (TryToDouble(v, out var d)) info.Spacings.Add(d);
            info.StartHook = MapHook(bg.StartHook);
            info.EndHook = MapHook(bg.EndHook);
        }
        else if (mo is TSM.SingleRebar sr)
        {
            info.Size = sr.Size ?? "";
            info.StartHook = MapHook(sr.StartHook);
            info.EndHook = MapHook(sr.EndHook);
        }
        else if (mo is TSM.RebarMesh mesh)
        {
            info.LongitudinalSize = mesh.LongitudinalSize ?? "";
            info.CrossSize = mesh.CrossSize ?? "";
            info.Size = info.LongitudinalSize + "/" + info.CrossSize;
            info.CatalogName = mesh.CatalogName ?? "";
            if (mesh.LongitudinalDistances != null)
                foreach (var v in mesh.LongitudinalDistances)
                    if (TryToDouble(v, out var d)) info.LongitudinalDistances.Add(d);
            if (mesh.CrossDistances != null)
                foreach (var v in mesh.CrossDistances)
                    if (TryToDouble(v, out var d)) info.CrossDistances.Add(d);
            info.StartHook = MapHook(mesh.StartHook);
            info.EndHook = MapHook(mesh.EndHook);
        }

        var sizeProp = "";
        if (string.IsNullOrWhiteSpace(info.Size) && mo.GetReportProperty("SIZE", ref sizeProp)) info.Size = sizeProp;
        var gradeProp = "";
        if (string.IsNullOrWhiteSpace(info.Grade) && mo.GetReportProperty("GRADE", ref gradeProp)) info.Grade = gradeProp;
        int number = 0;
        if (mo.GetReportProperty("NUMBER", ref number)) info.NumberOfBars = number;
        double lenTotal = 0, lenSingle = 0, weightTotal = 0, weightSingle = 0;
        if (mo.GetReportProperty("LENGTH_TOTAL", ref lenTotal) && lenTotal > 0)
            info.LengthTotalMm = Math.Round(lenTotal, 1);
        else if (mo.GetReportProperty("LENGTH", ref lenSingle) && lenSingle > 0)
            info.LengthTotalMm = Math.Round(lenSingle * (info.NumberOfBars ?? 1), 1);

        var hasWeightTotal = mo.GetReportProperty("WEIGHT_TOTAL", ref weightTotal);
        if (hasWeightTotal && weightTotal > 0)
            info.WeightTotalKg = Math.Round(weightTotal, 3);
        else if (mo.GetReportProperty("WEIGHT", ref weightSingle) && weightSingle > 0)
            info.WeightTotalKg = Math.Round(weightSingle, 3);
        else if (hasWeightTotal)
            info.WeightTotalKg = Math.Round(weightTotal, 3);
        return info;
    }

    private static bool TryToDouble(object? v, out double result)
    {
        if (v is double d) { result = d; return true; }
        if (v is int i) { result = i; return true; }
        return double.TryParse(v?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out result);
    }

    private static double ParseDiameter(string? size)
    {
        var raw = (size ?? "").Trim();
        var slash = raw.IndexOf('/');
        if (slash > 0) raw = raw.Substring(0, slash);
        raw = new string(raw.Where(c => char.IsDigit(c) || c == '.' || c == ',').ToArray()).Replace(',', '.');
        return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 12.0;
    }

    private static RebarHookSpec? MapHook(TSM.RebarHookData? hook) =>
        hook == null ? null : new RebarHookSpec
        {
            Shape = hook.Shape.ToString(),
            Angle = hook.Angle,
            Radius = hook.Radius,
            Length = hook.Length,
        };

    private static void ApplyHook(TSM.RebarHookData target, RebarHookSpec? spec)
    {
        if (spec == null || string.IsNullOrWhiteSpace(spec.Shape)) return;
        switch (spec.Shape.Trim().ToLowerInvariant())
        {
            case "90": case "hook_90_degrees": target.Shape = TSM.RebarHookData.RebarHookShapeEnum.HOOK_90_DEGREES; break;
            case "135": case "hook_135_degrees": target.Shape = TSM.RebarHookData.RebarHookShapeEnum.HOOK_135_DEGREES; break;
            case "180": case "hook_180_degrees": target.Shape = TSM.RebarHookData.RebarHookShapeEnum.HOOK_180_DEGREES; break;
            case "custom": case "custom_hook":
                target.Shape = TSM.RebarHookData.RebarHookShapeEnum.CUSTOM_HOOK;
                target.Angle = spec.Angle;
                target.Radius = spec.Radius;
                target.Length = spec.Length;
                break;
            default: target.Shape = TSM.RebarHookData.RebarHookShapeEnum.NO_HOOK; break;
        }
    }

    private static TSM.BaseRebarGroup.RebarGroupSpacingTypeEnum ParseRebarSpacingType(string raw)
    {
        switch ((raw ?? "").Trim().Replace('-', '_').ToLowerInvariant())
        {
            case "exact_spacings": return TSM.BaseRebarGroup.RebarGroupSpacingTypeEnum.SPACING_TYPE_EXACT_SPACINGS;
            case "exact_number": return TSM.BaseRebarGroup.RebarGroupSpacingTypeEnum.SPACING_TYPE_EXACT_NUMBER;
            case "exact_space_flex_at_start": return TSM.BaseRebarGroup.RebarGroupSpacingTypeEnum.SPACING_TYPE_EXACT_SPACE_FLEX_AT_START;
            case "exact_space_flex_at_end": return TSM.BaseRebarGroup.RebarGroupSpacingTypeEnum.SPACING_TYPE_EXACT_SPACE_FLEX_AT_END;
            case "exact_space_flex_at_both": return TSM.BaseRebarGroup.RebarGroupSpacingTypeEnum.SPACING_TYPE_EXACT_SPACE_FLEX_AT_BOTH;
            case "exact_space_flex_at_middle": return TSM.BaseRebarGroup.RebarGroupSpacingTypeEnum.SPACING_TYPE_EXACT_SPACE_FLEX_AT_MIDDLE;
            default: return TSM.BaseRebarGroup.RebarGroupSpacingTypeEnum.SPACING_TYPE_TARGET_SPACE;
        }
    }

    private static TSM.RebarGroup.RebarGroupStirrupTypeEnum ParseStirrupType(string raw)
    {
        switch ((raw ?? "").Trim().Replace('-', '_').ToLowerInvariant())
        {
            case "spiral": return TSM.RebarGroup.RebarGroupStirrupTypeEnum.STIRRUP_TYPE_SPIRAL;
            case "tapered_curved": return TSM.RebarGroup.RebarGroupStirrupTypeEnum.STIRRUP_TYPE_TAPERED_CURVED;
            default: return TSM.RebarGroup.RebarGroupStirrupTypeEnum.STIRRUP_TYPE_POLYGONAL;
        }
    }
}
