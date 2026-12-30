using System.Collections.Generic;
using System.ComponentModel;
using ModelContextProtocol.Server;
using TeklaMcp.Core;
using TeklaMcp.Core.Models;

namespace TeklaMcp.Server.Tools;

/// <summary>First-class bolt-group and weld tools (issues #25 §5, #48 §2, #60 B1).</summary>
[McpServerToolType]
[Toolset(ToolExposure.Model)]
public static class ModelFastenerTools
{
    [McpServerTool(Name = "tekla_list_fasteners", ReadOnly = true, OpenWorld = false)]
    [Description("List bolt groups and welds attached to explicit part GUIDs or the current Tekla " +
                 "UI selection. Never scans the whole model: pass partGuids or useSelection=true.")]
    public static FastenerListResult ListFasteners(
        ITeklaModelService model,
        [Description("Part GUIDs (comma/semicolon/newline separated). Ignored when useSelection=true.")] string? partGuids = null,
        [Description("Read fasteners attached to currently selected parts. Default false.")] bool useSelection = false,
        [Description("Include bolt groups. Default true.")] bool includeBolts = true,
        [Description("Include welds. Default true.")] bool includeWelds = true,
        [Description("Maximum items per category. Default 200.")] int limit = 200)
        => model.GetFasteners(
            ToolHelpers.ParseList(partGuids), useSelection, includeBolts, includeWelds, limit);

    [McpServerTool(Name = "tekla_create_bolt_group", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Create a BoltArray between two parts (and optional other parts) in global " +
                 "coordinates. Supports holes-only (bolt=false), oversized/slotted holes " +
                 "(holeType='slotted', slottedHoleX, slottedHoleY, rotateSlots), explicit spacing " +
                 "lists (boltDistX/boltDistY), and stored read-back. Preview unless apply=true.")]
    public static FastenerWriteResult CreateBoltGroup(
        ITeklaModelService model,
        [Description("Primary part GUID (PartToBoltTo).")] string partToBoltToGuid,
        [Description("Secondary part GUID (PartToBeBolted).")] string partToBeBoltedGuid,
        [Description("First position point 'x,y,z' (global mm).")] string firstPosition,
        [Description("Second position point 'x,y,z' (global mm).")] string secondPosition,
        [Description("Comma/semicolon separated X spacings (mm), e.g. '0' or '80,80'.")] string boltDistX = "0",
        [Description("Comma/semicolon separated Y spacings (mm), e.g. '0' or '70'.")] string boltDistY = "0",
        [Description("Optional additional part GUIDs (comma/semicolon separated).")] string? otherPartsGuids = null,
        [Description("Bolt standard (e.g. '7990').")] string boltStandard = "7990",
        [Description("Nominal bolt diameter (mm). Default 20.")] double boltSize = 20.0,
        [Description("site (default) or workshop.")] string boltType = "site",
        [Description("Hole tolerance (mm). Default 2.")] double tolerance = 2.0,
        [Description("Cut length (mm). Default 100.")] double cutLength = 100.0,
        [Description("Extra length (mm). Default 0.")] double extraLength = 0.0,
        [Description("True to place bolts (default), false for holes only.")] bool bolt = true,
        [Description("Hole type: none (default), oversized, or slotted.")] string holeType = "none",
        [Description("Slotted hole X allowance (mm).")] double slottedHoleX = 0.0,
        [Description("Slotted hole Y allowance (mm).")] double slottedHoleY = 0.0,
        [Description("Slot rotation: parallel (default), odd, or even.")] string rotateSlots = "parallel",
        [Description("Include washer 1. Default true.")] bool washer1 = true,
        [Description("Include washer 2. Default false.")] bool washer2 = false,
        [Description("Include washer 3. Default true.")] bool washer3 = true,
        [Description("Include nut 1. Default true.")] bool nut1 = true,
        [Description("Include nut 2. Default false.")] bool nut2 = false,
        [Description("Hole flags 1..5 for slotted/oversized holes.")] bool hole1 = false,
        [Description("Hole flag 2.")] bool hole2 = false,
        [Description("Hole flag 3.")] bool hole3 = false,
        [Description("Hole flag 4.")] bool hole4 = false,
        [Description("Hole flag 5.")] bool hole5 = false,
        [Description("Plane position: MIDDLE, LEFT, RIGHT.")] string? plane = null,
        [Description("Plane offset (mm).")] double? planeOffset = null,
        [Description("Rotation: FRONT, TOP, BACK, BELOW.")] string? rotation = null,
        [Description("Rotation offset (deg).")] double? rotationOffset = null,
        [Description("Depth: MIDDLE, FRONT, BEHIND.")] string? depth = null,
        [Description("Depth offset (mm).")] double? depthOffset = null,
        [Description("Start point offset Dx (mm).")] double startPointOffsetDx = 0.0,
        [Description("End point offset Dx (mm).")] double endPointOffsetDx = 0.0,
        [Description("Set true to commit. Default false = preview.")] bool apply = false,
        [Description(ToolHelpers.ExpectedModelPathDescription)] string? expectedModelPath = null)
    {
        var dx = ToolHelpers.ParseNums(boltDistX);
        var dy = ToolHelpers.ParseNums(boltDistY);
        var p1 = ToolHelpers.ParsePoint(firstPosition);
        var p2 = ToolHelpers.ParsePoint(secondPosition);
        return ToolHelpers.Write(model, expectedModelPath, () => model.CreateBoltGroup(new BoltGroupSpec
        {
            PartToBoltToGuid = partToBoltToGuid,
            PartToBeBoltedGuid = partToBeBoltedGuid,
            OtherPartsGuids = ToolHelpers.ParseList(otherPartsGuids),
            FirstPosition = p1,
            SecondPosition = p2,
            BoltDistX = dx.Count > 0 ? dx : new List<double> { 0 },
            BoltDistY = dy.Count > 0 ? dy : new List<double> { 0 },
            BoltStandard = boltStandard,
            BoltSize = boltSize,
            BoltType = boltType,
            Tolerance = tolerance,
            CutLength = cutLength,
            ExtraLength = extraLength,
            Bolt = bolt,
            HoleType = holeType,
            SlottedHoleX = slottedHoleX,
            SlottedHoleY = slottedHoleY,
            RotateSlots = rotateSlots,
            Washer1 = washer1,
            Washer2 = washer2,
            Washer3 = washer3,
            Nut1 = nut1,
            Nut2 = nut2,
            Hole1 = hole1,
            Hole2 = hole2,
            Hole3 = hole3,
            Hole4 = hole4,
            Hole5 = hole5,
            Position = ToolHelpers.BuildPosition(plane, planeOffset, rotation, rotationOffset, depth, depthOffset),
            StartPointOffsetDx = startPointOffsetDx,
            EndPointOffsetDx = endPointOffsetDx,
        }, apply));
    }

