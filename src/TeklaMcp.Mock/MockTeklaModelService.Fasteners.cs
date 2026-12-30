using System;
using System.Collections.Generic;
using System.Linq;
using TeklaMcp.Core;
using TeklaMcp.Core.Models;

namespace TeklaMcp.Mock;

/// <summary>Stateful mock bolts and welds attached to mock parts (issues #25 §5, #48 §2, #60 B1).</summary>
public sealed partial class MockTeklaModelService
{
    private readonly List<BoltGroupInfo> _bolts = new List<BoltGroupInfo>();
    private readonly List<WeldInfo> _welds = new List<WeldInfo>();

    public FastenerListResult GetFasteners(
        IReadOnlyList<string>? partGuids,
        bool useSelection,
        bool includeBolts,
        bool includeWelds,
        int limit)
    {
        var result = new FastenerListResult { Backend = BackendName };
        var targets = new List<ModelObjectInfo>();
        if (useSelection)
            targets.AddRange(_selectedObjects);
        else if (partGuids != null && partGuids.Count > 0)
        {
            foreach (var guid in partGuids.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var found = GetObjectByGuid(guid);
                if (found != null) targets.Add(found);
            }
        }
        else
        {
            result.Message = "Provide partGuids or useSelection=true.";
            return result;
        }

        var cap = Math.Max(1, limit);
        var guidSet = new HashSet<string>(targets.Select(t => t.Guid), StringComparer.OrdinalIgnoreCase);
        result.PartsScanned = targets.Count;

        if (includeBolts)
        {
            var matched = _bolts
                .Where(b => guidSet.Contains(b.PartToBoltToGuid) ||
                            guidSet.Contains(b.PartToBeBoltedGuid) ||
                            b.OtherPartsGuids.Any(guidSet.Contains))
                .ToList();
            if (matched.Count > cap) result.Truncated = true;
            result.Bolts.AddRange(matched.Take(cap).Select(CloneBolt));
        }

        if (includeWelds)
        {
            var matched = _welds
                .Where(w => guidSet.Contains(w.MainObjectGuid) || guidSet.Contains(w.SecondaryObjectGuid))
                .ToList();
            if (matched.Count > cap) result.Truncated = true;
            result.Welds.AddRange(matched.Take(cap).Select(CloneWeld));
        }

        return result;
    }

