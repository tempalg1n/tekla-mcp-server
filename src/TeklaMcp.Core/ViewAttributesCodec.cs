using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using TeklaMcp.Core.Models;

namespace TeklaMcp.Core;

/// <summary>
/// Byte-transparent codec for Tekla <c>.vi</c>, <c>.vi.filter</c>, and <c>.vi.npfilter</c> files
/// (issues #29, #60 C). Untouched lines in <c>.vi</c> files (especially embedded UTF-8 XML inside
/// <c>*ContentString</c>) are preserved byte-for-byte; CP1251 encode/decode uses an explicit
/// lookup table so it works identically on <c>netstandard2.0</c>, <c>net8.0</c>, and <c>net48</c>
/// with no extra package dependency.
/// </summary>
public static class ViewAttributesCodec
{
    private static readonly char[] Cp1251HighChars =
    {
        '\u0402', '\u0403', '\u201A', '\u0453', '\u201E', '\u2026', '\u2020', '\u2021',
        '\u20AC', '\u2030', '\u0409', '\u2039', '\u040A', '\u040C', '\u040B', '\u040F',
        '\u0452', '\u2018', '\u2019', '\u201C', '\u201D', '\u2022', '\u2013', '\u2014',
        '\u0098', '\u2122', '\u0459', '\u203A', '\u045A', '\u045C', '\u045B', '\u045F',
        '\u00A0', '\u040E', '\u045E', '\u0408', '\u00A4', '\u0490', '\u00A6', '\u00A7',
        '\u0401', '\u00A9', '\u0404', '\u00AB', '\u00AC', '\u00AD', '\u00AE', '\u0407',
        '\u00B0', '\u00B1', '\u0406', '\u0456', '\u0491', '\u00B5', '\u00B6', '\u00B7',
        '\u0451', '\u2116', '\u0454', '\u00BB', '\u0458', '\u0405', '\u0455', '\u0457',
        '\u0410', '\u0411', '\u0412', '\u0413', '\u0414', '\u0415', '\u0416', '\u0417',
        '\u0418', '\u0419', '\u041A', '\u041B', '\u041C', '\u041D', '\u041E', '\u041F',
        '\u0420', '\u0421', '\u0422', '\u0423', '\u0424', '\u0425', '\u0426', '\u0427',
        '\u0428', '\u0429', '\u042A', '\u042B', '\u042C', '\u042D', '\u042E', '\u042F',
        '\u0430', '\u0431', '\u0432', '\u0433', '\u0434', '\u0435', '\u0436', '\u0437',
        '\u0438', '\u0439', '\u043A', '\u043B', '\u043C', '\u043D', '\u043E', '\u043F',
        '\u0440', '\u0441', '\u0442', '\u0443', '\u0444', '\u0445', '\u0446', '\u0447',
        '\u0448', '\u0449', '\u044A', '\u044B', '\u044C', '\u044D', '\u044E', '\u044F',
    };

    private static readonly Dictionary<char, byte> UnicodeToCp1251 = BuildReverseTable();

    private static Dictionary<char, byte> BuildReverseTable()
    {
        var map = new Dictionary<char, byte>();
        for (var i = 0; i < Cp1251HighChars.Length; i++)
            map[Cp1251HighChars[i]] = (byte)(0x80 + i);
        return map;
    }

    public static string DecodeCp1251(byte[] bytes)
    {
        var sb = new StringBuilder(bytes.Length);
        foreach (var b in bytes)
            sb.Append(b < 0x80 ? (char)b : Cp1251HighChars[b - 0x80]);
        return sb.ToString();
    }