    [McpServerTool(Name = "tekla_modify_bolt_group", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Modify an existing BoltArray by GUID. Supplying boltDistX or boltDistY clears ALL " +
                 "previous spacing entries before adding the new ones (avoiding Tekla's trailing-entry " +
                 "quirk). Reads stored values back after commit. Preview unless apply=true.")]
    public static FastenerWriteResult ModifyBoltGroup(
        ITeklaModelService model,
        [Description("Bolt group GUID.")] string guid,
        [Description("Optional new PartToBoltTo GUID.")] string? partToBoltToGuid = null,
        [Description("Optional new PartToBeBolted GUID.")] string? partToBeBoltedGuid = null,
        [Description("Optional replacement X spacings (mm), e.g. '350' or '80,80'.")] string? boltDistX = null,
        [Description("Optional replacement Y spacings (mm).")] string? boltDistY = null,
        [Description("Optional new first position 'x,y,z'.")] string? firstPosition = null,
        [Description("Optional new second position 'x,y,z'.")] string? secondPosition = null,
        [Description("Optional bolt standard.")] string? boltStandard = null,
        [Description("Optional bolt diameter (mm).")] double? boltSize = null,
        [Description("Optional bolt type: site or workshop.")] string? boltType = null,
        [Description("Optional tolerance (mm).")] double? tolerance = null,
        [Description("Optional cut length (mm).")] double? cutLength = null,
        [Description("Optional extra length (mm).")] double? extraLength = null,
        [Description("Optional bolt flag (false = holes only).")] bool? bolt = null,
        [Description("Optional hole type: none, oversized, or slotted.")] string? holeType = null,
        [Description("Optional slotted hole X allowance (mm).")] double? slottedHoleX = null,
        [Description("Optional slotted hole Y allowance (mm).")] double? slottedHoleY = null,
        [Description("Optional slot rotation: parallel, odd, or even.")] string? rotateSlots = null,
        [Description("Optional washer 1 flag.")] bool? washer1 = null,
        [Description("Optional washer 2 flag.")] bool? washer2 = null,
        [Description("Optional washer 3 flag.")] bool? washer3 = null,
        [Description("Optional nut 1 flag.")] bool? nut1 = null,
        [Description("Optional nut 2 flag.")] bool? nut2 = null,
        [Description("Optional hole flag 1.")] bool? hole1 = null,
        [Description("Optional hole flag 2.")] bool? hole2 = null,
        [Description("Optional hole flag 3.")] bool? hole3 = null,
        [Description("Optional hole flag 4.")] bool? hole4 = null,
        [Description("Optional hole flag 5.")] bool? hole5 = null,
        [Description("Optional start point offset Dx (mm).")] double? startPointOffsetDx = null,
        [Description("Optional end point offset Dx (mm).")] double? endPointOffsetDx = null,
        [Description("Set true to commit. Default false = preview.")] bool apply = false,
        [Description(ToolHelpers.ExpectedModelPathDescription)] string? expectedModelPath = null)
        => ToolHelpers.Write(model, expectedModelPath, () => model.ModifyBoltGroup(new BoltGroupModification
        {
            Guid = guid,
            PartToBoltToGuid = string.IsNullOrWhiteSpace(partToBoltToGuid) ? null : partToBoltToGuid,
            PartToBeBoltedGuid = string.IsNullOrWhiteSpace(partToBeBoltedGuid) ? null : partToBeBoltedGuid,
            BoltDistX = string.IsNullOrWhiteSpace(boltDistX) ? null : ToolHelpers.ParseNums(boltDistX),
            BoltDistY = string.IsNullOrWhiteSpace(boltDistY) ? null : ToolHelpers.ParseNums(boltDistY),
            FirstPosition = ToolHelpers.ParsePoint(firstPosition),
            SecondPosition = ToolHelpers.ParsePoint(secondPosition),
            BoltStandard = string.IsNullOrWhiteSpace(boltStandard) ? null : boltStandard,
            BoltSize = boltSize,
            BoltType = string.IsNullOrWhiteSpace(boltType) ? null : boltType,
            Tolerance = tolerance,
            CutLength = cutLength,
            ExtraLength = extraLength,
            Bolt = bolt,
            HoleType = string.IsNullOrWhiteSpace(holeType) ? null : holeType,
            SlottedHoleX = slottedHoleX,
            SlottedHoleY = slottedHoleY,
            RotateSlots = string.IsNullOrWhiteSpace(rotateSlots) ? null : rotateSlots,
            Washer1 = washer1,
            Washer2 = washer2,
            Washer3 = washer3,
            Nut1 = nut1,
            Nut2 = nut2,
            Hole1 = hole1,
            Hole2 = hole2,
            Hole3 = hole3,
            Hole4 = hole4,
            Hole5 = hole5,
            StartPointOffsetDx = startPointOffsetDx,
            EndPointOffsetDx = endPointOffsetDx,
        }, apply));