    public FastenerWriteResult CreateBoltGroup(BoltGroupSpec spec, bool apply)
    {
        spec = spec ?? new BoltGroupSpec();
        var result = new FastenerWriteResult
        {
            Operation = "create_bolt_group",
            Applied = apply,
            Backend = BackendName,
        };
        if (GetObjectByGuid(spec.PartToBoltToGuid) == null)
        {
            result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
            result.Errors.Add("PartToBoltTo not found: " + spec.PartToBoltToGuid);
            return result;
        }
        if (GetObjectByGuid(spec.PartToBeBoltedGuid) == null)
        {
            result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
            result.Errors.Add("PartToBeBolted not found: " + spec.PartToBeBoltedGuid);
            return result;
        }
        if (spec.FirstPosition == null || spec.SecondPosition == null)
        {
            result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
            result.Errors.Add("firstPosition and secondPosition are required.");
            return result;
        }
        if (spec.BoltDistX == null || spec.BoltDistX.Count == 0 || spec.BoltDistY == null || spec.BoltDistY.Count == 0)
        {
            result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
            result.Errors.Add("boltDistX and boltDistY must each contain at least one spacing value.");
            return result;
        }

        var info = new BoltGroupInfo
        {
            Guid = apply ? Guid.NewGuid().ToString() : "(preview)",
            Id = apply ? _nextId++ : 0,
            Type = "BoltArray",
            BoltStandard = spec.BoltStandard,
            BoltSize = spec.BoltSize,
            BoltType = spec.BoltType,
            Tolerance = spec.Tolerance,
            CutLength = spec.CutLength,
            ExtraLength = spec.ExtraLength,
            Bolt = spec.Bolt,
            HoleType = spec.HoleType,
            SlottedHoleX = spec.SlottedHoleX,
            SlottedHoleY = spec.SlottedHoleY,
            RotateSlots = spec.RotateSlots,
            Washer1 = spec.Washer1,
            Washer2 = spec.Washer2,
            Washer3 = spec.Washer3,
            Nut1 = spec.Nut1,
            Nut2 = spec.Nut2,
            Hole1 = spec.Hole1,
            Hole2 = spec.Hole2,
            Hole3 = spec.Hole3,
            Hole4 = spec.Hole4,
            Hole5 = spec.Hole5,
            PartToBoltToGuid = spec.PartToBoltToGuid,
            PartToBeBoltedGuid = spec.PartToBeBoltedGuid,
            OtherPartsGuids = (spec.OtherPartsGuids ?? new List<string>()).ToList(),
            FirstPosition = new Point3D(spec.FirstPosition.X, spec.FirstPosition.Y, spec.FirstPosition.Z),
            SecondPosition = new Point3D(spec.SecondPosition.X, spec.SecondPosition.Y, spec.SecondPosition.Z),
            BoltDistX = spec.BoltDistX.ToList(),
            BoltDistY = spec.BoltDistY.ToList(),
            Position = spec.Position,
            StartPointOffsetDx = spec.StartPointOffsetDx,
            EndPointOffsetDx = spec.EndPointOffsetDx,
            BoltPositions = ComputeMockBoltPositions(spec.FirstPosition, spec.BoltDistX, spec.BoltDistY),
        };
        result.PlannedCount = 1;
        result.BoltGroup = CloneBolt(info);
        if (!apply)
        {
            result.Outcome = WriteOutcome.Planned;
            return result;
        }
        _bolts.Add(info);
        StampOrigin(info.Guid, "mcp:create_bolt_group");
        result.CreatedCount = 1;
        result.Outcome = WriteOutcome.Committed;
        return result;
    }

