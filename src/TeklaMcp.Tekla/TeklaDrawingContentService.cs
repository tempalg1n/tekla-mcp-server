using System;
using System.Collections.Generic;
using System.Linq;
using TeklaMcp.Core;
using TeklaMcp.Core.Geometry;
using TeklaMcp.Core.Models;
using TS = Tekla.Structures;
using TSD = Tekla.Structures.Drawing;
using TSG = Tekla.Structures.Geometry3d;
using TSM = Tekla.Structures.Model;

namespace TeklaMcp.Tekla;

public sealed partial class TeklaModelService
{
    private sealed class CreatedDrawingObject
    {
        public TSD.DrawingObject Object { get; set; } = null!;
        public bool AlreadyInserted { get; set; }
        /// <summary>What the server changed in the request before sending it, if anything.</summary>
        public string? Warning { get; set; }
    }

    public DrawingWriteResult CreateDrawingObjects(
        IReadOnlyList<DrawingObjectSpec> specs,
        bool apply)
    {
        var result = NewDrawingWriteResult("create_drawing_objects", apply);
        var safeSpecs = (specs ?? new List<DrawingObjectSpec>())
            .Take(DrawingObjectBatchLimit).ToList();

        try
        {
            var handler = GetDrawingHandler();
            var active = TryGetActiveDrawing(handler);
            if (active == null)
            {
                result.Message = "No active drawing.";
                result.Errors.Add(result.Message);
                result.Outcome = WriteOutcome.NotWritten;
                return result;
            }
            result.PlannedCount = safeSpecs.Count;
            if (!apply)
            {
                foreach (var spec in safeSpecs)
                {
                    var preview = PreviewDrawingObject(spec);
                    PreviewRadiusOrder(spec, preview, result);
                    PreviewArcPoints(spec, preview, result);
                    result.ObjectPreview.Add(preview);
                }
                return result;
            }
            var views = EnumerateViews(active);
            var createdRecords = new List<DrawingObjectRecord>();
            foreach (var spec in safeSpecs)
            {
                try
                {
                    var target = ResolveTargetView(active, views, spec);
                    var copiedContent = string.IsNullOrWhiteSpace(spec.CopyContentFromObjectId)
                        ? null
                        : FindMarkContent(handler, active, spec.CopyContentFromObjectId!);
                    var created = CreateOneDrawingObject(target, spec, copiedContent);
                    if (created.Object == null)
                        throw new InvalidOperationException("Drawing object creation returned null.");
                    if (!created.AlreadyInserted && !created.Object.Insert())
                        throw new InvalidOperationException("Tekla rejected drawing object Insert().");

                    if (created.Object is TSD.Text insertedText && !string.IsNullOrWhiteSpace(spec.Anchor) &&
                        spec.Points != null && spec.Points.Count > 0)
                    {
                        var anchorKey = DrawingTextAnchor.Normalize(spec.Anchor);
                        if (anchorKey != null)
                        {
                            var box = insertedText.GetAxisAlignedBoundingBox();
                            if (box != null)
                            {
                                var targetPts = TransformPoints(target, new DrawingObjectSpec
                                {
                                    Points = new List<Point3D> { spec.Points[0] },
                                    CoordinateSpace = spec.CoordinateSpace,
                                });
                                if (targetPts.Count > 0)
                                {
                                    var shift = DrawingTextAnchor.ComputeShift(
                                        ToPoint3D(targetPts[0]),
                                        ToPoint3D(box.MinPoint),
                                        ToPoint3D(box.MaxPoint),
                                        anchorKey);
                                    if (Math.Abs(shift.X) > 1e-4 || Math.Abs(shift.Y) > 1e-4)
                                    {
                                        insertedText.MoveObjectRelative(new TSG.Vector(shift.X, shift.Y, 0));
                                        insertedText.Modify();
                                    }
                                }
                            }
                        }
                    }

                    StampDrawingOrigin(created.Object, "mcp:create_drawing_object");
                    if (created.Warning != null) result.Warnings.Add(created.Warning);
                    createdRecords.Add(new DrawingObjectRecord
                    {
                        Object = created.Object,
                        View = target,
                        Index = -1,
                        ViewIndex = target is TSD.View placed
                            ? views.FindIndex(view => SameDatabaseObject(view, placed))
                            : -1,
                    });
                    result.CreatedCount++;
                }
                catch (Exception exItem)
                {
                    result.Errors.Add((spec.Kind ?? "object") + ": " + DrawingFailure(result, exItem));
                }
            }

            if (result.CreatedCount > 0)
                CommitActiveDrawingChanges(
                    active, "Tekla MCP: create drawing objects", result);
            result.ObjectPreview = createdRecords
                .Select(record => MapDrawingObject(record, new DrawingObjectQuery()))
                .ToList();
            ResolveModelGuids(result.ObjectPreview);
        }
        catch (Exception ex)
        {
            result.Message = DrawingFailure(result, ex);
        }
        return result;
    }