    public static byte[] EncodeCp1251(string text)
    {
        var bytes = new byte[text.Length];
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c < 0x80) bytes[i] = (byte)c;
            else if (UnicodeToCp1251.TryGetValue(c, out var mapped)) bytes[i] = mapped;
            else bytes[i] = (byte)'?';
        }
        return bytes;
    }

    /// <summary>Rejects path separators and traversal characters in attribute filenames.</summary>
    public static bool IsSafeAttributeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        var trimmed = name!.Trim();
        if (trimmed.Contains("/") || trimmed.Contains("\\") || trimmed.Contains("..")) return false;
        var invalid = Path.GetInvalidFileNameChars();
        return !trimmed.Any(c => invalid.Contains(c));
    }

    /// <summary>Suggests the next unused versioned name (<c>&lt;name&gt;_v2</c>, <c>_v3</c>, ...).</summary>
    public static string SuggestVersionedName(string name, ISet<string> existingNames)
    {
        var baseName = name.Trim();
        var v = 2;
        while (existingNames.Contains(baseName + "_v" + v)) v++;
        return baseName + "_v" + v;
    }

    /// <summary>Reads key/value pairs from a raw <c>.vi</c> byte buffer without re-encoding UTF-8 XML lines.</summary>
    public static Dictionary<string, string> ParseViSettings(byte[] raw)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var lineBytes in SplitLines(raw, out _))
        {
            if (lineBytes.Length == 0) continue;
            var spaceIdx = Array.IndexOf(lineBytes, (byte)' ');
            if (spaceIdx <= 0) continue;
            var key = Encoding.ASCII.GetString(lineBytes, 0, spaceIdx).Trim();
            if (key.Length == 0) continue;
            var valBytes = new byte[lineBytes.Length - spaceIdx - 1];
            Buffer.BlockCopy(lineBytes, spaceIdx + 1, valBytes, 0, valBytes.Length);
            var isUtf8Xml = key.IndexOf("ContentString", StringComparison.OrdinalIgnoreCase) >= 0;
            var value = (isUtf8Xml ? Encoding.UTF8.GetString(valBytes) : DecodeCp1251(valBytes)).Trim();
            if (value.Length >= 2 && value[0] == '"' && value[value.Length - 1] == '"')
                value = value.Substring(1, value.Length - 2);
            result[key] = value;
        }
        return result;
    }

    /// <summary>
    /// Patches <paramref name="overrides"/> in raw <c>.vi</c> bytes, preserving every untouched line
    /// byte-for-byte (critical for embedded UTF-8 XML inside CP1251 <c>.vi</c> files).
    /// </summary>
    public static byte[] PatchViBytes(byte[] baseRaw, IDictionary<string, string> overrides)
    {
        var remaining = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (overrides != null)
            foreach (var kv in overrides)
                if (!string.IsNullOrWhiteSpace(kv.Key))
                    remaining[kv.Key.Trim()] = kv.Value ?? "";

        var lines = SplitLines(baseRaw, out var hadCrLf);
        var newline = hadCrLf ? new byte[] { 13, 10 } : new byte[] { 10 };
        using (var ms = new MemoryStream(baseRaw.Length + 256))
        {
            for (var i = 0; i < lines.Count; i++)
            {
                var lineBytes = lines[i];
                var spaceIdx = Array.IndexOf(lineBytes, (byte)' ');
                var wroteOverride = false;
                if (spaceIdx > 0)
                {
                    var key = Encoding.ASCII.GetString(lineBytes, 0, spaceIdx).Trim();
                    if (remaining.TryGetValue(key, out var newVal))
                    {
                        var encoded = FormatViLine(key, newVal);
                        ms.Write(encoded, 0, encoded.Length);
                        remaining.Remove(key);
                        wroteOverride = true;
                    }
                }
                if (!wroteOverride) ms.Write(lineBytes, 0, lineBytes.Length);
                if (i < lines.Count - 1 || baseRaw.Length > 0 && baseRaw[baseRaw.Length - 1] == 10)
                    ms.Write(newline, 0, newline.Length);
            }
            foreach (var kv in remaining)
            {
                var encoded = FormatViLine(kv.Key, kv.Value);
                ms.Write(encoded, 0, encoded.Length);
                ms.Write(newline, 0, newline.Length);
            }
            return ms.ToArray();
        }
    }

    private static byte[] FormatViLine(string key, string value)
    {
        var isUtf8Xml = key.IndexOf("ContentString", StringComparison.OrdinalIgnoreCase) >= 0;
        var needsQuotes = isUtf8Xml || value.Length == 0 || value.Contains(" ") ||
                          key.EndsWith("file", StringComparison.OrdinalIgnoreCase) ||
                          key.Equals("StyleName", StringComparison.OrdinalIgnoreCase);
        var formatted = needsQuotes && !(value.Length >= 2 && value[0] == '"' && value[value.Length - 1] == '"')
            ? key + " \"" + value + "\""
            : key + " " + value;
        return isUtf8Xml ? Encoding.UTF8.GetBytes(formatted) : EncodeCp1251(formatted);
    }

    /// <summary>Parses a Tekla <c>TITLE_OBJECT_GROUP</c> filter file (<c>.vi.filter</c> / <c>.vi.npfilter</c>).</summary>
    public static List<ViewFilterRule> ParseFilterRules(byte[] raw)
    {
        var text = DecodeCp1251(raw);
        var rules = new List<ViewFilterRule>();
        var idx = 0;
        while ((idx = text.IndexOf("SECTION_OBJECT_GROUP", idx, StringComparison.Ordinal)) >= 0)
        {
            var open = text.IndexOf('{', idx);
            if (open < 0) break;
            var close = text.IndexOf('}', open);
            if (close < 0) break;
            var block = text.Substring(open + 1, close - open - 1);
            var lines = block
                .Split(new[] { "\r\n", "\n" }, StringSplitOptions.None)
                .Select(l => l.Trim())
                .Where(l => l.Length > 0)
                .ToList();
            if (lines.Count >= 10)
            {
                int.TryParse(lines[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var openParens);
                int.TryParse(lines[8], NumberStyles.Integer, CultureInfo.InvariantCulture, out var closeParens);
                rules.Add(new ViewFilterRule
                {
                    OpenParens = openParens,
                    Enabled = lines[1] == "1",
                    Category = lines[2],
                    Property = lines[3],
                    PropertyLabel = lines[4],
                    Operator = lines[5],
                    OperatorLabel = lines[6],
                    Value = lines[7] == "Empty" ? "" : lines[7],
                    CloseParens = closeParens,
                    Logic = lines[9],
                });
            }
            idx = close + 1;
        }
        return rules;
    }

    /// <summary>Serializes rules to exact Tekla <c>TITLE_OBJECT_GROUP</c> format (CP1251 + CRLF).</summary>
    public static byte[] SerializeFilterRules(IReadOnlyList<ViewFilterRule> rules, out List<string> warnings)
    {
        warnings = new List<string>();
        var normalized = (rules ?? new List<ViewFilterRule>()).Select(NormalizeRule).ToList();
        ValidateFlatParentheses(normalized, warnings);

        var sb = new StringBuilder();
        sb.Append("TITLE_OBJECT_GROUP \r\n");
        sb.Append("{\r\n");
        sb.Append("    Version= 1.05 \r\n");
        sb.Append("    Count= ").Append(normalized.Count.ToString(CultureInfo.InvariantCulture)).Append(" \r\n");
        foreach (var r in normalized)
        {
            sb.Append("    SECTION_OBJECT_GROUP \r\n");
            sb.Append("    {\r\n");
            sb.Append("        ").Append(r.OpenParens.ToString(CultureInfo.InvariantCulture)).Append(" \r\n");
            sb.Append("        ").Append(r.Enabled ? "1" : "0").Append(" \r\n");
            sb.Append("        ").Append(r.Category).Append(" \r\n");
            sb.Append("        ").Append(r.Property).Append(" \r\n");
            sb.Append("        ").Append(r.PropertyLabel).Append(" \r\n");
            sb.Append("        ").Append(r.Operator).Append(" \r\n");
            sb.Append("        ").Append(r.OperatorLabel).Append(" \r\n");
            sb.Append("        ").Append(string.IsNullOrEmpty(r.Value) ? "Empty" : r.Value).Append(" \r\n");
            sb.Append("        ").Append(r.CloseParens.ToString(CultureInfo.InvariantCulture)).Append(" \r\n");
            sb.Append("        ").Append(r.Logic).Append(" \r\n");
            sb.Append("        }\r\n");
        }
        sb.Append("    }\r\n");
        return EncodeCp1251(sb.ToString());
    }

    private static ViewFilterRule NormalizeRule(ViewFilterRule raw)
    {
        var r = new ViewFilterRule
        {
            OpenParens = Math.Max(0, raw.OpenParens),
            Enabled = raw.Enabled,
            Category = string.IsNullOrWhiteSpace(raw.Category) ? "co_part" : raw.Category.Trim(),
            Property = (raw.Property ?? "proNAME").Trim(),
            PropertyLabel = (raw.PropertyLabel ?? "").Trim(),
            Operator = (raw.Operator ?? "==").Trim(),
            OperatorLabel = (raw.OperatorLabel ?? "").Trim(),
            Value = raw.Value ?? "",
            CloseParens = Math.Max(0, raw.CloseParens),
            Logic = (raw.Logic ?? "&&").Trim() == "||" ? "||" : "&&",
        };

        switch (r.Property.ToLowerInvariant())
        {
            case "name": r.Category = "co_part"; r.Property = "proNAME"; r.PropertyLabel = "albl_Name"; break;
            case "profile": r.Category = "co_part"; r.Property = "proPROFILE"; r.PropertyLabel = "albl_Profile"; break;
            case "material": r.Category = "co_part"; r.Property = "proMATERIAL"; r.PropertyLabel = "albl_Material"; break;
            case "class": r.Category = "co_part"; r.Property = "proCLASS"; r.PropertyLabel = "albl_Class"; break;
            case "phase": r.Category = "co_part"; r.Property = "proPHASE"; r.PropertyLabel = "albl_Phase"; break;
            case "prefix": r.Category = "co_part"; r.Property = "proSERIE"; r.PropertyLabel = "albl_Prefix"; break;
            case "assembly_prefix": r.Category = "co_assembly"; r.Property = "proNUMBERING_SERIE"; r.PropertyLabel = "albl_Prefix"; break;
            case "assembly_name": r.Category = "co_assembly"; r.Property = "proASSEMBLY_NAME"; r.PropertyLabel = "albl_Name"; break;
            default:
                if (r.Property.StartsWith("template:", StringComparison.OrdinalIgnoreCase))
                {
                    var tplProp = r.Property.Substring("template:".Length).Trim();
                    r.Category = "TemplateCategory";
                    r.Property = tplProp;
                    if (r.PropertyLabel.Length == 0) r.PropertyLabel = tplProp;
                }
                else if (r.PropertyLabel.Length == 0) r.PropertyLabel = r.Property;
                break;
        }

        if (r.OperatorLabel.Length == 0)
        {
            switch (r.Operator)
            {
                case "==": r.OperatorLabel = "albl_Equals"; break;
                case "!=": r.OperatorLabel = "albl_DoesNotEqual"; break;
                case "<": r.OperatorLabel = "albl_LessThan"; break;
                case ">": r.OperatorLabel = "albl_GreaterThan"; break;
                case "<=": r.OperatorLabel = "albl_LessThanOrEqual"; break;
                case ">=": r.OperatorLabel = "albl_GreaterThanOrEqual"; break;
                case "contains": r.Operator = "*"; r.OperatorLabel = "albl_Contains"; break;
                case "not_contains": r.Operator = "!*"; r.OperatorLabel = "albl_DoesNotContain"; break;
                default: r.OperatorLabel = "albl_Equals"; break;
            }
        }
        return r;
    }

    private static void ValidateFlatParentheses(List<ViewFilterRule> rules, List<string> warnings)
    {
        var depth = 0;
        var maxDepth = 0;
        foreach (var r in rules)
        {
            depth += r.OpenParens;
            if (depth > maxDepth) maxDepth = depth;
            depth -= r.CloseParens;
        }
        if (maxDepth >= 2)
            warnings.Add("Nested parentheses detected in filter rules — Tekla 2021 misparses nested (A && B) || (C && D) expressions (issue #60 C); prefer flat expressions.");
        if (depth != 0)
            warnings.Add("Unbalanced parentheses in filter rules (final depth=" + depth + ").");
    }

    private static List<byte[]> SplitLines(byte[] raw, out bool hadCrLf)
    {
        hadCrLf = false;
        var lines = new List<byte[]>();
        var start = 0;
        for (var i = 0; i < raw.Length; i++)
        {
            if (raw[i] == 10)
            {
                var end = i;
                if (end > start && raw[end - 1] == 13)
                {
                    hadCrLf = true;
                    end--;
                }
                var len = end - start;
                var line = new byte[len];
                if (len > 0) Buffer.BlockCopy(raw, start, line, 0, len);
                lines.Add(line);
                start = i + 1;
            }
        }
        if (start < raw.Length)
        {
            var len = raw.Length - start;
            var line = new byte[len];
            Buffer.BlockCopy(raw, start, line, 0, len);
            lines.Add(line);
        }
        return lines;
    }
}