    public FastenerWriteResult ModifyBoltGroup(BoltGroupModification mod, bool apply)
    {
        mod = mod ?? new BoltGroupModification();
        var result = new FastenerWriteResult
        {
            Operation = "modify_bolt_group",
            Applied = apply,
            Backend = BackendName,
        };
        var existing = _bolts.FirstOrDefault(b => Eq(b.Guid, mod.Guid));
        if (existing == null)
        {
            result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
            result.Errors.Add("Bolt group not found: " + mod.Guid);
            return result;
        }

        var copy = CloneBolt(existing);
        if (!string.IsNullOrWhiteSpace(mod.PartToBoltToGuid)) copy.PartToBoltToGuid = mod.PartToBoltToGuid!;
        if (!string.IsNullOrWhiteSpace(mod.PartToBeBoltedGuid)) copy.PartToBeBoltedGuid = mod.PartToBeBoltedGuid!;
        if (mod.OtherPartsGuids != null) copy.OtherPartsGuids = mod.OtherPartsGuids.ToList();
        if (mod.FirstPosition != null) copy.FirstPosition = new Point3D(mod.FirstPosition.X, mod.FirstPosition.Y, mod.FirstPosition.Z);
        if (mod.SecondPosition != null) copy.SecondPosition = new Point3D(mod.SecondPosition.X, mod.SecondPosition.Y, mod.SecondPosition.Z);
        if (mod.BoltDistX != null && mod.BoltDistX.Count > 0) copy.BoltDistX = mod.BoltDistX.ToList();
        if (mod.BoltDistY != null && mod.BoltDistY.Count > 0) copy.BoltDistY = mod.BoltDistY.ToList();
        if (!string.IsNullOrWhiteSpace(mod.BoltStandard)) copy.BoltStandard = mod.BoltStandard!;
        if (mod.BoltSize.HasValue) copy.BoltSize = mod.BoltSize.Value;
        if (!string.IsNullOrWhiteSpace(mod.BoltType)) copy.BoltType = mod.BoltType!;
        if (mod.Tolerance.HasValue) copy.Tolerance = mod.Tolerance.Value;
        if (mod.CutLength.HasValue) copy.CutLength = mod.CutLength.Value;
        if (mod.ExtraLength.HasValue) copy.ExtraLength = mod.ExtraLength.Value;
        if (mod.Bolt.HasValue) copy.Bolt = mod.Bolt.Value;
        if (!string.IsNullOrWhiteSpace(mod.HoleType)) copy.HoleType = mod.HoleType!;
        if (mod.SlottedHoleX.HasValue) copy.SlottedHoleX = mod.SlottedHoleX.Value;
        if (mod.SlottedHoleY.HasValue) copy.SlottedHoleY = mod.SlottedHoleY.Value;
        if (!string.IsNullOrWhiteSpace(mod.RotateSlots)) copy.RotateSlots = mod.RotateSlots!;
        if (mod.Washer1.HasValue) copy.Washer1 = mod.Washer1.Value;
        if (mod.Washer2.HasValue) copy.Washer2 = mod.Washer2.Value;
        if (mod.Washer3.HasValue) copy.Washer3 = mod.Washer3.Value;
        if (mod.Nut1.HasValue) copy.Nut1 = mod.Nut1.Value;
        if (mod.Nut2.HasValue) copy.Nut2 = mod.Nut2.Value;
        if (mod.Hole1.HasValue) copy.Hole1 = mod.Hole1.Value;
        if (mod.Hole2.HasValue) copy.Hole2 = mod.Hole2.Value;
        if (mod.Hole3.HasValue) copy.Hole3 = mod.Hole3.Value;
        if (mod.Hole4.HasValue) copy.Hole4 = mod.Hole4.Value;
        if (mod.Hole5.HasValue) copy.Hole5 = mod.Hole5.Value;
        if (mod.Position != null) copy.Position = mod.Position;
        if (mod.StartPointOffsetDx.HasValue) copy.StartPointOffsetDx = mod.StartPointOffsetDx.Value;
        if (mod.EndPointOffsetDx.HasValue) copy.EndPointOffsetDx = mod.EndPointOffsetDx.Value;
        if (copy.FirstPosition != null)
            copy.BoltPositions = ComputeMockBoltPositions(copy.FirstPosition, copy.BoltDistX, copy.BoltDistY);

        result.PlannedCount = 1;
        result.BoltGroup = CloneBolt(copy);
        if (!apply)
        {
            result.Outcome = WriteOutcome.Planned;
            return result;
        }
        var idx = _bolts.IndexOf(existing);
        _bolts[idx] = copy;
        StampOrigin(copy.Guid, "mcp:modify_bolt_group");
        result.ModifiedCount = 1;
        result.Outcome = WriteOutcome.Committed;
        return result;
    }

