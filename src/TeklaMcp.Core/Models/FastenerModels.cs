using System.Collections.Generic;

namespace TeklaMcp.Core.Models;

/// <summary>Serializable snapshot of a bolt group (issues #25 §5, #48 §2, #60 B1).</summary>
public sealed class BoltGroupInfo
{
    public string Guid { get; set; } = "";
    public int Id { get; set; }
    public string Type { get; set; } = "";
    public string BoltStandard { get; set; } = "";
    public double BoltSize { get; set; }
    public string BoltType { get; set; } = "";
    public double Tolerance { get; set; }
    public double CutLength { get; set; }
    public double ExtraLength { get; set; }
    public bool Bolt { get; set; } = true;
    public string HoleType { get; set; } = "";
    public double SlottedHoleX { get; set; }
    public double SlottedHoleY { get; set; }
    public string RotateSlots { get; set; } = "";
    public bool Washer1 { get; set; }
    public bool Washer2 { get; set; }
    public bool Washer3 { get; set; }
    public bool Nut1 { get; set; }
    public bool Nut2 { get; set; }
    public bool Hole1 { get; set; }
    public bool Hole2 { get; set; }
    public bool Hole3 { get; set; }
    public bool Hole4 { get; set; }
    public bool Hole5 { get; set; }
    public string PartToBoltToGuid { get; set; } = "";
    public string PartToBeBoltedGuid { get; set; } = "";
    public List<string> OtherPartsGuids { get; set; } = new List<string>();
    public Point3D? FirstPosition { get; set; }
    public Point3D? SecondPosition { get; set; }
    public List<double> BoltDistX { get; set; } = new List<double>();
    public List<double> BoltDistY { get; set; } = new List<double>();
    public List<Point3D> BoltPositions { get; set; } = new List<Point3D>();
    public PartPosition? Position { get; set; }
    public double StartPointOffsetDx { get; set; }
    public double EndPointOffsetDx { get; set; }
}

/// <summary>Specification for creating a <c>BoltArray</c>.</summary>
public sealed class BoltGroupSpec
{
    public string PartToBoltToGuid { get; set; } = "";
    public string PartToBeBoltedGuid { get; set; } = "";
    public List<string> OtherPartsGuids { get; set; } = new List<string>();
    public Point3D? FirstPosition { get; set; }
    public Point3D? SecondPosition { get; set; }
    public List<double> BoltDistX { get; set; } = new List<double> { 0 };
    public List<double> BoltDistY { get; set; } = new List<double> { 0 };
    public string BoltStandard { get; set; } = "7990";
    public double BoltSize { get; set; } = 20.0;
    /// <summary>site | workshop.</summary>
    public string BoltType { get; set; } = "site";
    public double Tolerance { get; set; } = 2.0;
    public double CutLength { get; set; } = 100.0;
    public double ExtraLength { get; set; }
    /// <summary>False creates holes only (no bolt hardware).</summary>
    public bool Bolt { get; set; } = true;
    /// <summary>none | oversized | slotted.</summary>
    public string HoleType { get; set; } = "none";
    public double SlottedHoleX { get; set; }
    public double SlottedHoleY { get; set; }
    /// <summary>parallel | odd | even.</summary>
    public string RotateSlots { get; set; } = "parallel";
    public bool Washer1 { get; set; } = true;
    public bool Washer2 { get; set; }
    public bool Washer3 { get; set; } = true;
    public bool Nut1 { get; set; } = true;
    public bool Nut2 { get; set; }
    public bool Hole1 { get; set; }
    public bool Hole2 { get; set; }
    public bool Hole3 { get; set; }
    public bool Hole4 { get; set; }
    public bool Hole5 { get; set; }
    public PartPosition? Position { get; set; }
    public double StartPointOffsetDx { get; set; }
    public double EndPointOffsetDx { get; set; }
}

/// <summary>Partial modification for an existing <c>BoltArray</c> (null fields keep current values).</summary>
public sealed class BoltGroupModification
{
    public string Guid { get; set; } = "";
    public string? PartToBoltToGuid { get; set; }
    public string? PartToBeBoltedGuid { get; set; }
    public List<string>? OtherPartsGuids { get; set; }
    public Point3D? FirstPosition { get; set; }
    public Point3D? SecondPosition { get; set; }
    /// <summary>Replaces all BoltDistX entries cleanly (removes old entries before adding).</summary>
    public List<double>? BoltDistX { get; set; }
    /// <summary>Replaces all BoltDistY entries cleanly (removes old entries before adding).</summary>
    public List<double>? BoltDistY { get; set; }
    public string? BoltStandard { get; set; }
    public double? BoltSize { get; set; }
    public string? BoltType { get; set; }
    public double? Tolerance { get; set; }
    public double? CutLength { get; set; }
    public double? ExtraLength { get; set; }
    public bool? Bolt { get; set; }
    public string? HoleType { get; set; }
    public double? SlottedHoleX { get; set; }
    public double? SlottedHoleY { get; set; }
    public string? RotateSlots { get; set; }
    public bool? Washer1 { get; set; }
    public bool? Washer2 { get; set; }
    public bool? Washer3 { get; set; }
    public bool? Nut1 { get; set; }
    public bool? Nut2 { get; set; }
    public bool? Hole1 { get; set; }
    public bool? Hole2 { get; set; }
    public bool? Hole3 { get; set; }
    public bool? Hole4 { get; set; }
    public bool? Hole5 { get; set; }
    public PartPosition? Position { get; set; }
    public double? StartPointOffsetDx { get; set; }
    public double? EndPointOffsetDx { get; set; }
}

