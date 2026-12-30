using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TeklaMcp.Core.Models;

namespace TeklaMcp.Core;

/// <summary>
/// Strict parsing and scope validation for drawing and model selector strings (issue #58).
/// Distinguishes omitted (null/whitespace), valid, and supplied-but-invalid inputs so a
/// separator-only filter like ";" or a malformed identifier like "12002:typo" is rejected
/// before resolving targets instead of widening a preview/write to every object in scope.
/// </summary>
public static class DrawingSelectors
{
    private static readonly char[] TokenSeparators = { ',', ';', '\r', '\n' };
    private static readonly char[] PairSeparators = { ';', '\r', '\n' };

    public static bool TryParseTokenList(
        string? raw,
        string parameterName,
        out List<string> values,
        out string? error)
    {
        values = new List<string>();
        error = null;
        if (raw is null || string.IsNullOrWhiteSpace(raw)) return true;

        foreach (var part in raw.Split(TokenSeparators, StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = part.Trim();
            if (trimmed.Length > 0) values.Add(trimmed);
        }

        if (values.Count == 0)
        {
            error = parameterName + " was supplied but contained no valid entries.";
            return false;
        }
        return true;
    }

    public static bool TryParseIdentifiers(
        string? raw,
        out List<TeklaIdentifierInfo> values,
        out string? error)
    {
        values = new List<TeklaIdentifierInfo>();
        error = null;
        if (raw is null || string.IsNullOrWhiteSpace(raw)) return true;

        var tokens = new List<string>();
        foreach (var part in raw.Split(TokenSeparators, StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = part.Trim();
            if (trimmed.Length > 0) tokens.Add(trimmed);
        }

        if (tokens.Count == 0)
        {
            error = "objectIds was supplied but contained no valid 'id' or 'id:id2' identifiers.";
            return false;
        }

        foreach (var token in tokens)
        {
            var parts = token.Split(':');
            if (parts.Length > 2 ||
                !int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
            {
                values.Clear();
                error = "Invalid objectIds entry '" + token + "'. Use integer 'id' or 'id:id2' pairs.";
                return false;
            }

            var id2 = 0;
            if (parts.Length == 2 &&
                !int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out id2))
            {
                values.Clear();
                error = "Invalid secondary ID in objectIds entry '" + token + "'. Use integer 'id' or 'id:id2' pairs.";
                return false;
            }

            values.Add(new TeklaIdentifierInfo
            {
                Id = id,
                Id2 = id2,
                Key = id.ToString(CultureInfo.InvariantCulture) + ":" + id2.ToString(CultureInfo.InvariantCulture),
            });
        }
        return true;
    }

    public static bool TryParseInts(
        string? raw,
        string parameterName,
        out List<int> values,
        out string? error)
    {
        values = new List<int>();
        error = null;
        if (raw is null || string.IsNullOrWhiteSpace(raw)) return true;

        var tokens = new List<string>();
        foreach (var part in raw.Split(TokenSeparators, StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = part.Trim();
            if (trimmed.Length > 0) tokens.Add(trimmed);
        }

        if (tokens.Count == 0)
        {
            error = parameterName + " was supplied but contained no valid integer values.";
            return false;
        }

        foreach (var token in tokens)
        {
            if (!int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            {
                values.Clear();
                error = "Invalid integer '" + token + "' in " + parameterName + ".";
                return false;
            }
            values.Add(value);
        }
        return true;
    }

    public static bool TryParseKeyValuePairs(
        string? raw,
        string parameterName,
        out Dictionary<string, string> pairs,
        out string? error)
    {
        pairs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        error = null;
        if (raw is null || string.IsNullOrWhiteSpace(raw)) return true;

        foreach (var chunk in raw.Split(PairSeparators, StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = chunk.Trim();
            if (trimmed.Length == 0) continue;

            var idx = trimmed.IndexOf('=');
            if (idx <= 0)
            {
                pairs.Clear();
                error = "Invalid entry '" + trimmed + "' in " + parameterName + ". Use 'KEY=VALUE;KEY2=VALUE2' (empty value 'KEY=' clears a string UDA).";
                return false;
            }

            var key = trimmed.Substring(0, idx).Trim();
            if (key.Length == 0)
            {
                pairs.Clear();
                error = "Empty key in " + parameterName + " entry '" + trimmed + "'. Use 'KEY=VALUE'.";
                return false;
            }

            var value = trimmed.Substring(idx + 1).Trim();
            pairs[key] = value;
        }

        if (pairs.Count == 0)
        {
            error = parameterName + " was supplied but contained no valid 'KEY=VALUE' pairs.";
            return false;
        }
        return true;
    }

    public static bool HasDrawingScope(DrawingQuery? query)
    {
        if (query == null) return false;
        return query.SelectedOnly ||
               query.ActiveOnly ||
               (query.KeyIn != null && query.KeyIn.Any(k => !string.IsNullOrWhiteSpace(k))) ||
               !string.IsNullOrWhiteSpace(query.Type) ||
               !string.IsNullOrWhiteSpace(query.MarkContains) ||
               !string.IsNullOrWhiteSpace(query.NameContains) ||
               !string.IsNullOrWhiteSpace(query.TitleContains) ||
               !string.IsNullOrWhiteSpace(query.AssociatedModelGuid) ||
               !string.IsNullOrWhiteSpace(query.UpToDateStatusContains) ||
               query.IsIssued.HasValue ||
               query.IsLocked.HasValue ||
               query.IsReadyForIssue.HasValue;
    }

    public static bool HasDrawingObjectScope(DrawingObjectQuery? query)
    {
        if (query == null) return false;
        return query.UseSelection ||
               (query.ObjectIds != null && query.ObjectIds.Count > 0) ||
               (query.TypeIn != null && query.TypeIn.Any(t => !string.IsNullOrWhiteSpace(t))) ||
               (query.IndexIn != null && query.IndexIn.Count > 0) ||
               query.ViewId.HasValue ||
               query.ViewIndex.HasValue ||
               !string.IsNullOrWhiteSpace(query.ModelGuid) ||
               !string.IsNullOrWhiteSpace(query.TextContains) ||
               query.EmptyMarksOnly;
    }
}
