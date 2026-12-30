using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TeklaMcp.Core.Models;

namespace TeklaMcp.Core;

/// <summary>
/// Compares what <c>tekla_modify_parts</c> asked for with what the database holds after the
/// commit (issue #22). Both backends feed it the re-selected objects; the comparison, the status
/// and the wording are shared and unit-tested here.
/// </summary>
public static class PartWriteCheck
{
    /// <summary>End points closer than this (mm) count as equal.</summary>
    public const double PointTolerance = 0.1;

    /// <summary>
    /// Where the ends of a linear member should be after <paramref name="mod"/>: the handle swap
    /// first, then explicit new points. Null for an end the modification does not touch.
    /// </summary>
    public static void ExpectedEnds(
        PartModification mod, Point3D? originalStart, Point3D? originalEnd,
        out Point3D? start, out Point3D? end)
    {
        start = null;
        end = null;
        if (mod.SwapHandles)
        {
            start = originalEnd;
            end = originalStart;
        }
        if (mod.NewStart != null) start = mod.NewStart;
        if (mod.NewEnd != null) end = mod.NewEnd;
    }

    /// <summary>
    /// Build a non-mutating copy of <paramref name="current"/> with the planned edits from
    /// <paramref name="mod"/> overlaid, so <c>tekla_modify_part(s)</c> previews show the intended
    /// post-change values rather than only the old state (issue #49 F3).
    /// </summary>
    public static ModelObjectInfo ApplyPreview(
        ModelObjectInfo current, PartModification mod, PartPosition? matchedPosition = null)
    {
        var copy = new ModelObjectInfo
        {
            Guid = current.Guid,
            Id = current.Id,
            Type = current.Type,
            Name = !string.IsNullOrWhiteSpace(mod.Name) ? mod.Name! : current.Name,
            Class = !string.IsNullOrWhiteSpace(mod.Class) ? mod.Class! : current.Class,
            Profile = !string.IsNullOrWhiteSpace(mod.Profile) ? mod.Profile! : current.Profile,
            Material = !string.IsNullOrWhiteSpace(mod.Material) ? mod.Material! : current.Material,
            Finish = current.Finish,
            AssemblyPos = current.AssemblyPos,
            Phase = mod.Phase ?? current.Phase,
            PartPrefix = !string.IsNullOrWhiteSpace(mod.PartPrefix) ? mod.PartPrefix!.Trim() : current.PartPrefix,
            PartStartNumber = mod.PartStartNumber ?? current.PartStartNumber,
            AssemblyPrefix = !string.IsNullOrWhiteSpace(mod.AssemblyPrefix) ? mod.AssemblyPrefix!.Trim() : current.AssemblyPrefix,
            AssemblyStartNumber = mod.AssemblyStartNumber ?? current.AssemblyStartNumber,
            LengthMm = current.LengthMm,
            WeightKg = current.WeightKg,
            StartX = current.StartX,
            StartY = current.StartY,
            StartZ = current.StartZ,
            EndX = current.EndX,
            EndY = current.EndY,
            EndZ = current.EndZ,
            CenterX = current.CenterX,
            CenterY = current.CenterY,
            CenterZ = current.CenterZ,
            MinX = current.MinX,
            MinY = current.MinY,
            MinZ = current.MinZ,
            MaxX = current.MaxX,
            MaxY = current.MaxY,
            MaxZ = current.MaxZ,
            Position = MergePosition(matchedPosition ?? current.Position, mod.Position),
        };

        var origStart = current.StartX.HasValue
            ? new Point3D(current.StartX.Value, current.StartY ?? 0, current.StartZ ?? 0)
            : null;
        var origEnd = current.EndX.HasValue
            ? new Point3D(current.EndX.Value, current.EndY ?? 0, current.EndZ ?? 0)
            : null;
        ExpectedEnds(mod, origStart, origEnd, out var nextStart, out var nextEnd);
        if (nextStart != null)
        {
            copy.StartX = nextStart.X;
            copy.StartY = nextStart.Y;
            copy.StartZ = nextStart.Z;
        }
        if (nextEnd != null)
        {
            copy.EndX = nextEnd.X;
            copy.EndY = nextEnd.Y;
            copy.EndZ = nextEnd.Z;
        }
        if ((nextStart != null || nextEnd != null) &&
            copy.StartX.HasValue && copy.StartY.HasValue && copy.StartZ.HasValue &&
            copy.EndX.HasValue && copy.EndY.HasValue && copy.EndZ.HasValue)
        {
            copy.CenterX = (copy.StartX.Value + copy.EndX.Value) / 2.0;
            copy.CenterY = (copy.StartY.Value + copy.EndY.Value) / 2.0;
            copy.CenterZ = (copy.StartZ.Value + copy.EndZ.Value) / 2.0;
            var dx = copy.EndX.Value - copy.StartX.Value;
            var dy = copy.EndY.Value - copy.StartY.Value;
            var dz = copy.EndZ.Value - copy.StartZ.Value;
            copy.LengthMm = Math.Round(Math.Sqrt(dx * dx + dy * dy + dz * dz), 1);
        }

        return copy;
    }

