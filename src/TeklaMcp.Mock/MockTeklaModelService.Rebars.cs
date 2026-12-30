using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TeklaMcp.Core;
using TeklaMcp.Core.Models;

namespace TeklaMcp.Mock;

public sealed partial class MockTeklaModelService
{
    private readonly List<RebarInfo> _rebars = new List<RebarInfo>();

    public RebarListResult GetRebars(IReadOnlyList<string>? partGuids, bool useSelection, int limit)
    {
        var targets = useSelection
            ? new HashSet<string>(_selectedObjects.Select(o => o.Guid), StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(partGuids ?? new List<string>(), StringComparer.OrdinalIgnoreCase);

        if (targets.Count == 0)
            return new RebarListResult { Backend = BackendName, Message = "Provide partGuids or useSelection=true." };

        var cap = Math.Max(1, limit);
        var matched = _rebars.Where(r => targets.Contains(r.FatherGuid)).ToList();
        return new RebarListResult
        {
            PartsScanned = targets.Count,
            Rebars = matched.Take(cap).ToList(),
            Truncated = matched.Count > cap,
            Backend = BackendName,
        };
    }

    public RebarScheduleResult GetRebarSchedule(
        ObjectQuery query, IReadOnlyList<string>? partGuids, bool groupByName, bool groupByClass, int limit)
    {
        IEnumerable<ModelObjectInfo> parts = partGuids != null && partGuids.Count > 0
            ? _objects.Where(o => partGuids.Any(g => Eq(o.Guid, g)))
            : FindObjects(query ?? new ObjectQuery());
        var partSet = new HashSet<string>(parts.Select(p => p.Guid), StringComparer.OrdinalIgnoreCase);
        var cap = Math.Max(1, limit);
        var rebars = _rebars.Where(r => partSet.Contains(r.FatherGuid)).Take(cap).ToList();

        var groups = new Dictionary<string, RebarScheduleRow>(StringComparer.OrdinalIgnoreCase);
        var totalBars = 0;
        var totalLenM = 0.0;
        var totalWt = 0.0;
        foreach (var r in rebars)
        {
            var key = $"{r.Grade}|{r.Size}|{(groupByClass ? r.Class.ToString(CultureInfo.InvariantCulture) : "")}|{(groupByName ? r.Name : "")}";
            if (!groups.TryGetValue(key, out var row))
            {
                row = new RebarScheduleRow
                {
                    Grade = r.Grade,
                    Size = r.Size,
                    Class = groupByClass ? r.Class : (int?)null,
                    Name = groupByName ? r.Name : null,
                };
                groups[key] = row;
            }
            var bars = r.NumberOfBars ?? 1;
            var lenM = (r.LengthTotalMm ?? 0) / 1000.0;
            var wt = r.WeightTotalKg ?? 0;
            row.GroupCount++;
            row.BarCount += bars;
            row.TotalLengthM = Math.Round(row.TotalLengthM + lenM, 3);
            row.TotalWeightKg = Math.Round(row.TotalWeightKg + wt, 3);
            totalBars += bars;
            totalLenM += lenM;
            totalWt += wt;
        }
        return new RebarScheduleResult
        {
            PartsScanned = partSet.Count,
            RebarObjectsScanned = rebars.Count,
            TotalBars = totalBars,
            TotalLengthM = Math.Round(totalLenM, 3),
            TotalWeightKg = Math.Round(totalWt, 3),
            Rows = groups.Values.ToList(),
            Backend = BackendName,
        };
    }

    public RebarWriteResult CreateRebarGroup(RebarGroupSpec spec, bool apply)
    {
        spec = spec ?? new RebarGroupSpec();
        var result = new RebarWriteResult { Operation = "create_rebar_group", Applied = apply, Backend = BackendName };
        if (spec.Polygons == null || spec.Polygons.Count == 0 || spec.StartPoint == null || spec.EndPoint == null || spec.Spacings.Count == 0)
        {
            result.Errors.Add("polygons, startPoint, endPoint and spacings are required.");
            result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
            return result;
        }
        if (GetObjectByGuid(spec.FatherGuid) == null)
        {
            result.Errors.Add("Father part not found: " + spec.FatherGuid);
            result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
            return result;
        }
        result.PlannedCount = 1;
        var info = new RebarInfo
        {
            Guid = apply ? Guid.NewGuid().ToString() : "(preview)",
            Id = apply ? 70000 + _rebars.Count + 1 : 0,
            Type = "RebarGroup",
            FatherGuid = spec.FatherGuid,
            Name = spec.Name,
            Grade = spec.Grade,
            Size = spec.Size,
            Class = spec.Class,
            Prefix = spec.Prefix,
            StartNumber = spec.StartNumber,
            NumberOfBars = Math.Max(1, spec.Spacings.Count + 1),
            LengthTotalMm = 12000,
            WeightTotalKg = 10.656,
            SpacingType = spec.SpacingType,
            Spacings = spec.Spacings.ToList(),
            FromPlaneOffset = spec.FromPlaneOffset,
            StartHook = spec.StartHook,
            EndHook = spec.EndHook,
        };
        if (apply) { _rebars.Add(info); result.CreatedCount = 1; result.Outcome = WriteOutcome.Committed; }
        else result.Outcome = WriteOutcome.Planned;
        result.Rebars.Add(info);
        return result;
    }

    public RebarWriteResult CreateRebarMesh(RebarMeshSpec spec, bool apply)
    {
        spec = spec ?? new RebarMeshSpec();
        var result = new RebarWriteResult { Operation = "create_rebar_mesh", Applied = apply, Backend = BackendName };
        if (spec.Polygon == null || spec.Polygon.Count < 3 || spec.LongitudinalDistances.Count == 0 || spec.CrossDistances.Count == 0)
        {
            result.Errors.Add("polygon (>=3), longitudinalDistances and crossDistances are required.");
            result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
            return result;
        }
        if (GetObjectByGuid(spec.FatherGuid) == null)
        {
            result.Errors.Add("Father part not found: " + spec.FatherGuid);
            result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
            return result;
        }
        result.PlannedCount = 1;
        var info = new RebarInfo
        {
            Guid = apply ? Guid.NewGuid().ToString() : "(preview)",
            Id = apply ? 70000 + _rebars.Count + 1 : 0,
            Type = "RebarMesh",
            FatherGuid = spec.FatherGuid,
            Name = spec.Name,
            Grade = spec.Grade,
            Size = spec.LongitudinalSize + "/" + spec.CrossSize,
            LongitudinalSize = spec.LongitudinalSize,
            CrossSize = spec.CrossSize,
            LongitudinalDistances = spec.LongitudinalDistances.ToList(),
            CrossDistances = spec.CrossDistances.ToList(),
            Class = spec.Class,
            Prefix = spec.Prefix,
            StartNumber = spec.StartNumber,
            NumberOfBars = 1,
            LengthTotalMm = 20000,
            WeightTotalKg = 12.34,
            FromPlaneOffset = spec.FromPlaneOffset,
            CatalogName = spec.CatalogName,
        };
        if (apply) { _rebars.Add(info); result.CreatedCount = 1; result.Outcome = WriteOutcome.Committed; }
        else result.Outcome = WriteOutcome.Planned;
        result.Rebars.Add(info);
        return result;
    }

    public RebarWriteResult ModifyRebars(IReadOnlyList<RebarModification> mods, bool apply)
    {
        var result = new RebarWriteResult { Operation = "modify_rebars", Applied = apply, Backend = BackendName };
        foreach (var mod in mods ?? new List<RebarModification>())
        {
            result.PlannedCount++;
            var existing = _rebars.FirstOrDefault(r => Eq(r.Guid, mod.Guid));
            if (existing == null)
            {
                result.Errors.Add("Reinforcement not found: " + mod.Guid);
                continue;
            }
            if (apply)
            {
                if (!string.IsNullOrWhiteSpace(mod.Grade)) existing.Grade = mod.Grade!;
                if (!string.IsNullOrWhiteSpace(mod.Size)) existing.Size = mod.Size!;
                if (!string.IsNullOrWhiteSpace(mod.Name)) existing.Name = mod.Name!;
                if (mod.Class.HasValue) existing.Class = mod.Class.Value;
                if (mod.FromPlaneOffset.HasValue) existing.FromPlaneOffset = mod.FromPlaneOffset.Value;
                if (mod.Spacings != null) existing.Spacings = mod.Spacings.ToList();
                if (!string.IsNullOrWhiteSpace(mod.SpacingType)) existing.SpacingType = mod.SpacingType!;
                if (mod.Prefix != null) existing.Prefix = mod.Prefix;
                if (mod.StartNumber.HasValue) existing.StartNumber = mod.StartNumber.Value;
                result.ModifiedCount++;
            }
            result.Rebars.Add(existing);
        }
        result.Outcome = WriteOutcome.FromCounts(apply, result.ModifiedCount, result.Errors.Count);
        return result;
    }
}
