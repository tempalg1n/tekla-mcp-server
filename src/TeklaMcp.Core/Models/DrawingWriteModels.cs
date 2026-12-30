using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace TeklaMcp.Core.Models;

/// <summary>Declarative drawing to create.</summary>
public sealed class DrawingSpec
{
    /// <summary>assembly, single_part, cast_unit or ga.</summary>
    [Description("assembly, single_part, cast_unit, or ga.")]
    public string Type { get; set; } = "";
    [Description("Source model object GUID; empty only for a GA drawing.")]
    public string ModelGuid { get; set; } = "";
    [Description("Saved drawing attributes filename; empty uses defaults.")]
    public string AttributeFile { get; set; } = "";
    [Description("Optional Tekla sheet number.")]
    public int? SheetNumber { get; set; }
    [Description("Optional drawing name.")]
    public string Name { get; set; } = "";
}

/// <summary>Optional drawing-list fields to change; null means keep the existing value.</summary>
public sealed class DrawingModification
{
    public string? Name { get; set; }
    public string? Title1 { get; set; }
    public string? Title2 { get; set; }
    public string? Title3 { get; set; }
    public bool? IsFrozen { get; set; }
    public bool? IsLocked { get; set; }
    public bool? IsMasterDrawing { get; set; }
    public bool? IsReadyForIssue { get; set; }
    /// <summary>Drawing-level UDA updates (issue #59); empty value clears a string UDA.</summary>
    public Dictionary<string, string> UdaUpdates { get; set; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
}

/// <summary>PDF/printer settings for a drawing print operation.</summary>
public sealed class DrawingPrintOptions
{
    public string OutputType { get; set; } = "PDF";
    public string OutputFile { get; set; } = "";
    public string PrinterName { get; set; } = "";
    public string ColorMode { get; set; } = "Color";
    public string Orientation { get; set; } = "Auto";
    public string PaperSize { get; set; } = "Auto";
    public string ScalingMethod { get; set; } = "Auto";
    public double ScaleFactor { get; set; } = 1.0;
    public int NumberOfCopies { get; set; } = 1;
    public bool OpenFileWhenFinished { get; set; }
    public bool Overwrite { get; set; }
}

/// <summary>Orthogonal/3D view to create on the currently active drawing.</summary>
public sealed class DrawingViewSpec
{
    /// <summary>front, top, back, bottom, 3d, ga_model, section, curved_section or detail.</summary>
    public string Type { get; set; } = "front";
    public Point3D InsertionPoint { get; set; } = new Point3D();
    /// <summary>Required for ga_model: global model coordinate system of the restriction box.</summary>
    public CoordinateSystemInfo? ViewCoordinateSystem { get; set; }
    /// <summary>Required for ga_model: global model coordinate system of the display plane.</summary>
    public CoordinateSystemInfo? DisplayCoordinateSystem { get; set; }
    /// <summary>Required for ga_model: minimum restriction-box point in ViewCoordinateSystem.</summary>
    public Point3D? RestrictionMin { get; set; }
    /// <summary>Required for ga_model: maximum restriction-box point in ViewCoordinateSystem.</summary>
    public Point3D? RestrictionMax { get; set; }
    public int? SourceViewId { get; set; }
    public int? SourceViewId2 { get; set; }
    public int SourceViewIndex { get; set; } = -1;
    public List<Point3D> Points { get; set; } = new List<Point3D>();
    public double? DepthUp { get; set; }
    public double? DepthDown { get; set; }
    public string AttributeFile { get; set; } = "";
    public string MarkAttributeFile { get; set; } = "";
    public string Name { get; set; } = "";
    public double? Scale { get; set; }
    /// <summary>
    /// What <see cref="InsertionPoint"/> means (issue #33): origin (default — where the MODEL
    /// origin lands on the sheet), frame_lower_left or frame_center (where the view FRAME goes;
    /// the view is moved after the insert, once Tekla knows the frame with its margins).
    /// </summary>
    public string PlaceBy { get; set; } = "origin";
}

/// <summary>Editable properties of one active-drawing view.</summary>
public sealed class DrawingViewModification
{
    public int ViewIndex { get; set; }
    public int? ViewId { get; set; }
    public int? ViewId2 { get; set; }
    public string? Name { get; set; }
    public Point3D? Origin { get; set; }
    public double? Width { get; set; }
    public double? Height { get; set; }
    public double? Scale { get; set; }
    public double? RotateXDegrees { get; set; }
    public double? RotateYDegrees { get; set; }
    public double? RotateZDegrees { get; set; }
    public double? RotateOnDrawingPlaneDegrees { get; set; }
    public bool Delete { get; set; }
    /// <summary>
    /// A saved view attributes file to load (issue #28), used verbatim (a leading space is part
    /// of the name). It brings its own part and neighbour-part filters, but also scale, view
    /// size, the label and the name, so the Keep* flags put those back.
    /// </summary>
    public string? AttributeFile { get; set; }
    public bool KeepScale { get; set; } = true;
    public bool KeepRestrictionBox { get; set; } = true;
    public bool KeepOrigin { get; set; } = true;
    /// <summary>Keep the view label (TagsAttributes and label positions) — the file replaces it.</summary>
    public bool KeepLabel { get; set; } = true;
    /// <summary>Keep the view Name — the file replaces it.</summary>
    public bool KeepName { get; set; } = true;
    /// <summary>
    /// With a new Scale: move each leader-line mark's text so its paper distance to the leader
    /// start stays the same (issue #39). Dimension lines keep their paper offset by themselves.
    /// </summary>
    public bool KeepMarkOffsets { get; set; } = true;
    /// <summary>
    /// New view label text (issue #35): replaces tag A1 with this text. Views created or reloaded
    /// through the API often get an empty label.
    /// </summary>
    public string? LabelText { get; set; }
    /// <summary>Label font name; default = the font of the current label text, else Arial.</summary>
    public string? LabelFont { get; set; }
    /// <summary>Label text height, paper mm (default 3.5 or the current label's).</summary>
    public double? LabelHeight { get; set; }
    /// <summary>top or bottom.</summary>
    public string? LabelVertical { get; set; }
    /// <summary>centered_by_frame, centered_by_restriction_box, left_by_frame, right_by_frame, left_by_restriction_box, right_by_restriction_box.</summary>
    public string? LabelHorizontal { get; set; }
    /// <summary>With LabelText: empty tags A2–A5 so only the new text shows (default true).</summary>
    public bool ClearOtherTags { get; set; } = true;
    /// <summary>
    /// With a new Name: also rename the section/detail mark (in any view of the drawing) whose
    /// mark name equals the view's old name, so mark and view agree.
    /// </summary>
    public bool RenameMark { get; set; }
}

/// <summary>
/// Generic annotation/graphic primitive for the active drawing. Coordinates are in the
/// selected view's coordinate system; paper distances use drawing paper millimetres.
/// </summary>
public sealed class DrawingObjectSpec
{
    /// <summary>text, line, rectangle, circle, arc, polyline, polygon, cloud, dimension or mark.</summary>
    [Description("Object kind: text, line, rectangle, circle, arc, polyline, polygon, cloud, " +
                 "straight_dimension, angle_dimension, radius_dimension, curved_radial, " +
                 "curved_orthogonal, mark, level_mark, detail_mark, section_mark, or symbol.")]
    public string Kind { get; set; } = "";
    [Description("Ephemeral target view index; use -1 only for the drawing sheet.")]
    public int ViewIndex { get; set; }
    [Description("Preferred non-zero target view session ID.")]
    public int? ViewId { get; set; }
    [Description("Target view session ID2.")]
    public int? ViewId2 { get; set; }
    /// <summary>
    /// view (default: local to the target view), model (global model coordinates transformed
    /// through DisplayCoordinateSystem), or sheet (requires the sheet target).
    /// </summary>
    [Description("view, model, or sheet. sheet requires ViewIndex=-1.")]
    public string CoordinateSpace { get; set; } = "view";
    [Description("Defining points in CoordinateSpace. radius_dimension: arc start, a point " +
                 "between, arc end (either direction; the server orders them for Tekla).")]
    public List<Point3D> Points { get; set; } = new List<Point3D>();
    [Description("Text contents for a text object; the mark name for detail_mark / section_mark.")]
    public string Text { get; set; } = "";
    [Description("Represented model GUID for a mark.")]
    public string ModelGuid { get; set; } = "";
    [Description("Symbol library filename.")]
    public string SymbolFile { get; set; } = "";
    [Description("Symbol index, normally 0..255.")]
    public int? SymbolIndex { get; set; }
    [Description("Kind-specific subtype such as a level-mark leader type.")]
    public string SubType { get; set; } = "";
    [Description("Saved object attributes filename.")]
    public string AttributeFile { get; set; } = "";
    [Description("Radius for a circle/arc when applicable.")]
    public double? Radius { get; set; }
    [Description("For 3-point arcs: 'start_end_center' (default: start; end; center, matching Tekla Drawing.Arc) " +
                 "or 'through' (three points ON the arc: start; mid; end — server computes center).")]
    public string? ArcPointsMode { get; set; }
    [Description("Polyline/polygon/cloud bulge when applicable.")]
    public double? Bulge { get; set; }
    [Description("Object width when applicable.")]
    public double? Width { get; set; }
    [Description("Object height when applicable.")]
    public double? Height { get; set; }
    [Description("Rotation angle in degrees when applicable.")]
    public double? AngleDegrees { get; set; }
    [Description("Dimension up direction in view coordinates.")]
    public Point3D? UpDirection { get; set; }
    [Description("Dimension line distance in paper millimetres (converted to view units with " +
                 "the view scale where Tekla expects them). Straight dimensions: measured from " +
                 "the outermost point along UpDirection.")]
    public double? Distance { get; set; }
    [Description("Straight dimensions: 'fixed' keeps the line exactly at Distance; 'free' lets Tekla move " +
                 "it away from marks (it then does not keep the offset). Marks: leader_line (needs LeaderStart), " +
                 "base_line / along_line (LeaderStart → LineEnd is the line) or point. Empty = default.")]
    public string? Placing { get; set; }
    [Description("Marks: where the leader line starts (a point on the VISIBLE part), in CoordinateSpace.")]
    public Point3D? LeaderStart { get; set; }
    [Description("Marks with base_line / along_line placing: the line's end point, in CoordinateSpace.")]
    public Point3D? LineEnd { get; set; }
    [Description("Marks: replace the content with this text.")]
    public string? ContentText { get; set; }
    [Description("Marks: structured content elements (text, newline, symbol, property, uda).")]
    public List<MarkContentElementSpec>? ContentElements { get; set; }
    [Description("Marks: copy the content of this existing mark ('id:id2' from tekla_list_drawing_objects).")]
    public string? CopyContentFromObjectId { get; set; }
    [Description("Text objects: bbox anchor placed on the target point (top_left, middle_left, center, etc.).")]
    public string? Anchor { get; set; }
    [Description("Text objects: left, center, or right.")]
    public string? Alignment { get; set; }
    [Description("Text objects: font family name override.")]
    public string? FontName { get; set; }
    [Description("Text objects: font height in paper mm.")]
    public double? FontHeight { get; set; }
    [Description("Text objects: font bold override.")]
    public bool? FontBold { get; set; }
    [Description("Text objects: font italic override.")]
    public bool? FontItalic { get; set; }
}

/// <summary>Structured element spec for mark content creation/editing (issue #60 A2).</summary>
public sealed class MarkContentElementSpec
{
    /// <summary>text | newline | symbol | property | uda.</summary>
    [Description("Element kind: text, newline, symbol, property, or uda.")]
    public string Kind { get; set; } = "text";
    [Description("Literal text for kind='text'.")]
    public string? Text { get; set; }
    [Description("Property or UDA name for kind='property' or 'uda'.")]
    public string? Name { get; set; }
    [Description("Symbol library file for kind='symbol' (e.g. 'gostsym').")]
    public string? SymbolFile { get; set; }
    [Description("Symbol index (0..255) for kind='symbol'.")]
    public int? SymbolIndex { get; set; }
    [Description("Optional font family name override.")]
    public string? FontName { get; set; }
    [Description("Optional font height override (paper mm).")]
    public double? FontHeight { get; set; }
}

/// <summary>Batch edit/action over active-drawing objects selected by a query.</summary>
public sealed class DrawingObjectModification
{
    public string? Text { get; set; }
    public Point3D? MoveBy { get; set; }
    /// <summary>drawing, view, show_drawing, show_view, or null to keep.</summary>
    public string? Visibility { get; set; }
    public string? AttributeFile { get; set; }
    /// <summary>Marks only (issue #37): new insertion point (object/view coordinates).</summary>
    public Point3D? InsertionPoint { get; set; }
    /// <summary>Marks only: put the mark on a leader line starting here (object/view coordinates).</summary>
    public Point3D? LeaderStart { get; set; }
    /// <summary>Marks only: replace the content with this text (supports \n and {{symbol:file@index}}).</summary>
    public string? ContentText { get; set; }
    /// <summary>Marks only: structured content elements (text, newline, symbol, property, uda).</summary>
    public List<MarkContentElementSpec>? ContentElements { get; set; }
    /// <summary>SectionMark / DetailMark only: set MarkName directly by objectId (issue #60 A5).</summary>
    public string? MarkName { get; set; }
    /// <summary>Optional font family override (issue #60 B5).</summary>
    public string? FontName { get; set; }
    /// <summary>Optional font height override in paper mm (issue #60 B5).</summary>
    public double? FontHeight { get; set; }
    /// <summary>Optional font bold override (issue #60 B5).</summary>
    public bool? FontBold { get; set; }
    /// <summary>Optional font italic override (issue #60 B5).</summary>
    public bool? FontItalic { get; set; }
    public bool Delete { get; set; }
}

/// <summary>Preview/apply result for all drawing-side mutations.</summary>
public sealed class DrawingWriteResult
{
    public string Operation { get; set; } = "";
    public bool Applied { get; set; }
    /// <summary>
    /// planned / not_written / committed / partial / unknown (see <see cref="TeklaMcp.Core.WriteOutcome"/>).
    /// Drawing writes are tracked coarsely: a lost connection during apply is always "unknown".
    /// </summary>
    public string Outcome { get; set; } = "";
    /// <summary>The model (and Tekla process) whose drawings this write or preview was about.</summary>
    public WriteTarget? Target { get; set; }
    public int PlannedCount { get; set; }
    public int CreatedCount { get; set; }
    public int ModifiedCount { get; set; }
    public int DeletedCount { get; set; }
    public List<DrawingInfo> DrawingPreview { get; set; } = new List<DrawingInfo>();
    public List<DrawingViewInfo> ViewPreview { get; set; } = new List<DrawingViewInfo>();
    public List<DrawingObjectInfo> ObjectPreview { get; set; } = new List<DrawingObjectInfo>();
    public List<string> OutputFiles { get; set; } = new List<string>();
    /// <summary>
    /// False when this write was committed to the OPEN drawing but not saved (issue #41) —
    /// <c>CommitChanges</c> does not save; tekla_save_drawing does. True after a save. Null
    /// when the write did not touch the open drawing.
    /// </summary>
    public bool? DrawingSaved { get; set; }
    public List<string> Errors { get; set; } = new List<string>();
    /// <summary>Non-fatal warnings, including possible partial changes after a failed commit.</summary>
    public List<string> Warnings { get; set; } = new List<string>();
    public string Backend { get; set; } = "";
    public string? Message { get; set; }
}
