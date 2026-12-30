using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using TeklaMcp.Core;
using TeklaMcp.Core.FileExchange;
using TeklaMcp.Core.Models;
using TeklaMcp.Core.Organizer;
using TSM = Tekla.Structures.Model;
using TSMUI = Tekla.Structures.Model.UI;

namespace TeklaMcp.Tekla;

/// <summary>Live-Tekla implementations of <c>tekla_export_wireframe</c> (#48 §6) and read-only Organizer XML tools (#24 Stage 1).</summary>
public sealed partial class TeklaModelService
{
    public WireframeExportResult ExportWireframe(WireframeExportRequest request, bool apply)
    {
        request = request ?? new WireframeExportRequest();
        var result = new WireframeExportResult
        {
            Applied = apply,
            Backend = BackendName,
        };
        var model = GetConnectedModel();
        RequireOpenModel();
        var modelInfo = model.GetInfo();
        var policy = FilePathPolicy.FromEnvironment(modelInfo?.ModelPath);
        if (!policy.TryResolveForWrite(request.Path, new[] { ".json" }, out var fullPath, out var pathError))
        {
            result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
            result.Errors.Add(pathError);
            result.Message = pathError;
            return result;
        }
        result.Path = fullPath;

        var builder = new WireframeBuilder(request.NodeToleranceMm);
        var cap = Math.Max(1, request.MaxObjects);
        var query = request.Query ?? new ObjectQuery();

        InGlobalWorkPlane(model, () =>
        {
            foreach (var mo in EnumerateSource(model, query, partsFallback: true))
            {
                if (result.ScannedObjects >= cap) { result.Truncated = true; break; }
                result.ScannedObjects++;
                var basic = MapBasic(mo);
                if (basic == null || !Matches(basic, query) || !MatchesUda(mo, query)) continue;

                int? phase = mo.GetPhase(out var ph) ? ph.PhaseNumber : (int?)null;
                var asmPos = "";
                mo.GetReportProperty("ASSEMBLY_POS", ref asmPos);

                if (mo is TSM.Beam beam)
                {
                    builder.AddMember(
                        ModelGuid(beam), beam.Identifier.ID, beam.GetType().Name,
                        beam.Name ?? "", beam.Profile?.ProfileString ?? "",
                        beam.Material?.MaterialString ?? "", beam.Class ?? "",
                        phase, asmPos,
                        ToPoint3D(beam.StartPoint), ToPoint3D(beam.EndPoint),
                        beam.Position?.RotationOffset ?? 0.0);
                }
                else if (mo is TSM.PolyBeam poly && poly.Contour?.ContourPoints != null && poly.Contour.ContourPoints.Count >= 2)
                {
                    var pts = poly.Contour.ContourPoints.Cast<object>().OfType<TSM.ContourPoint>().ToList();
                    for (var i = 0; i < pts.Count - 1; i++)
                    {
                        builder.AddMember(
                            ModelGuid(poly), poly.Identifier.ID, poly.GetType().Name,
                            poly.Name ?? "", poly.Profile?.ProfileString ?? "",
                            poly.Material?.MaterialString ?? "", poly.Class ?? "",
                            phase, asmPos,
                            ToPoint3D(pts[i]), ToPoint3D(pts[i + 1]),
                            poly.Position?.RotationOffset ?? 0.0);
                    }
                }
            }
            return 0;
        });

        result.NodeCount = builder.NodeCount;
        result.MemberCount = builder.MemberCount;
        if (!apply)
        {
            result.Outcome = WriteOutcome.Planned;
            result.Message = $"Preview: would write wireframe JSON ({result.NodeCount} nodes, {result.MemberCount} members) to '{fullPath}'.";
            return result;
        }

        try
        {
            var json = builder.ToJson(modelInfo?.ModelName ?? "");
            var bytes = Encoding.UTF8.GetBytes(json);
            File.WriteAllBytes(fullPath, bytes);
            result.FileSizeBytes = bytes.Length;
            using (var sha = SHA256.Create())
                result.Sha256 = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
            result.Outcome = WriteOutcome.Committed;
            result.Message = $"Wireframe JSON written ({result.NodeCount} nodes, {result.MemberCount} members, {bytes.Length} bytes).";
        }
        catch (Exception ex)
        {
            result.Errors.Add(ErrorText.Flatten(ex));
            result.Outcome = WriteOutcome.NotWritten;
            result.Message = ErrorText.Flatten(ex);
        }
        return result;
    }

