using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using TeklaMcp.Core;
using TeklaMcp.Core.FileExchange;
using TeklaMcp.Core.Ifc;
using TeklaMcp.Core.Models;
using TeklaMcp.Core.Organizer;

namespace TeklaMcp.Mock;

public sealed partial class MockTeklaModelService
{
    private readonly Dictionary<string, (byte[] Vi, byte[]? Filter, byte[]? NpFilter)> _mockViewAttrs =
        new Dictionary<string, (byte[], byte[]?, byte[]?)>(StringComparer.OrdinalIgnoreCase);

    private readonly HashSet<string> _mockLoadedViewAttrs =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "standard" };

    public TeklaInstanceListResult ListInstances() => new TeklaInstanceListResult
    {
        CurrentChannel = "Tekla.Structures.Model-Console:2023.0.0.0",
        CurrentPid = 12345,
        CompiledTeklaVersion = "mock",
        SwitchingSupported = true,
        Backend = BackendName,
        Instances = new List<TeklaInstanceInfo>
        {
            new TeklaInstanceInfo
            {
                Pid = 12345,
                FileVersion = "2023.0.0.0",
                MajorVersion = 2023,
                WindowTitle = "MockTekla - MockModel.db1",
                MatchesBuildVersion = true,
                IsCurrentTarget = true,
                SwitchingSupported = true,
                PublishedChannels = new List<string> { "Tekla.Structures.Model-Console:2023.0.0.0" },
            },
        },
    };

    public SelectInstanceResult SelectInstance(int? pid, string? channel, string? expectedModelPath)
    {
        var ok = pid == null || pid == 12345;
        return new SelectInstanceResult
        {
            Selected = ok,
            Pid = ok ? 12345 : pid,
            Channel = channel ?? "Tekla.Structures.Model-Console:2023.0.0.0",
            PreviousChannel = "Tekla.Structures.Model-Console:2023.0.0.0",
            ModelName = "MockModel.db1",
            ModelPath = "/mock/MockModel",
            Backend = BackendName,
            Message = ok ? "Selected mock instance." : $"Mock instance PID {pid} not found.",
        };
    }

    public ViewAttributesInfo GetViewAttributes(string name)
    {
        var key = (name ?? "").Trim();
        var info = new ViewAttributesInfo { Name = key, Backend = BackendName };
        if (!ViewAttributesCodec.IsSafeAttributeName(key) || !_mockViewAttrs.TryGetValue(key, out var entry))
        {
            info.Message = $"View attributes '{key}' not found in mock store.";
            return info;
        }
        info.Found = true;
        info.Settings = ViewAttributesCodec.ParseViSettings(entry.Vi);
        if (entry.Filter != null) info.FilterRules = ViewAttributesCodec.ParseFilterRules(entry.Filter);
        if (entry.NpFilter != null) info.NeighbourFilterRules = ViewAttributesCodec.ParseFilterRules(entry.NpFilter);
        return info;
    }

    public ViewAttributesSaveResult SaveViewAttributes(ViewAttributesSaveRequest request, bool apply)
    {
        request = request ?? new ViewAttributesSaveRequest();
        var name = (request.Name ?? "").Trim();
        var result = new ViewAttributesSaveResult { Applied = apply, Name = name, Backend = BackendName };
        if (!ViewAttributesCodec.IsSafeAttributeName(name))
        {
            result.Errors.Add("Invalid attribute name.");
            result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
            return result;
        }
        if (_mockLoadedViewAttrs.Contains(name) && !request.OverwriteCached)
        {
            var existing = new HashSet<string>(_mockLoadedViewAttrs.Concat(_mockViewAttrs.Keys), StringComparer.OrdinalIgnoreCase);
            result.SuggestedName = ViewAttributesCodec.SuggestVersionedName(name, existing);
            result.Errors.Add($"View attribute '{name}' is already loaded in this session; use '{result.SuggestedName}'.");
            result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
            return result;
        }
        var baseRaw = _mockViewAttrs.TryGetValue(request.BaseFile ?? "standard", out var baseEntry)
            ? baseEntry.Vi
            : ViewAttributesCodec.EncodeCp1251($"encoding 1251\r\nin_file \"{name}\"\r\n");
        var overrides = new Dictionary<string, string>(request.Overrides ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase)
        {
            ["in_file"] = name,
        };
        var viBytes = ViewAttributesCodec.PatchViBytes(baseRaw, overrides);
        byte[]? flt = null;
        if (request.FilterRules != null)
        {
            flt = ViewAttributesCodec.SerializeFilterRules(request.FilterRules, out var fw);
            result.Warnings.AddRange(fw);
        }
        byte[]? npf = null;
        if (request.NeighbourFilterRules != null)
        {
            npf = ViewAttributesCodec.SerializeFilterRules(request.NeighbourFilterRules, out var nfw);
            result.Warnings.AddRange(nfw);
        }
        result.WrittenFiles.Add("/mock/MockModel/attributes/" + name + ".vi");
        if (flt != null) result.WrittenFiles.Add("/mock/MockModel/attributes/" + name + ".vi.filter");
        if (npf != null) result.WrittenFiles.Add("/mock/MockModel/attributes/" + name + ".vi.npfilter");

        if (apply)
        {
            _mockViewAttrs[name] = (viBytes, flt, npf);
            result.Outcome = WriteOutcome.Committed;
        }
        else result.Outcome = WriteOutcome.Planned;
        return result;
    }

    public ComponentInspectResult InspectComponent(
        string guid, IReadOnlyList<string>? attributeNames, int childOffset, int childLimit)
    {
        var comp = _components.FirstOrDefault(c => Eq(c.Guid, guid));
        if (comp == null)
            return new ComponentInspectResult { Guid = guid ?? "", Backend = BackendName, Message = "Component not found." };
        return new ComponentInspectResult
        {
            Found = true,
            Guid = comp.Guid,
            Id = comp.Id,
            Type = comp.Type,
            Name = comp.Name,
            Number = comp.Number,
            PrimaryGuid = comp.PrimaryGuid,
            SecondaryGuids = comp.SecondaryGuids.ToList(),
            Attributes = (attributeNames ?? new List<string>()).ToDictionary(a => a, _ => "mock", StringComparer.OrdinalIgnoreCase),
            ChildrenTotal = 0,
            Backend = BackendName,
        };
    }

    public ComponentModifyResult ModifyComponent(
        string guid, string? attributesFile, IReadOnlyList<ComponentAttributeSpec>? attributes, bool apply)
    {
        var comp = _components.FirstOrDefault(c => Eq(c.Guid, guid));
        var result = new ComponentModifyResult { Guid = guid ?? "", Applied = apply, Backend = BackendName };
        if (comp == null)
        {
            result.Errors.Add("Component not found: " + guid);
            result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
            return result;
        }
        result.Name = comp.Name;
        result.Number = comp.Number;
        if (!string.IsNullOrWhiteSpace(attributesFile)) result.AttributesApplied.Add("attributesFile:" + attributesFile);
        foreach (var a in attributes ?? new List<ComponentAttributeSpec>()) result.AttributesApplied.Add(a.Name);
        result.Outcome = apply ? WriteOutcome.Committed : WriteOutcome.Planned;
        return result;
    }

    public ReferenceModelInventoryResult ListReferenceModels(int limit) => new ReferenceModelInventoryResult
    {
        TotalCount = 1,
        Backend = BackendName,
        Models = new List<ReferenceModelInventoryItem>
        {
            new ReferenceModelInventoryItem
            {
                Id = 9001,
                Guid = "mock-ref-model-guid",
                Title = "MockOverlay.ifc",
                Filename = "/mock/MockOverlay.ifc",
                ActiveFilePath = "/mock/MockOverlay.ifc",
                Visibility = true,
                Position = new Point3D(0, 0, 0),
                Scale = 1.0,
            },
        },
    };

    public IdResolutionResult ResolveIds(IReadOnlyList<int> ids)
    {
        var result = new IdResolutionResult { Backend = BackendName };
        var distinct = (ids ?? new List<int>()).Distinct().Take(200).ToList();
        result.RequestedCount = distinct.Count;
        foreach (var id in distinct)
        {
            var found = _objects.FirstOrDefault(o => o.Id == id);
            result.Items.Add(found != null
                ? new ResolvedIdItem { Id = id, Found = true, Guid = found.Guid, Type = found.Type, Name = found.Name }
                : new ResolvedIdItem { Id = id, Found = false });
            if (found != null) result.ResolvedCount++;
        }
        return result;
    }

    public BasePointListResult ListBasePoints() => new BasePointListResult
    {
        ProjectBasePointGuid = "00000000-0000-0000-0000-000000000001",
        CurrentBasePointGuid = "00000000-0000-0000-0000-000000000001",
        Backend = BackendName,
        BasePoints = new List<BasePointInfo>
        {
            new BasePointInfo
            {
                Id = 1,
                Guid = "00000000-0000-0000-0000-000000000001",
                Name = "Project Base Point",
                CoordinateSystem = "Local",
                IsProjectBasePoint = true,
                IsCurrentBasePoint = true,
            },
        },
    };

    public ReferenceConvertResult ConvertReferenceObjects(ReferenceConvertRequest request, bool apply)
    {
        request = request ?? new ReferenceConvertRequest();
        var result = new ReferenceConvertResult { Applied = apply, Backend = BackendName };
        var geoms = GetReferenceGeometry(request.Ids, request.UseSelection, request.Limit, externalGuids: request.ExternalGuids);
        var specs = new List<PartSpec>();
        var idxs = new List<int>();
        foreach (var g in geoms)
        {
            if (string.IsNullOrWhiteSpace(g.Guid) && g.Id == 0) continue;
            result.ScannedCount++;
            var rule = ReferenceConverter.MatchRule(g, request.MappingRules);
            if (rule == null)
            {
                result.SkippedCount++;
                result.Items.Add(new ReferenceConvertItem { SourceId = g.Id, ExternalGuid = g.ExternalGuid, SourceEntity = g.Entity, SourceName = g.Name, SkippedReason = "No rule matched." });
                continue;
            }
            result.MatchedCount++;
            if (ReferenceConverter.TryBuildSpec(g, rule, out var spec, out var item) && spec != null)
            {
                idxs.Add(result.Items.Count);
                specs.Add(spec);
            }
            else result.SkippedCount++;
            result.Items.Add(item);
        }
        if (apply && specs.Count > 0)
        {
            var w = CreateParts(specs, true);
            result.CreatedCount = w.CreatedCount;
            for (var i = 0; i < Math.Min(idxs.Count, w.CreatedGuids.Count); i++)
                result.Items[idxs[i]].CreatedGuid = w.CreatedGuids[i];
            result.Outcome = w.Outcome;
        }
        else result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
        return result;
    }

    public WireframeExportResult ExportWireframe(WireframeExportRequest request, bool apply)
    {
        request = request ?? new WireframeExportRequest();
        var result = new WireframeExportResult { Applied = apply, Backend = BackendName };
        var policy = FilePathPolicy.FromEnvironment("/mock/MockModel");
        if (!policy.TryResolveForWrite(request.Path, new[] { ".json" }, out var fullPath, out var err))
        {
            result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
            result.Errors.Add(err);
            result.Message = err;
            return result;
        }
        result.Path = fullPath;
        var builder = new WireframeBuilder(request.NodeToleranceMm);
        foreach (var o in FindObjects(request.Query ?? new ObjectQuery(), request.MaxObjects))
        {
            result.ScannedObjects++;
            if (o.StartX.HasValue && o.StartY.HasValue && o.StartZ.HasValue &&
                o.EndX.HasValue && o.EndY.HasValue && o.EndZ.HasValue)
            {
                builder.AddMember(
                    o.Guid, o.Id, o.Type, o.Name, o.Profile, o.Material, o.Class, o.Phase,
                    o.AssemblyPos ?? "",
                    new Point3D(o.StartX.Value, o.StartY.Value, o.StartZ.Value),
                    new Point3D(o.EndX.Value, o.EndY.Value, o.EndZ.Value),
                    o.Position?.RotationOffset ?? 0);
            }
        }
        result.NodeCount = builder.NodeCount;
        result.MemberCount = builder.MemberCount;
        if (!apply)
        {
            result.Outcome = WriteOutcome.Planned;
            return result;
        }
        var bytes = Encoding.UTF8.GetBytes(builder.ToJson("MockModel.db1"));
        File.WriteAllBytes(fullPath, bytes);
        result.FileSizeBytes = bytes.Length;
        using (var sha = SHA256.Create())
            result.Sha256 = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        result.Outcome = WriteOutcome.Committed;
        return result;
    }

    public OrganizerTemplateInfo ReadOrganizerTemplate(string path)
    {
        var policy = FilePathPolicy.FromEnvironment("/mock/MockModel");
        if (!policy.TryResolveForRead(path, FilePathPolicy.OrganizerReadExtensions, out var fullPath, out var err))
            throw new InvalidOperationException(err);
        return OrganizerXmlParser.ParsePropertyTemplate(File.ReadAllText(fullPath, Encoding.UTF8), fullPath);
    }

    public OrganizerCategoryTreeResult ReadOrganizerCategory(string path)
    {
        var policy = FilePathPolicy.FromEnvironment("/mock/MockModel");
        if (!policy.TryResolveForRead(path, FilePathPolicy.OrganizerReadExtensions, out var fullPath, out var err))
            throw new InvalidOperationException(err);
        return OrganizerXmlParser.ParseCategoryXml(File.ReadAllText(fullPath, Encoding.UTF8), fullPath);
    }

    public OrganizerAnalysisResult AnalyzeOrganizerScope(OrganizerAnalysisRequest request)
    {
        var tpl = ReadOrganizerTemplate(request.TemplatePath);
        var scope = request.Guids.Count > 0
            ? _objects.Where(o => request.Guids.Any(g => Eq(o.Guid, g))).ToList()
            : (request.UseSelection ? _selectedObjects.ToList() : new List<ModelObjectInfo>());
        var res = new OrganizerAnalysisResult
        {
            TemplateName = tpl.Name,
            ScopeCount = scope.Count,
            MatchedObjects = scope.Count,
            UnsupportedColumns = tpl.Columns.Where(c => !c.Supported).Select(c => c.Name).ToList(),
            GroupByColumns = tpl.Columns.Where(c => c.Supported && c.GroupBy).Select(c => c.Name).ToList(),
            Backend = BackendName,
        };
        foreach (var o in scope.Take(Math.Max(1, request.Limit)))
        {
            var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["guid"] = o.Guid };
            foreach (var col in tpl.Columns.Where(c => c.Supported))
            {
                var p = col.PropertyNames.FirstOrDefault() ?? col.Name;
                if (TryGetAttributeValue(o, p, out var v)) row[col.Name] = v;
            }
            res.Rows.Add(row);
        }
        return res;
    }
}