    public FastenerWriteResult CreateWeld(WeldSpec spec, bool apply)
    {
        spec = spec ?? new WeldSpec();
        var result = new FastenerWriteResult
        {
            Operation = "create_weld",
            Applied = apply,
            Backend = BackendName,
        };
        if (GetObjectByGuid(spec.MainObjectGuid) == null)
        {
            result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
            result.Errors.Add("MainObject not found: " + spec.MainObjectGuid);
            return result;
        }
        if (GetObjectByGuid(spec.SecondaryObjectGuid) == null)
        {
            result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
            result.Errors.Add("SecondaryObject not found: " + spec.SecondaryObjectGuid);
            return result;
        }

        var info = new WeldInfo
        {
            Guid = apply ? Guid.NewGuid().ToString() : "(preview)",
            Id = apply ? _nextId++ : 0,
            MainObjectGuid = spec.MainObjectGuid,
            SecondaryObjectGuid = spec.SecondaryObjectGuid,
            ShopWeld = spec.ShopWeld,
            AroundWeld = spec.AroundWeld,
            ConnectAssemblies = spec.ConnectAssemblies,
            TypeAbove = spec.TypeAbove,
            TypeBelow = spec.TypeBelow,
            SizeAbove = spec.SizeAbove,
            SizeBelow = spec.SizeBelow,
            LengthAbove = spec.LengthAbove,
            LengthBelow = spec.LengthBelow,
            PitchAbove = spec.PitchAbove,
            PitchBelow = spec.PitchBelow,
            PrefixAboveLine = spec.PrefixAboveLine ?? "",
            PrefixBelowLine = spec.PrefixBelowLine ?? "",
            ReferenceText = spec.ReferenceText ?? "",
            Position = spec.Position,
            Placement = spec.Placement,
        };
        result.PlannedCount = 1;
        result.Weld = CloneWeld(info);
        if (!apply)
        {
            result.Outcome = WriteOutcome.Planned;
            return result;
        }
        _welds.Add(info);
        StampOrigin(info.Guid, "mcp:create_weld");
        result.CreatedCount = 1;
        result.Outcome = WriteOutcome.Committed;
        return result;
    }

    public FastenerWriteResult ModifyWeld(WeldModification mod, bool apply)
    {
        mod = mod ?? new WeldModification();
        var result = new FastenerWriteResult
        {
            Operation = "modify_weld",
            Applied = apply,
            Backend = BackendName,
        };
        var existing = _welds.FirstOrDefault(w => Eq(w.Guid, mod.Guid));
        if (existing == null)
        {
            result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
            result.Errors.Add("Weld not found: " + mod.Guid);
            return result;
        }

        var copy = CloneWeld(existing);
        if (mod.ShopWeld.HasValue) copy.ShopWeld = mod.ShopWeld.Value;
        if (mod.AroundWeld.HasValue) copy.AroundWeld = mod.AroundWeld.Value;
        if (mod.ConnectAssemblies.HasValue) copy.ConnectAssemblies = mod.ConnectAssemblies.Value;
        if (!string.IsNullOrWhiteSpace(mod.TypeAbove)) copy.TypeAbove = mod.TypeAbove!;
        if (!string.IsNullOrWhiteSpace(mod.TypeBelow)) copy.TypeBelow = mod.TypeBelow!;
        if (mod.SizeAbove.HasValue) copy.SizeAbove = mod.SizeAbove.Value;
        if (mod.SizeBelow.HasValue) copy.SizeBelow = mod.SizeBelow.Value;
        if (mod.LengthAbove.HasValue) copy.LengthAbove = mod.LengthAbove.Value;
        if (mod.LengthBelow.HasValue) copy.LengthBelow = mod.LengthBelow.Value;
        if (mod.PitchAbove.HasValue) copy.PitchAbove = mod.PitchAbove.Value;
        if (mod.PitchBelow.HasValue) copy.PitchBelow = mod.PitchBelow.Value;
        if (mod.PrefixAboveLine != null) copy.PrefixAboveLine = mod.PrefixAboveLine;
        if (mod.PrefixBelowLine != null) copy.PrefixBelowLine = mod.PrefixBelowLine;
        if (mod.ReferenceText != null) copy.ReferenceText = mod.ReferenceText;
        if (!string.IsNullOrWhiteSpace(mod.Position)) copy.Position = mod.Position!;
        if (!string.IsNullOrWhiteSpace(mod.Placement)) copy.Placement = mod.Placement!;

        result.PlannedCount = 1;
        result.Weld = CloneWeld(copy);
        if (!apply)
        {
            result.Outcome = WriteOutcome.Planned;
            return result;
        }
        var idx = _welds.IndexOf(existing);
        _welds[idx] = copy;
        StampOrigin(copy.Guid, "mcp:modify_weld");
        result.ModifiedCount = 1;
        result.Outcome = WriteOutcome.Committed;
        return result;
    }