    public DrawingWriteResult ModifyDrawingObjects(
        DrawingObjectQuery query,
        DrawingObjectModification modification,
        bool apply,
        int? limit = null)
    {
        modification = modification ?? new DrawingObjectModification();
        var result = NewDrawingWriteResult(
            modification.Delete ? "delete_drawing_objects" : "modify_drawing_objects", apply);
        if (!DrawingSelectors.HasDrawingObjectScope(query))
        {
            result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
            result.Message = "Refusing an unscoped drawing-object mutation. Supply objectIds, types, or useSelection=true.";
            return result;
        }
        if (!modification.Delete &&
            modification.Text == null &&
            modification.MoveBy == null &&
            string.IsNullOrWhiteSpace(modification.Visibility) &&
            string.IsNullOrWhiteSpace(modification.AttributeFile) &&
            modification.InsertionPoint == null && modification.LeaderStart == null &&
            modification.ContentText == null &&
            (modification.ContentElements == null || modification.ContentElements.Count == 0) &&
            modification.MarkName == null &&
            string.IsNullOrWhiteSpace(modification.FontName) &&
            !modification.FontHeight.HasValue &&
            !modification.FontBold.HasValue &&
            !modification.FontItalic.HasValue)
        {
            result.Message = "No drawing-object changes were supplied.";
            return result;
        }
        try
        {
            var handler = GetDrawingHandler();
            var active = TryGetActiveDrawing(handler);
            if (active == null)
            {
                result.Message = "No active drawing.";
                return result;
            }

            var effective = query ?? new DrawingObjectQuery();
            var records = GetDrawingObjectRecords(
                handler, active, effective, limit ?? DrawingObjectBatchLimit);
            result.PlannedCount = records.Count;
            result.ObjectPreview.AddRange(
                records.Take(20).Select(r => MapDrawingObject(r, effective)));
            if (!apply) return result;

            var modified = new List<DrawingObjectRecord>();
            foreach (var record in records)
            {
                try
                {
                    if (modification.Delete)
                    {
                        if (!record.Object.Delete())
                            throw new InvalidOperationException("Tekla rejected Delete().");
                        result.DeletedCount++;
                        continue;
                    }

                    ApplyDrawingObjectModification(record.Object, modification);
                    if (!record.Object.Modify())
                        throw new InvalidOperationException("Tekla rejected Modify().");
                    StampDrawingOrigin(record.Object, "mcp:modify_drawing_object");
                    result.ModifiedCount++;
                    modified.Add(record);
                }
                catch (Exception exItem)
                {
                    result.Errors.Add(
                        record.Object.GetType().Name + " #" + record.Index + ": " + DrawingFailure(result, exItem));
                }
            }

            if (result.ModifiedCount > 0 || result.DeletedCount > 0)
                CommitActiveDrawingChanges(
                    active, "Tekla MCP: modify drawing objects", result);
            if (modified.Count > 0)
            {
                // Read the edited objects back fresh from the drawing database: Tekla 2026 can
                // keep stale cached Mark.Attributes.Content on the original CLR instance even
                // after Select() (issue #49). Re-query by object ID first, falling back to Select().
                result.ObjectPreview.Clear();
                var modifiedBatch = modified.Take(20).ToList();
                var freshById = new Dictionary<string, DrawingObjectRecord>(StringComparer.Ordinal);
                try
                {
                    var idQuery = new DrawingObjectQuery();
                    foreach (var record in modifiedBatch)
                    {
                        var id = GetDrawingIdentifier(record.Object);
                        if (id.ID != 0 || id.ID2 != 0)
                            idQuery.ObjectIds.Add(new TeklaIdentifierInfo { Id = id.ID, Id2 = id.ID2 });
                    }
                    if (idQuery.ObjectIds.Count > 0)
                    {
                        foreach (var fresh in GetDrawingObjectRecords(handler, active, idQuery, idQuery.ObjectIds.Count))
                        {
                            var fid = GetDrawingIdentifier(fresh.Object);
                            freshById[fid.ID + ":" + fid.ID2] = fresh;
                        }
                    }
                }
                catch
                {
                    // Fall back to in-place Select() below.
                }

                foreach (var record in modifiedBatch)
                {
                    var id = GetDrawingIdentifier(record.Object);
                    if (freshById.TryGetValue(id.ID + ":" + id.ID2, out var fresh))
                    {
                        result.ObjectPreview.Add(MapDrawingObject(fresh, effective));
                    }
                    else
                    {
                        try { record.Object.Select(); } catch { }
                        result.ObjectPreview.Add(MapDrawingObject(record, effective));
                    }
                }
                ResolveModelGuids(result.ObjectPreview);
            }
        }
        catch (Exception ex)
        {
            result.Message = DrawingFailure(result, ex);
        }
        return result;
    }

    public DrawingWriteResult OperateDrawingMarks(
        DrawingObjectQuery query,
        string operation,
        bool apply,
        int? limit = null)
    {
        var op = (operation ?? "").Trim().ToLowerInvariant();
        var result = NewDrawingWriteResult(op + "_drawing_marks", apply);
        if (!DrawingSelectors.HasDrawingObjectScope(query))
        {
            result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
            result.Message = "Refusing an unscoped drawing-mark operation. Supply objectIds or useSelection=true.";
            return result;
        }
        try
        {
            var handler = GetDrawingHandler();
            var active = TryGetActiveDrawing(handler);
            if (active == null)
            {
                result.Message = "No active drawing.";
                return result;
            }
            var records = GetDrawingObjectRecords(
                    handler, active, query ?? new DrawingObjectQuery(),
                    limit ?? DrawingObjectBatchLimit)
                .Where(r => r.Object is TSD.MarkBase)
                .ToList();
            result.PlannedCount = records.Count;
            result.ObjectPreview.AddRange(records.Take(20)
                .Select(r => MapDrawingObject(r, query ?? new DrawingObjectQuery())));
            if (!apply) return result;

            var marks = records.Select(r => (TSD.MarkBase)r.Object).ToList();
            if (op == "merge")
            {
                if (marks.Count < 2)
                    throw new ArgumentException("Merge requires at least two compatible marks.");
                List<TSD.MarkBase> merged;
                if (!TSD.Operations.Operation.MergeMarks(marks, out merged))
                    throw new InvalidOperationException("Tekla rejected MergeMarks().");
                result.ModifiedCount = marks.Count;
                result.CreatedCount = merged?.Count ?? 0;
            }
            else if (op == "split")
            {
                if (marks.Count == 0)
                    throw new ArgumentException("No marks matched.");
                if (!TSD.Operations.Operation.SplitMarks(marks))
                    throw new InvalidOperationException("Tekla rejected SplitMarks().");
                result.ModifiedCount = marks.Count;
            }
            else
            {
                throw new ArgumentException("operation must be merge or split.");
            }
            CommitActiveDrawingChanges(
                active, "Tekla MCP: " + op + " drawing marks", result);
        }
        catch (Exception ex)
        {
            result.Message = DrawingFailure(result, ex);
        }
        return result;
    }

    private static DrawingObjectInfo PreviewDrawingObject(DrawingObjectSpec spec)
    {
        var isSheet = spec.ViewIndex == -1 && !spec.ViewId.HasValue;
        var space = string.IsNullOrWhiteSpace(spec.CoordinateSpace)
            ? (isSheet ? "sheet" : "view")
            : spec.CoordinateSpace!.Trim().ToLowerInvariant();
        return new DrawingObjectInfo
        {
            Index = -1,
            ViewIndex = spec.ViewIndex,
            ViewId = spec.ViewId ?? 0,
            ViewId2 = spec.ViewId2 ?? 0,
            ViewName = isSheet ? "(sheet)" : "",
            CoordinateSpace = space,
            Type = NormalizeDrawingObjectKind(spec.Kind),
            ModelGuid = spec.ModelGuid ?? "",
            Text = spec.Text ?? "",
            Points = (spec.Points ?? new List<Point3D>()).ToList(),
            Radius = spec.Radius,
            Bulge = spec.Bulge,
        };
    }

