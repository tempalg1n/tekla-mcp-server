using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using TeklaMcp.Core;
using TeklaMcp.Core.Models;
using TS = Tekla.Structures;
using TSG = Tekla.Structures.Geometry3d;
using TSM = Tekla.Structures.Model;
using TSMUI = Tekla.Structures.Model.UI;

namespace TeklaMcp.Tekla;

/// <summary>Live-Tekla implementation of first-class bolt-group and weld tools (issues #25 §5, #48 §2, #60 B1).</summary>
public sealed partial class TeklaModelService
{
    public FastenerListResult GetFasteners(
        IReadOnlyList<string>? partGuids,
        bool useSelection,
        bool includeBolts,
        bool includeWelds,
        int limit)
    {
        var result = new FastenerListResult { Backend = BackendName };
        var model = GetConnectedModel();
        RequireOpenModel();

        return InGlobalWorkPlane(model, () =>
        {
            var parts = new List<TSM.Part>();
            var seenParts = new HashSet<int>();
            if (useSelection)
            {
                var en = new TSMUI.ModelObjectSelector().GetSelectedObjects();
                while (en.MoveNext())
                {
                    if (en.Current is TSM.Part p && seenParts.Add(p.Identifier.ID))
                        parts.Add(p);
                }
            }
            else if (partGuids != null && partGuids.Count > 0)
            {
                foreach (var guid in partGuids.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (TrySelectObjectByGuid(model, guid) is TSM.Part p && seenParts.Add(p.Identifier.ID))
                        parts.Add(p);
                }
            }
            else
            {
                result.Message = "Provide partGuids or useSelection=true.";
                return result;
            }

            result.PartsScanned = parts.Count;
            var cap = Math.Max(1, limit);
            var seenBolts = new HashSet<int>();
            var seenWelds = new HashSet<int>();

            foreach (var part in parts)
            {
                if (includeBolts)
                {
                    var bolts = part.GetBolts();
                    while (bolts.MoveNext())
                    {
                        if (!(bolts.Current is TSM.BoltGroup bg) || !seenBolts.Add(bg.Identifier.ID)) continue;
                        if (result.Bolts.Count >= cap) { result.Truncated = true; continue; }
                        result.Bolts.Add(MapBoltGroup(bg));
                    }
                }
                if (includeWelds)
                {
                    var welds = part.GetWelds();
                    while (welds.MoveNext())
                    {
                        if (!(welds.Current is TSM.BaseWeld w) || !seenWelds.Add(w.Identifier.ID)) continue;
                        if (result.Welds.Count >= cap) { result.Truncated = true; continue; }
                        result.Welds.Add(MapWeld(w));
                    }
                }
            }
            return result;
        });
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
        var progress = new WriteProgress();

        if (spec.FirstPosition == null || spec.SecondPosition == null)
        {
            result.Errors.Add("firstPosition and secondPosition are required.");
            result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
            return result;
        }
        if (spec.BoltDistX == null || spec.BoltDistX.Count == 0 ||
            spec.BoltDistY == null || spec.BoltDistY.Count == 0)
        {
            result.Errors.Add("boltDistX and boltDistY must each contain at least one spacing value.");
            result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
            return result;
        }

        try
        {
            var model = GetConnectedModel();
            RequireOpenModel();
            return InGlobalWorkPlane(model, () =>
            {
                if (!(TrySelectObjectByGuid(model, spec.PartToBoltToGuid) is TSM.Part partToBoltTo))
                {
                    result.Errors.Add("PartToBoltTo not found: " + spec.PartToBoltToGuid);
                    result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
                    return result;
                }
                if (!(TrySelectObjectByGuid(model, spec.PartToBeBoltedGuid) is TSM.Part partToBeBolted))
                {
                    result.Errors.Add("PartToBeBolted not found: " + spec.PartToBeBoltedGuid);
                    result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
                    return result;
                }

                var otherParts = new List<TSM.Part>();
                foreach (var otherGuid in spec.OtherPartsGuids ?? new List<string>())
                {
                    if (string.IsNullOrWhiteSpace(otherGuid)) continue;
                    if (TrySelectObjectByGuid(model, otherGuid) is TSM.Part op) otherParts.Add(op);
                    else
                    {
                        result.Errors.Add("OtherPart not found: " + otherGuid);
                        result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
                        return result;
                    }
                }

                result.PlannedCount = 1;
                if (!apply)
                {
                    result.BoltGroup = PreviewBoltGroup(spec);
                    result.Outcome = WriteOutcome.Planned;
                    return result;
                }

                var ba = new TSM.BoltArray
                {
                    PartToBoltTo = partToBoltTo,
                    PartToBeBolted = partToBeBolted,
                    FirstPosition = ToPoint(spec.FirstPosition),
                    SecondPosition = ToPoint(spec.SecondPosition),
                    BoltStandard = spec.BoltStandard ?? "7990",
                    BoltSize = spec.BoltSize,
                    BoltType = ParseBoltType(spec.BoltType),
                    Tolerance = spec.Tolerance,
                    CutLength = spec.CutLength,
                    ExtraLength = spec.ExtraLength,
                    Bolt = spec.Bolt,
                    HoleType = ParseHoleType(spec.HoleType),
                    SlottedHoleX = spec.SlottedHoleX,
                    SlottedHoleY = spec.SlottedHoleY,
                    RotateSlots = ParseRotateSlots(spec.RotateSlots),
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
                    StartPointOffset = new TSM.Offset { Dx = spec.StartPointOffsetDx },
                    EndPointOffset = new TSM.Offset { Dx = spec.EndPointOffsetDx },
                };
                foreach (var dx in spec.BoltDistX) ba.AddBoltDistX(dx);
                foreach (var dy in spec.BoltDistY) ba.AddBoltDistY(dy);
                foreach (var op in otherParts) ba.AddOtherPartToBolt(op);
                ApplyPosition(ba.Position, spec.Position);

                progress.BeginWrite();
                if (!ba.Insert())
                    throw new InvalidOperationException("Tekla rejected BoltArray.Insert().");
                result.CreatedCount = 1;
                ba.SetUserProperty("MCP_ORIGIN", "mcp:create_bolt_group");
                ModelWriteGuard.CommitChecked(() => model.CommitChanges(), progress, result.Operation);

                var fresh = model.SelectModelObject(ba.Identifier) as TSM.BoltGroup ?? ba;
                result.BoltGroup = MapBoltGroup(fresh);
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

    public FastenerWriteResult ModifyBoltGroup(BoltGroupModification mod, bool apply)
    {
        mod = mod ?? new BoltGroupModification();
        var result = new FastenerWriteResult
        {
            Operation = "modify_bolt_group",
            Applied = apply,
            Backend = BackendName,
        };
        var progress = new WriteProgress();

        try
        {
            var model = GetConnectedModel();
            RequireOpenModel();
            return InGlobalWorkPlane(model, () =>
            {
                if (!(TrySelectObjectByGuid(model, mod.Guid) is TSM.BoltGroup existing))
                {
                    result.Errors.Add("Bolt group not found: " + mod.Guid);
                    result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
                    return result;
                }

                result.PlannedCount = 1;
                if (!apply)
                {
                    result.BoltGroup = MapBoltGroup(existing);
                    result.Outcome = WriteOutcome.Planned;
                    return result;
                }

                if (!string.IsNullOrWhiteSpace(mod.PartToBoltToGuid))
                {
                    if (!(TrySelectObjectByGuid(model, mod.PartToBoltToGuid!) is TSM.Part p1))
                        throw new InvalidOperationException("PartToBoltTo not found: " + mod.PartToBoltToGuid);
                    existing.PartToBoltTo = p1;
                }
                if (!string.IsNullOrWhiteSpace(mod.PartToBeBoltedGuid))
                {
                    if (!(TrySelectObjectByGuid(model, mod.PartToBeBoltedGuid!) is TSM.Part p2))
                        throw new InvalidOperationException("PartToBeBolted not found: " + mod.PartToBeBoltedGuid);
                    existing.PartToBeBolted = p2;
                }
                if (mod.OtherPartsGuids != null)
                {
                    var currentOthers = existing.GetOtherPartsToBolt();
                    if (currentOthers != null)
                    {
                        foreach (var item in currentOthers.Cast<object>().OfType<TSM.Part>().ToList())
                            existing.RemoveOtherPartToBolt(item);
                    }
                    foreach (var og in mod.OtherPartsGuids)
                    {
                        if (string.IsNullOrWhiteSpace(og)) continue;
                        if (!(TrySelectObjectByGuid(model, og) is TSM.Part op))
                            throw new InvalidOperationException("OtherPart not found: " + og);
                        existing.AddOtherPartToBolt(op);
                    }
                }
                if (mod.FirstPosition != null) existing.FirstPosition = ToPoint(mod.FirstPosition);
                if (mod.SecondPosition != null) existing.SecondPosition = ToPoint(mod.SecondPosition);
                if (!string.IsNullOrWhiteSpace(mod.BoltStandard)) existing.BoltStandard = mod.BoltStandard!;
                if (mod.BoltSize.HasValue) existing.BoltSize = mod.BoltSize.Value;
                if (!string.IsNullOrWhiteSpace(mod.BoltType)) existing.BoltType = ParseBoltType(mod.BoltType!);
                if (mod.Tolerance.HasValue) existing.Tolerance = mod.Tolerance.Value;
                if (mod.CutLength.HasValue) existing.CutLength = mod.CutLength.Value;
                if (mod.ExtraLength.HasValue) existing.ExtraLength = mod.ExtraLength.Value;
                if (mod.Bolt.HasValue) existing.Bolt = mod.Bolt.Value;
                if (!string.IsNullOrWhiteSpace(mod.HoleType)) existing.HoleType = ParseHoleType(mod.HoleType!);
                if (mod.SlottedHoleX.HasValue) existing.SlottedHoleX = mod.SlottedHoleX.Value;
                if (mod.SlottedHoleY.HasValue) existing.SlottedHoleY = mod.SlottedHoleY.Value;
                if (!string.IsNullOrWhiteSpace(mod.RotateSlots)) existing.RotateSlots = ParseRotateSlots(mod.RotateSlots!);
                if (mod.Washer1.HasValue) existing.Washer1 = mod.Washer1.Value;
                if (mod.Washer2.HasValue) existing.Washer2 = mod.Washer2.Value;
                if (mod.Washer3.HasValue) existing.Washer3 = mod.Washer3.Value;
                if (mod.Nut1.HasValue) existing.Nut1 = mod.Nut1.Value;
                if (mod.Nut2.HasValue) existing.Nut2 = mod.Nut2.Value;
                if (mod.Hole1.HasValue) existing.Hole1 = mod.Hole1.Value;
                if (mod.Hole2.HasValue) existing.Hole2 = mod.Hole2.Value;
                if (mod.Hole3.HasValue) existing.Hole3 = mod.Hole3.Value;
                if (mod.Hole4.HasValue) existing.Hole4 = mod.Hole4.Value;
                if (mod.Hole5.HasValue) existing.Hole5 = mod.Hole5.Value;
                if (mod.StartPointOffsetDx.HasValue) existing.StartPointOffset = new TSM.Offset { Dx = mod.StartPointOffsetDx.Value };
                if (mod.EndPointOffsetDx.HasValue) existing.EndPointOffset = new TSM.Offset { Dx = mod.EndPointOffsetDx.Value };
                if (mod.Position != null) ApplyPosition(existing.Position, mod.Position);

                if (mod.BoltDistX != null || mod.BoltDistY != null)
                {
                    if (!(existing is TSM.BoltArray ba))
                        throw new InvalidOperationException("boltDistX/boltDistY can only be replaced on BoltArray objects.");
                    if (mod.BoltDistX != null)
                    {
                        if (mod.BoltDistX.Count == 0)
                            throw new InvalidOperationException("boltDistX must contain at least one spacing value.");
                        // Issue #48 §2: remove ALL entries first so Tekla does not retain stale trailing values.
                        while (ba.GetBoltDistXCount() > 0) ba.RemoveBoltDistX(0);
                        foreach (var dx in mod.BoltDistX) ba.AddBoltDistX(dx);
                    }
                    if (mod.BoltDistY != null)
                    {
                        if (mod.BoltDistY.Count == 0)
                            throw new InvalidOperationException("boltDistY must contain at least one spacing value.");
                        while (ba.GetBoltDistYCount() > 0) ba.RemoveBoltDistY(0);
                        foreach (var dy in mod.BoltDistY) ba.AddBoltDistY(dy);
                    }
                }

                progress.BeginWrite();
                if (!existing.Modify())
                    throw new InvalidOperationException("Tekla rejected BoltGroup.Modify().");
                result.ModifiedCount = 1;
                existing.SetUserProperty("MCP_ORIGIN", "mcp:modify_bolt_group");
                ModelWriteGuard.CommitChecked(() => model.CommitChanges(), progress, result.Operation);

                var fresh = model.SelectModelObject(existing.Identifier) as TSM.BoltGroup ?? existing;
                result.BoltGroup = MapBoltGroup(fresh);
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

    public FastenerWriteResult CreateWeld(WeldSpec spec, bool apply)
    {
        spec = spec ?? new WeldSpec();
        var result = new FastenerWriteResult
        {
            Operation = "create_weld",
            Applied = apply,
            Backend = BackendName,
        };
        var progress = new WriteProgress();

        try
        {
            var model = GetConnectedModel();
            RequireOpenModel();
            return InGlobalWorkPlane(model, () =>
            {
                var main = TrySelectObjectByGuid(model, spec.MainObjectGuid);
                if (main == null)
                {
                    result.Errors.Add("MainObject not found: " + spec.MainObjectGuid);
                    result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
                    return result;
                }
                var secondary = TrySelectObjectByGuid(model, spec.SecondaryObjectGuid);
                if (secondary == null)
                {
                    result.Errors.Add("SecondaryObject not found: " + spec.SecondaryObjectGuid);
                    result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
                    return result;
                }

                result.PlannedCount = 1;
                if (!apply)
                {
                    result.Weld = new WeldInfo
                    {
                        Guid = "(preview)",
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
                    result.Outcome = WriteOutcome.Planned;
                    return result;
                }

                var weld = new TSM.Weld
                {
                    MainObject = main,
                    SecondaryObject = secondary,
                    ShopWeld = spec.ShopWeld,
                    AroundWeld = spec.AroundWeld,
                    ConnectAssemblies = spec.ConnectAssemblies,
                    TypeAbove = ParseWeldType(spec.TypeAbove),
                    TypeBelow = ParseWeldType(spec.TypeBelow),
                    SizeAbove = spec.SizeAbove,
                    SizeBelow = spec.SizeBelow,
                    LengthAbove = spec.LengthAbove,
                    LengthBelow = spec.LengthBelow,
                    PitchAbove = spec.PitchAbove,
                    PitchBelow = spec.PitchBelow,
                    PrefixAboveLine = spec.PrefixAboveLine ?? "",
                    PrefixBelowLine = spec.PrefixBelowLine ?? "",
                    ReferenceText = spec.ReferenceText ?? "",
                    Position = ParseWeldPosition(spec.Position),
                    Placement = ParseWeldPlacement(spec.Placement),
                };

                progress.BeginWrite();
                if (!weld.Insert())
                    throw new InvalidOperationException("Tekla rejected Weld.Insert().");
                result.CreatedCount = 1;
                weld.SetUserProperty("MCP_ORIGIN", "mcp:create_weld");
                ModelWriteGuard.CommitChecked(() => model.CommitChanges(), progress, result.Operation);

                var fresh = model.SelectModelObject(weld.Identifier) as TSM.BaseWeld ?? weld;
                result.Weld = MapWeld(fresh);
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

    public FastenerWriteResult ModifyWeld(WeldModification mod, bool apply)
    {
        mod = mod ?? new WeldModification();
        var result = new FastenerWriteResult
        {
            Operation = "modify_weld",
            Applied = apply,
            Backend = BackendName,
        };
        var progress = new WriteProgress();

        try
        {
            var model = GetConnectedModel();
            RequireOpenModel();
            return InGlobalWorkPlane(model, () =>
            {
                if (!(TrySelectObjectByGuid(model, mod.Guid) is TSM.BaseWeld existing))
                {
                    result.Errors.Add("Weld not found: " + mod.Guid);
                    result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
                    return result;
                }

                result.PlannedCount = 1;
                if (!apply)
                {
                    result.Weld = MapWeld(existing);
                    result.Outcome = WriteOutcome.Planned;
                    return result;
                }

                if (mod.ShopWeld.HasValue) existing.ShopWeld = mod.ShopWeld.Value;
                if (mod.AroundWeld.HasValue) existing.AroundWeld = mod.AroundWeld.Value;
                if (mod.ConnectAssemblies.HasValue) existing.ConnectAssemblies = mod.ConnectAssemblies.Value;
                if (!string.IsNullOrWhiteSpace(mod.TypeAbove)) existing.TypeAbove = ParseWeldType(mod.TypeAbove!);
                if (!string.IsNullOrWhiteSpace(mod.TypeBelow)) existing.TypeBelow = ParseWeldType(mod.TypeBelow!);
                if (mod.SizeAbove.HasValue) existing.SizeAbove = mod.SizeAbove.Value;
                if (mod.SizeBelow.HasValue) existing.SizeBelow = mod.SizeBelow.Value;
                if (mod.LengthAbove.HasValue) existing.LengthAbove = mod.LengthAbove.Value;
                if (mod.LengthBelow.HasValue) existing.LengthBelow = mod.LengthBelow.Value;
                if (mod.PitchAbove.HasValue) existing.PitchAbove = mod.PitchAbove.Value;
                if (mod.PitchBelow.HasValue) existing.PitchBelow = mod.PitchBelow.Value;
                if (mod.PrefixAboveLine != null) existing.PrefixAboveLine = mod.PrefixAboveLine;
                if (mod.PrefixBelowLine != null) existing.PrefixBelowLine = mod.PrefixBelowLine;
                if (mod.ReferenceText != null) existing.ReferenceText = mod.ReferenceText;
                if (!string.IsNullOrWhiteSpace(mod.Placement)) existing.Placement = ParseWeldPlacement(mod.Placement!);
                if (!string.IsNullOrWhiteSpace(mod.Position) && existing is TSM.Weld w)
                    w.Position = ParseWeldPosition(mod.Position!);

                progress.BeginWrite();
                if (!existing.Modify())
                    throw new InvalidOperationException("Tekla rejected Weld.Modify().");
                result.ModifiedCount = 1;
                existing.SetUserProperty("MCP_ORIGIN", "mcp:modify_weld");
                ModelWriteGuard.CommitChecked(() => model.CommitChanges(), progress, result.Operation);

                var fresh = model.SelectModelObject(existing.Identifier) as TSM.BaseWeld ?? existing;
                result.Weld = MapWeld(fresh);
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

    private static BoltGroupInfo MapBoltGroup(TSM.BoltGroup bg)
    {
        var info = new BoltGroupInfo
        {
            Guid = ModelGuid(bg),
            Id = bg.Identifier.ID,
            Type = bg.GetType().Name,
            BoltStandard = bg.BoltStandard ?? "",
            BoltSize = bg.BoltSize,
            BoltType = bg.BoltType == TSM.BoltGroup.BoltTypeEnum.BOLT_TYPE_WORKSHOP ? "workshop" : "site",
            Tolerance = bg.Tolerance,
            CutLength = bg.CutLength,
            ExtraLength = bg.ExtraLength,
            Bolt = bg.Bolt,
            HoleType = bg.HoleType == TSM.BoltGroup.BoltHoleTypeEnum.HOLE_TYPE_SLOTTED
                ? "slotted"
                : bg.HoleType == TSM.BoltGroup.BoltHoleTypeEnum.HOLE_TYPE_OVERSIZED
                    ? "oversized"
                    : "none",
            SlottedHoleX = bg.SlottedHoleX,
            SlottedHoleY = bg.SlottedHoleY,
            RotateSlots = bg.RotateSlots == TSM.BoltGroup.BoltRotateSlotsEnum.ROTATE_SLOTS_ODD
                ? "odd"
                : bg.RotateSlots == TSM.BoltGroup.BoltRotateSlotsEnum.ROTATE_SLOTS_EVEN
                    ? "even"
                    : "parallel",
            Washer1 = bg.Washer1,
            Washer2 = bg.Washer2,
            Washer3 = bg.Washer3,
            Nut1 = bg.Nut1,
            Nut2 = bg.Nut2,
            Hole1 = bg.Hole1,
            Hole2 = bg.Hole2,
            Hole3 = bg.Hole3,
            Hole4 = bg.Hole4,
            Hole5 = bg.Hole5,
            PartToBoltToGuid = bg.PartToBoltTo != null ? ModelGuid(bg.PartToBoltTo) : "",
            PartToBeBoltedGuid = bg.PartToBeBolted != null ? ModelGuid(bg.PartToBeBolted) : "",
            FirstPosition = bg.FirstPosition != null ? ToPoint3D(bg.FirstPosition) : null,
            SecondPosition = bg.SecondPosition != null ? ToPoint3D(bg.SecondPosition) : null,
            StartPointOffsetDx = bg.StartPointOffset?.Dx ?? 0,
            EndPointOffsetDx = bg.EndPointOffset?.Dx ?? 0,
            Position = bg.Position == null
                ? null
                : new PartPosition
                {
                    Plane = bg.Position.Plane.ToString(),
                    PlaneOffset = Math.Round(bg.Position.PlaneOffset, 2),
                    Rotation = bg.Position.Rotation.ToString(),
                    RotationOffset = Math.Round(bg.Position.RotationOffset, 2),
                    Depth = bg.Position.Depth.ToString(),
                    DepthOffset = Math.Round(bg.Position.DepthOffset, 2),
                },
        };
        try
        {
            var others = bg.GetOtherPartsToBolt();
            if (others != null)
                foreach (var o in others.Cast<object>().OfType<TSM.ModelObject>())
                    info.OtherPartsGuids.Add(ModelGuid(o));
        }
        catch { }
        if (bg is TSM.BoltArray ba)
        {
            for (var i = 0; i < ba.GetBoltDistXCount(); i++) info.BoltDistX.Add(Math.Round(ba.GetBoltDistX(i), 3));
            for (var i = 0; i < ba.GetBoltDistYCount(); i++) info.BoltDistY.Add(Math.Round(ba.GetBoltDistY(i), 3));
        }
        try
        {
            if (bg.BoltPositions != null)
                foreach (var p in bg.BoltPositions.Cast<object>().OfType<TSG.Point>())
                    info.BoltPositions.Add(ToPoint3D(p));
        }
        catch { }
        return info;
    }

    private static BoltGroupInfo PreviewBoltGroup(BoltGroupSpec spec) => new BoltGroupInfo
    {
        Guid = "(preview)",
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
        PartToBoltToGuid = spec.PartToBoltToGuid,
        PartToBeBoltedGuid = spec.PartToBeBoltedGuid,
        OtherPartsGuids = spec.OtherPartsGuids.ToList(),
        FirstPosition = spec.FirstPosition,
        SecondPosition = spec.SecondPosition,
        BoltDistX = spec.BoltDistX.ToList(),
        BoltDistY = spec.BoltDistY.ToList(),
        Position = spec.Position,
    };

    private static WeldInfo MapWeld(TSM.BaseWeld w) => new WeldInfo
    {
        Guid = ModelGuid(w),
        Id = w.Identifier.ID,
        MainObjectGuid = w.MainObject != null ? ModelGuid(w.MainObject) : "",
        SecondaryObjectGuid = w.SecondaryObject != null ? ModelGuid(w.SecondaryObject) : "",
        ShopWeld = w.ShopWeld,
        AroundWeld = w.AroundWeld,
        ConnectAssemblies = w.ConnectAssemblies,
        TypeAbove = w.TypeAbove.ToString(),
        TypeBelow = w.TypeBelow.ToString(),
        SizeAbove = w.SizeAbove,
        SizeBelow = w.SizeBelow,
        LengthAbove = w.LengthAbove,
        LengthBelow = w.LengthBelow,
        PitchAbove = w.PitchAbove,
        PitchBelow = w.PitchBelow,
        PrefixAboveLine = w.PrefixAboveLine ?? "",
        PrefixBelowLine = w.PrefixBelowLine ?? "",
        ReferenceText = w.ReferenceText ?? "",
        Position = w is TSM.Weld weld ? weld.Position.ToString() : "",
        Placement = w.Placement.ToString(),
    };

    private static TSM.BoltGroup.BoltTypeEnum ParseBoltType(string raw) =>
        (raw ?? "").Trim().Equals("workshop", StringComparison.OrdinalIgnoreCase)
            ? TSM.BoltGroup.BoltTypeEnum.BOLT_TYPE_WORKSHOP
            : TSM.BoltGroup.BoltTypeEnum.BOLT_TYPE_SITE;

    private static TSM.BoltGroup.BoltHoleTypeEnum ParseHoleType(string raw)
    {
        switch ((raw ?? "").Trim().ToLowerInvariant())
        {
            case "slotted": return TSM.BoltGroup.BoltHoleTypeEnum.HOLE_TYPE_SLOTTED;
            case "oversized": return TSM.BoltGroup.BoltHoleTypeEnum.HOLE_TYPE_OVERSIZED;
            default: return TSM.BoltGroup.BoltHoleTypeEnum.HOLE_TYPE_NO_HOLE;
        }
    }

    private static TSM.BoltGroup.BoltRotateSlotsEnum ParseRotateSlots(string raw)
    {
        switch ((raw ?? "").Trim().ToLowerInvariant())
        {
            case "odd": return TSM.BoltGroup.BoltRotateSlotsEnum.ROTATE_SLOTS_ODD;
            case "even": return TSM.BoltGroup.BoltRotateSlotsEnum.ROTATE_SLOTS_EVEN;
            default: return TSM.BoltGroup.BoltRotateSlotsEnum.ROTATE_SLOTS_PARALLEL;
        }
    }

    private static TSM.BaseWeld.WeldTypeEnum ParseWeldType(string raw)
    {
        switch ((raw ?? "").Trim().Replace("-", "_").ToLowerInvariant())
        {
            case "none": return TSM.BaseWeld.WeldTypeEnum.WELD_TYPE_NONE;
            case "fillet": return TSM.BaseWeld.WeldTypeEnum.WELD_TYPE_FILLET;
            case "square_groove": return TSM.BaseWeld.WeldTypeEnum.WELD_TYPE_SQUARE_GROOVE_SQUARE_BUTT;
            case "bevel_groove_v": return TSM.BaseWeld.WeldTypeEnum.WELD_TYPE_BEVEL_GROOVE_SINGLE_V_BUTT;
            case "bevel_groove_bevel": return TSM.BaseWeld.WeldTypeEnum.WELD_TYPE_BEVEL_GROOVE_SINGLE_BEVEL_BUTT;
            case "plug": return TSM.BaseWeld.WeldTypeEnum.WELD_TYPE_PLUG;
            case "spot": return TSM.BaseWeld.WeldTypeEnum.WELD_TYPE_SPOT;
            case "seam": return TSM.BaseWeld.WeldTypeEnum.WELD_TYPE_SEAM;
            case "slot": return TSM.BaseWeld.WeldTypeEnum.WELD_TYPE_SLOT;
            default:
                if (Enum.TryParse<TSM.BaseWeld.WeldTypeEnum>(raw, true, out var parsed)) return parsed;
                throw new ArgumentException("Unknown weld type: " + raw);
        }
    }

    private static TSM.Weld.WeldPositionEnum ParseWeldPosition(string raw)
    {
        switch ((raw ?? "").Trim().Replace("-", "_").ToLowerInvariant())
        {
            case "minus_x": return TSM.Weld.WeldPositionEnum.WELD_POSITION_MINUS_X;
            case "plus_y": return TSM.Weld.WeldPositionEnum.WELD_POSITION_PLUS_Y;
            case "minus_y": return TSM.Weld.WeldPositionEnum.WELD_POSITION_MINUS_Y;
            case "plus_z": return TSM.Weld.WeldPositionEnum.WELD_POSITION_PLUS_Z;
            case "minus_z": return TSM.Weld.WeldPositionEnum.WELD_POSITION_MINUS_Z;
            default: return TSM.Weld.WeldPositionEnum.WELD_POSITION_PLUS_X;
        }
    }

    private static TSM.BaseWeld.WeldPlacementTypeEnum ParseWeldPlacement(string raw)
    {
        switch ((raw ?? "").Trim().ToLowerInvariant())
        {
            case "main": return TSM.BaseWeld.WeldPlacementTypeEnum.PLACEMENT_MAIN;
            case "secondary": return TSM.BaseWeld.WeldPlacementTypeEnum.PLACEMENT_SECONDARY;
            default: return TSM.BaseWeld.WeldPlacementTypeEnum.PLACEMENT_AUTO;
        }
    }

    private static void ApplyPosition(TSM.Position target, PartPosition? pos)
    {
        if (pos == null) return;
        if (!string.IsNullOrWhiteSpace(pos.Plane) && Enum.TryParse<TSM.Position.PlaneEnum>(pos.Plane, true, out var pl))
            target.Plane = pl;
        if (pos.PlaneOffset.HasValue) target.PlaneOffset = pos.PlaneOffset.Value;
        if (!string.IsNullOrWhiteSpace(pos.Rotation) && Enum.TryParse<TSM.Position.RotationEnum>(pos.Rotation, true, out var rot))
            target.Rotation = rot;
        if (pos.RotationOffset.HasValue) target.RotationOffset = pos.RotationOffset.Value;
        if (!string.IsNullOrWhiteSpace(pos.Depth) && Enum.TryParse<TSM.Position.DepthEnum>(pos.Depth, true, out var dep))
            target.Depth = dep;
        if (pos.DepthOffset.HasValue) target.DepthOffset = pos.DepthOffset.Value;
    }
}
