using System;
using System.Globalization;
using TeklaMcp.Core.Models;

namespace TeklaMcp.Core.Ifc;

/// <summary>
/// Insertion transform of a Tekla reference model (overlay) applied to IFC-file placements:
/// <c>world = Position + Scale * (x * AxisX + y * AxisY + z * AxisZ)</c>.
///
/// Field report (issue #44, Tekla 2026): a rotation set in the UI lives in
/// <c>ReferenceModel.Rotation3D</c> (<c>AxisX</c>/<c>AxisY</c>/<c>AxisZ</c>) while scalar
/// <c>ReferenceModel.Rotation</c> stays 0. This type honors <c>Rotation3D</c> whenever it is
/// present and non-identity, falls back to scalar <c>Rotation</c> around Z when <c>Rotation3D</c>
/// is absent or identity, and emits a diagnostic warning whenever the two disagree.
/// </summary>
public sealed class ReferencePlacementTransform
{
    public Point3D Position { get; }
    public double Scale { get; }
    public double RotationDegrees { get; }
    public Point3D AxisX { get; }
    public Point3D AxisY { get; }
    public Point3D AxisZ { get; }

    /// <summary>"rotation3d", "rotation" or "identity".</summary>
    public string Source { get; }

    /// <summary>Diagnostic warning when Rotation and Rotation3D disagree (or Rotation was 0 with a non-identity Rotation3D).</summary>
    public string? Warning { get; }

    private ReferencePlacementTransform(
        Point3D position,
        double scale,
        double rotationDegrees,
        Point3D axisX,
        Point3D axisY,
        Point3D axisZ,
        string source,
        string? warning)
    {
        Position = position;
        Scale = scale;
        RotationDegrees = rotationDegrees;
        AxisX = axisX;
        AxisY = axisY;
        AxisZ = axisZ;
        Source = source;
        Warning = warning;
    }

    public static ReferencePlacementTransform Create(
        Point3D? position,
        double scale,
        double rotationDegrees,
        Point3D? rotation3DAxisX = null,
        Point3D? rotation3DAxisY = null,
        Point3D? rotation3DAxisZ = null)
    {
        var pos = position ?? new Point3D(0, 0, 0);
        var safeScale = scale > 0 && !double.IsNaN(scale) && !double.IsInfinity(scale) ? scale : 1.0;
        var safeRot = !double.IsNaN(rotationDegrees) && !double.IsInfinity(rotationDegrees) ? rotationDegrees : 0.0;
        var hasScalarRotation = Math.Abs(NormalizeDegrees(safeRot)) > 1e-6;

        var hasRot3D = TryBuildBasis(rotation3DAxisX, rotation3DAxisY, rotation3DAxisZ,
            out var r3x, out var r3y, out var r3z);
        var rot3DIsIdentity = hasRot3D && IsIdentity(r3x, r3y, r3z);

        BuildZRotationBasis(safeRot, out var rzx, out var rzy, out var rzz);

        if (hasRot3D && !rot3DIsIdentity)
        {
            string? warning = null;
            if (!hasScalarRotation)
            {
                warning = "ReferenceModel.Rotation is 0° while Rotation3D is non-identity; applied Rotation3D.";
            }
            else if (!BasesMatch(r3x, r3y, r3z, rzx, rzy, rzz))
            {
                warning = string.Format(
                    CultureInfo.InvariantCulture,
                    "ReferenceModel.Rotation ({0:0.###}°) and Rotation3D disagree; applied Rotation3D.",
                    safeRot);
            }

            return new ReferencePlacementTransform(pos, safeScale, safeRot, r3x, r3y, r3z, "rotation3d", warning);
        }

        if (hasScalarRotation)
        {
            string? warning = hasRot3D
                ? string.Format(
                    CultureInfo.InvariantCulture,
                    "ReferenceModel.Rotation ({0:0.###}°) and identity Rotation3D disagree; applied Rotation.",
                    safeRot)
                : null;
            return new ReferencePlacementTransform(pos, safeScale, safeRot, rzx, rzy, rzz, "rotation", warning);
        }

        return new ReferencePlacementTransform(
            pos, safeScale, safeRot,
            new Point3D(1, 0, 0), new Point3D(0, 1, 0), new Point3D(0, 0, 1),
            "identity", null);
    }

    public Point3D TransformPoint(Point3D local)
    {
        var sx = local.X * Scale;
        var sy = local.Y * Scale;
        var sz = local.Z * Scale;
        return new Point3D(
            Math.Round(Position.X + sx * AxisX.X + sy * AxisY.X + sz * AxisZ.X, 2),
            Math.Round(Position.Y + sx * AxisX.Y + sy * AxisY.Y + sz * AxisZ.Y, 2),
            Math.Round(Position.Z + sx * AxisX.Z + sy * AxisY.Z + sz * AxisZ.Z, 2));
    }