    public OrganizerTemplateInfo ReadOrganizerTemplate(string path)
    {
        var model = GetConnectedModel();
        var modelPath = model.GetInfo()?.ModelPath ?? "";
        var policy = BuildOrganizerReadPolicy(modelPath);
        if (!policy.TryResolveForRead(path, FilePathPolicy.OrganizerReadExtensions, out var fullPath, out var error))
            throw new InvalidOperationException(error);
        return OrganizerXmlParser.ParsePropertyTemplate(File.ReadAllText(fullPath, Encoding.UTF8), fullPath);
    }

    public OrganizerCategoryTreeResult ReadOrganizerCategory(string path)
    {
        var model = GetConnectedModel();
        var modelPath = model.GetInfo()?.ModelPath ?? "";
        var policy = BuildOrganizerReadPolicy(modelPath);
        if (!policy.TryResolveForRead(path, FilePathPolicy.OrganizerReadExtensions, out var fullPath, out var error))
            throw new InvalidOperationException(error);
        return OrganizerXmlParser.ParseCategoryXml(File.ReadAllText(fullPath, Encoding.UTF8), fullPath);
    }

    public OrganizerAnalysisResult AnalyzeOrganizerScope(OrganizerAnalysisRequest request)
    {
        request = request ?? new OrganizerAnalysisRequest();
        var template = ReadOrganizerTemplate(request.TemplatePath);
        var model = GetConnectedModel();
        RequireOpenModel();
        var info = model.GetInfo();
        ModelPaths.TryReadModelFingerprint(info.ModelPath, info.ModelName, out var fp, out _, out _);

        var result = new OrganizerAnalysisResult
        {
            TemplateName = template.Name,
            ModelFingerprint = fp,
            Backend = BackendName,
        };
        result.Warnings.AddRange(template.Warnings);

        var supportedCols = template.Columns.Where(c => c.Supported).ToList();
        result.UnsupportedColumns = template.Columns.Where(c => !c.Supported).Select(c => c.Name).ToList();
        result.GroupByColumns = supportedCols.Where(c => c.GroupBy).OrderBy(c => c.GroupByIndex).Select(c => c.Name).ToList();

        var targets = new List<TSM.ModelObject>();
        var seen = new HashSet<int>();
        if (request.Guids != null && request.Guids.Count > 0)
        {
            foreach (var g in request.Guids.Distinct(StringComparer.OrdinalIgnoreCase))
                if (TrySelectObjectByGuid(model, g) is TSM.ModelObject mo && seen.Add(mo.Identifier.ID))
                    targets.Add(mo);
        }
        else if (!string.IsNullOrWhiteSpace(request.CategoryPath))
        {
            var tree = ReadOrganizerCategory(request.CategoryPath!);
            result.Warnings.AddRange(tree.Warnings);
            var node = string.IsNullOrWhiteSpace(request.CategoryName)
                ? tree.Roots.FirstOrDefault()
                : OrganizerXmlParser.FindCategoryByName(tree, request.CategoryName);
            if (node == null)
            {
                result.Message = $"Category '{request.CategoryName}' not found in '{request.CategoryPath}'.";
                return result;
            }
            if (!node.HasExplicitMembership)
            {
                result.Message = $"Category '{node.Name}' contains no explicit object GUIDs in the XML export (rules only). Pass guids or useSelection=true.";
                return result;
            }
            foreach (var g in node.ExplicitGuids)
                if (TrySelectObjectByGuid(model, g) is TSM.ModelObject mo && seen.Add(mo.Identifier.ID))
                    targets.Add(mo);
        }
        else if (request.UseSelection)
        {
            var en = new TSMUI.ModelObjectSelector().GetSelectedObjects();
            while (en.MoveNext())
                if (en.Current is TSM.ModelObject mo && seen.Add(mo.Identifier.ID))
                    targets.Add(mo);
        }
        else
        {
            result.Message = "Provide guids, categoryPath with explicit GUID membership, or useSelection=true.";
            return result;
        }

        result.ScopeCount = targets.Count;
        var cap = Math.Max(1, request.Limit);
        var groupMap = new Dictionary<string, OrganizerGroupRow>(StringComparer.OrdinalIgnoreCase);

        foreach (var mo in targets)
        {
            if (result.MatchedObjects >= cap) { result.Truncated = true; break; }
            result.MatchedObjects++;
            var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["guid"] = ModelGuid(mo),
            };
            foreach (var col in supportedCols)
            {
                var prop = col.PropertyNames.FirstOrDefault() ?? col.Name;
                var valStr = "";
                double? numVal = null;
                if (col.ValueType.Equals("Double", StringComparison.OrdinalIgnoreCase) ||
                    col.UnitType.IndexOf("Weight", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    col.UnitType.IndexOf("Length", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    col.UnitType.IndexOf("Area", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    col.UnitType.IndexOf("Volume", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    double dv = 0;
                    if (mo.GetReportProperty(prop, ref dv) || mo.GetUserProperty(prop, ref dv))
                    {
                        numVal = dv;
                        valStr = Math.Round(dv, 3).ToString(CultureInfo.InvariantCulture);
                    }
                }
                else if (col.ValueType.Equals("Integer", StringComparison.OrdinalIgnoreCase))
                {
                    int iv = 0;
                    if (mo.GetReportProperty(prop, ref iv) || mo.GetUserProperty(prop, ref iv))
                    {
                        numVal = iv;
                        valStr = iv.ToString(CultureInfo.InvariantCulture);
                    }
                }
                else
                {
                    string sv = "";
                    if (mo.GetReportProperty(prop, ref sv) || mo.GetUserProperty(prop, ref sv))
                        valStr = sv ?? "";
                }
                row[col.Name] = valStr;
                if (numVal.HasValue)
                {
                    result.Totals[col.Name] = Math.Round(
                        (result.Totals.TryGetValue(col.Name, out var cur) ? cur : 0.0) + numVal.Value, 3);
                }
            }
            if (result.Rows.Count < 100) result.Rows.Add(row);

            if (result.GroupByColumns.Count > 0)
            {
                var gKey = string.Join(" | ", result.GroupByColumns.Select(g => row.TryGetValue(g, out var v) ? v : ""));
                if (!groupMap.TryGetValue(gKey, out var gRow))
                {
                    gRow = new OrganizerGroupRow { Key = gKey };
                    groupMap[gKey] = gRow;
                }
                gRow.Count++;
                foreach (var kv in result.Totals.Keys.ToList())
                {
                    if (row.TryGetValue(kv, out var sv) &&
                        double.TryParse(sv, NumberStyles.Float, CultureInfo.InvariantCulture, out var dv))
                    {
                        gRow.Sums[kv] = Math.Round((gRow.Sums.TryGetValue(kv, out var s) ? s : 0.0) + dv, 3);
                    }
                }
            }
        }
        result.Groups = groupMap.Values.OrderByDescending(g => g.Count).ToList();
        return result;
    }

    private static FilePathPolicy BuildOrganizerReadPolicy(string modelPath)
    {
        var basePolicy = FilePathPolicy.FromEnvironment(modelPath);
        var roots = basePolicy.Roots.ToList();
        if (!string.IsNullOrWhiteSpace(modelPath))
            roots.Add(Path.Combine(modelPath, "ProjectOrganizerData"));
        var binDir = TeklaAssemblyResolver.BinDir;
        if (!string.IsNullOrWhiteSpace(binDir))
        {
            var parent = Directory.GetParent(binDir!);
            if (parent != null)
            {
                var envs = Path.Combine(parent.FullName, "environments");
                if (Directory.Exists(envs)) roots.Add(envs);
            }
        }
        return new FilePathPolicy(roots);
    }
}
