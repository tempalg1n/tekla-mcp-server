using TeklaMcp.Core.Models;

namespace TeklaMcp.Core;

/// <summary>
/// Computes the translation vector that places a chosen anchor point of a drawing text's
/// axis-aligned bounding box exactly onto the requested insertion point.
/// </summary>
public static class DrawingTextAnchor
{
    /// <summary>Normalize an anchor name, or return null when unrecognized.</summary>
    public static string? Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var normalized = raw!.Trim().Replace('-', '_').Replace(' ', '_').ToLowerInvariant();
        switch (normalized)
        {
            case "top_left":
            case "top_center":
            case "top_right":
            case "middle_left":
            case "center":
            case "middle_right":
            case "bottom_left":
            case "bottom_center":
            case "bottom_right":
                return normalized;
            case "middle_center":
                return "center";
            default:
                return null;
        }
    }

    /// <summary>
    /// Return (dx, dy) such that shifting the bbox by (dx, dy) places <paramref name="anchor"/>
    /// of [bboxMin, bboxMax] onto <paramref name="target"/>.
    /// </summary>
    public static Point3D ComputeShift(Point3D target, Point3D bboxMin, Point3D bboxMax, string anchor)
    {
        var key = Normalize(anchor) ?? "center";
        var midX = 0.5 * (bboxMin.X + bboxMax.X);
        var midY = 0.5 * (bboxMin.Y + bboxMax.Y);

        double ax;
        if (key.EndsWith("_left")) ax = bboxMin.X;
        else if (key.EndsWith("_right")) ax = bboxMax.X;
        else ax = midX;

        double ay;
        if (key.StartsWith("top_")) ay = bboxMax.Y;
        else if (key.StartsWith("bottom_")) ay = bboxMin.Y;
        else ay = midY;

        return new Point3D(target.X - ax, target.Y - ay, 0);
    }
}