    [McpServerTool(Name = "tekla_create_weld", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Create a Weld between MainObject and SecondaryObject. shopWeld=true attaches " +
                 "secondary into the main assembly; shopWeld=false marks a site weld. Reads stored " +
                 "values back after commit. Preview unless apply=true.")]
    public static FastenerWriteResult CreateWeld(
        ITeklaModelService model,
        [Description("Main part GUID.")] string mainObjectGuid,
        [Description("Secondary part GUID.")] string secondaryObjectGuid,
        [Description("True = shop weld (default), false = site weld.")] bool shopWeld = true,
        [Description("Weld all around. Default false.")] bool aroundWeld = false,
        [Description("Connect assemblies. Default false.")] bool connectAssemblies = false,
        [Description("Weld type above line: fillet (default), none, square_groove, bevel_groove_v, bevel_groove_bevel, plug, spot, seam, slot.")] string typeAbove = "fillet",
        [Description("Weld type below line (default 'none').")] string typeBelow = "none",
        [Description("Size/leg above line (mm). Default 6.")] double sizeAbove = 6.0,
        [Description("Size/leg below line (mm). Default 0.")] double sizeBelow = 0.0,
        [Description("Length above line (mm).")] double lengthAbove = 0.0,
        [Description("Length below line (mm).")] double lengthBelow = 0.0,
        [Description("Pitch above line (mm).")] double pitchAbove = 0.0,
        [Description("Pitch below line (mm).")] double pitchBelow = 0.0,
        [Description("Prefix above line.")] string prefixAboveLine = "",
        [Description("Prefix below line.")] string prefixBelowLine = "",
        [Description("Reference text.")] string referenceText = "",
        [Description("Position: plus_x (default), minus_x, plus_y, minus_y, plus_z, minus_z.")] string position = "plus_x",
        [Description("Placement: auto (default), main, or secondary.")] string placement = "auto",
        [Description("Set true to commit. Default false = preview.")] bool apply = false,
        [Description(ToolHelpers.ExpectedModelPathDescription)] string? expectedModelPath = null)
        => ToolHelpers.Write(model, expectedModelPath, () => model.CreateWeld(new WeldSpec
        {
            MainObjectGuid = mainObjectGuid,
            SecondaryObjectGuid = secondaryObjectGuid,
            ShopWeld = shopWeld,
            AroundWeld = aroundWeld,
            ConnectAssemblies = connectAssemblies,
            TypeAbove = typeAbove,
            TypeBelow = typeBelow,
            SizeAbove = sizeAbove,
            SizeBelow = sizeBelow,
            LengthAbove = lengthAbove,
            LengthBelow = lengthBelow,
            PitchAbove = pitchAbove,
            PitchBelow = pitchBelow,
            PrefixAboveLine = prefixAboveLine ?? "",
            PrefixBelowLine = prefixBelowLine ?? "",
            ReferenceText = referenceText ?? "",
            Position = position,
            Placement = placement,
        }, apply));

