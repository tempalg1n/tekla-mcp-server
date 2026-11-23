using System;
using System.Collections.Generic;
using TeklaMcp.Core.Models;

namespace TeklaMcp.Core.Geometry;

/// <summary>
/// Conventions the drawing-dimension tools apply before handing points and distances to Tekla
/// (issues #26, #27). Both backends use them, so a mock preview shows what the live call will
/// send.
/// </summary>
public static class DimensionMath
{
    /// <summary>
    /// The tools take dimension-line distances in paper millimetres. Tekla's
    /// <c>StraightDimensionSetHandler.CreateDimensionSet</c> takes view units instead (model mm in a
    /// view) — verified live on Tekla 2021 (issue #26: distance 8 at 1:50 put the line 0.16 mm off
    /// the parts, 400 gave the intended 8 mm), although the Open API documents
    /// <c>StraightDimensionSet.Distance</c> as paper mm. The sheet has no scale (1).
    /// </summary>
    public static double PaperToViewDistance(double paperMm, double viewScale) =>
        paperMm * (viewScale > 0 ? viewScale : 1.0);

    /// <summary>
    /// Orders three arc points so that the CLOCKWISE path from the first to the third, in the
    /// view's XY plane, passes through the second — the way Tekla's <c>RadiusDimension</c> draws
    /// its arc whatever the second point (verified live on Tekla 2021, issue #27: a
    /// counter-clockwise arc passed start → mid → end got the complementary, near-full circle).
    /// Input: start, any point on the arc strictly between, end — in either direction.
    /// Returns the points unchanged when they already run clockwise, reversed when they run
    /// counter-clockwise, and null when they are coincident or collinear (no arc).
    /// </summary>
    public static IReadOnlyList<Point3D>? OrderArcClockwise(
        Point3D first, Point3D between, Point3D last, out bool reversed)
    {
        reversed = false;
        if (first == null || between == null || last == null) return null;
        var abX = between.X - first.X;
        var abY = between.Y - first.Y;
        var acX = last.X - first.X;
        var acY = last.Y - first.Y;
        var bcX = last.X - between.X;
        var bcY = last.Y - between.Y;
        var ab = Math.Sqrt(abX * abX + abY * abY);
        var ac = Math.Sqrt(acX * acX + acY * acY);
        var bc = Math.Sqrt(bcX * bcX + bcY * bcY);
        if (ab <= CurveMath.Tolerance || ac <= CurveMath.Tolerance || bc <= CurveMath.Tolerance)
            return null;

        // z of (b − a) × (c − a): positive = a → b → c turns counter-clockwise.
        var cross = abX * acY - abY * acX;
        // Height of b over the chord a–c, relative to the tolerance: below it the three points
        // are a straight line as far as a drawing is concerned.
        if (Math.Abs(cross) / ac <= CurveMath.Tolerance) return null;

        if (cross < 0) return new[] { first, between, last };
        reversed = true;
        return new[] { last, between, first };
    }

    /// <summary>
    /// Normalize the 3-point convention for <c>tekla_create_drawing_arc</c> (issue #49 F13):
    /// <c>start_end_center</c> (default, matching Tekla's <c>Drawing.Arc(view, start, end, center)</c>)
    /// or <c>through</c> (three points ON the arc: start, mid, end). Returns null for unknown values.
    /// </summary>
    public static string? NormalizeArcPointsMode(string? mode)
    {
        var raw = (mode ?? "").Trim().Replace('-', '_').ToLowerInvariant();
        switch (raw)
        {
            case "":
            case "start_end_center":
            case "center": return "start_end_center";
            case "through":
            case "on_arc":
            case "three_points":
            case "start_mid_end": return "through";
            default: return null;
        }
    }