    private static List<Point3D> ComputeMockBoltPositions(Point3D origin, List<double> dx, List<double> dy)
    {
        var xs = new List<double> { 0 };
        var runningX = 0.0;
        foreach (var step in dx)
        {
            if (step == 0 && xs.Count == 1) continue;
            runningX += step;
            xs.Add(runningX);
        }
        var ys = new List<double> { 0 };
        var runningY = 0.0;
        foreach (var step in dy)
        {
            if (step == 0 && ys.Count == 1) continue;
            runningY += step;
            ys.Add(runningY);
        }
        var positions = new List<Point3D>();
        foreach (var x in xs)
            foreach (var y in ys)
                positions.Add(new Point3D(origin.X + x, origin.Y + y, origin.Z));
        return positions;
    }

    private static BoltGroupInfo CloneBolt(BoltGroupInfo b) => new BoltGroupInfo
    {
        Guid = b.Guid,
        Id = b.Id,
        Type = b.Type,
        BoltStandard = b.BoltStandard,
        BoltSize = b.BoltSize,
        BoltType = b.BoltType,
        Tolerance = b.Tolerance,
        CutLength = b.CutLength,
        ExtraLength = b.ExtraLength,
        Bolt = b.Bolt,
        HoleType = b.HoleType,
        SlottedHoleX = b.SlottedHoleX,
        SlottedHoleY = b.SlottedHoleY,
        RotateSlots = b.RotateSlots,
        Washer1 = b.Washer1,
        Washer2 = b.Washer2,
        Washer3 = b.Washer3,
        Nut1 = b.Nut1,
        Nut2 = b.Nut2,
        Hole1 = b.Hole1,
        Hole2 = b.Hole2,
        Hole3 = b.Hole3,
        Hole4 = b.Hole4,
        Hole5 = b.Hole5,
        PartToBoltToGuid = b.PartToBoltToGuid,
        PartToBeBoltedGuid = b.PartToBeBoltedGuid,
        OtherPartsGuids = b.OtherPartsGuids.ToList(),
        FirstPosition = b.FirstPosition == null ? null : new Point3D(b.FirstPosition.X, b.FirstPosition.Y, b.FirstPosition.Z),
        SecondPosition = b.SecondPosition == null ? null : new Point3D(b.SecondPosition.X, b.SecondPosition.Y, b.SecondPosition.Z),
        BoltDistX = b.BoltDistX.ToList(),
        BoltDistY = b.BoltDistY.ToList(),
        BoltPositions = b.BoltPositions.Select(p => new Point3D(p.X, p.Y, p.Z)).ToList(),
        Position = b.Position,
        StartPointOffsetDx = b.StartPointOffsetDx,
        EndPointOffsetDx = b.EndPointOffsetDx,
    };

    private static WeldInfo CloneWeld(WeldInfo w) => new WeldInfo
    {
        Guid = w.Guid,
        Id = w.Id,
        MainObjectGuid = w.MainObjectGuid,
        SecondaryObjectGuid = w.SecondaryObjectGuid,
        ShopWeld = w.ShopWeld,
        AroundWeld = w.AroundWeld,
        ConnectAssemblies = w.ConnectAssemblies,
        TypeAbove = w.TypeAbove,
        TypeBelow = w.TypeBelow,
        SizeAbove = w.SizeAbove,
        SizeBelow = w.SizeBelow,
        LengthAbove = w.LengthAbove,
        LengthBelow = w.LengthBelow,
        PitchAbove = w.PitchAbove,
        PitchBelow = w.PitchBelow,
        PrefixAboveLine = w.PrefixAboveLine,
        PrefixBelowLine = w.PrefixBelowLine,
        ReferenceText = w.ReferenceText,
        Position = w.Position,
        Placement = w.Placement,
    };
}
