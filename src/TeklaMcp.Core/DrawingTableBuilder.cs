using System;
using System.Collections.Generic;
using System.Linq;
using TeklaMcp.Core.Models;

namespace TeklaMcp.Core;

/// <summary>
/// Pure builder that expands a <see cref="DrawingTableSpec"/> into grid <c>line</c> specs and
/// fixed-placing anchored <c>text</c> specs suitable for <see cref="ITeklaModelService.CreateDrawingObjects"/>.
/// </summary>
public static class DrawingTableBuilder
{
    public const int MaxObjects = 500;

    /// <summary>Validate <paramref name="spec"/> and emit drawing object specs, or return an error message.</summary>
    public static bool TryBuild(
        DrawingTableSpec spec,
        out List<DrawingObjectSpec> objects,
        out string? error)
    {
        objects = new List<DrawingObjectSpec>();
        error = null;

        if (spec == null)
        {
            error = "Table spec is required.";
            return false;
        }
        if (spec.ColWidths == null || spec.ColWidths.Count == 0)
        {
            error = "colWidths must contain at least one positive column width.";
            return false;
        }
        if (spec.ColWidths.Any(w => w <= 0 || double.IsNaN(w) || double.IsInfinity(w)))
        {
            error = "Every column width must be a finite number > 0.";
            return false;
        }

        var hasHeaders = spec.Headers != null && spec.Headers.Count > 0;
        var rowCount = (hasHeaders ? 1 : 0) + (spec.Rows?.Count ?? 0);
        if (rowCount == 0)
        {
            error = "Provide headers and/or at least one data row.";
            return false;
        }

        var heights = ResolveRowHeights(spec, hasHeaders, rowCount, out error);
        if (error != null) return false;

        var totalWidth = spec.ColWidths.Sum();
        var totalHeight = heights.Sum();
        var colCount = spec.ColWidths.Count;

        // Horizontal borders: top of row 0..bottom of last row.
        var y = spec.Origin.Y;
        for (var r = 0; r <= rowCount; r++)
        {
            objects.Add(MakeLine(spec, spec.Origin.X, y, spec.Origin.X + totalWidth, y));
            if (r < rowCount) y -= heights[r];
        }

        // Vertical borders: left of col 0..right of last col.
        var x = spec.Origin.X;
        for (var c = 0; c <= colCount; c++)
        {
            objects.Add(MakeLine(spec, x, spec.Origin.Y, x, spec.Origin.Y - totalHeight));
            if (c < colCount) x += spec.ColWidths[c];
        }

        // Cell texts.
        var rowTop = spec.Origin.Y;
        var dataRowIndex = 0;
        for (var r = 0; r < rowCount; r++)
        {
            var isHeader = hasHeaders && r == 0;
            var h = heights[r];
            var midY = rowTop - 0.5 * h;
            var values = isHeader ? spec.Headers! : (spec.Rows![dataRowIndex++] ?? new List<string>());

            var colLeft = spec.Origin.X;
            for (var c = 0; c < colCount; c++)
            {
                var w = spec.ColWidths[c];
                var text = c < values.Count ? (values[c] ?? "") : "";
                if (text.Length > 0)
                {
                    var align = ResolveAlignment(spec.Alignments, c, isHeader);
                    var padding = Math.Max(0, Math.Min(spec.PaddingMm, 0.45 * w));
                    double tx;
                    string anchor;
                    switch (align)
                    {
                        case "right":
                            tx = colLeft + w - padding;
                            anchor = "middle_right";
                            break;
                        case "center":
                            tx = colLeft + 0.5 * w;
                            anchor = "center";
                            break;
                        default:
                            tx = colLeft + padding;
                            anchor = "middle_left";
                            break;
                    }

                    objects.Add(new DrawingObjectSpec
                    {
                        Kind = "text",
                        ViewId = spec.ViewId,
                        ViewId2 = spec.ViewId2,
                        ViewIndex = spec.ViewIndex,
                        CoordinateSpace = spec.CoordinateSpace,
                        Points = new List<Point3D> { new Point3D(tx, midY, spec.Origin.Z) },
                        Text = text,
                        Placing = "fixed",
                        Anchor = anchor,
                        Alignment = align,
                        FontName = string.IsNullOrWhiteSpace(spec.FontName) ? null : spec.FontName,
                        FontHeight = spec.FontHeight,
                        FontBold = isHeader && spec.HeaderFontBold ? (bool?)true : null,
                        AttributeFile = spec.TextAttributeFile ?? "",
                    });
                }
                colLeft += w;
            }
            rowTop -= h;
        }

        if (objects.Count > MaxObjects)
        {
            error = $"Table requires {objects.Count} drawing objects (limit {MaxObjects}). Split it into smaller tables.";
            objects.Clear();
            return false;
        }

        return true;
    }

    private static List<double> ResolveRowHeights(
        DrawingTableSpec spec, bool hasHeaders, int rowCount, out string? error)
    {
        error = null;
        var heights = new List<double>(rowCount);
        if (spec.RowHeights != null && spec.RowHeights.Count > 0)
        {
            if (spec.RowHeights.Count != rowCount)
            {
                error = $"rowHeights has {spec.RowHeights.Count} entries, expected {rowCount}.";
                return heights;
            }
            foreach (var h in spec.RowHeights)
            {
                if (h <= 0 || double.IsNaN(h) || double.IsInfinity(h))
                {
                    error = "Every row height must be a finite number > 0.";
                    return heights;
                }
                heights.Add(h);
            }
            return heights;
        }

        if (spec.DefaultRowHeight <= 0 || (hasHeaders && spec.HeaderHeight <= 0))
        {
            error = "defaultRowHeight and headerHeight must be > 0.";
            return heights;
        }
        for (var r = 0; r < rowCount; r++)
            heights.Add(hasHeaders && r == 0 ? spec.HeaderHeight : spec.DefaultRowHeight);
        return heights;
    }

    private static string ResolveAlignment(List<string>? alignments, int colIndex, bool isHeader)
    {
        if (isHeader && (alignments == null || colIndex >= alignments.Count || string.IsNullOrWhiteSpace(alignments[colIndex])))
            return "center";
        if (alignments == null || colIndex >= alignments.Count) return "left";
        var raw = (alignments[colIndex] ?? "").Trim().ToLowerInvariant();
        return raw == "center" || raw == "right" ? raw : "left";
    }

    private static DrawingObjectSpec MakeLine(DrawingTableSpec spec, double x1, double y1, double x2, double y2) =>
        new DrawingObjectSpec
        {
            Kind = "line",
            ViewId = spec.ViewId,
            ViewId2 = spec.ViewId2,
            ViewIndex = spec.ViewIndex,
            CoordinateSpace = spec.CoordinateSpace,
            Points = new List<Point3D>
            {
                new Point3D(x1, y1, spec.Origin.Z),
                new Point3D(x2, y2, spec.Origin.Z),
            },
            AttributeFile = spec.LineAttributeFile ?? "",
        };
}