    /// <summary>
    /// Validate or convert three drawing-arc points into Tekla's <c>(start, end, center)</c>
    /// constructor arguments (XY plane; Z preserved from <paramref name="p0"/>).
    /// In <c>start_end_center</c> mode, verifies that <paramref name="p0"/> and <paramref name="p1"/>
    /// are equidistant from <paramref name="p2"/> (refusing bad inputs BEFORE Tekla throws
    /// <c>Start and end points must be equidistant from center</c>, and hinting at
    /// <c>pointsMode='through'</c>). In <c>through</c> mode, computes the circumcenter of the
    /// three on-arc points and orders <c>start</c>/<c>end</c> counter-clockwise through <paramref name="p1"/>.
    /// </summary>
    public static bool TryResolveDrawingArc(
        Point3D p0,
        Point3D p1,
        Point3D p2,
        string? pointsMode,
        out Point3D start,
        out Point3D end,
        out Point3D center,
        out bool isLargeArc,
        out string? error)
    {
        start = p0;
        end = p1;
        center = p2;
        isLargeArc = false;
        error = null;

        var mode = NormalizeArcPointsMode(pointsMode);
        if (mode == null)
        {
            error = "pointsMode must be 'start_end_center' (default) or 'through'.";
            return false;
        }

        if (p0 == null || p1 == null || p2 == null)
        {
            error = "arc requires three non-null points.";
            return false;
        }

        if (mode == "through")
        {
            var ax = p0.X; var ay = p0.Y;
            var bx = p1.X; var by = p1.Y;
            var cx = p2.X; var cy = p2.Y;
            var d = 2.0 * (ax * (by - cy) + bx * (cy - ay) + cx * (ay - by));
            var chordAC = Math.Sqrt((cx - ax) * (cx - ax) + (cy - ay) * (cy - ay));
            if (chordAC <= CurveMath.Tolerance || Math.Abs(d) <= 1e-6 * Math.Max(1.0, chordAC))
            {
                error = "arc in pointsMode='through' requires three distinct non-collinear points.";
                return false;
            }

            var a2 = ax * ax + ay * ay;
            var b2 = bx * bx + by * by;
            var c2 = cx * cx + cy * cy;
            var ux = (a2 * (by - cy) + b2 * (cy - ay) + c2 * (ay - by)) / d;
            var uy = (a2 * (cx - bx) + b2 * (ax - cx) + c2 * (bx - ax)) / d;
            center = new Point3D(ux, uy, p0.Z);

            // Order start -> end counter-clockwise so the CCW sweep passes through p1.
            var cross = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
            if (cross < 0)
            {
                start = p2;
                end = p0;
            }
            else
            {
                start = p0;
                end = p2;
            }

            var aStart = Math.Atan2(start.Y - uy, start.X - ux);
            var aEnd = Math.Atan2(end.Y - uy, end.X - ux);
            var ccw = aEnd - aStart;
            while (ccw <= 0) ccw += 2.0 * Math.PI;
            isLargeArc = ccw > Math.PI + 1e-6;
            return true;
        }

        // start_end_center mode: Tekla requires distance(start, center) == distance(end, center).
        var r1 = Math.Sqrt((p0.X - p2.X) * (p0.X - p2.X) + (p0.Y - p2.Y) * (p0.Y - p2.Y));
        var r2 = Math.Sqrt((p1.X - p2.X) * (p1.X - p2.X) + (p1.Y - p2.Y) * (p1.Y - p2.Y));
        if (r1 <= CurveMath.Tolerance || r2 <= CurveMath.Tolerance)
        {
            error = "arc in start_end_center mode requires start and end points distinct from center.";
            return false;
        }

        var tol = Math.Max(0.1, Math.Max(r1, r2) * 1e-4);
        if (Math.Abs(r1 - r2) > tol)
        {
            error = string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "arc in start_end_center mode expects (start; end; center) equidistant from center, " +
                "but distances to point 3 differ (d1={0:0.###}, d2={1:0.###}). If all 3 points lie ON " +
                "the arc (start; mid; end), pass pointsMode='through'.",
                r1, r2);
            return false;
        }

        start = p0;
        end = p1;
        center = p2;
        return true;
    }
}