/// <summary>Serializable snapshot of a weld (issues #25 §5, #48 §2, #60 B1).</summary>
public sealed class WeldInfo
{
    public string Guid { get; set; } = "";
    public int Id { get; set; }
    public string MainObjectGuid { get; set; } = "";
    public string SecondaryObjectGuid { get; set; } = "";
    public bool ShopWeld { get; set; } = true;
    public bool AroundWeld { get; set; }
    public bool ConnectAssemblies { get; set; }
    public string TypeAbove { get; set; } = "";
    public string TypeBelow { get; set; } = "";
    public double SizeAbove { get; set; }
    public double SizeBelow { get; set; }
    public double LengthAbove { get; set; }
    public double LengthBelow { get; set; }
    public double PitchAbove { get; set; }
    public double PitchBelow { get; set; }
    public string PrefixAboveLine { get; set; } = "";
    public string PrefixBelowLine { get; set; } = "";
    public string ReferenceText { get; set; } = "";
    public string Position { get; set; } = "";
    public string Placement { get; set; } = "";
}

/// <summary>Specification for creating a <c>Weld</c>.</summary>
public sealed class WeldSpec
{
    public string MainObjectGuid { get; set; } = "";
    public string SecondaryObjectGuid { get; set; } = "";
    public bool ShopWeld { get; set; } = true;
    public bool AroundWeld { get; set; }
    public bool ConnectAssemblies { get; set; }
    /// <summary>none | fillet | square_groove | bevel_groove_v | bevel_groove_bevel | plug | spot | seam | slot | ...</summary>
    public string TypeAbove { get; set; } = "fillet";
    public string TypeBelow { get; set; } = "none";
    public double SizeAbove { get; set; } = 6.0;
    public double SizeBelow { get; set; }
    public double LengthAbove { get; set; }
    public double LengthBelow { get; set; }
    public double PitchAbove { get; set; }
    public double PitchBelow { get; set; }
    public string PrefixAboveLine { get; set; } = "";
    public string PrefixBelowLine { get; set; } = "";
    public string ReferenceText { get; set; } = "";
    /// <summary>plus_x | minus_x | plus_y | minus_y | plus_z | minus_z.</summary>
    public string Position { get; set; } = "plus_x";
    /// <summary>auto | main | secondary.</summary>
    public string Placement { get; set; } = "auto";
}

/// <summary>Partial modification for an existing <c>Weld</c>.</summary>
public sealed class WeldModification
{
    public string Guid { get; set; } = "";
    public bool? ShopWeld { get; set; }
    public bool? AroundWeld { get; set; }
    public bool? ConnectAssemblies { get; set; }
    public string? TypeAbove { get; set; }
    public string? TypeBelow { get; set; }
    public double? SizeAbove { get; set; }
    public double? SizeBelow { get; set; }
    public double? LengthAbove { get; set; }
    public double? LengthBelow { get; set; }
    public double? PitchAbove { get; set; }
    public double? PitchBelow { get; set; }
    public string? PrefixAboveLine { get; set; }
    public string? PrefixBelowLine { get; set; }
    public string? ReferenceText { get; set; }
    public string? Position { get; set; }
    public string? Placement { get; set; }
}

/// <summary>Read result for fasteners attached to specified parts or selection.</summary>
public sealed class FastenerListResult
{
    public int PartsScanned { get; set; }
    public bool Truncated { get; set; }
    public List<BoltGroupInfo> Bolts { get; set; } = new List<BoltGroupInfo>();
    public List<WeldInfo> Welds { get; set; } = new List<WeldInfo>();
    public string Backend { get; set; } = "";
    public string? Message { get; set; }
}

/// <summary>Preview/apply result for bolt-group and weld writes, with stored read-back.</summary>
public sealed class FastenerWriteResult
{
    public string Operation { get; set; } = "";
    public bool Applied { get; set; }
    public string Outcome { get; set; } = "";
    public WriteTarget? Target { get; set; }
    public int PlannedCount { get; set; }
    public int CreatedCount { get; set; }
    public int ModifiedCount { get; set; }
    public BoltGroupInfo? BoltGroup { get; set; }
    public WeldInfo? Weld { get; set; }
    public List<string> Errors { get; set; } = new List<string>();
    public List<string> Warnings { get; set; } = new List<string>();
    public string Backend { get; set; } = "";
    public string? Message { get; set; }
}