    [McpServerTool(Name = "tekla_modify_weld", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Modify an existing Weld by GUID (shop/site, sizes, types, around, reference text, " +
                 "position, placement). Reads stored values back after commit. Preview unless apply=true.")]
    public static FastenerWriteResult ModifyWeld(
        ITeklaModelService model,
        [Description("Weld GUID.")] string guid,
        [Description("Optional shopWeld flag (true=shop, false=site).")] bool? shopWeld = null,
        [Description("Optional aroundWeld flag.")] bool? aroundWeld = null,
        [Description("Optional connectAssemblies flag.")] bool? connectAssemblies = null,
        [Description("Optional typeAbove.")] string? typeAbove = null,
        [Description("Optional typeBelow.")] string? typeBelow = null,
        [Description("Optional sizeAbove (mm).")] double? sizeAbove = null,
        [Description("Optional sizeBelow (mm).")] double? sizeBelow = null,
        [Description("Optional lengthAbove (mm).")] double? lengthAbove = null,
        [Description("Optional lengthBelow (mm).")] double? lengthBelow = null,
        [Description("Optional pitchAbove (mm).")] double? pitchAbove = null,
        [Description("Optional pitchBelow (mm).")] double? pitchBelow = null,
        [Description("Optional prefixAboveLine.")] string? prefixAboveLine = null,
        [Description("Optional prefixBelowLine.")] string? prefixBelowLine = null,
        [Description("Optional referenceText.")] string? referenceText = null,
        [Description("Optional position: plus_x, minus_x, plus_y, minus_y, plus_z, minus_z.")] string? position = null,
        [Description("Optional placement: auto, main, or secondary.")] string? placement = null,
        [Description("Set true to commit. Default false = preview.")] bool apply = false,
        [Description(ToolHelpers.ExpectedModelPathDescription)] string? expectedModelPath = null)
        => ToolHelpers.Write(model, expectedModelPath, () => model.ModifyWeld(new WeldModification
        {
            Guid = guid,
            ShopWeld = shopWeld,
            AroundWeld = aroundWeld,
            ConnectAssemblies = connectAssemblies,
            TypeAbove = string.IsNullOrWhiteSpace(typeAbove) ? null : typeAbove,
            TypeBelow = string.IsNullOrWhiteSpace(typeBelow) ? null : typeBelow,
            SizeAbove = sizeAbove,
            SizeBelow = sizeBelow,
            LengthAbove = lengthAbove,
            LengthBelow = lengthBelow,
            PitchAbove = pitchAbove,
            PitchBelow = pitchBelow,
            PrefixAboveLine = prefixAboveLine,
            PrefixBelowLine = prefixBelowLine,
            ReferenceText = referenceText,
            Position = string.IsNullOrWhiteSpace(position) ? null : position,
            Placement = string.IsNullOrWhiteSpace(placement) ? null : placement,
        }, apply));
}
