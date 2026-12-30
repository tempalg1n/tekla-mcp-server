using System;
using System.Collections.Generic;
using TeklaMcp.Core.Models;

namespace TeklaMcp.Core;

/// <summary>
/// Parses inline mark content text into structured elements: splits line breaks (<c>\r\n</c>/<c>\n</c>)
/// into <c>newline</c> elements and recognizes <c>{{symbol:file@index}}</c> tokens (e.g.
/// <c>{{symbol:gostsym@0}}</c> for Ø on CP1251 Tekla 2021) without touching literal text.
/// </summary>
public static class DrawingMarkContent
{
    private const string SymbolPrefix = "{{symbol:";
    private const string SymbolSuffix = "}}";

    /// <summary>Parse inline mark text into ordered element specs.</summary>
    public static List<MarkContentElementSpec> Parse(string? text)
    {
        var result = new List<MarkContentElementSpec>();
        if (string.IsNullOrEmpty(text)) return result;

        var normalized = text!.Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = normalized.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0)
                result.Add(new MarkContentElementSpec { Kind = "newline" });
            ParseLine(lines[i], result);
        }
        return result;
    }

    private static void ParseLine(string line, List<MarkContentElementSpec> target)
    {
        if (line.Length == 0) return;

        var pos = 0;
        while (pos < line.Length)
        {
            var start = line.IndexOf(SymbolPrefix, pos, StringComparison.OrdinalIgnoreCase);
            if (start < 0)
            {
                target.Add(new MarkContentElementSpec { Kind = "text", Text = line.Substring(pos) });
                return;
            }

            if (start > pos)
                target.Add(new MarkContentElementSpec { Kind = "text", Text = line.Substring(pos, start - pos) });

            var end = line.IndexOf(SymbolSuffix, start + SymbolPrefix.Length, StringComparison.Ordinal);
            if (end < 0)
            {
                target.Add(new MarkContentElementSpec { Kind = "text", Text = line.Substring(start) });
                return;
            }

            var payload = line.Substring(start + SymbolPrefix.Length, end - start - SymbolPrefix.Length).Trim();
            if (TryParseSymbol(payload, out var file, out var index))
            {
                target.Add(new MarkContentElementSpec
                {
                    Kind = "symbol",
                    SymbolFile = file,
                    SymbolIndex = index,
                });
            }
            else
            {
                // Preserve malformed token literally so nothing disappears silently.
                target.Add(new MarkContentElementSpec
                {
                    Kind = "text",
                    Text = line.Substring(start, end + SymbolSuffix.Length - start),
                });
            }

            pos = end + SymbolSuffix.Length;
        }
    }

    private static bool TryParseSymbol(string payload, out string file, out int index)
    {
        file = "";
        index = 0;
        var at = payload.LastIndexOf('@');
        if (at <= 0 || at >= payload.Length - 1) return false;
        var candidateFile = payload.Substring(0, at).Trim();
        var candidateIndex = payload.Substring(at + 1).Trim();
        if (candidateFile.Length == 0) return false;
        if (!int.TryParse(candidateIndex, out var parsed) || parsed < 0 || parsed > 255) return false;
        file = candidateFile;
        index = parsed;
        return true;
    }
}