    private static PartPosition? MergePosition(PartPosition? basis, PartPosition? overlay)
    {
        if (basis == null && overlay == null) return null;
        return new PartPosition
        {
            Plane = !string.IsNullOrWhiteSpace(overlay?.Plane) ? overlay!.Plane : basis?.Plane,
            PlaneOffset = overlay?.PlaneOffset ?? basis?.PlaneOffset,
            Rotation = !string.IsNullOrWhiteSpace(overlay?.Rotation) ? overlay!.Rotation : basis?.Rotation,
            RotationOffset = overlay?.RotationOffset ?? basis?.RotationOffset,
            Depth = !string.IsNullOrWhiteSpace(overlay?.Depth) ? overlay!.Depth : basis?.Depth,
            DepthOffset = overlay?.DepthOffset ?? basis?.DepthOffset,
        };
    }

    /// <summary>Requested fields that <paramref name="stored"/> does not hold.</summary>
    public static List<FieldMismatch> Compare(
        PartModification mod, ModelObjectInfo stored, Point3D? expectedStart, Point3D? expectedEnd)
    {
        var mismatches = new List<FieldMismatch>();
        var guid = string.IsNullOrWhiteSpace(stored.Guid) ? mod.Guid : stored.Guid;

        void Text(string field, string? requested, string storedValue, bool ignoreSpaces)
        {
            if (string.IsNullOrWhiteSpace(requested)) return; // the backends leave blanks alone
            if (SameText(requested!, storedValue, ignoreSpaces)) return;
            mismatches.Add(new FieldMismatch
            {
                Guid = guid, Field = field, Requested = requested!.Trim(), Stored = storedValue ?? "",
            });
        }

        Text("profile", mod.Profile, stored.Profile, ignoreSpaces: true);
        Text("material", mod.Material, stored.Material, ignoreSpaces: false);
        Text("class", mod.Class, stored.Class, ignoreSpaces: false);
        Text("name", mod.Name, stored.Name, ignoreSpaces: false);
        if (mod.Phase.HasValue && stored.Phase != mod.Phase.Value)
            mismatches.Add(new FieldMismatch
            {
                Guid = guid,
                Field = "phase",
                Requested = mod.Phase.Value.ToString(CultureInfo.InvariantCulture),
                Stored = stored.Phase?.ToString(CultureInfo.InvariantCulture) ?? "(not readable)",
            });
        Text("partPrefix", mod.PartPrefix, stored.PartPrefix ?? "", ignoreSpaces: false);
        if (mod.PartStartNumber.HasValue && stored.PartStartNumber != mod.PartStartNumber.Value)
            mismatches.Add(new FieldMismatch
            {
                Guid = guid,
                Field = "partStartNumber",
                Requested = mod.PartStartNumber.Value.ToString(CultureInfo.InvariantCulture),
                Stored = stored.PartStartNumber?.ToString(CultureInfo.InvariantCulture) ?? "(not readable)",
            });
        Text("assemblyPrefix", mod.AssemblyPrefix, stored.AssemblyPrefix ?? "", ignoreSpaces: false);
        if (mod.AssemblyStartNumber.HasValue && stored.AssemblyStartNumber != mod.AssemblyStartNumber.Value)
            mismatches.Add(new FieldMismatch
            {
                Guid = guid,
                Field = "assemblyStartNumber",
                Requested = mod.AssemblyStartNumber.Value.ToString(CultureInfo.InvariantCulture),
                Stored = stored.AssemblyStartNumber?.ToString(CultureInfo.InvariantCulture) ?? "(not readable)",
            });
        Point("start", expectedStart, stored.StartX, stored.StartY, stored.StartZ, guid, mismatches);
        Point("end", expectedEnd, stored.EndX, stored.EndY, stored.EndZ, guid, mismatches);
        return mismatches;
    }