    private static string NormalizeDrawingObjectKind(string? kind)
    {
        switch ((kind ?? "").Trim().Replace("-", "_").ToLowerInvariant())
        {
            case "straight_dimension":
            case "dimension": return "StraightDimensionSet";
            case "angle_dimension": return "AngleDimension";
            case "radius_dimension": return "RadiusDimension";
            case "curved_radial": return "CurvedDimensionSetRadial";
            case "curved_orthogonal": return "CurvedDimensionSetOrthogonal";
            case "level_mark": return "LevelMark";
            case "detail_mark": return "DetailMark";
            case "section_mark": return "SectionMark";
            default:
                var text = (kind ?? "").Trim();
                return text.Length == 0
                    ? ""
                    : char.ToUpperInvariant(text[0]) + text.Substring(1).ToLowerInvariant();
        }
    }

    private static TSD.ViewBase ResolveTargetView(
        TSD.Drawing drawing,
        IReadOnlyList<TSD.View> views,
        DrawingObjectSpec spec)
    {
        if (spec.ViewIndex == -1 && !spec.ViewId.HasValue)
        {
            if (!string.Equals(spec.CoordinateSpace, "sheet", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException(
                    "The sheet target requires coordinateSpace=sheet (paper millimetres).");
            return drawing.GetSheet();
        }

        var view = ResolveView(views, spec.ViewIndex, spec.ViewId, spec.ViewId2);
        if (view == null) throw new ArgumentException("Target view not found.");
        if (string.Equals(spec.CoordinateSpace, "sheet", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("sheet coordinates require viewIndex=-1 (the drawing sheet).");
        return view;
    }

    /// <summary>The content of an existing mark ('id:id2'), cloned, for a new mark (issue #37).</summary>
    private static TSD.ContainerElement FindMarkContent(TSD.DrawingHandler handler, TSD.Drawing active, string objectId)
    {
        var parts = objectId.Trim().Split(':');
        if (!int.TryParse(parts[0], out var id) || (parts.Length > 1 && !int.TryParse(parts[1], out _)))
            throw new ArgumentException("copyContentFromMarkId must be 'id:id2'.");
        var id2 = parts.Length > 1 ? int.Parse(parts[1]) : 0;
        var query = new DrawingObjectQuery();
        query.ObjectIds.Add(new TeklaIdentifierInfo { Id = id, Id2 = id2 });
        var record = GetDrawingObjectRecords(handler, active, query, 1).FirstOrDefault();
        if (!(record?.Object is TSD.Mark source))
            throw new ArgumentException("No mark " + objectId + " in the active drawing to copy the content from.");
        return (TSD.ContainerElement)source.Attributes.Content.Clone();
    }

    /// <summary>Leader/base-line/along-line/point placing of a mark (issue #37), points in the spec's space.</summary>
    private static void ApplyMarkPlacing(TSD.Mark mark, TSD.ViewBase target, DrawingObjectSpec spec)
    {
        var placing = (spec.Placing ?? "").Trim().Replace("-", "_").ToLowerInvariant();
        if (placing.Length == 0 && spec.LeaderStart == null) return;
        var linePoints = new List<Point3D>();
        if (spec.LeaderStart != null) linePoints.Add(spec.LeaderStart);
        if (spec.LineEnd != null) linePoints.Add(spec.LineEnd);
        var transformed = TransformPoints(target,
            new DrawingObjectSpec { Points = linePoints, CoordinateSpace = spec.CoordinateSpace });
        switch (placing)
        {
            case "":
            case "leader_line":
                if (transformed.Count < 1) throw new ArgumentException("leader_line placing needs leaderStart.");
                mark.Placing = new TSD.LeaderLinePlacing(transformed[0]);
                break;
            case "base_line":
            case "along_line":
                if (transformed.Count < 2)
                    throw new ArgumentException(placing + " placing needs leaderStart and lineEnd (the line).");
                mark.Placing = placing == "base_line"
                    ? (TSD.PlacingBase)new TSD.BaseLinePlacing(transformed[0], transformed[1])
                    : new TSD.AlongLinePlacing(transformed[0], transformed[1]);
                break;
            case "point":
                mark.Placing = new TSD.PointPlacing();
                break;
            default:
                throw new ArgumentException("Mark placing must be leader_line, base_line, along_line or point.");
        }
    }

    private static void SetMarkText(TSD.Mark mark, string text) =>
        SetMarkContent(mark, DrawingMarkContent.Parse(text));

    private static void SetMarkContent(TSD.Mark mark, IReadOnlyList<MarkContentElementSpec> elements)
    {
        var attributes = mark.Attributes;
        var existingFont = FirstMarkFont(attributes.Content);
        attributes.Content.Clear();
        foreach (var item in elements ?? Array.Empty<MarkContentElementSpec>())
        {
            var kind = (item.Kind ?? "text").Trim().ToLowerInvariant();
            var font = CloneFontWithOverride(existingFont, item.FontName, item.FontHeight, null, null);
            switch (kind)
            {
                case "newline":
                    attributes.Content.Add(new TSD.NewLineElement());
                    break;
                case "symbol":
                    if (!string.IsNullOrWhiteSpace(item.SymbolFile))
                        attributes.Content.Add(new TSD.SymbolElement(
                            new TSD.SymbolInfo(item.SymbolFile!.Trim(), Math.Max(0, Math.Min(255, item.SymbolIndex ?? 0)))));
                    break;
                case "uda":
                    if (!string.IsNullOrWhiteSpace(item.Name))
                        attributes.Content.Add(font != null
                            ? new TSD.UserDefinedElement(item.Name!.Trim(), font)
                            : new TSD.UserDefinedElement(item.Name!.Trim()));
                    break;
                case "property":
                    if (!string.IsNullOrWhiteSpace(item.Name))
                    {
                        var propEl = TryBuildPropertyElement(item.Name!.Trim(), font);
                        attributes.Content.Add(propEl);
                    }
                    break;
                default:
                    var literal = item.Text ?? "";
                    if (literal.Length > 0)
                        attributes.Content.Add(font != null
                            ? new TSD.TextElement(literal, font)
                            : new TSD.TextElement(literal));
                    break;
            }
        }
        mark.Attributes = attributes;
    }

    private static TSD.FontAttributes? FirstMarkFont(TSD.ContainerElement? content)
    {
        if (content == null) return null;
        foreach (var element in content)
        {
            if (element is TSD.TextElement te && te.Font != null) return te.Font;
            if (element is TSD.PropertyElement pe && pe.Font != null) return pe.Font;
            if (element is TSD.UserDefinedElement ue && ue.Font != null) return ue.Font;
        }
        return null;
    }

    private static TSD.FontAttributes? CloneFontWithOverride(
        TSD.FontAttributes? basis,
        string? name,
        double? height,
        bool? bold,
        bool? italic)
    {
        if (basis == null && string.IsNullOrWhiteSpace(name) && !height.HasValue && !bold.HasValue && !italic.HasValue)
            return null;
        var font = basis != null ? (TSD.FontAttributes)basis.Clone() : new TSD.FontAttributes();
        if (!string.IsNullOrWhiteSpace(name)) font.Name = name!.Trim();
        if (height.HasValue && height.Value > 0) font.Height = height.Value;
        if (bold.HasValue) font.Bold = bold.Value;
        if (italic.HasValue) font.Italic = italic.Value;
        return font;
    }

    private static TSD.ElementBase TryBuildPropertyElement(string name, TSD.FontAttributes? font)
    {
        var method = typeof(TSD.PropertyElement.PropertyElementType.PartMarkPropertyElementTypes)
            .GetMethod(name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static, null, Type.EmptyTypes, null)
            ?? typeof(TSD.PropertyElement.PropertyElementType.BoltMarkPropertyElementTypes)
                .GetMethod(name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static, null, Type.EmptyTypes, null);
        if (method != null && method.Invoke(null, null) is TSD.PropertyElement.PropertyElementType propType)
        {
            var el = new TSD.PropertyElement(propType);
            if (font != null) el.Font = font;
            return el;
        }
        return font != null ? new TSD.UserDefinedElement(name, font) : new TSD.UserDefinedElement(name);
    }

    private static CreatedDrawingObject CreateOneDrawingObject(
        TSD.ViewBase target,
        DrawingObjectSpec spec,
        TSD.ContainerElement? copiedContent = null)
    {
        var points = TransformPoints(target, spec);
        var kind = (spec.Kind ?? "").Trim().Replace("-", "_").ToLowerInvariant();
        switch (kind)
        {
            case "text":
            {
                RequirePoints(points, 1, kind);
                var textAttrs = string.IsNullOrWhiteSpace(spec.AttributeFile)
                    ? new TSD.Text.TextAttributes()
                    : new TSD.Text.TextAttributes(spec.AttributeFile);
                var textPlacing = (spec.Placing ?? "").Trim().ToLowerInvariant();
                if (textPlacing == "fixed")
                    textAttrs.PlacingAttributes.IsFixed = true;
                else if (textPlacing == "free")
                    textAttrs.PlacingAttributes.IsFixed = false;
                switch ((spec.Alignment ?? "").Trim().ToLowerInvariant())
                {
                    case "left": textAttrs.Alignment = TSD.TextAlignment.Left; break;
                    case "center": textAttrs.Alignment = TSD.TextAlignment.Center; break;
                    case "right": textAttrs.Alignment = TSD.TextAlignment.Right; break;
                }
                var fontOverride = CloneFontWithOverride(
                    textAttrs.Font, spec.FontName, spec.FontHeight, spec.FontBold, spec.FontItalic);
                if (fontOverride != null) textAttrs.Font = fontOverride;
                return New(new TSD.Text(target, points[0], spec.Text ?? "", textAttrs));
            }
            case "line":
                RequirePoints(points, 2, kind);
                var line = new TSD.Line(
                    target, points[0], points[1],
                    string.IsNullOrWhiteSpace(spec.AttributeFile)
                        ? new TSD.Line.LineAttributes()
                        : new TSD.Line.LineAttributes(spec.AttributeFile));
                if (spec.Bulge.HasValue) line.Bulge = spec.Bulge.Value;
                return New(line);
            case "rectangle":
                RequirePoints(points, 1, kind);
                TSD.Rectangle rectangle;
                var rectangleAttributes = string.IsNullOrWhiteSpace(spec.AttributeFile)
                    ? new TSD.Rectangle.RectangleAttributes()
                    : new TSD.Rectangle.RectangleAttributes(spec.AttributeFile);
                if (points.Count >= 2)
                    rectangle = new TSD.Rectangle(target, points[0], points[1], rectangleAttributes);
                else if (spec.Width.HasValue && spec.Height.HasValue)
                    rectangle = new TSD.Rectangle(
                        target, points[0], spec.Width.Value, spec.Height.Value, rectangleAttributes);
                else
                    throw new ArgumentException("rectangle requires two points or width+height.");
                if (spec.AngleDegrees.HasValue) rectangle.Angle = spec.AngleDegrees.Value;
                return New(rectangle);
            case "circle":
                RequirePoints(points, 1, kind);
                if (!spec.Radius.HasValue || spec.Radius.Value <= 0)
                    throw new ArgumentException("circle requires radius > 0.");
                return New(new TSD.Circle(
                    target, points[0], spec.Radius.Value,
                    string.IsNullOrWhiteSpace(spec.AttributeFile)
                        ? new TSD.Circle.CircleAttributes()
                        : new TSD.Circle.CircleAttributes(spec.AttributeFile)));
            case "arc":
                RequirePoints(points, 2, kind);
                if (points.Count >= 3)
                {
                    if (!DimensionMath.TryResolveDrawingArc(
                            ToDto(points[0]), ToDto(points[1]), ToDto(points[2]),
                            spec.ArcPointsMode,
                            out var arcStart, out var arcEnd, out var arcCenter, out var isLargeArc, out var arcError))
                        throw new ArgumentException(arcError);
                    var through = DimensionMath.NormalizeArcPointsMode(spec.ArcPointsMode) == "through";
                    // Tekla 2026 renders the complementary sweep of the API's CCW arc.
                    // Reverse both the traversal and the segment choice at the editor boundary.
                    if (through && typeof(TSD.Arc).Assembly.GetName().Version.Major == 2026)
                    {
                        (arcStart, arcEnd) = (arcEnd, arcStart);
                        isLargeArc = !isLargeArc;
                    }
                    var arc = new TSD.Arc(
                        target, ToDrawingPoint(arcStart), ToDrawingPoint(arcEnd), ToDrawingPoint(arcCenter),
                        string.IsNullOrWhiteSpace(spec.AttributeFile)
                            ? new TSD.Arc.ArcAttributes()
                            : new TSD.Arc.ArcAttributes(spec.AttributeFile));
                    if (through)
                    {
                        var largeProp = arc.GetType().GetProperty("IsLargeArc");
                        if (largeProp != null && largeProp.CanWrite)
                            largeProp.SetValue(arc, isLargeArc, null);
                    }
                    return New(arc);
                }
                if (!spec.Radius.HasValue || spec.Radius.Value <= 0)
                    throw new ArgumentException("arc requires three points or two points + radius.");
                return New(new TSD.Arc(
                    target, points[0], points[1], spec.Radius.Value,
                    string.IsNullOrWhiteSpace(spec.AttributeFile)
                        ? new TSD.Arc.ArcAttributes()
                        : new TSD.Arc.ArcAttributes(spec.AttributeFile)));
            case "polyline":
                RequirePoints(points, 2, kind);
                var polyline = new TSD.Polyline(
                    target, ToPointList(points),
                    string.IsNullOrWhiteSpace(spec.AttributeFile)
                        ? new TSD.Polyline.PolylineAttributes()
                        : new TSD.Polyline.PolylineAttributes(spec.AttributeFile));
                if (spec.Bulge.HasValue) polyline.Bulge = spec.Bulge.Value;
                return New(polyline);
            case "polygon":
                RequirePoints(points, 3, kind);
                var polygon = new TSD.Polygon(
                    target, ToPointList(points),
                    string.IsNullOrWhiteSpace(spec.AttributeFile)
                        ? new TSD.Polygon.PolygonAttributes()
                        : new TSD.Polygon.PolygonAttributes(spec.AttributeFile));
                if (spec.Bulge.HasValue) polygon.Bulge = spec.Bulge.Value;
                return New(polygon);
            case "cloud":
                RequirePoints(points, 3, kind);
                var cloud = new TSD.Cloud(
                    target, ToPointList(points),
                    string.IsNullOrWhiteSpace(spec.AttributeFile)
                        ? new TSD.Cloud.CloudAttributes()
                        : new TSD.Cloud.CloudAttributes(spec.AttributeFile));
                if (spec.Bulge.HasValue) cloud.Bulge = spec.Bulge.Value;
                return New(cloud);
            case "straight_dimension":
            case "dimension":
                RequirePoints(points, 2, kind);
                var up = spec.UpDirection == null
                    ? new TSG.Vector(0, 1, 0)
                    : ToDrawingVector(spec.UpDirection);
                var straightHandler = new TSD.StraightDimensionSetHandler();
                // The tool contract is paper mm; CreateDimensionSet takes view units (issue #26).
                var straightDistance = DimensionMath.PaperToViewDistance(
                    spec.Distance ?? 10, ViewScale(target));
                TSD.StraightDimensionSet straight;
                var placing = (spec.Placing ?? "").Trim().ToLowerInvariant();
                if (string.IsNullOrWhiteSpace(spec.AttributeFile) && placing.Length == 0)
                {
                    straight = straightHandler.CreateDimensionSet(
                        target, ToPointList(points), up, straightDistance);
                }
                else
                {
                    var straightAttributes = string.IsNullOrWhiteSpace(spec.AttributeFile)
                        ? new TSD.StraightDimensionSet.StraightDimensionSetAttributes((TSD.ModelObject)null!)
                        : new TSD.StraightDimensionSet.StraightDimensionSetAttributes(null, spec.AttributeFile);
                    // Free placing moved lines away from nearby marks, so the offset was not kept
                    // (Tekla 2021, issue #26); Fixed keeps it.
                    if (placing == "fixed")
                        straightAttributes.Placing.Placing = TSD.DimensionSetBaseAttributes.Placings.Fixed;
                    else if (placing == "free")
                        straightAttributes.Placing.Placing = TSD.DimensionSetBaseAttributes.Placings.Free;
                    straight = straightHandler.CreateDimensionSet(
                        target, ToPointList(points), up, straightDistance, straightAttributes);
                }
                if (straight == null) throw new InvalidOperationException("CreateDimensionSet returned null.");
                return New(straight, true);
            case "angle_dimension":
                RequirePoints(points, 3, kind);
                return New(new TSD.AngleDimension(
                    target, points[0], points[1], points[2], spec.Distance ?? 10,
                    string.IsNullOrWhiteSpace(spec.AttributeFile)
                        ? new TSD.AngleDimensionAttributes()
                        : new TSD.AngleDimensionAttributes(spec.AttributeFile)));
            case "radius_dimension":
                RequirePoints(points, 3, kind);
                // Tekla draws the arc clockwise from point 1 to point 3 (issue #27).
                // TODO(windows): Distance units of RadiusDimension are undocumented; passed as is.
                var radiusWarning = OrderRadiusPoints(points);
                var radius = New(new TSD.RadiusDimension(
                    target, points[0], points[1], points[2], spec.Distance ?? 10,
                    string.IsNullOrWhiteSpace(spec.AttributeFile)
                        ? new TSD.RadiusDimensionAttributes()
                        : new TSD.RadiusDimensionAttributes(spec.AttributeFile)));
                radius.Warning = radiusWarning;
                return radius;
            case "curved_radial":
            case "curved_orthogonal":
                RequirePoints(points, 4, kind);
                var arcPoints = points.Take(3).ToList();
                var dimensionPoints = ToPointList(points.Skip(3));
                var curvedHandler = new TSD.CurvedDimensionSetHandler();
                TSD.DrawingObject? curved;
                if (kind == "curved_radial")
                    curved = string.IsNullOrWhiteSpace(spec.AttributeFile)
                        ? curvedHandler.CreateCurvedDimensionSetRadial(
                            target, arcPoints[0], arcPoints[1], arcPoints[2],
                            dimensionPoints, spec.Distance ?? 10)
                        : curvedHandler.CreateCurvedDimensionSetRadial(
                            target, arcPoints[0], arcPoints[1], arcPoints[2],
                            dimensionPoints, spec.Distance ?? 10,
                            new TSD.CurvedDimensionSetRadial.CurvedDimensionSetRadialAttributes(
                                spec.AttributeFile));
                else
                    curved = string.IsNullOrWhiteSpace(spec.AttributeFile)
                        ? curvedHandler.CreateCurvedDimensionSetOrthogonal(
                            target, arcPoints[0], arcPoints[1], arcPoints[2],
                            dimensionPoints, spec.Distance ?? 10)
                        : curvedHandler.CreateCurvedDimensionSetOrthogonal(
                            target, arcPoints[0], arcPoints[1], arcPoints[2],
                            dimensionPoints, spec.Distance ?? 10,
                            new TSD.CurvedDimensionSetOrthogonal.CurvedDimensionSetOrthogonalAttributes(
                                spec.AttributeFile));
                if (curved == null) throw new InvalidOperationException("Curved dimension creation returned null.");
                return New(curved, true);
            case "mark":
                if (!(target is TSD.View markView))
                    throw new ArgumentException("mark requires a real drawing view, not the sheet.");
                var modelObject = ResolveDrawingModelObject(markView, spec.ModelGuid);
                var mark = new TSD.Mark(modelObject);
                if (!string.IsNullOrWhiteSpace(spec.AttributeFile))
                    mark.Attributes = new TSD.Mark.MarkAttributes(modelObject, spec.AttributeFile);
                ApplyMarkPlacing(mark, markView, spec);
                if (points.Count > 0) mark.InsertionPoint = points[0];
                if (copiedContent != null)
                {
                    var markAttributes = mark.Attributes;
                    markAttributes.Content = copiedContent;
                    mark.Attributes = markAttributes;
                }
                if (spec.ContentElements != null && spec.ContentElements.Count > 0)
                    SetMarkContent(mark, spec.ContentElements);
                else if (!string.IsNullOrWhiteSpace(spec.ContentText))
                    SetMarkText(mark, spec.ContentText!);
                return New(mark);
            case "detail_mark":
            {
                // A callout without a view (issue #36): circle + label referencing another sheet.
                if (!(target is TSD.View detailView))
                    throw new ArgumentException("detail_mark requires a real drawing view, not the sheet.");
                RequirePoints(points, 2, kind);
                TSG.Point boundary, label;
                if (points.Count >= 3)
                {
                    boundary = points[1];
                    label = points[2];
                }
                else if (spec.Radius.HasValue && spec.Radius.Value > 0)
                {
                    boundary = new TSG.Point(points[0].X + spec.Radius.Value, points[0].Y, points[0].Z);
                    label = points[1];
                }
                else
                    throw new ArgumentException(
                        "detail_mark needs center, boundary and label points, or center and label plus radius.");
                var detailAttributes = string.IsNullOrWhiteSpace(spec.AttributeFile)
                    ? new TSD.DetailMark.DetailMarkAttributes()
                    : new TSD.DetailMark.DetailMarkAttributes(spec.AttributeFile);
                if (!string.IsNullOrWhiteSpace(spec.Text)) detailAttributes.MarkName = spec.Text;
                return New(new TSD.DetailMark(detailView, points[0], boundary, label, detailAttributes));
            }
            case "section_mark":
            {
                if (!(target is TSD.View sectionView))
                    throw new ArgumentException("section_mark requires a real drawing view, not the sheet.");
                RequirePoints(points, 2, kind);
                var sectionAttributes = string.IsNullOrWhiteSpace(spec.AttributeFile)
                    ? new TSD.SectionMarkBase.SectionMarkAttributes()
                    : new TSD.SectionMarkBase.SectionMarkAttributes(spec.AttributeFile);
                if (!string.IsNullOrWhiteSpace(spec.Text)) sectionAttributes.MarkName = spec.Text;
                return New(new TSD.SectionMark(sectionView, points[0], points[1], sectionAttributes));
            }
            case "level_mark":
                RequirePoints(points, 2, kind);
                var levelMark = new TSD.LevelMark(
                    target, points[0], points[1],
                    string.IsNullOrWhiteSpace(spec.AttributeFile)
                        ? new TSD.LevelMark.LevelMarkAttributes()
                        : new TSD.LevelMark.LevelMarkAttributes(spec.AttributeFile));
                if (!string.IsNullOrWhiteSpace(spec.SubType) &&
                    Enum.TryParse(spec.SubType, true, out TSD.LevelMark.LevelMarkType levelType))
                    levelMark.SubType = levelType;
                return New(levelMark);
            case "symbol":
                RequirePoints(points, 1, kind);
                var symbolInfo = string.IsNullOrWhiteSpace(spec.SymbolFile)
                    ? TSD.SymbolInfo.Default
                    : new TSD.SymbolInfo(spec.SymbolFile, spec.SymbolIndex ?? 0);
                return New(new TSD.Symbol(
                    target, points[0], symbolInfo,
                    string.IsNullOrWhiteSpace(spec.AttributeFile)
                        ? new TSD.Symbol.SymbolAttributes()
                        : new TSD.Symbol.SymbolAttributes(spec.AttributeFile)));
            default:
                throw new ArgumentException(
                    "Unknown kind. Use text, line, rectangle, circle, arc, polyline, polygon, cloud, " +
                    "straight_dimension, angle_dimension, radius_dimension, curved_radial, " +
                    "curved_orthogonal, mark, level_mark, detail_mark, section_mark or symbol.");
        }
    }

    private static CreatedDrawingObject New(TSD.DrawingObject obj, bool alreadyInserted = false) =>
        new CreatedDrawingObject { Object = obj, AlreadyInserted = alreadyInserted };

    /// <summary>The scale of a placed view (1:Scale); the sheet and unknown views count as 1.</summary>
    private static double ViewScale(TSD.ViewBase target)
    {
        if (!(target is TSD.View view)) return 1.0;
        try { return view.Attributes.Scale; }
        catch { return 1.0; }
    }

    /// <summary>
    /// Reorders the three view-space arc points in place (<see cref="DimensionMath.OrderArcClockwise"/>)
    /// and says so; refuses points that do not span an arc.
    /// </summary>
    private static string? OrderRadiusPoints(List<TSG.Point> points)
    {
        var ordered = DimensionMath.OrderArcClockwise(
            ToPoint3D(points[0]), ToPoint3D(points[1]), ToPoint3D(points[2]), out var reversed);
        if (ordered == null)
            throw new ArgumentException(
                "radius_dimension needs three distinct points on an arc, not on a straight line.");
        if (!reversed) return null;
        var first = points[0];
        points[0] = points[2];
        points[2] = first;
        return "radius_dimension: points 1 and 3 were swapped so that Tekla's clockwise arc " +
               "from point 1 to point 3 passes through point 2.";
    }

    /// <summary>
    /// The preview of a radius dimension given in view/sheet coordinates says what apply will do:
    /// swap points 1 and 3 or refuse collinear points (the preview used to plan both silently).
    /// Model-space points are checked at apply, after the view transform.
    /// </summary>
    private static void PreviewRadiusOrder(DrawingObjectSpec spec, DrawingObjectInfo preview, DrawingWriteResult result)
    {
        if (NormalizeDrawingObjectKind(spec.Kind) != "RadiusDimension" || preview.Points.Count != 3) return;
        if ((spec.CoordinateSpace ?? "view").Trim().Equals("model", StringComparison.OrdinalIgnoreCase)) return;
        var ordered = DimensionMath.OrderArcClockwise(preview.Points[0], preview.Points[1], preview.Points[2], out var reversed);
        if (ordered == null)
        {
            result.Errors.Add("radius_dimension needs three distinct points on an arc, not on a straight line.");
            return;
        }
        if (!reversed) return;
        preview.Points = ordered.ToList();
        result.Warnings.Add("radius_dimension: points 1 and 3 will be swapped so that Tekla's clockwise arc " +
                            "from point 1 to point 3 passes through point 2.");
    }

    /// <summary>
    /// Preview-time check/resolution for 3-point drawing arcs (issue #49 F13): validates
    /// start/end/center equidistance or resolves the circumcenter in pointsMode='through'.
    /// </summary>
    private static void PreviewArcPoints(DrawingObjectSpec spec, DrawingObjectInfo preview, DrawingWriteResult result)
    {
        if (NormalizeDrawingObjectKind(spec.Kind) != "Arc" || preview.Points.Count < 3) return;
        if ((spec.CoordinateSpace ?? "view").Trim().Equals("model", StringComparison.OrdinalIgnoreCase)) return;
        if (!DimensionMath.TryResolveDrawingArc(
                preview.Points[0], preview.Points[1], preview.Points[2],
                spec.ArcPointsMode,
                out var arcStart, out var arcEnd, out var arcCenter, out _, out var error))
        {
            result.Errors.Add(error ?? "Invalid arc points.");
            return;
        }
        if (string.Equals(DimensionMath.NormalizeArcPointsMode(spec.ArcPointsMode), "through", StringComparison.Ordinal))
        {
            preview.Points = new List<Point3D> { arcStart, arcEnd, arcCenter };
            preview.Radius = Math.Round(
                Math.Sqrt(
                    (arcStart.X - arcCenter.X) * (arcStart.X - arcCenter.X) +
                    (arcStart.Y - arcCenter.Y) * (arcStart.Y - arcCenter.Y)),
                3);
        }
    }

    private static List<TSG.Point> TransformPoints(TSD.ViewBase target, DrawingObjectSpec spec)
    {
        var result = (spec.Points ?? new List<Point3D>()).Select(ToDrawingPoint).ToList();
        var space = (spec.CoordinateSpace ?? "view").Trim().ToLowerInvariant();
        if (space == "view" || space == "sheet") return result;
        if (space != "model")
            throw new ArgumentException("coordinateSpace must be view, model or sheet.");
        if (!(target is TSD.View view))
            throw new ArgumentException("model coordinates require a real drawing view.");

        var model = GetConnectedModel();
        var workPlaneHandler = model.GetWorkPlaneHandler();
        var previous = workPlaneHandler.GetCurrentTransformationPlane();
        try
        {
            if (!workPlaneHandler.SetCurrentTransformationPlane(new TSM.TransformationPlane()))
                throw new InvalidOperationException(
                    "Could not switch to the global work plane for coordinate conversion.");
            var toView = GlobalToViewMatrix(view);
            return result.Select(toView.Transform).ToList();
        }
        finally
        {
            workPlaneHandler.SetCurrentTransformationPlane(previous);
        }
    }

    /// <summary>
    /// Global model → view display coordinates. The ONE transform behind coordinateSpace=model
    /// here and behind the view projection of tekla_get_part_curve_geometry, so points read by
    /// the latter in view space equal what the former produces from model points. Callers run
    /// it with the global work plane active.
    /// </summary>
    private static TSG.Matrix GlobalToViewMatrix(TSD.View view)
    {
        var global = new TSG.CoordinateSystem(
            new TSG.Point(0, 0, 0),
            new TSG.Vector(1, 0, 0),
            new TSG.Vector(0, 1, 0));
        return TSG.MatrixFactory.ByCoordinateSystems(global, view.DisplayCoordinateSystem);
    }

    private static void RequirePoints(IReadOnlyCollection<TSG.Point> points, int count, string kind)
    {
        if (points.Count < count)
            throw new ArgumentException(kind + " requires at least " + count + " point(s).");
    }

    private static TSD.PointList ToPointList(IEnumerable<TSG.Point> points)
    {
        var result = new TSD.PointList();
        foreach (var point in points) result.Add(point);
        return result;
    }

    private static TSD.ModelObject ResolveDrawingModelObject(TSD.View view, string modelGuid)
    {
        if (!Guid.TryParse(modelGuid, out var guid))
            throw new ArgumentException("mark requires a valid modelGuid.");
        var enumerator = view.GetModelObjects(new TS.Identifier(guid));
        while (SafeMoveNext(enumerator))
            if (enumerator.Current is TSD.ModelObject modelObject)
                return modelObject;
        throw new InvalidOperationException("The model object is not represented in the target view.");
    }

    private static void ApplyDrawingObjectModification(
        TSD.DrawingObject obj,
        DrawingObjectModification modification)
    {
        if (modification.Text != null)
        {
            if (!(obj is TSD.Text text))
                throw new InvalidOperationException("text can only be changed on Text objects.");
            text.TextString = modification.Text;
        }

        if (modification.MoveBy != null)
        {
            if (!(obj is TSD.IMovableRelative movable))
                throw new InvalidOperationException(obj.GetType().Name + " does not support relative movement.");
            if (!movable.MoveObjectRelative(ToDrawingVector(modification.MoveBy)))
                throw new InvalidOperationException("Tekla rejected MoveObjectRelative().");
        }

        if (!string.IsNullOrWhiteSpace(modification.Visibility))
        {
            if (!(obj is TSD.IHideable hideable))
                throw new InvalidOperationException(obj.GetType().Name + " does not support visibility.");
            switch (modification.Visibility!.Trim().Replace("-", "_").ToLowerInvariant())
            {
                case "drawing": hideable.Hideable.HideFromDrawing(); break;
                case "view": hideable.Hideable.HideFromDrawingView(); break;
                case "show_drawing": hideable.Hideable.ShowInDrawing(); break;
                case "show_view": hideable.Hideable.ShowInDrawingView(); break;
                default:
                    throw new ArgumentException(
                        "visibility must be drawing, view, show_drawing or show_view.");
            }
        }

        if (modification.MarkName != null)
        {
            if (obj is TSD.SectionMarkBase sectionMark)
            {
                var attrs = sectionMark.Attributes;
                attrs.MarkName = modification.MarkName;
                sectionMark.Attributes = attrs;
            }
            else if (obj is TSD.DetailMark detailMark)
            {
                var attrs = detailMark.Attributes;
                attrs.MarkName = modification.MarkName;
                detailMark.Attributes = attrs;
            }
            else
            {
                throw new InvalidOperationException("markName can only be changed on SectionMark or DetailMark objects.");
            }
        }

        if (modification.InsertionPoint != null || modification.LeaderStart != null ||
            modification.ContentText != null ||
            (modification.ContentElements != null && modification.ContentElements.Count > 0))
        {
            if (!(obj is TSD.Mark mark))
                throw new InvalidOperationException(
                    "insertionPoint, leaderStart, contentText and contentElements can only be changed on Mark objects.");
            if (modification.LeaderStart != null)
                mark.Placing = new TSD.LeaderLinePlacing(ToDrawingPoint(modification.LeaderStart));
            if (modification.InsertionPoint != null) mark.InsertionPoint = ToDrawingPoint(modification.InsertionPoint);
            if (modification.ContentElements != null && modification.ContentElements.Count > 0)
                SetMarkContent(mark, modification.ContentElements);
            else if (modification.ContentText != null)
                SetMarkText(mark, modification.ContentText);
        }

        if (!string.IsNullOrWhiteSpace(modification.AttributeFile))
        {
            var file = modification.AttributeFile!;
            if (obj is TSD.Mark markToLoad)
            {
                var loaded = false;
                try
                {
                    var markAttrs = markToLoad.Attributes;
                    loaded = markAttrs.LoadAttributes(file);
                    if (loaded) markToLoad.Attributes = markAttrs;
                }
                catch
                {
                    loaded = false;
                }
                if (!loaded)
                {
                    // Issue #60 A4: GA drawing marks often require MarkAttributes(relatedModelObject, file).
                    TSD.ModelObject? related = null;
                    try
                    {
                        var relEn = markToLoad.GetRelatedObjects(new[] { typeof(TSD.ModelObject) });
                        if (SafeMoveNext(relEn)) related = relEn.Current as TSD.ModelObject;
                    }
                    catch { }
                    if (related == null)
                        throw new InvalidOperationException("Could not load attributes file '" + file + "'.");
                    var rebuilt = new TSD.Mark.MarkAttributes(related, file);
                    if (rebuilt.Content == null || rebuilt.Content.Count == 0)
                        throw new InvalidOperationException(
                            "Could not load attributes file '" + file + "' (MarkAttributes returned empty content; refusing to wipe the mark).");
                    markToLoad.Attributes = rebuilt;
                }
            }
            else
            {
                var attributes = obj.Attributes;
                if (!attributes.LoadAttributes(file))
                    throw new InvalidOperationException(
                        "Could not load attributes file '" + file + "'.");
                obj.Attributes = attributes;
            }
        }

        if (!string.IsNullOrWhiteSpace(modification.FontName) ||
            modification.FontHeight.HasValue ||
            modification.FontBold.HasValue ||
            modification.FontItalic.HasValue)
        {
            ApplyFontOverride(obj, modification);
        }
    }

    private static void ApplyFontOverride(TSD.DrawingObject obj, DrawingObjectModification mod)
    {
        switch (obj)
        {
            case TSD.Text text:
            {
                var attrs = text.Attributes;
                attrs.Font = CloneFontWithOverride(attrs.Font, mod.FontName, mod.FontHeight, mod.FontBold, mod.FontItalic)!;
                text.Attributes = attrs;
                break;
            }
            case TSD.LevelMark level:
            {
                var attrs = level.Attributes;
                attrs.Font = CloneFontWithOverride(attrs.Font, mod.FontName, mod.FontHeight, mod.FontBold, mod.FontItalic)!;
                level.Attributes = attrs;
                break;
            }
            case TSD.DimensionSetBase dim:
            {
                var attrs = dim.Attributes;
                attrs.Text.Font = CloneFontWithOverride(attrs.Text.Font, mod.FontName, mod.FontHeight, mod.FontBold, mod.FontItalic)!;
                dim.Attributes = attrs;
                break;
            }
            case TSD.Grid grid:
            {
                var attrs = grid.Attributes;
                attrs.Font = CloneFontWithOverride(attrs.Font, mod.FontName, mod.FontHeight, mod.FontBold, mod.FontItalic)!;
                grid.Attributes = attrs;
                break;
            }
            case TSD.Mark mark:
            {
                var attrs = mark.Attributes;
                ApplyFontToContainer(attrs.Content, mod);
                mark.Attributes = attrs;
                break;
            }
            case TSD.SectionMarkBase section:
            {
                var attrs = section.Attributes;
                var tags = attrs.TagsAttributes;
                ApplyFontToContainer(tags?.TagA1?.TagContent, mod);
                ApplyFontToContainer(tags?.TagA2?.TagContent, mod);
                ApplyFontToContainer(tags?.TagA3?.TagContent, mod);
                ApplyFontToContainer(tags?.TagA4?.TagContent, mod);
                ApplyFontToContainer(tags?.TagA5?.TagContent, mod);
                section.Attributes = attrs;
                break;
            }
            case TSD.DetailMark detail:
            {
                var attrs = detail.Attributes;
                var tags = attrs.TagsAttributes;
                ApplyFontToContainer(tags?.TagA1?.TagContent, mod);
                ApplyFontToContainer(tags?.TagA2?.TagContent, mod);
                ApplyFontToContainer(tags?.TagA3?.TagContent, mod);
                ApplyFontToContainer(tags?.TagA4?.TagContent, mod);
                ApplyFontToContainer(tags?.TagA5?.TagContent, mod);
                detail.Attributes = attrs;
                break;
            }
            default:
                throw new InvalidOperationException(
                    "Font override is not supported on " + obj.GetType().Name + ".");
        }
    }

    private static void ApplyFontToContainer(TSD.ContainerElement? content, DrawingObjectModification mod)
    {
        if (content == null) return;
        foreach (var element in content)
        {
            if (element is TSD.TextElement te)
                te.Font = CloneFontWithOverride(te.Font, mod.FontName, mod.FontHeight, mod.FontBold, mod.FontItalic)!;
            else if (element is TSD.PropertyElement pe)
                pe.Font = CloneFontWithOverride(pe.Font, mod.FontName, mod.FontHeight, mod.FontBold, mod.FontItalic)!;
            else if (element is TSD.UserDefinedElement ue)
                ue.Font = CloneFontWithOverride(ue.Font, mod.FontName, mod.FontHeight, mod.FontBold, mod.FontItalic)!;
        }
    }
}
