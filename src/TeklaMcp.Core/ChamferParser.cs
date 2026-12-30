using System;
using System.Collections.Generic;
using System.Globalization;
using TeklaMcp.Core.Models;

namespace TeklaMcp.Core;

/// <summary>
/// Parses compact contour-plate corner chamfer specs:
/// <c>"index:type:x[:y[:dz1[:dz2]]]; ..."</c>, e.g. <c>"0:line:20:20; 2:rounding:15"</c>.
/// </summary>
public static class ChamferParser
{
    private static readonly HashSet<string> AllowedTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "none", "line", "rounding", "arc", "arc_point", "square", "square_parallel", "line_and_arc",
    };

    /// <summary>Parse and validate corner chamfer specifications against <paramref name="pointCount"/>.</summary>
    public static bool TryParse(
        string? raw,
        int pointCount,
        out List<ContourChamferSpec> chamfers,
        out string? error)
    {
        chamfers = new List<ContourChamferSpec>();
        error = null;
        if (string.IsNullOrWhiteSpace(raw)) return true;

        var entries = raw!.Split(new[] { ';', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (var entry in entries)
        {
            var trimmed = entry.Trim();
            if (trimmed.Length == 0) continue;

            var parts = trimmed.Split(':');
            if (parts.Length < 3 || parts.Length > 6)
            {
                error = $"Invalid chamfer entry '{trimmed}'. Expected 'index:type:x[:y[:dz1[:dz2]]]'.";
                chamfers.Clear();
                return false;
            }

            if (!int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var index) ||
                index < 0 || (pointCount > 0 && index >= pointCount))
            {
                error = $"Invalid chamfer point index '{parts[0].Trim()}' in '{trimmed}' (contour has {pointCount} points).";
                chamfers.Clear();
                return false;
            }

            var type = parts[1].Trim().Replace('-', '_').ToLowerInvariant();
            if (!AllowedTypes.Contains(type))
            {
                error = $"Unknown chamfer type '{parts[1].Trim()}'. Allowed: {string.Join(", ", AllowedTypes)}.";
                chamfers.Clear();
                return false;
            }

            if (!TryParseDouble(parts[2], out var x))
            {
                error = $"Invalid chamfer X value '{parts[2].Trim()}' in '{trimmed}'.";
                chamfers.Clear();
                return false;
            }

            var y = x;
            if (parts.Length >= 4 && !TryParseDouble(parts[3], out y))
            {
                error = $"Invalid chamfer Y value '{parts[3].Trim()}' in '{trimmed}'.";
                chamfers.Clear();
                return false;
            }

            var dz1 = 0.0;
            if (parts.Length >= 5 && !TryParseDouble(parts[4], out dz1))
            {
                error = $"Invalid chamfer DZ1 value '{parts[4].Trim()}' in '{trimmed}'.";
                chamfers.Clear();
                return false;
            }

            var dz2 = 0.0;
            if (parts.Length >= 6 && !TryParseDouble(parts[5], out dz2))
            {
                error = $"Invalid chamfer DZ2 value '{parts[5].Trim()}' in '{trimmed}'.";
                chamfers.Clear();
                return false;
            }

            chamfers.Add(new ContourChamferSpec
            {
                Index = index,
                Type = type,
                X = x,
                Y = y,
                DZ1 = dz1,
                DZ2 = dz2,
            });
        }

        return true;
    }

    private static bool TryParseDouble(string text, out double value) =>
        double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
}