    private static void Point(
        string field, Point3D? expected, double? x, double? y, double? z, string guid, List<FieldMismatch> into)
    {
        if (expected == null) return;
        if (x.HasValue && y.HasValue && z.HasValue &&
            Math.Abs(x.Value - expected.X) <= PointTolerance &&
            Math.Abs(y.Value - expected.Y) <= PointTolerance &&
            Math.Abs(z.Value - expected.Z) <= PointTolerance)
            return;
        into.Add(new FieldMismatch
        {
            Guid = guid,
            Field = field,
            Requested = Format(expected.X, expected.Y, expected.Z),
            Stored = x.HasValue && y.HasValue && z.HasValue ? Format(x.Value, y.Value, z.Value) : "(not readable)",
        });
    }

    private static bool SameText(string requested, string stored, bool ignoreSpaces)
    {
        string Norm(string s) => ignoreSpaces
            ? new string((s ?? "").Where(c => !char.IsWhiteSpace(c)).ToArray())
            : (s ?? "").Trim();
        return string.Equals(Norm(requested), Norm(stored), StringComparison.OrdinalIgnoreCase);
    }

    private static string Format(double x, double y, double z) =>
        string.Join(",", new[] { x, y, z }.Select(v => Math.Round(v, 3).ToString(CultureInfo.InvariantCulture)));

    /// <summary>Collects the per-object comparisons of one batch into a <see cref="WriteVerification"/>.</summary>
    public sealed class Batch
    {
        private readonly WriteVerification _result = new WriteVerification();
        private readonly List<string> _errors = new List<string>();
        private bool _positionRequested;

        /// <summary>One error line per mismatching object, for <c>WriteResult.Errors</c>.</summary>
        public IReadOnlyList<string> Errors => _errors;

        /// <summary>
        /// Records one written object. <paramref name="stored"/> is the re-selected object, or
        /// null when it could not be read back.
        /// </summary>
        public void Add(PartModification mod, ModelObjectInfo? stored, Point3D? expectedStart, Point3D? expectedEnd)
        {
            if (mod.Position != null || !string.IsNullOrWhiteSpace(mod.MatchPositionGuid)) _positionRequested = true;
            if (stored == null)
            {
                _result.UnreadObjects++;
                _errors.Add(mod.Guid + ": written, but could not be read back to verify it.");
                return;
            }

            _result.CheckedObjects++;
            var mismatches = Compare(mod, stored, expectedStart, expectedEnd);
            if (mismatches.Count == 0)
            {
                _result.VerifiedObjects++;
                return;
            }

            _result.MismatchedObjects++;
            foreach (var mismatch in mismatches)
            {
                if (_result.Mismatches.Count < WriteVerification.MismatchLimit) _result.Mismatches.Add(mismatch);
                else _result.MismatchesTruncated = true;
            }
            _errors.Add(mod.Guid + ": Tekla accepted the change but the database holds other values — " +
                        string.Join("; ", mismatches.Select(m =>
                            $"{m.Field} requested '{m.Requested}', stored '{m.Stored}'")) +
                        ". Not retried: find out why (a component or lock may own the field) before writing again.");
        }

        public WriteVerification Build()
        {
            _result.Status =
                _result.MismatchedObjects > 0 ? "mismatch" :
                _result.UnreadObjects > 0 ? "incomplete" :
                _result.CheckedObjects > 0 ? "verified" : "not_checked";
            if (_positionRequested)
                _result.NotCompared.Add(
                    "position: Tekla canonicalizes Part.Position on commit (TOP + 180° is stored as BELOW + 0°), " +
                    "so it is not compared — the read-back preview shows what was stored.");
            return _result;
        }
    }
}
