using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TeklaMcp.Core;
using TeklaMcp.Core.Models;
using TS = Tekla.Structures;

namespace TeklaMcp.Tekla;

/// <summary>Live-Tekla implementation of <c>tekla_get_view_attributes</c> and <c>tekla_save_view_attributes</c> (issue #29).</summary>
public sealed partial class TeklaModelService
{
    private static readonly object ViewAttrGate = new object();
    private static readonly HashSet<string> SessionLoadedViewAttrs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    internal static void RecordLoadedViewAttribute(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        lock (ViewAttrGate) SessionLoadedViewAttrs.Add(name!.Trim());
    }

    public ViewAttributesInfo GetViewAttributes(string name)
    {
        var result = new ViewAttributesInfo { Name = (name ?? "").Trim(), Backend = BackendName };
        if (!ViewAttributesCodec.IsSafeAttributeName(result.Name))
        {
            result.Message = "Invalid attribute file name.";
            return result;
        }

        var model = GetConnectedModel();
        RequireOpenModel();
        var modelPath = model.GetInfo()?.ModelPath ?? "";
        var dirs = ResolveAttributeSearchDirs(modelPath);

        result.ViPath = FindAttributeFile(dirs, result.Name + ".vi");
        result.FilterPath = FindAttributeFile(dirs, result.Name + ".vi.filter");
        result.NeighbourFilterPath = FindAttributeFile(dirs, result.Name + ".vi.npfilter");
        if (result.ViPath == null && result.FilterPath == null && result.NeighbourFilterPath == null)
        {
            result.Message = $"View attributes '{result.Name}' not found in model attributes or configured firm/project/system folders.";
            return result;
        }

        result.Found = true;
        if (result.ViPath != null)
            result.Settings = ViewAttributesCodec.ParseViSettings(File.ReadAllBytes(result.ViPath));
        if (result.FilterPath != null)
            result.FilterRules = ViewAttributesCodec.ParseFilterRules(File.ReadAllBytes(result.FilterPath));
        if (result.NeighbourFilterPath != null)
            result.NeighbourFilterRules = ViewAttributesCodec.ParseFilterRules(File.ReadAllBytes(result.NeighbourFilterPath));
        return result;
    }

    public ViewAttributesSaveResult SaveViewAttributes(ViewAttributesSaveRequest request, bool apply)
    {
        request = request ?? new ViewAttributesSaveRequest();
        var name = (request.Name ?? "").Trim();
        var result = new ViewAttributesSaveResult
        {
            Applied = apply,
            Name = name,
            Backend = BackendName,
        };
        if (!ViewAttributesCodec.IsSafeAttributeName(name))
        {
            result.Errors.Add("Invalid attribute name (no path separators or '..' allowed).");
            result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
            return result;
        }

        var model = GetConnectedModel();
        RequireOpenModel();
        var modelPath = model.GetInfo()?.ModelPath ?? "";
        var attrsDir = Path.Combine(modelPath, "attributes");

        var existingNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        lock (ViewAttrGate)
            foreach (var n in SessionLoadedViewAttrs) existingNames.Add(n);
        if (Directory.Exists(attrsDir))
            foreach (var f in Directory.EnumerateFiles(attrsDir, "*.vi"))
                existingNames.Add(Path.GetFileNameWithoutExtension(f));

        bool isCached;
        lock (ViewAttrGate) isCached = SessionLoadedViewAttrs.Contains(name);
        if (isCached && !request.OverwriteCached)
        {
            result.SuggestedName = ViewAttributesCodec.SuggestVersionedName(name, existingNames);
            result.Errors.Add(
                $"View attribute '{name}' was already loaded in this session; Tekla caches view filters by name. " +
                $"Use a new name such as '{result.SuggestedName}' (or set overwriteCached=true).");
            result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
            return result;
        }

        var baseName = string.IsNullOrWhiteSpace(request.BaseFile) ? "standard" : request.BaseFile.Trim();
        var searchDirs = ResolveAttributeSearchDirs(modelPath);
        var baseViPath = FindAttributeFile(searchDirs, baseName + ".vi");
        byte[] baseBytes;
        if (baseViPath != null)
            baseBytes = File.ReadAllBytes(baseViPath);
        else
        {
            result.Warnings.Add($"Base file '{baseName}.vi' not found; starting from minimal CP1251 .vi header.");
            baseBytes = ViewAttributesCodec.EncodeCp1251($"encoding 1251\r\nin_file \"{name}\"\r\nout_file \"standard\"\r\n");
        }

        var overrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (request.Overrides != null)
            foreach (var kv in request.Overrides) overrides[kv.Key] = kv.Value;
        overrides["in_file"] = name;
        var viBytes = ViewAttributesCodec.PatchViBytes(baseBytes, overrides);

        byte[]? filterBytes = null;
        if (request.FilterRules != null)
        {
            filterBytes = ViewAttributesCodec.SerializeFilterRules(request.FilterRules, out var fw);
            result.Warnings.AddRange(fw);
        }
        byte[]? npFilterBytes = null;
        if (request.NeighbourFilterRules != null)
        {
            npFilterBytes = ViewAttributesCodec.SerializeFilterRules(request.NeighbourFilterRules, out var nfw);
            result.Warnings.AddRange(nfw);
        }

        var viOut = Path.Combine(attrsDir, name + ".vi");
        var filterOut = Path.Combine(attrsDir, name + ".vi.filter");
        var npFilterOut = Path.Combine(attrsDir, name + ".vi.npfilter");

        result.WrittenFiles.Add(viOut);
        if (filterBytes != null) result.WrittenFiles.Add(filterOut);
        if (npFilterBytes != null) result.WrittenFiles.Add(npFilterOut);

        if (!apply)
        {
            result.Outcome = WriteOutcome.Planned;
            result.Message = $"Preview: would write {result.WrittenFiles.Count} file(s) under '{attrsDir}'.";
            return result;
        }

        Directory.CreateDirectory(attrsDir);
        File.WriteAllBytes(viOut, viBytes);
        if (filterBytes != null) File.WriteAllBytes(filterOut, filterBytes);
        if (npFilterBytes != null) File.WriteAllBytes(npFilterOut, npFilterBytes);
        result.Outcome = WriteOutcome.Committed;
        result.Message = $"Wrote {result.WrittenFiles.Count} view attribute file(s) under '{attrsDir}'.";
        return result;
    }

    private static List<string> ResolveAttributeSearchDirs(string modelPath)
    {
        var dirs = new List<string>();
        if (!string.IsNullOrWhiteSpace(modelPath)) dirs.Add(Path.Combine(modelPath, "attributes"));
        foreach (var opt in new[] { "XS_FIRM", "XS_PROJECT", "XS_SYSTEM" })
        {
            try
            {
                var val = "";
                if (TS.TeklaStructuresSettings.GetAdvancedOption(opt, ref val) && !string.IsNullOrWhiteSpace(val))
                {
                    foreach (var part in val.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        var trimmed = part.Trim();
                        if (Directory.Exists(trimmed)) dirs.Add(trimmed);
                        var sub = Path.Combine(trimmed, "DrawingSettings");
                        if (Directory.Exists(sub)) dirs.Add(sub);
                        var flt = Path.Combine(trimmed, "DrawingFilters");
                        if (Directory.Exists(flt)) dirs.Add(flt);
                    }
                }
            }
            catch { }
        }
        return dirs;
    }

    private static string? FindAttributeFile(IReadOnlyList<string> dirs, string fileName)
    {
        foreach (var dir in dirs)
        {
            var candidate = Path.Combine(dir, fileName);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }
}