    public Point3D TransformDirection(Point3D local)
    {
        var wx = local.X * AxisX.X + local.Y * AxisY.X + local.Z * AxisZ.X;
        var wy = local.X * AxisX.Y + local.Y * AxisY.Y + local.Z * AxisZ.Y;
        var wz = local.X * AxisX.Z + local.Y * AxisY.Z + local.Z * AxisZ.Z;
        var unit = TryNormalize(wx, wy, wz);
        return unit is null
            ? new Point3D(Math.Round(wx, 6), Math.Round(wy, 6), Math.Round(wz, 6))
            : new Point3D(Math.Round(unit.X, 6), Math.Round(unit.Y, 6), Math.Round(unit.Z, 6));
    }

    public ReferenceOverlayTransformInfo ToDto() => new ReferenceOverlayTransformInfo
    {
        Position = new Point3D(Math.Round(Position.X, 2), Math.Round(Position.Y, 2), Math.Round(Position.Z, 2)),
        Scale = Math.Round(Scale, 6),
        RotationDegrees = Math.Round(RotationDegrees, 4),
        AxisX = new Point3D(Math.Round(AxisX.X, 6), Math.Round(AxisX.Y, 6), Math.Round(AxisX.Z, 6)),
        AxisY = new Point3D(Math.Round(AxisY.X, 6), Math.Round(AxisY.Y, 6), Math.Round(AxisY.Z, 6)),
        AxisZ = new Point3D(Math.Round(AxisZ.X, 6), Math.Round(AxisZ.Y, 6), Math.Round(AxisZ.Z, 6)),
        Source = Source,
    };

    private static bool TryBuildBasis(
        Point3D? rawX, Point3D? rawY, Point3D? rawZ,
        out Point3D ex, out Point3D ey, out Point3D ez)
    {
        ex = new Point3D(1, 0, 0);
        ey = new Point3D(0, 1, 0);
        ez = new Point3D(0, 0, 1);

        if (rawX is null || rawY is null) return false;
        var nx = TryNormalize(rawX.X, rawX.Y, rawX.Z);
        var ny = TryNormalize(rawY.X, rawY.Y, rawY.Z);
        if (nx is null || ny is null) return false;

        var cross = Cross(nx, ny);
        var crossUnit = TryNormalize(cross.X, cross.Y, cross.Z);
        if (crossUnit is null) return false; // parallel axes

        var nz = rawZ != null ? TryNormalize(rawZ.X, rawZ.Y, rawZ.Z) : null;
        if (nz is null) nz = crossUnit;

        // Re-orthogonalize Y slightly if tiny drift came from floating-point serialization,
        // while preserving handedness.
        var orthoY = Cross(nz, nx);
        var nyOrtho = TryNormalize(orthoY.X, orthoY.Y, orthoY.Z);
        if (nyOrtho != null && Dot(nyOrtho, ny) > 0.99)
            ny = nyOrtho;

        ex = nx;
        ey = ny;
        ez = nz;
        return true;
    }

    private static void BuildZRotationBasis(double degrees, out Point3D ex, out Point3D ey, out Point3D ez)
    {
        if (Math.Abs(NormalizeDegrees(degrees)) <= 1e-9)
        {
            ex = new Point3D(1, 0, 0);
            ey = new Point3D(0, 1, 0);
            ez = new Point3D(0, 0, 1);
            return;
        }
        var rad = degrees * Math.PI / 180.0;
        var c = Math.Cos(rad);
        var s = Math.Sin(rad);
        ex = new Point3D(c, s, 0);
        ey = new Point3D(-s, c, 0);
        ez = new Point3D(0, 0, 1);
    }

    private static bool IsIdentity(Point3D x, Point3D y, Point3D z) =>
        BasesMatch(x, y, z, new Point3D(1, 0, 0), new Point3D(0, 1, 0), new Point3D(0, 0, 1));

    private static bool BasesMatch(Point3D ax, Point3D ay, Point3D az, Point3D bx, Point3D by, Point3D bz) =>
        VecNear(ax, bx) && VecNear(ay, by) && VecNear(az, bz);

    private static bool VecNear(Point3D a, Point3D b) =>
        Math.Abs(a.X - b.X) <= 1e-3 && Math.Abs(a.Y - b.Y) <= 1e-3 && Math.Abs(a.Z - b.Z) <= 1e-3;

    private static double NormalizeDegrees(double deg)
    {
        var r = deg % 360.0;
        if (r > 180.0) r -= 360.0;
        if (r < -180.0) r += 360.0;
        return r;
    }

    private static Point3D? TryNormalize(double x, double y, double z)
    {
        if (double.IsNaN(x) || double.IsNaN(y) || double.IsNaN(z) ||
            double.IsInfinity(x) || double.IsInfinity(y) || double.IsInfinity(z))
            return null;
        var len = Math.Sqrt(x * x + y * y + z * z);
        if (len <= 1e-9) return null;
        return new Point3D(x / len, y / len, z / len);
    }

    private static Point3D Cross(Point3D a, Point3D b) => new Point3D(
        a.Y * b.Z - a.Z * b.Y,
        a.Z * b.X - a.X * b.Z,
        a.X * b.Y - a.Y * b.X);

    private static double Dot(Point3D a, Point3D b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
}
