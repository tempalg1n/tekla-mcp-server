using System;
using System.Collections.Generic;
using System.Linq;
using TeklaMcp.Core;
using TeklaMcp.Core.Geometry;
using TeklaMcp.Core.Models;

namespace TeklaMcp.Mock;

/// <summary>
/// Deterministic, in-memory fake of <see cref="ITeklaModelService"/>.
///
/// Purpose: let the MCP server run and be exercised end-to-end on machines without
/// Tekla (e.g. macOS during development). The data is synthetic but structurally
/// realistic — a small steel frame of columns, beams, braces, base plates and bolts —
/// so the read/analyze tools return believable results.
///
/// This implementation contains NO Tekla references and is safe everywhere.
/// </summary>
public sealed partial class MockTeklaModelService : ITeklaModelService
{
    private const string BackendName = "Mock";
    private static readonly string[] DefaultAttributeCandidates =
    {
        "MCP_TAG",
        "MCP_TYPE",
        "RU_FN1_MRK",
        "ASSEMBLY_POS",
        "PROFILE",
        "MATERIAL",
        "NAME",
        "CLASS",
    };

    private readonly List<ModelObjectInfo> _objects = BuildSampleModel();
    private readonly Dictionary<string, Dictionary<string, string>> _udasByGuid =
        new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
    private readonly List<ComponentInfo> _components = new List<ComponentInfo>();
    private readonly List<DrawingInfo> _drawings = BuildSampleDrawings();
    private readonly Dictionary<string, List<DrawingViewInfo>> _drawingViewsByDrawing =
        new Dictionary<string, List<DrawingViewInfo>>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<DrawingObjectInfo>> _drawingObjectsByDrawing =
        new Dictionary<string, List<DrawingObjectInfo>>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<string, string>> _drawingUdasByKey =
        new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
    private List<ModelObjectInfo> _selectedObjects;
    private string? _activeDrawingKey;
    private int _nextId = 100000;

    public MockTeklaModelService()
    {
        _selectedObjects = _objects.Take(3).ToList();
        _activeDrawingKey = _drawings.FirstOrDefault()?.Key;
        foreach (var drawing in _drawings)
        {
            _drawingViewsByDrawing[drawing.Key] = new List<DrawingViewInfo>();
            _drawingObjectsByDrawing[drawing.Key] = new List<DrawingObjectInfo>();
            _drawingUdasByKey[drawing.Key] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
        if (_drawings.Count > 0)
        {
            _drawingUdasByKey[_drawings[0].Key]["DR_TITLE_BLOCK"] = "STD";
            _drawingUdasByKey[_drawings[0].Key]["ru_list"] = "1";
        }
        if (!string.IsNullOrWhiteSpace(_activeDrawingKey))
        {
            _drawingViewsByDrawing[_activeDrawingKey!] = BuildSampleDrawingViews();
            _drawingObjectsByDrawing[_activeDrawingKey!] = BuildSampleDrawingObjects();
        }
        SeedUdas();
        if (_objects.Count >= 2)
        {
            _components.Add(new ComponentInfo
            {
                Guid = "cccccccc-0000-0000-0000-000000000001",
                Id = 80001,
                Type = "Connection",
                Name = "Mock end plate",
                Number = -1,
                PrimaryGuid = _objects[0].Guid,
                SecondaryGuids = new List<string> { _objects[1].Guid },
                UpVector = new Point3D(0, 0, 1),
                AutoDirection = "AUTODIR_NA",
                Status = "OK",
            });
        }
    }

    public ConnectionInfo GetConnectionInfo() => new()
    {
        Connected = true,
        ApiConnected = true,
        ModelOpen = true,
        ModelReady = true,
        ModelName = _modelName,
        ModelPath = _modelPath,
        ModelLastSavedUtc = "2026-12-29T12:00:00Z",
        ModelDbSizeBytes = 1048576,
        ModelFingerprint = "1048576:639341424000000000",
        TeklaVersion = "2026 (mock)",
        Backend = BackendName,
        Message = "Synthetic data — no Tekla involved.",
    };

    public WriteTarget GetWriteTarget() => new()
    {
        ModelName = _modelName,
        ModelPath = _modelPath,
        Note = "Mock backend — no Tekla process.",
    };

    public NumberingStatus GetNumberingStatus(IReadOnlyList<string>? guids)
    {
        // The mock never edits geometry behind its marks, so its numbering is always current.
        var status = new NumberingStatus
        {
            Backend = BackendName,
            ModelName = "MockModel",
            ModelPath = "",
            UpToDateAll = true,
            Notes = { "Mock backend: numbering is always reported as up to date." },
        };
        var requested = (guids ?? new List<string>()).Where(g => !string.IsNullOrWhiteSpace(g)).ToList();
        status.NotChecked = Math.Max(0, requested.Count - NumberingStatus.ObjectLimit);
        foreach (var guid in requested.Take(NumberingStatus.ObjectLimit))
        {
            var obj = GetObjectByGuid(guid);
            if (obj is null)
            {
                status.NotFound++;
                status.Objects.Add(new NumberingObjectStatus { Guid = guid, Found = false });
                continue;
            }
            status.Objects.Add(new NumberingObjectStatus
            {
                Guid = obj.Guid, Found = true, Type = obj.Type, UpToDate = true, AssemblyPos = obj.AssemblyPos,
            });
        }
        return status;
    }

    public ModelSummary GetModelSummary(bool includeWeights = true, int? maxObjects = null)
    {
        var s = new ModelSummary { Backend = BackendName };
        var totalWeight = 0.0;
        foreach (var o in _objects)
        {
            if (maxObjects is int cap && cap > 0 && s.TotalObjects >= cap)
            {
                s.Truncated = true;
                s.Message = $"Scan stopped after {cap} of {_objects.Count} objects (maxObjects); all counts are partial.";
                break;
            }

            s.TotalObjects++;
            Bump(s.CountByType, o.Type);
            Bump(s.CountByClass, o.Class);
            Bump(s.CountByProfile, o.Profile);
            Bump(s.CountByMaterial, o.Material);
            if (includeWeights && o.WeightKg is double w)
            {
                totalWeight += w;
                s.WeightByMaterialKg[o.Material] =
                    s.WeightByMaterialKg.TryGetValue(o.Material, out var cur) ? cur + w : w;
            }
        }
        if (!includeWeights)
            s.Message = (s.Message + " Weights skipped (includeWeights=false).").TrimStart();
        // null (not 0) when weights were skipped — 0 kg would read as a real measurement.
        s.TotalWeightKg = includeWeights ? Math.Round(totalWeight, 1) : (double?)null;
        return s;
    }

    public int CountObjects(ObjectQuery query) => FindObjects(query).Count;

    public IReadOnlyList<ModelObjectInfo> GetAllObjects(int? limit = null) => Limit(_objects, limit);

    public IReadOnlyList<ModelObjectInfo> FindObjects(ObjectQuery query, int? limit = null)
    {
        // Honor "scope = current UI selection" just like the real backend.
        IEnumerable<ModelObjectInfo> q = query.UseSelection ? _selectedObjects : _objects;
        if (query.GuidIn != null && query.GuidIn.Count > 0)
        {
            var guidSet = new HashSet<string>(query.GuidIn.Where(x => !string.IsNullOrWhiteSpace(x)), StringComparer.OrdinalIgnoreCase);
            q = q.Where(o => guidSet.Contains(o.Guid));
        }
        q = q.Where(o => MatchesFilters(o, query));
        return Limit(q.ToList(), limit);
    }

    public ModelObjectInfo? GetObjectByGuid(string guid) =>
        _objects.FirstOrDefault(o => string.Equals(o.Guid, guid, StringComparison.OrdinalIgnoreCase));

    public ObjectUdaResult GetProperties(string guid, IReadOnlyList<string> names)
    {
        var obj = GetObjectByGuid(guid);
        if (obj is null)
            return new ObjectUdaResult { Guid = guid ?? "", Backend = BackendName, Message = "Object not found." };

        var result = new ObjectUdaResult
        {
            Guid = obj.Guid,
            Id = obj.Id,
            Type = obj.Type,
            Backend = BackendName,
        };

        foreach (var name in names)
        {
            if (string.IsNullOrWhiteSpace(name)) continue;
            if (TryGetAttributeValue(obj, name, out var value)) result.Udas[name] = value;
            else result.NotFound.Add(name);
        }

        if (result.NotFound.Count > 0 && result.Udas.Count == 0)
            result.Message =
                "None of the requested names resolved on this " + result.Type +
                ". Report-property names are template names (VOLUME, AREA, ASSEMBLY_POS); " +
                "use tekla_find_attributes_by_value to discover where a known value lives.";

        return result;
    }

    /// <summary>Pretend the user has selected objects in the UI.</summary>
    public IReadOnlyList<ModelObjectInfo> GetSelectedObjects() => _selectedObjects;

    public IReadOnlyList<ReferenceGeometryInfo> GetReferenceGeometry(
        IReadOnlyList<int> ids,
        bool useSelection = false,
        int maxObjects = 20,
        int maxFacesPerObject = 100,
        int maxTotalFaces = 1000,
        int maxTotalPoints = 20000,
        IReadOnlyList<string>? externalGuids = null)
    {
        var requested = ids ?? new List<int>();
        if (externalGuids != null && externalGuids.Count > 0)
            // The mock knows exactly one IFC window; resolve its canonical GUID, reject others.
            requested = externalGuids
                .Select((g, i) => string.Equals(g, "2X_m0ckWindowGuid", StringComparison.Ordinal) ? 901 + i : -1)
                .Where(id => id > 0)
                .ToList();
        else if (useSelection)
            requested = _selectedObjects
                .Where(o => Eq(o.Type, "ReferenceModelObject"))
                .Select(o => o.Id)
                .ToList();

        var rows = new List<ReferenceGeometryInfo>();
        var facesLeft = Math.Max(0, maxTotalFaces);
        var pointsLeft = Math.Max(0, maxTotalPoints);
        foreach (var id in requested.Distinct().Take(Math.Max(0, Math.Min(maxObjects, 100))))
        {
            var includeFace =
                maxFacesPerObject > 0 && facesLeft > 0 && pointsLeft >= 4;
            var row = new ReferenceGeometryInfo
            {
                Id = id,
                Guid = "",
                ExternalGuid = "2X_m0ckWindowGuid",
                Entity = "IFCWINDOW",
                Name = "Mock window",
                ObjectType = "Window",
                ReferenceModelTitle = "Mock architectural IFC",
                ReferenceModelFile = "mock-architecture.ifc",
                OverallWidth = 1200,
                OverallHeight = 1500,
                MinX = 5400,
                MinY = 0,
                MinZ = 900,
                MaxX = 6600,
                MaxY = 200,
                MaxZ = 2400,
                AabbSource = "tekla-faces",
                PlacementOrigin = new Point3D(5400, 0, 900),
                PlacementXAxis = new Point3D(1, 0, 0),
                PlacementYAxis = new Point3D(0, 1, 0),
                PlacementZAxis = new Point3D(0, 0, 1),
                PlacementSource = "ifc-file",
                Truncated = maxFacesPerObject > 0 && !includeFace,
                Faces = includeFace
                    ? new List<ReferenceFaceInfo>
                    {
                        new ReferenceFaceInfo
                        {
                            Points = new List<Point3D>
                            {
                                new Point3D(5400, 0, 900),
                                new Point3D(6600, 0, 900),
                                new Point3D(6600, 0, 2400),
                                new Point3D(5400, 0, 2400),
                            },
                        },
                    }
                    : new List<ReferenceFaceInfo>(),
                Attributes = new Dictionary<string, string>
                {
                    ["GlobalId"] = "2X_m0ckWindowGuid",
                    ["Entity"] = "IFCWINDOW",
                    ["OverallWidth"] = "1200",
                    ["OverallHeight"] = "1500",
                },
            };
            if (includeFace)
            {
                facesLeft--;
                pointsLeft -= 4;
            }
            rows.Add(row);
        }
        return rows;
    }

    public SelectionResult SelectObjects(ObjectQuery query, int? limit = null)
    {
        _selectedObjects = FindObjects(query, limit).ToList();
        return new SelectionResult
        {
            SelectedCount = _selectedObjects.Count,
            Preview = _selectedObjects.Take(20).ToList(),
            Backend = BackendName,
        };
    }

    public AttributeSearchResult FindAttributesByValue(
        string value,
        IReadOnlyList<string>? candidateAttributeNames = null,
        bool exactMatch = false,
        int? objectLimit = 2000,
        int? resultLimit = 50,
        bool partsOnly = true,
        bool useSelection = false)
    {
        var search = new AttributeSearchResult { Backend = BackendName };
        if (string.IsNullOrWhiteSpace(value))
        {
            search.Message = "Empty search value — nothing scanned.";
            return search;
        }

        var candidates = BuildAttributeCandidateList(candidateAttributeNames);
        search.CandidatesTried = candidates.Count;
        var source = ScopedObjects(useSelection, partsOnly).ToList();
        var objects = Limit(source, objectLimit);
        search.ScannedObjects = objects.Count;
        search.Truncated = objects.Count < source.Count;
        var matches = new Dictionary<string, AttributeValueMatch>(StringComparer.OrdinalIgnoreCase);

        foreach (var obj in objects)
        {
            foreach (var attributeName in candidates)
            {
                if (!TryGetAttributeValue(obj, attributeName, out var attrValue)) continue;
                if (!ValueMatches(attrValue, value, exactMatch)) continue;

                if (!matches.TryGetValue(attributeName, out var row))
                {
                    row = new AttributeValueMatch { AttributeName = attributeName };
                    matches[attributeName] = row;
                }

                row.MatchCount++;
                if (!row.MatchedValues.Any(v => Eq(v, attrValue)) && row.MatchedValues.Count < 5)
                    row.MatchedValues.Add(attrValue);
                if (row.SampleGuids.Count < 5)
                    row.SampleGuids.Add(obj.Guid);
            }
        }

        var scope = useSelection ? "current UI selection" : (partsOnly ? "parts" : "all objects");
        search.Message = search.Truncated
            ? $"Scanned the first {search.ScannedObjects} {scope} (objectLimit) against {search.CandidatesTried} candidate names; " +
              "an empty result means NOT FOUND IN THIS SAMPLE, not absent — raise objectLimit or narrow the query to be sure."
            : $"Scanned all {search.ScannedObjects} {scope} against {search.CandidatesTried} candidate names.";
        if (matches.Count == 0 && !search.Truncated)
            search.Message += " The value is absent from the tried candidates in this scope — " +
                              "tekla_discover_udas can enumerate the fields that actually exist.";

        var ordered = matches.Values
            .OrderByDescending(x => x.MatchCount)
            .ThenBy(x => x.AttributeName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (resultLimit is int n && n > 0 && ordered.Count > n)
            ordered = ordered.Take(n).ToList();

        search.Matches = ordered;
        return search;
    }

    public AggregationResult AggregateBy(
        ObjectQuery query,
        string? groupBy,
        int? limit = 100,
        string? cursor = null,
        int? maxObjects = null,
        bool partsOnly = true)
    {
        var result = new AggregationResult { Backend = BackendName };
        if (!Aggregation.TryParseGroupKey(groupBy, out var mode, out var keyName, out var normalized, out var error))
        {
            result.Message = error;
            return result;
        }
        result.GroupBy = normalized;

        if (!Aggregation.TryParseCursor(cursor, out var skip, out var cursorError))
        {
            result.Message = cursorError;
            return result;
        }

        query ??= new ObjectQuery();
        // Source mirrors the real backend: selection > explicit type > parts chain > all.
        var source = query.UseSelection
            ? (IEnumerable<ModelObjectInfo>)_selectedObjects
            : partsOnly && string.IsNullOrWhiteSpace(query.Type)
                ? _objects.Where(o => PartTypeNames.Contains(o.Type))
                : _objects;

        var agg = new Dictionary<string, double[]>(StringComparer.Ordinal);
        long skipped = 0;
        var stoppedEarly = false;

        foreach (var obj in source)
        {
            if (skipped < skip) { skipped++; continue; }
            if (maxObjects is int cap && cap > 0 && result.ScannedObjects >= cap)
            {
                stoppedEarly = true;
                break;
            }
            result.ScannedObjects++;

            if (!MatchesFilters(obj, query)) continue;
            result.MatchedObjects++;

            var key = Aggregation.NormalizeKey(ReadGroupKey(obj, mode, keyName));
            Aggregation.Accumulate(agg, key, obj.WeightKg);
            if (obj.WeightKg is double w)
            {
                result.ObjectsWithWeight++;
                result.TotalWeightKg += w;
            }
        }

        result.TotalWeightKg = Math.Round(result.TotalWeightKg, 2);
        result.Rows = Aggregation.BuildRows(agg, limit, result);
        result.Truncated = stoppedEarly;
        if (stoppedEarly)
        {
            result.NextCursor = (skip + result.ScannedObjects).ToString();
            result.Message = Aggregation.Append(result.Message,
                $"Partial page: stopped after {result.ScannedObjects} source objects (maxObjects). " +
                "Repeat the call with cursor=NextCursor and the SAME filters, then merge rows by key — pages cover disjoint slices.");
        }
        else if (skip > 0 && result.ScannedObjects == 0)
        {
            result.Message = Aggregation.Append(result.Message,
                "Cursor points at or beyond the end of the source — nothing left to scan.");
        }

        return result;
    }

    public UdaDiscoveryResult DiscoverUdas(
        ObjectQuery query,
        int sampleSize = 200,
        int topValuesPerField = 5,
        bool partsOnly = true)
    {
        var result = new UdaDiscoveryResult { Backend = BackendName };
        if (sampleSize <= 0) sampleSize = 200;
        if (topValuesPerField <= 0) topValuesPerField = 5;

        query ??= new ObjectQuery();
        var chunked = !query.UseSelection && string.IsNullOrWhiteSpace(query.Type) && partsOnly;
        var scoped = ScopedObjects(query.UseSelection, partsOnly && string.IsNullOrWhiteSpace(query.Type));
        var sources = chunked
            ? scoped.GroupBy(o => o.Type ?? "", StringComparer.OrdinalIgnoreCase)
                .Select(g => (IEnumerable<ModelObjectInfo>)g)
                .ToList()
            : new List<IEnumerable<ModelObjectInfo>> { scoped };
        var sample = Aggregation.SampleRoundRobin(
            sources, sampleSize, o => MatchesFilters(o, query), out var truncated);
        result.SampledObjects = sample.Count;
        result.Truncated = truncated;

        var valueCounts = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
        foreach (var obj in sample)
        {
            if (!_udasByGuid.TryGetValue(obj.Guid, out var udas)) continue;
            foreach (var kv in udas)
            {
                var value = (kv.Value ?? "").Trim();
                if (value.Length == 0) continue; // empty string = unset field

                if (!valueCounts.TryGetValue(kv.Key, out var counts))
                {
                    counts = new Dictionary<string, int>(StringComparer.Ordinal);
                    valueCounts[kv.Key] = counts;
                }
                counts[value] = counts.TryGetValue(value, out var c) ? c + 1 : 1;
            }
        }

        result.Fields = valueCounts
            .Select(kv => new UdaFieldStat
            {
                Name = kv.Key,
                ObjectCount = kv.Value.Values.Sum(),
                DistinctValueCount = kv.Value.Count,
                TopValues = kv.Value
                    .OrderByDescending(v => v.Value)
                    .ThenBy(v => v.Key, StringComparer.OrdinalIgnoreCase)
                    .Take(topValuesPerField)
                    .Select(v => new UdaValueCount { Value = v.Key, Count = v.Value })
                    .ToList(),
            })
            .OrderByDescending(f => f.ObjectCount)
            .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var scope = query.UseSelection ? "current UI selection" : (partsOnly ? "parts" : "all objects");
        result.Message = $"Sampled {result.SampledObjects} objects ({scope}).";
        if (result.Truncated)
            result.Message += " SAMPLE ONLY — fields carried exclusively by unsampled objects are invisible here; " +
                              "verify a specific field with a filtered count before concluding it is absent.";
        return result;
    }

    public ProfileConnectionSummary AnalyzeConnectionsForProfile(string profile, double toleranceMm = 50, int? limit = 1000)
    {
        var source = FindObjects(new ObjectQuery { Profile = profile, Type = "Beam" }, limit)
            .Where(o => o.StartX.HasValue && o.StartY.HasValue && o.StartZ.HasValue &&
                        o.EndX.HasValue && o.EndY.HasValue && o.EndZ.HasValue)
            .ToList();
        var all = _objects;
        var signatures = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var beam in source)
        {
            AddConnectionSignature(beam, all, toleranceMm, true, signatures);
            AddConnectionSignature(beam, all, toleranceMm, false, signatures);
        }

        var rows = signatures
            .Select(kv => new ProfileConnectionType { Signature = kv.Key, Occurrences = kv.Value })
            .OrderByDescending(r => r.Occurrences)
            .ThenBy(r => r.Signature, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new ProfileConnectionSummary
        {
            SourceProfile = profile ?? "",
            SourceObjects = source.Count,
            UniqueConnectionTypes = rows.Count,
            ToleranceMm = toleranceMm,
            ConnectionTypes = rows,
        };
    }

    public ObjectUdaResult GetObjectUdas(string guid, IReadOnlyList<string> udaNames)
    {
        var obj = GetObjectByGuid(guid);
        if (obj is null)
            return new ObjectUdaResult
            {
                Guid = guid,
                Backend = BackendName,
                Message = "Object not found.",
            };

        _udasByGuid.TryGetValue(obj.Guid, out var objectUdas);
        objectUdas ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var result = new ObjectUdaResult
        {
            Guid = obj.Guid,
            Id = obj.Id,
            Type = obj.Type,
            Backend = BackendName,
        };

        foreach (var name in udaNames)
        {
            if (string.IsNullOrWhiteSpace(name)) continue;
            if (objectUdas.TryGetValue(name, out var value))
                result.Udas[name] = value;
        }

        return result;
    }

    public UdaOperationResult SetObjectUdas(string guid, IReadOnlyDictionary<string, string> updates, bool apply)
    {
        var obj = GetObjectByGuid(guid);
        if (obj is null)
            return new UdaOperationResult
            {
                Applied = apply,
                Backend = BackendName,
                Message = "Object not found.",
            };

        var result = new UdaOperationResult
        {
            Applied = apply,
            MatchedObjects = 1,
            Backend = BackendName,
            Preview = new List<ModelObjectInfo> { obj },
        };

        if (!apply)
            return result;

        if (!_udasByGuid.TryGetValue(obj.Guid, out var objectUdas))
        {
            objectUdas = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            _udasByGuid[obj.Guid] = objectUdas;
        }

        foreach (var kv in updates)
        {
            if (string.IsNullOrWhiteSpace(kv.Key)) continue;
            objectUdas[kv.Key] = kv.Value ?? "";
            result.UpdatedFields++;
        }

        result.UpdatedObjects = result.UpdatedFields > 0 ? 1 : 0;
        return result;
    }

    public UdaOperationResult SetUdas(
        ObjectQuery query,
        IReadOnlyDictionary<string, string> updates,
        bool apply,
        int? limit = null)
    {
        var matched = FindObjects(query, limit).ToList();
        var result = new UdaOperationResult
        {
            Applied = apply,
            MatchedObjects = matched.Count,
            Backend = BackendName,
            Preview = matched.Take(20).ToList(),
        };

        if (!apply) return result;

        foreach (var obj in matched)
        {
            if (!_udasByGuid.TryGetValue(obj.Guid, out var objectUdas))
            {
                objectUdas = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                _udasByGuid[obj.Guid] = objectUdas;
            }

            var changed = 0;
            foreach (var kv in updates)
            {
                if (string.IsNullOrWhiteSpace(kv.Key)) continue;
                objectUdas[kv.Key] = kv.Value ?? "";
                changed++;
            }

            if (changed <= 0) continue;
            result.UpdatedObjects++;
            result.UpdatedFields += changed;
        }

        return result;
    }

    // -- Geometry / grids ---------------------------------------------------------------

    private static readonly List<GridLineInfo> Grids = new List<GridLineInfo>
    {
        new GridLineInfo { Axis = "X", Label = "1", Coordinate = 0 },
        new GridLineInfo { Axis = "X", Label = "2", Coordinate = 6000 },
        new GridLineInfo { Axis = "X", Label = "3", Coordinate = 12000 },
        new GridLineInfo { Axis = "Y", Label = "А", Coordinate = 0 },
        new GridLineInfo { Axis = "Y", Label = "Б", Coordinate = 6000 },
        new GridLineInfo { Axis = "Y", Label = "Д", Coordinate = 12000 },
    };

    public IReadOnlyList<GridLineInfo> GetGrids() => Grids;

    public PointResult ResolvePoint(string axisXLabel, string axisYLabel, double z) =>
        TeklaMcp.Core.Geometry.GridMath.Resolve(Grids, axisXLabel, axisYLabel, z);

    // -- Mutations ----------------------------------------------------------------------

    public WriteResult CreateParts(IReadOnlyList<PartSpec> specs, bool apply)
    {
        var result = new WriteResult { Operation = "create", Applied = apply, Backend = BackendName };
        if (specs == null || specs.Count == 0) { result.Message = "No specs provided."; return result; }

        foreach (var spec in specs)
        {
            var guid = apply ? Guid.NewGuid().ToString() : "(preview)";
            var info = MakeInfoFromSpec(spec, guid, apply ? _nextId++ : 0);
            result.PlannedCount++;
            if (result.Preview.Count < 20) result.Preview.Add(info);

            if (!apply) continue;
            _objects.Add(info);
            _udasByGuid[guid] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["MCP_ORIGIN"] = "mcp:create",
            };
            result.CreatedCount++;
            result.CreatedGuids.Add(guid);
        }
        return result;
    }

    public WriteResult ModifyParts(IReadOnlyList<PartModification> modifications, bool apply)
    {
        var result = new WriteResult { Operation = "modify", Applied = apply, Backend = BackendName };
        if (modifications == null || modifications.Count == 0) { result.Message = "No modifications provided."; return result; }

        var check = new PartWriteCheck.Batch();
        foreach (var mod in modifications)
        {
            var obj = GetObjectByGuid(mod.Guid);
            if (obj is null) { result.Errors.Add($"Not found: {mod.Guid}"); continue; }

            result.PlannedCount++;
            if (!apply)
            {
                PartPosition? matchedPos = null;
                if (!string.IsNullOrWhiteSpace(mod.MatchPositionGuid))
                {
                    var sourcePart = GetObjectByGuid(mod.MatchPositionGuid!);
                    if (sourcePart == null)
                    {
                        result.Errors.Add($"Position source part not found: {mod.MatchPositionGuid}");
                        continue;
                    }
                    matchedPos = sourcePart.Position;
                }
                if (result.Preview.Count < 20)
                    result.Preview.Add(PartWriteCheck.ApplyPreview(obj, mod, matchedPos));
                continue;
            }
            if (result.Preview.Count < 20) result.Preview.Add(obj);

            PartWriteCheck.ExpectedEnds(
                mod,
                obj.StartX.HasValue ? new Point3D(obj.StartX.Value, obj.StartY ?? 0, obj.StartZ ?? 0) : null,
                obj.EndX.HasValue ? new Point3D(obj.EndX.Value, obj.EndY ?? 0, obj.EndZ ?? 0) : null,
                out var expectedStart, out var expectedEnd);
            // Blank fields are left alone, as in the live backend.
            if (!string.IsNullOrWhiteSpace(mod.Profile)) obj.Profile = mod.Profile!;
            if (!string.IsNullOrWhiteSpace(mod.Material)) obj.Material = mod.Material!;
            if (!string.IsNullOrWhiteSpace(mod.Class)) obj.Class = mod.Class!;
            if (!string.IsNullOrWhiteSpace(mod.Name)) obj.Name = mod.Name!;
            if (mod.Phase.HasValue) obj.Phase = mod.Phase.Value;
            if (!string.IsNullOrWhiteSpace(mod.PartPrefix)) obj.PartPrefix = mod.PartPrefix!.Trim();
            if (mod.PartStartNumber.HasValue) obj.PartStartNumber = mod.PartStartNumber.Value;
            if (!string.IsNullOrWhiteSpace(mod.AssemblyPrefix)) obj.AssemblyPrefix = mod.AssemblyPrefix!.Trim();
            if (mod.AssemblyStartNumber.HasValue) obj.AssemblyStartNumber = mod.AssemblyStartNumber.Value;
            var position = ResolveMockPosition(mod.MatchPositionGuid, mod.Position, obj.Position);
            if (position != null) obj.Position = position;
            if (mod.SwapHandles) SwapEnds(obj);
            if (mod.NewStart != null) { obj.StartX = mod.NewStart.X; obj.StartY = mod.NewStart.Y; obj.StartZ = mod.NewStart.Z; }
            if (mod.NewEnd != null) { obj.EndX = mod.NewEnd.X; obj.EndY = mod.NewEnd.Y; obj.EndZ = mod.NewEnd.Z; }
            Recenter(obj);
            StampOrigin(obj.Guid, "mcp:modify");
            result.ModifiedCount++;
            check.Add(mod, obj, expectedStart, expectedEnd);
        }
        if (apply)
        {
            result.Verification = check.Build();
            result.Errors.AddRange(check.Errors);
        }
        result.PreviewTotal = apply ? result.ModifiedCount : result.PlannedCount;
        result.PreviewTruncated = result.Preview.Count < result.PreviewTotal;
        return result;
    }

    public IReadOnlyList<ComponentInfo> GetConnections(string partGuid, bool includeChildren = true) =>
        _components
            .Where(c => Eq(c.PrimaryGuid, partGuid) ||
                        c.SecondaryGuids.Any(g => Eq(g, partGuid)))
            .ToList();

    public void ReadConnectionChildren(IReadOnlyList<ComponentInfo> components)
    {
        // Mock component rows already hold their child summary in memory.
    }

    public WriteResult CreateConnections(IReadOnlyList<ConnectionSpec> specs, bool apply)
    {
        var result = new WriteResult
        {
            Operation = "create_connections",
            Applied = apply,
            Backend = BackendName,
        };
        if (specs == null || specs.Count == 0)
        {
            result.Message = "No connection specs provided.";
            return result;
        }

        var plannedReplacements = 0;
        foreach (var spec in specs)
        {
            result.PlannedCount++;
            var primary = GetObjectByGuid(spec.PrimaryGuid);
            var secondaries = spec.SecondaryGuids
                .Select(GetObjectByGuid)
                .Where(o => o != null)
                .ToList();
            if (primary == null)
            {
                result.Errors.Add("Primary not found: " + spec.PrimaryGuid);
                continue;
            }
            if (secondaries.Count != spec.SecondaryGuids.Count)
            {
                result.Errors.Add("One or more secondary objects were not found.");
                continue;
            }
            // Tekla refuses a second connection on an occupied primary/secondary pair, so a
            // node-type swap is delete + insert. Mirror that here.
            var doomed = spec.ReplaceExisting
                ? FindComponentsOnPair(spec.PrimaryGuid, spec.SecondaryGuids)
                : new List<ComponentInfo>();
            plannedReplacements += doomed.Count;

            var id = apply ? _nextId++ : 0;
            var guid = apply ? Guid.NewGuid().ToString() : "(preview)";
            var component = new ComponentInfo
            {
                Guid = guid,
                Id = id,
                Type = "Connection",
                Name = spec.Name ?? "",
                Number = spec.Number,
                PrimaryGuid = spec.PrimaryGuid,
                SecondaryGuids = spec.SecondaryGuids.ToList(),
                UpVector = spec.UpVector,
                AutoDirection = NormalizeAutoDirection(spec.AutoDirection),
                Status = "OK",
            };
            if (result.ComponentPreview.Count < 20) result.ComponentPreview.Add(component);
            if (!apply) continue;

            foreach (var existing in doomed)
            {
                _components.Remove(existing);
                result.DeletedCount++;
            }

            _components.Add(component);
            result.CreatedCount++;
            result.CreatedGuids.Add(guid);
            result.CreatedIds.Add(id);
        }

        if (plannedReplacements > 0)
            result.Message = apply
                ? "Replace mode: deleted " + result.DeletedCount +
                  " existing component(s) on the targeted pair(s) before inserting."
                : "Replace mode: " + plannedReplacements +
                  " existing component(s) on the targeted pair(s) would be deleted first.";

        return result;
    }

    public WriteResult ModifyConnections(
        IReadOnlyList<ConnectionModification> modifications, bool apply)
    {
        var result = new WriteResult
        {
            Operation = "modify_connections",
            Applied = apply,
            Backend = BackendName,
        };
        if (modifications == null || modifications.Count == 0)
        {
            result.Message = "No connection modifications provided.";
            return result;
        }

        foreach (var mod in modifications)
        {
            result.PlannedCount++;
            var component = _components.FirstOrDefault(c =>
                (!string.IsNullOrWhiteSpace(mod.Guid) && Eq(c.Guid, mod.Guid)) ||
                (mod.Id.HasValue && mod.Id.Value != 0 && c.Id == mod.Id.Value));
            if (component == null)
            {
                result.Errors.Add("Connection not found: " +
                    (string.IsNullOrWhiteSpace(mod.Guid) ? "id " + (mod.Id ?? 0) : mod.Guid));
                continue;
            }

            // An explicit up vector only persists under AUTODIR_NA, so it selects that mode
            // unless the caller named one. See ConnectionModification for the live evidence.
            var autoDirection = !string.IsNullOrWhiteSpace(mod.AutoDirection)
                ? NormalizeAutoDirection(mod.AutoDirection)
                : (mod.UpVector != null ? "AUTODIR_NA" : component.AutoDirection);
            var vectorSticks = mod.UpVector != null && Eq(autoDirection, "AUTODIR_NA");

            if (!apply)
            {
                if (result.ComponentPreview.Count < 20)
                    result.ComponentPreview.Add(new ComponentInfo
                    {
                        Guid = component.Guid,
                        Id = component.Id,
                        Type = component.Type,
                        Name = component.Name,
                        Number = component.Number,
                        PrimaryGuid = component.PrimaryGuid,
                        SecondaryGuids = component.SecondaryGuids.ToList(),
                        UpVector = vectorSticks ? mod.UpVector : component.UpVector,
                        AutoDirection = autoDirection,
                        Status = component.Status,
                    });
                continue;
            }

            component.AutoDirection = autoDirection;
            // Mirror the live quirk: under any non-NA mode Tekla recomputes the vector and the
            // written value is silently dropped, even though Modify() reports success.
            if (vectorSticks) component.UpVector = mod.UpVector;
            StampOrigin(component.Guid, "mcp:modify_connection");
            result.ModifiedCount++;
            if (result.ComponentPreview.Count < 20) result.ComponentPreview.Add(component);
        }
        return result;
    }

    private List<ComponentInfo> FindComponentsOnPair(
        string primaryGuid, IReadOnlyList<string> secondaryGuids) =>
        _components
            .Where(c => Eq(c.PrimaryGuid, primaryGuid) &&
                        c.SecondaryGuids.Any(g => secondaryGuids.Any(s => Eq(g, s))))
            .ToList();

    private static string NormalizeAutoDirection(string? value)
    {
        var normalized = string.IsNullOrWhiteSpace(value) ? "AUTODIR_NA" : value!.Trim();
        if (!normalized.StartsWith("AUTODIR_", StringComparison.OrdinalIgnoreCase))
            normalized = "AUTODIR_" + normalized;
        return normalized.ToUpperInvariant();
    }

    public WriteResult DeleteObjects(ObjectQuery query, bool apply, int? limit = null)
    {
        var matched = FindObjects(query, limit).ToList();
        var result = new WriteResult
        {
            Operation = "delete",
            Applied = apply,
            Backend = BackendName,
            PlannedCount = matched.Count,
            Preview = matched.Take(20).ToList(),
        };
        if (!apply) return result;

        foreach (var obj in matched)
        {
            _objects.RemoveAll(o => string.Equals(o.Guid, obj.Guid, StringComparison.OrdinalIgnoreCase));
            _udasByGuid.Remove(obj.Guid);
            result.DeletedCount++;
        }
        return result;
    }

    // -- Script escape hatch --------------------------------------------------------------

    // ---------------------------------------------------------------- drawings ----

    public DrawingStatusInfo GetDrawingStatus(IReadOnlyList<string>? udaNames = null)
    {
        var active = _drawings.FirstOrDefault(d =>
            string.Equals(d.Key, _activeDrawingKey, StringComparison.OrdinalIgnoreCase));
        foreach (var drawing in _drawings)
            drawing.IsActive = ReferenceEquals(drawing, active);
        return new DrawingStatusInfo
        {
            Connected = true,
            AnyDrawingOpen = active != null,
            ActiveDrawing = active != null ? CloneDrawingWithUdas(active, udaNames) : null,
            UnsavedMcpWrites = active != null ? _drawingSaves.UnsavedWrites : 0,
            Backend = BackendName,
            Message = "Synthetic drawing data — no Tekla involved.",
        };
    }

    public IReadOnlyList<DrawingInfo> FindDrawings(DrawingQuery query, int? limit = null)
    {
        query = query ?? new DrawingQuery();
        foreach (var drawing in _drawings)
            drawing.IsActive = string.Equals(drawing.Key, _activeDrawingKey, StringComparison.OrdinalIgnoreCase);

        IEnumerable<DrawingInfo> rows = _drawings;
        if (query.ActiveOnly) rows = rows.Where(d => d.IsActive);
        if (query.SelectedOnly) rows = rows.Take(Math.Min(2, _drawings.Count));
        if (query.KeyIn != null && query.KeyIn.Count > 0)
        {
            var validKeys = query.KeyIn.Where(k => !string.IsNullOrWhiteSpace(k)).ToList();
            if (validKeys.Count == 0) return new List<DrawingInfo>();
            var keys = new HashSet<string>(validKeys, StringComparer.OrdinalIgnoreCase);
            rows = rows.Where(d => keys.Contains(d.Key));
        }
        if (!string.IsNullOrWhiteSpace(query.Type))
            rows = rows.Where(d => DrawingTypeMatches(d.Type, query.Type!));
        if (!string.IsNullOrWhiteSpace(query.MarkContains))
            rows = rows.Where(d => Contains(d.Mark, query.MarkContains));
        if (!string.IsNullOrWhiteSpace(query.NameContains))
            rows = rows.Where(d => Contains(d.Name, query.NameContains));
        if (!string.IsNullOrWhiteSpace(query.TitleContains))
            rows = rows.Where(d => Contains(d.Title1 + "\n" + d.Title2 + "\n" + d.Title3, query.TitleContains));
        if (!string.IsNullOrWhiteSpace(query.AssociatedModelGuid))
            rows = rows.Where(d => Eq(d.AssociatedModelGuid, query.AssociatedModelGuid));
        if (!string.IsNullOrWhiteSpace(query.UpToDateStatusContains))
            rows = rows.Where(d => Contains(d.UpToDateStatus, query.UpToDateStatusContains));
        if (query.IsIssued.HasValue) rows = rows.Where(d => d.IsIssued == query.IsIssued.Value);
        if (query.IsLocked.HasValue) rows = rows.Where(d => d.IsLocked == query.IsLocked.Value);
        if (query.IsReadyForIssue.HasValue)
            rows = rows.Where(d => d.IsReadyForIssue == query.IsReadyForIssue.Value);

        var matched = Limit(rows.ToList(), limit);
        if (query.UdaNames != null && query.UdaNames.Count > 0)
            return matched.Select(d => CloneDrawingWithUdas(d, query.UdaNames)).ToList();
        return matched;
    }

    public DrawingModelObjectResult GetDrawingModelObjects(
        string keyOrMark,
        int offset = 0,
        int limit = 500)
    {
        var result = new DrawingModelObjectResult
        {
            Backend = BackendName,
            Offset = Math.Max(0, offset),
        };
        var drawing = ResolveMockDrawing(keyOrMark);
        if (drawing == null)
        {
            result.Message = "Drawing not found or key/mark is ambiguous.";
            return result;
        }
        List<TeklaIdentifierInfo> identifiers;
        if (!string.IsNullOrWhiteSpace(drawing.AssociatedModelGuid))
            identifiers = new List<TeklaIdentifierInfo>
            {
                new TeklaIdentifierInfo
                {
                    Id = _objects.FirstOrDefault(o => Eq(o.Guid, drawing.AssociatedModelGuid))?.Id ?? 0,
                    Guid = drawing.AssociatedModelGuid,
                    Key = (_objects.FirstOrDefault(o =>
                        Eq(o.Guid, drawing.AssociatedModelGuid))?.Id ?? 0) + ":0",
                },
            };
        else
            identifiers = _objects.Take(8).Select(o => new TeklaIdentifierInfo
            {
                Id = o.Id,
                Guid = o.Guid,
                Key = o.Id + ":0",
            }).ToList();
        result.TotalCount = identifiers.Count;
        var cap = Math.Max(0, Math.Min(limit, 5000));
        result.Items = identifiers.Skip(result.Offset).Take(cap).ToList();
        result.ReturnedCount = result.Items.Count;
        result.Truncated = result.Offset + result.ReturnedCount < result.TotalCount;
        return result;
    }

    public DrawingSheetInfo GetDrawingSheet()
    {
        var active = ResolveMockDrawing(_activeDrawingKey ?? "");
        if (active == null)
            return new DrawingSheetInfo
            {
                Backend = BackendName,
                Message = "No active drawing.",
            };

        return new DrawingSheetInfo
        {
            Available = true,
            DrawingKey = active.Key,
            Origin = new Point3D(0, 0, 0),
            FrameOrigin = new Point3D(0, 0, 0),
            Width = 841,
            Height = 594,
            SizeDefinitionMode = "SpecifiedSize",
            AutoSizeOptions = "CalculatedAndFixedSizes",
            LayoutSheetWidth = 841,
            LayoutSheetHeight = 594,
            Backend = BackendName,
        };
    }

    public IReadOnlyList<DrawingViewInfo> GetDrawingViews() =>
        string.IsNullOrWhiteSpace(_activeDrawingKey)
            ? new List<DrawingViewInfo>()
            : GetActiveMockDrawingViews().ToList();

    public IReadOnlyList<DrawingObjectInfo> FindDrawingObjects(
        DrawingObjectQuery query,
        int? limit = null)
    {
        if (string.IsNullOrWhiteSpace(_activeDrawingKey))
            return new List<DrawingObjectInfo>();

        query = query ?? new DrawingObjectQuery();
        var activeObjects = GetActiveMockDrawingObjects();
        IEnumerable<DrawingObjectInfo> rows = query.UseSelection
            ? activeObjects.Take(Math.Min(2, activeObjects.Count))
            : activeObjects;
        if (query.IndexIn != null && query.IndexIn.Count > 0)
        {
            var indices = new HashSet<int>(query.IndexIn);
            rows = rows.Where(o => indices.Contains(o.Index));
        }
        if (query.ObjectIds != null && query.ObjectIds.Count > 0)
            rows = rows.Where(o => query.ObjectIds.Any(id =>
                id.Id == o.ObjectId && id.Id2 == o.ObjectId2));
        if (query.TypeIn != null && query.TypeIn.Count > 0)
        {
            var validTypes = query.TypeIn.Where(t => !string.IsNullOrWhiteSpace(t)).ToList();
            if (validTypes.Count == 0) return new List<DrawingObjectInfo>();
            var types = new HashSet<string>(validTypes, StringComparer.OrdinalIgnoreCase);
            rows = rows.Where(o => types.Contains(o.Type));
        }
        if (query.ViewIndex.HasValue) rows = rows.Where(o => o.ViewIndex == query.ViewIndex.Value);
        if (query.ViewId.HasValue)
            rows = rows.Where(o => o.ViewId == query.ViewId.Value &&
                                   (!query.ViewId2.HasValue || o.ViewId2 == query.ViewId2.Value));
        if (!string.IsNullOrWhiteSpace(query.ModelGuid))
            rows = rows.Where(o => Eq(o.ModelGuid, query.ModelGuid));
        if (!string.IsNullOrWhiteSpace(query.TextContains))
            rows = rows.Where(o => Contains(o.Text, query.TextContains));
        if (query.EmptyMarksOnly)
            rows = rows.Where(o => o.IsEmptyMark == true);
        if (!query.IncludeModelGeometry) return Limit(rows.ToList(), limit);
        // The mock's view coordinates are its model coordinates (issue #38 shape, not projection).
        // Model-geometry filters run before the cap, as in the live backend (ViewGeometry.HasFilter).
        var candidates = rows.ToList();
        foreach (var row in candidates)
        {
            if (row.Type != "Part" && row.Type != "Bolt") continue;
            var source = GetObjectByGuid(row.ModelGuid);
            row.ModelGeometry = source == null
                ? new DrawingModelGeometry { Message = "The model object was not found." }
                : new DrawingModelGeometry
                {
                    Name = source.Name,
                    Profile = source.Profile,
                    AssemblyPos = source.AssemblyPos,
                    Min = source.MinX.HasValue ? new Point3D(source.MinX.Value, source.MinY ?? 0, source.MinZ ?? 0) : null,
                    Max = source.MaxX.HasValue ? new Point3D(source.MaxX.Value, source.MaxY ?? 0, source.MaxZ ?? 0) : null,
                    Source = "mock bounding box",
                };
        }
        return Limit(candidates.Where(row => ViewGeometry.Matches(row.ModelGeometry, query)).ToList(), limit);
    }

    public DrawingSelectionResult SelectDrawingObjects(DrawingObjectQuery query, int? limit = null)
    {
        var selected = FindDrawingObjects(query, limit).ToList();
        return new DrawingSelectionResult
        {
            SelectedCount = selected.Count,
            Preview = selected.Take(20).ToList(),
            Backend = BackendName,
        };
    }

    public DrawingWriteResult OpenDrawing(string keyOrMark, bool showDrawing, bool apply)
    {
        var drawing = ResolveMockDrawing(keyOrMark);
        var result = NewDrawingResult("open_drawing", apply);
        if (drawing == null)
        {
            result.Message = "Drawing not found or exact mark is ambiguous.";
            return result;
        }
        result.PlannedCount = 1;
        result.DrawingPreview.Add(drawing);
        if (!apply) return result;
        var active = ResolveMockDrawing(_activeDrawingKey ?? "");
        if (active != null && !Eq(active.Key, drawing.Key))
        {
            result.Message =
                "Another drawing is active. Close it explicitly before opening a different drawing.";
            return result;
        }
        if (active != null)
        {
            result.Message = "The requested drawing is already active.";
            return result;
        }
        _activeDrawingKey = drawing.Key;
        result.ModifiedCount = 1;
        return result;
    }

    public DrawingWriteResult CloseActiveDrawing(bool save, bool apply)
    {
        var result = NewDrawingResult("close_drawing", apply);
        var active = ResolveMockDrawing(_activeDrawingKey ?? "");
        if (active == null)
        {
            result.Message = "No active drawing.";
            return result;
        }
        result.PlannedCount = 1;
        result.DrawingPreview.Add(active);
        if (apply)
        {
            _activeDrawingKey = null;
            result.ModifiedCount = 1;
            result.DrawingSaved = save;
            _drawingSaves.Reset();
        }
        return result;
    }

    public DrawingWriteResult SaveActiveDrawing(bool apply)
    {
        var result = NewDrawingResult("save_drawing", apply);
        var active = ResolveMockDrawing(_activeDrawingKey ?? "");
        if (active == null)
        {
            result.Message = "No active drawing.";
            return result;
        }
        result.PlannedCount = 1;
        result.DrawingPreview.Add(active);
        if (apply)
        {
            active.ModificationDate = DateTime.UtcNow;
            result.ModifiedCount = 1;
            result.DrawingSaved = true;
            _drawingSaves.Reset();
        }
        return result;
    }

    public DrawingWriteResult CreateDrawings(IReadOnlyList<DrawingSpec> specs, bool apply)
    {
        var result = NewDrawingResult("create_drawings", apply);
        var safe = (specs ?? new List<DrawingSpec>()).Take(200).ToList();
        result.PlannedCount = safe.Count;
        var firstDrawingId = _drawings.Select(d => d.DrawingId).DefaultIfEmpty(10000).Max() + 1;
        for (var i = 0; i < safe.Count; i++)
        {
            var spec = safe[i];
            var index = _drawings.Count + i + 1;
            var drawingId = firstDrawingId + i;
            var type = NormalizeDrawingType(spec.Type);
            var drawing = new DrawingInfo
            {
                Key = "drawing:" + drawingId + ":0",
                DrawingId = drawingId,
                Type = type,
                Mark = type == "GeneralArrangementDrawing" ? "G-" + index : "A-" + index,
                Name = string.IsNullOrWhiteSpace(spec.Name) ? "MCP drawing " + index : spec.Name,
                AssociatedModelGuid = spec.ModelGuid ?? "",
                SheetNumber = spec.SheetNumber,
                UpToDateStatus = "DrawingIsUpToDate",
                CreationDate = DateTime.UtcNow,
                ModificationDate = DateTime.UtcNow,
            };
            result.DrawingPreview.Add(drawing);
        }
        if (!apply) return result;
        if (!string.IsNullOrWhiteSpace(_activeDrawingKey))
        {
            result.Message =
                "Drawing creation requires the drawing editor to be closed. " +
                "Close the active drawing explicitly.";
            return result;
        }
        foreach (var drawing in result.DrawingPreview)
        {
            _drawings.Add(drawing);
            _drawingViewsByDrawing[drawing.Key] = new List<DrawingViewInfo>();
            _drawingObjectsByDrawing[drawing.Key] = new List<DrawingObjectInfo>();
            _drawingUdasByKey[drawing.Key] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            result.CreatedCount++;
        }
        return result;
    }

    public DrawingWriteResult CreateDrawingsFromRule(
        string ruleFile,
        IReadOnlyList<string> modelGuids,
        bool apply)
    {
        var result = NewDrawingResult("create_drawings_from_rule", apply);
        var guids = (modelGuids ?? new List<string>()).Take(50).ToList();
        result.PlannedCount = guids.Count;
        foreach (var guid in guids)
            result.DrawingPreview.Add(new DrawingInfo
            {
                Key = "(preview)",
                Type = "AutoDrawingRule",
                Name = ruleFile ?? "",
                AssociatedModelGuid = guid,
            });
        if (!apply) return result;
        if (!string.IsNullOrWhiteSpace(_activeDrawingKey))
        {
            result.Message =
                "AutoDrawing creation requires the drawing editor to be closed.";
            return result;
        }
        if (string.IsNullOrWhiteSpace(ruleFile))
        {
            result.Message = "ruleFile is required.";
            return result;
        }
        var created = CreateDrawings(guids.Select((guid, i) => new DrawingSpec
        {
            Type = "assembly",
            ModelGuid = guid,
            Name = "Rule " + ruleFile + " " + (i + 1),
        }).ToList(), true);
        result.CreatedCount = created.CreatedCount;
        result.DrawingPreview = created.DrawingPreview;
        result.Errors.AddRange(created.Errors);
        result.Warnings.AddRange(created.Warnings);
        result.Message = created.Message;
        return result;
    }

    public DrawingWriteResult ModifyDrawings(
        DrawingQuery query,
        DrawingModification modification,
        bool apply,
        int? limit = null)
    {
        var result = NewDrawingResult("modify_drawings", apply);
        modification = modification ?? new DrawingModification();
        var hasUdas = modification.UdaUpdates != null && modification.UdaUpdates.Count > 0;
        if (modification.Name == null &&
            modification.Title1 == null &&
            modification.Title2 == null &&
            modification.Title3 == null &&
            !modification.IsFrozen.HasValue &&
            !modification.IsLocked.HasValue &&
            !modification.IsMasterDrawing.HasValue &&
            !modification.IsReadyForIssue.HasValue &&
            !hasUdas)
        {
            result.Message = "No drawing fields were supplied to modify.";
            return result;
        }
        var udaKeys = hasUdas ? modification.UdaUpdates!.Keys.ToList() : null;
        var targets = FindMockDrawings(query, limit ?? 200);
        result.PlannedCount = targets.Count;
        if (!apply)
        {
            foreach (var d in targets.Take(20))
            {
                var preview = CloneDrawingWithUdas(d, udaKeys, includeMissingKeys: hasUdas);
                if (modification.Name != null) preview.Name = modification.Name;
                if (modification.Title1 != null) preview.Title1 = modification.Title1;
                if (modification.Title2 != null) preview.Title2 = modification.Title2;
                if (modification.Title3 != null) preview.Title3 = modification.Title3;
                if (modification.IsFrozen.HasValue) preview.IsFrozen = modification.IsFrozen.Value;
                if (modification.IsLocked.HasValue) preview.IsLocked = modification.IsLocked.Value;
                if (modification.IsMasterDrawing.HasValue) preview.IsMasterDrawing = modification.IsMasterDrawing.Value;
                if (modification.IsReadyForIssue.HasValue) preview.IsReadyForIssue = modification.IsReadyForIssue.Value;
                if (hasUdas)
                {
                    preview.Udas ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var kv in modification.UdaUpdates!)
                        preview.Udas[kv.Key] = kv.Value ?? "";
                }
                result.DrawingPreview.Add(preview);
            }
            return result;
        }
        var touchedActive = false;
        foreach (var d in targets)
        {
            if (modification.Name != null) d.Name = modification.Name;
            if (modification.Title1 != null) d.Title1 = modification.Title1;
            if (modification.Title2 != null) d.Title2 = modification.Title2;
            if (modification.Title3 != null) d.Title3 = modification.Title3;
            if (modification.IsFrozen.HasValue) d.IsFrozen = modification.IsFrozen.Value;
            if (modification.IsLocked.HasValue) d.IsLocked = modification.IsLocked.Value;
            if (modification.IsMasterDrawing.HasValue) d.IsMasterDrawing = modification.IsMasterDrawing.Value;
            if (modification.IsReadyForIssue.HasValue) d.IsReadyForIssue = modification.IsReadyForIssue.Value;
            if (hasUdas)
            {
                if (!_drawingUdasByKey.TryGetValue(d.Key, out var udas))
                {
                    udas = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    _drawingUdasByKey[d.Key] = udas;
                }
                foreach (var kv in modification.UdaUpdates!)
                    udas[kv.Key] = kv.Value ?? "";
            }
            d.ModificationDate = DateTime.UtcNow;
            result.ModifiedCount++;
            if (Eq(d.Key, _activeDrawingKey)) touchedActive = true;
        }
        foreach (var d in targets.Take(20))
            result.DrawingPreview.Add(CloneDrawingWithUdas(d, udaKeys, includeMissingKeys: hasUdas));
        if (touchedActive) _drawingSaves.Committed(result);
        return result;
    }

    public DrawingWriteResult OperateDrawings(
        DrawingQuery query,
        string operation,
        DrawingPrintOptions? printOptions,
        bool apply,
        int? limit = null)
    {
        var op = (operation ?? "").Trim().ToLowerInvariant();
        var result = NewDrawingResult(op + "_drawings", apply);
        if (op == "delete" && !DrawingSelectors.HasDrawingScope(query))
        {
            result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
            result.Message = "Delete requires a key/type/mark/name filter or Drawing List selection.";
            return result;
        }
        var targets = FindMockDrawings(query, limit ?? 200);
        result.PlannedCount = targets.Count;
        result.DrawingPreview.AddRange(targets.Take(20));
        var plannedOutputs = new List<string>();
        if (op == "print")
        {
            var options = printOptions ?? new DrawingPrintOptions();
            if (string.Equals(options.OutputType, "PDF", StringComparison.OrdinalIgnoreCase) &&
                string.IsNullOrWhiteSpace(options.OutputFile))
            {
                result.Message =
                    "PDF export requires an explicit absolute outputFile. Use {mark}/{name} " +
                    "in a batch template.";
                return result;
            }
            foreach (var drawing in targets)
            {
                var path = ResolveMockPrintOutput(drawing, options);
                if (!string.IsNullOrWhiteSpace(path)) plannedOutputs.Add(path);
            }
            if (plannedOutputs.Any(path => !System.IO.Path.IsPathRooted(path)))
            {
                result.Message = "Every print output path must be absolute.";
                return result;
            }
            if (plannedOutputs.Distinct(StringComparer.OrdinalIgnoreCase).Count() !=
                plannedOutputs.Count)
            {
                result.Message =
                    "The output template resolves multiple drawings to the same file.";
                return result;
            }
            if (!options.Overwrite)
            {
                var existing = plannedOutputs.Where(System.IO.File.Exists).ToList();
                if (existing.Count > 0)
                {
                    result.Message =
                        "Export was not started because output file(s) already exist and overwrite=false.";
                    result.Errors.AddRange(existing);
                    return result;
                }
            }
        }
        if (!apply)
        {
            result.OutputFiles.AddRange(plannedOutputs);
            return result;
        }
        if (op == "print" && !string.IsNullOrWhiteSpace(_activeDrawingKey))
        {
            result.Message =
                "Printing requires the drawing editor to be closed. Save and close it explicitly first.";
            return result;
        }

        foreach (var drawing in targets.ToList())
        {
            switch (op)
            {
                case "delete":
                    if (Eq(drawing.Key, _activeDrawingKey))
                    {
                        result.Errors.Add("Cannot delete active drawing " + drawing.Key + ".");
                        continue;
                    }
                    _drawings.Remove(drawing);
                    _drawingViewsByDrawing.Remove(drawing.Key);
                    _drawingObjectsByDrawing.Remove(drawing.Key);
                    _drawingUdasByKey.Remove(drawing.Key);
                    result.DeletedCount++;
                    break;
                case "issue":
                    drawing.IsIssued = true;
                    drawing.IsIssuedButModified = false;
                    drawing.IssuingDate = DateTime.UtcNow;
                    result.ModifiedCount++;
                    break;
                case "unissue":
                    drawing.IsIssued = false;
                    result.ModifiedCount++;
                    break;
                case "update":
                    if (Eq(drawing.Key, _activeDrawingKey))
                    {
                        result.Errors.Add("Cannot update active drawing " + drawing.Key + ".");
                        continue;
                    }
                    drawing.UpToDateStatus = "DrawingIsUpToDate";
                    drawing.ModificationDate = DateTime.UtcNow;
                    result.ModifiedCount++;
                    break;
                case "place_views":
                    if (!Eq(drawing.Key, _activeDrawingKey))
                    {
                        result.Errors.Add("PlaceViews requires drawing " + drawing.Key + " to be active.");
                        continue;
                    }
                    result.ModifiedCount++;
                    break;
                case "print":
                    var options = printOptions ?? new DrawingPrintOptions();
                    var output = ResolveMockPrintOutput(drawing, options);
                    if (!options.Overwrite && !string.IsNullOrWhiteSpace(output) &&
                        System.IO.File.Exists(output))
                    {
                        result.Errors.Add(
                            "Output file already exists and overwrite=false: " + output);
                        continue;
                    }
                    if (!string.IsNullOrWhiteSpace(output))
                        result.OutputFiles.Add(output);
                    drawing.OutputDate = DateTime.UtcNow;
                    result.ModifiedCount++;
                    break;
                default:
                    result.Errors.Add("Unknown drawing operation: " + op + ".");
                    break;
            }
        }
        return result;
    }

    public DrawingWriteResult CreateDrawingViews(IReadOnlyList<DrawingViewSpec> specs, bool apply)
    {
        var result = NewDrawingResult("create_drawing_views", apply);
        if (string.IsNullOrWhiteSpace(_activeDrawingKey))
        {
            result.Message = "No active drawing.";
            return result;
        }
        var safe = (specs ?? new List<DrawingViewSpec>()).Take(50).ToList();
        result.PlannedCount = safe.Count;
        var views = GetActiveMockDrawingViews();
        var firstViewId = NextMockViewId();
        var baseViewCount = views.Count;
        var validSequence = 0;
        var activeDrawing = ResolveMockDrawing(_activeDrawingKey!);
        for (var i = 0; i < safe.Count; i++)
        {
            var spec = safe[i];
            var kind = (spec.Type ?? "").Trim().Replace("-", "_").ToLowerInvariant();
            var activeIsGa = activeDrawing != null &&
                Eq(activeDrawing.Type, "GeneralArrangementDrawing");
            if (kind == "ga_model")
            {
                if (!activeIsGa)
                {
                    result.Errors.Add(
                        "ga_model views require an active general-arrangement drawing.");
                    continue;
                }
                if (spec.ViewCoordinateSystem == null ||
                    spec.DisplayCoordinateSystem == null ||
                    spec.RestrictionMin == null ||
                    spec.RestrictionMax == null)
                {
                    result.Errors.Add(
                        "ga_model requires view/display coordinate systems and restriction bounds.");
                    continue;
                }
            }
            else if (activeIsGa &&
                     (kind == "front" || kind == "top" || kind == "back" ||
                      kind == "bottom" || kind == "3d" || kind == "_3d"))
            {
                result.Errors.Add(
                    "Front/top/back/bottom/3D helpers do not support GA drawings; use ga_model.");
                continue;
            }
            var placeBy = ViewPlacement.Normalize(spec.PlaceBy);
            if (placeBy == null)
            {
                result.Errors.Add("placeBy must be origin, frame_lower_left or frame_center.");
                continue;
            }
            var view = new DrawingViewInfo
            {
                Index = baseViewCount + validSequence,
                ViewId = firstViewId + validSequence,
                Type = NormalizeViewType(spec.Type),
                Name = string.IsNullOrWhiteSpace(spec.Name) ? NormalizeViewType(spec.Type) : spec.Name,
                Origin = spec.InsertionPoint,
                FrameOrigin = new Point3D(),
                Width = 180,
                Height = 120,
                Scale = spec.Scale ?? 10,
                ModelObjectCount = 12,
            };
            if (spec.RestrictionMin != null && spec.RestrictionMax != null)
            {
                // The frame of a plan: the restriction box at the scale, plus a 15 mm margin.
                var scale = view.Scale ?? 10;
                view.FrameOrigin = new Point3D(spec.RestrictionMin.X / scale - 15, spec.RestrictionMin.Y / scale - 15, 0);
                view.Width = (spec.RestrictionMax.X - spec.RestrictionMin.X) / scale + 30;
                view.Height = (spec.RestrictionMax.Y - spec.RestrictionMin.Y) / scale + 30;
            }
            SetMockFrame(view);
            if (placeBy != ViewPlacement.Origin)
            {
                view.Origin = ViewPlacement.OriginForFrame(
                    placeBy, spec.InsertionPoint, view.Origin!, view.FrameMin!, view.FrameMax!);
                SetMockFrame(view);
            }
            validSequence++;
            result.ViewPreview.Add(view);
            if ((kind == "section" || kind == "curved_section") && spec.Points != null && spec.Points.Count >= 2)
                result.Message = Aggregation.Append(result.Message, SectionViews.Describe(
                    spec.Points[0], spec.Points[spec.Points.Count - 1], spec.DepthUp ?? 0, spec.DepthDown ?? 0));
            if (!apply) continue;
            views.Add(view);
            result.CreatedCount++;
            if (kind == "section" || kind == "curved_section" || kind == "detail")
                result.ObjectPreview.Add(new DrawingObjectInfo
                {
                    Index = -1,
                    ObjectId = 70000 + view.ViewId,
                    Type = kind == "detail" ? "DetailMark" : kind == "curved_section" ? "CurvedSectionMark" : "SectionMark",
                    ViewId = spec.SourceViewId ?? 0,
                    ViewId2 = spec.SourceViewId2 ?? 0,
                });
        }
        _drawingSaves.Committed(result);
        return result;
    }

    private static void SetMockFrame(DrawingViewInfo view)
    {
        var origin = view.Origin ?? new Point3D();
        var offset = view.FrameOrigin ?? new Point3D();
        view.FrameMin = new Point3D(origin.X + offset.X, origin.Y + offset.Y, 0);
        view.FrameMax = new Point3D(view.FrameMin.X + view.Width, view.FrameMin.Y + view.Height, 0);
    }

    public DrawingWriteResult ModifyDrawingViews(
        IReadOnlyList<DrawingViewModification> modifications,
        bool apply)
    {
        var result = NewDrawingResult("modify_drawing_views", apply);
        var views = GetActiveMockDrawingViews();
        var objects = GetActiveMockDrawingObjects();
        foreach (var mod in (modifications ?? new List<DrawingViewModification>()).Take(50))
        {
            var view = views.FirstOrDefault(v => v.Index == mod.ViewIndex);
            if (mod.ViewId.HasValue)
                view = mod.ViewId.Value == 0 &&
                       (!mod.ViewId2.HasValue || mod.ViewId2.Value == 0)
                    ? null
                    : views.FirstOrDefault(v =>
                    v.ViewId == mod.ViewId.Value &&
                    (!mod.ViewId2.HasValue || v.ViewId2 == mod.ViewId2.Value));
            if (view == null)
            {
                result.Errors.Add("View index not found: " + mod.ViewIndex + ".");
                continue;
            }
            result.PlannedCount++;
            result.ViewPreview.Add(view);
            if (!apply) continue;
            if (mod.Delete)
            {
                views.Remove(view);
                objects.RemoveAll(obj =>
                    obj.ViewId == view.ViewId && obj.ViewId2 == view.ViewId2);
                ReindexMockDrawingViews();
                ReindexMockDrawingObjects();
                result.DeletedCount++;
                continue;
            }
            if (!string.IsNullOrWhiteSpace(mod.AttributeFile))
            {
                // The mock has no attribute files: scale, size and origin stay unless Keep* is off.
                result.Warnings.Add("Mock backend: view attributes file '" + mod.AttributeFile +
                                    "' is not evaluated; filters and model-object counts are unchanged.");
                if (!mod.KeepScale) view.Scale = 1;
            }
            if (mod.LabelText != null) view.LabelText = mod.LabelText;
            if (mod.RenameMark && mod.Name != null && mod.Name != view.Name)
                result.Warnings.Add("Mock backend: no section or detail marks to rename.");
            if (mod.Name != null) view.Name = mod.Name;
            if (mod.Origin != null) view.Origin = mod.Origin;
            if (mod.Width.HasValue) view.Width = mod.Width.Value;
            if (mod.Height.HasValue) view.Height = mod.Height.Value;
            if (mod.Scale.HasValue) view.Scale = mod.Scale.Value;
            SetMockFrame(view);
            result.ModifiedCount++;
        }
        _drawingSaves.Committed(result);
        return result;
    }

    public DrawingWriteResult CreateDrawingObjects(
        IReadOnlyList<DrawingObjectSpec> specs,
        bool apply)
    {
        var result = NewDrawingResult("create_drawing_objects", apply);
        if (string.IsNullOrWhiteSpace(_activeDrawingKey))
        {
            result.Message = "No active drawing.";
            result.Errors.Add(result.Message);
            result.Outcome = WriteOutcome.NotWritten;
            return result;
        }
        var safe = (specs ?? new List<DrawingObjectSpec>()).Take(DrawingTableBuilder.MaxObjects).ToList();
        result.PlannedCount = safe.Count;
        var views = GetActiveMockDrawingViews();
        var objects = GetActiveMockDrawingObjects();
        var firstObjectId = NextMockDrawingObjectId();
        var baseObjectCount = objects.Count;
        var validSequence = 0;
        foreach (var spec in safe)
        {
            var isSheet = spec.ViewIndex == -1 && !spec.ViewId.HasValue;
            DrawingViewInfo? view = null;
            if (!isSheet)
                view = spec.ViewId.HasValue
                    ? views.FirstOrDefault(v =>
                        v.ViewId == spec.ViewId.Value &&
                        (!spec.ViewId2.HasValue || v.ViewId2 == spec.ViewId2.Value))
                    : views.FirstOrDefault(v => v.Index == spec.ViewIndex);
            if (!isSheet && view == null)
            {
                result.Errors.Add("View index not found: " + spec.ViewIndex + ".");
                continue;
            }
            if (isSheet && !Eq(spec.CoordinateSpace, "sheet"))
            {
                result.Errors.Add(
                    "The sheet target requires coordinateSpace=sheet (paper millimetres).");
                continue;
            }
            if (!isSheet && Eq(spec.CoordinateSpace, "sheet"))
            {
                result.Errors.Add("sheet coordinates require viewIndex=-1 (the drawing sheet).");
                continue;
            }
            var points = (spec.Points ?? new List<Point3D>()).ToList();
            var effectiveRadius = spec.Radius;
            if (Eq(spec.Kind, "arc") && points.Count >= 3)
            {
                if (!DimensionMath.TryResolveDrawingArc(
                        points[0], points[1], points[2], spec.ArcPointsMode,
                        out var arcStart, out var arcEnd, out var arcCenter, out _, out var arcError))
                {
                    result.Errors.Add(arcError ?? "Invalid arc points.");
                    continue;
                }
                if (string.Equals(DimensionMath.NormalizeArcPointsMode(spec.ArcPointsMode), "through", StringComparison.Ordinal))
                {
                    points = new List<Point3D> { arcStart, arcEnd, arcCenter };
                    effectiveRadius = Math.Round(
                        Math.Sqrt(
                            (arcStart.X - arcCenter.X) * (arcStart.X - arcCenter.X) +
                            (arcStart.Y - arcCenter.Y) * (arcStart.Y - arcCenter.Y)),
                        3);
                }
            }
            if (Eq(spec.Kind, "radius_dimension") && points.Count >= 3)
            {
                // Same ordering as the live backend (issue #27); the mock's points stand for view space.
                var ordered = DimensionMath.OrderArcClockwise(
                    points[0], points[1], points[2], out var reversed);
                if (ordered == null)
                {
                    result.Errors.Add(
                        "radius_dimension needs three distinct points on an arc, not on a straight line.");
                    continue;
                }
                if (reversed)
                {
                    points[0] = ordered[0];
                    points[2] = ordered[2];
                    result.Warnings.Add(
                        "radius_dimension: points 1 and 3 were swapped so that Tekla's clockwise arc " +
                        "from point 1 to point 3 passes through point 2.");
                }
            }
            var info = new DrawingObjectInfo
            {
                Index = baseObjectCount + validSequence,
                ObjectId = firstObjectId + validSequence,
                ViewIndex = isSheet ? -1 : view!.Index,
                ViewId = isSheet ? 0 : view!.ViewId,
                ViewId2 = isSheet ? 0 : view!.ViewId2,
                ViewName = isSheet ? "(sheet)" : view!.Name,
                CoordinateSpace = isSheet ? "sheet" : "view",
                Type = NormalizeDrawingObjectType(spec.Kind),
                ModelGuid = spec.ModelGuid ?? "",
                Text = spec.Text ?? "",
                Points = points,
                Radius = effectiveRadius,
                Bulge = spec.Bulge,
                Udas = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["MCP_ORIGIN"] = "mcp:create_drawing_object",
                },
            };
            if (info.Type == "StraightDimensionSet")
            {
                var paper = spec.Distance ?? 10;
                info.DimensionDistancePaperMm = paper;
                info.DimensionDistance = paper * (isSheet ? 1 : view!.Scale ?? 1);
                info.UpDirection = spec.UpDirection ?? new Point3D(0, 1, 0);
                info.DimensionPlacing = string.IsNullOrWhiteSpace(spec.Placing)
                    ? "Free"
                    : char.ToUpperInvariant(spec.Placing![0]) + spec.Placing.Substring(1).ToLowerInvariant();
            }
            if (info.Type == "Mark")
            {
                // A part mark showing the assembly position, like Tekla's default mark content.
                var marked = GetObjectByGuid(spec.ModelGuid ?? "");
                var mark = marked?.AssemblyPos ?? "";
                info.MarkContent = new List<MarkContentElement>
                {
                    new MarkContentElement { Kind = "property", Name = "ASSEMBLY_POS", Value = mark },
                };
                if (!string.IsNullOrWhiteSpace(spec.CopyContentFromObjectId))
                {
                    var source = objects.FirstOrDefault(o => o.Type == "Mark" &&
                        (o.ObjectId + ":" + o.ObjectId2 == spec.CopyContentFromObjectId!.Trim() ||
                         o.ObjectId.ToString() == spec.CopyContentFromObjectId!.Trim()));
                    if (source == null)
                    {
                        result.Errors.Add("No mark " + spec.CopyContentFromObjectId + " to copy the content from.");
                        continue;
                    }
                    info.MarkContent = (source.MarkContent ?? new List<MarkContentElement>()).ToList();
                    mark = source.Text;
                }
                if (spec.ContentElements != null && spec.ContentElements.Count > 0)
                {
                    info.MarkContent = spec.ContentElements.Select(ToMockMarkElement).ToList();
                    mark = MockMarkText(info.MarkContent);
                }
                else if (!string.IsNullOrWhiteSpace(spec.ContentText))
                {
                    info.MarkContent = DrawingMarkContent.Parse(spec.ContentText!).Select(ToMockMarkElement).ToList();
                    mark = MockMarkText(info.MarkContent);
                }
                info.Text = mark;
                info.IsEmptyMark = mark.Trim().Length == 0;
                info.RelatedObjectType = marked == null ? null : "Part";
            }
            if (!string.IsNullOrWhiteSpace(spec.FontName)) info.FontName = spec.FontName;
            if (spec.FontHeight.HasValue) info.FontHeight = spec.FontHeight;
            if (spec.FontBold.HasValue) info.FontBold = spec.FontBold;
            if (spec.FontItalic.HasValue) info.FontItalic = spec.FontItalic;
            validSequence++;
            result.ObjectPreview.Add(info);
            if (!apply) continue;
            objects.Add(info);
            result.CreatedCount++;
        }
        _drawingSaves.Committed(result);
        return result;
    }

    public DrawingWriteResult ModifyDrawingObjects(
        DrawingObjectQuery query,
        DrawingObjectModification modification,
        bool apply,
        int? limit = null)
    {
        modification = modification ?? new DrawingObjectModification();
        var result = NewDrawingResult(
            modification.Delete ? "delete_drawing_objects" : "modify_drawing_objects", apply);
        if (!DrawingSelectors.HasDrawingObjectScope(query))
        {
            result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
            result.Message = "Refusing an unscoped drawing-object mutation. Supply objectIds, types, or useSelection=true.";
            return result;
        }
        if (!modification.Delete &&
            modification.Text == null &&
            modification.MoveBy == null &&
            string.IsNullOrWhiteSpace(modification.Visibility) &&
            string.IsNullOrWhiteSpace(modification.AttributeFile) &&
            modification.InsertionPoint == null && modification.LeaderStart == null &&
            modification.ContentText == null &&
            (modification.ContentElements == null || modification.ContentElements.Count == 0) &&
            modification.MarkName == null &&
            string.IsNullOrWhiteSpace(modification.FontName) &&
            !modification.FontHeight.HasValue &&
            !modification.FontBold.HasValue &&
            !modification.FontItalic.HasValue)
        {
            result.Message = "No drawing-object changes were supplied.";
            return result;
        }
        var objects = GetActiveMockDrawingObjects();
        var targets = FindDrawingObjects(query, limit ?? 200).ToList();
        result.PlannedCount = targets.Count;
        result.ObjectPreview.AddRange(targets.Take(20));
        if (!apply) return result;

        foreach (var obj in targets.ToList())
        {
            if (modification.Delete)
            {
                objects.Remove(obj);
                result.DeletedCount++;
                continue;
            }
            if (modification.Text != null && obj.Type == "Text") obj.Text = modification.Text;
            if (modification.MarkName != null)
            {
                if (obj.Type == "SectionMark" || obj.Type == "CurvedSectionMark" || obj.Type == "DetailMark")
                    obj.Text = modification.MarkName;
                else
                {
                    result.Errors.Add(obj.Type + " #" + obj.Index + ": markName can only be changed on SectionMark or DetailMark objects.");
                    continue;
                }
            }
            if (modification.InsertionPoint != null || modification.LeaderStart != null ||
                modification.ContentText != null ||
                (modification.ContentElements != null && modification.ContentElements.Count > 0))
            {
                if (obj.Type != "Mark")
                {
                    result.Errors.Add(obj.Type + " #" + obj.Index +
                                      ": insertionPoint, leaderStart, contentText and contentElements can only be changed on Mark objects.");
                    continue;
                }
                if (modification.InsertionPoint != null)
                {
                    if (obj.Points.Count == 0) obj.Points.Add(modification.InsertionPoint);
                    else obj.Points[0] = modification.InsertionPoint;
                }
                if (modification.ContentElements != null && modification.ContentElements.Count > 0)
                {
                    obj.MarkContent = modification.ContentElements.Select(ToMockMarkElement).ToList();
                    obj.Text = MockMarkText(obj.MarkContent);
                    obj.IsEmptyMark = obj.Text.Trim().Length == 0;
                }
                else if (modification.ContentText != null)
                {
                    obj.MarkContent = DrawingMarkContent.Parse(modification.ContentText).Select(ToMockMarkElement).ToList();
                    obj.Text = MockMarkText(obj.MarkContent);
                    obj.IsEmptyMark = obj.Text.Trim().Length == 0;
                }
            }
            if (!string.IsNullOrWhiteSpace(modification.FontName)) obj.FontName = modification.FontName;
            if (modification.FontHeight.HasValue) obj.FontHeight = modification.FontHeight;
            if (modification.FontBold.HasValue) obj.FontBold = modification.FontBold;
            if (modification.FontItalic.HasValue) obj.FontItalic = modification.FontItalic;
            if (modification.MoveBy != null)
            {
                foreach (var p in obj.Points)
                {
                    p.X += modification.MoveBy.X;
                    p.Y += modification.MoveBy.Y;
                    p.Z += modification.MoveBy.Z;
                }
            }
            if (!string.IsNullOrWhiteSpace(modification.Visibility))
                obj.IsHidden = modification.Visibility == "drawing" || modification.Visibility == "view";
            obj.Udas["MCP_ORIGIN"] = "mcp:modify_drawing_object";
            result.ModifiedCount++;
        }
        ReindexMockDrawingObjects();
        _drawingSaves.Committed(result);
        return result;
    }

    private static MarkContentElement ToMockMarkElement(MarkContentElementSpec spec)
    {
        var kind = (spec.Kind ?? "text").Trim().ToLowerInvariant();
        if (kind == "symbol")
            return new MarkContentElement
            {
                Kind = "symbol",
                Name = spec.SymbolFile ?? "",
                Value = (spec.SymbolFile ?? "") + "@" + (spec.SymbolIndex ?? 0),
            };
        if (kind == "newline")
            return new MarkContentElement { Kind = "newline", Value = "\n" };
        if (kind == "property" || kind == "uda")
            return new MarkContentElement { Kind = kind, Name = spec.Name ?? "", Value = "[" + (spec.Name ?? "") + "]" };
        return new MarkContentElement { Kind = "text", Value = spec.Text ?? "" };
    }

    private static string MockMarkText(IEnumerable<MarkContentElement> elements) =>
        string.Concat(elements.Select(e =>
            e.Kind == "newline" ? "\n" :
            e.Kind == "symbol" ? "{{" + e.Value + "}}" :
            e.Value ?? ""));

    public DrawingWriteResult OperateDrawingMarks(
        DrawingObjectQuery query,
        string operation,
        bool apply,
        int? limit = null)
    {
        var result = NewDrawingResult((operation ?? "") + "_drawing_marks", apply);
        if (!DrawingSelectors.HasDrawingObjectScope(query))
        {
            result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
            result.Message = "Refusing an unscoped drawing-mark operation. Supply objectIds or useSelection=true.";
            return result;
        }
        var targets = FindDrawingObjects(query, limit ?? 200)
            .Where(o => o.Type == "Mark" || o.Type == "MarkBase" || o.Type == "MarkSet")
            .ToList();
        result.PlannedCount = targets.Count;
        result.ObjectPreview.AddRange(targets.Take(20));
        if (apply) result.ModifiedCount = targets.Count;
        _drawingSaves.Committed(result);
        return result;
    }

    // ---------------------------------------------------------------- scripts ----

    public ScriptResult ExecuteScript(
        string code,
        bool allowMutations = false,
        int timeoutSeconds = 60,
        bool compileOnly = false)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var result = new ScriptResult
        {
            Backend = BackendName,
            Stage = "policy",
            CodeSha256 = Scripting.ScriptEngine.ComputeCodeSha256(code),
        };

        var policy = Scripting.ScriptPolicy.Analyze(code, allowMutations);
        if (policy.HardViolations.Count > 0)
        {
            result.DetectedMutatingMembers.AddRange(policy.MutatingMembers);
            result.PolicyViolations.AddRange(policy.HardViolations);
            result.Guidance = "Fix the policy violations and retry.";
            result.DurationMs = watch.ElapsedMilliseconds;
            return result;
        }

        // Compile-only validation: possible on any OS when the Tekla DLLs are available
        // (e.g. extracted from the NuGet packages — see tools/TeklaApiDoc/README.md).
        var dllDir = Environment.GetEnvironmentVariable("TEKLA_MCP_SCRIPT_REF_DIR");
        var hasDllDir = !string.IsNullOrWhiteSpace(dllDir) && System.IO.Directory.Exists(dllDir);
        Scripting.ScriptReferenceSelection? references = null;
        Microsoft.CodeAnalysis.Scripting.Script<object>? script = null;
        if (hasDllDir)
        {
            // Same selection as the live backend, minus loaded assemblies (the mock loads no
            // Tekla): the folder alone decides, and mixed Tekla years are still rejected.
            references = Scripting.ScriptReferenceSelector.Select(
                loadedAssemblyPaths: null,
                directoryFiles: System.IO.Directory.GetFiles(dllDir!, "Tekla.*.dll")
                    .OrderBy(path => path, StringComparer.OrdinalIgnoreCase),
                expectedTeklaMajor: null);
            result.ReferenceSummary = references.Summary;
            script = Scripting.ScriptEngine.Create(
                code, Scripting.ScriptEngine.BuildReferences(teklaDllPaths: references.Paths));
        }
        else if (policy.MutatingMembers.Count > 0)
        {
            // Even without Tekla DLLs, Roslyn's BCL references let us drop safe BCL false
            // positives like List<T>.Insert while staying fail-closed on unresolved Tekla calls.
            script = Scripting.ScriptEngine.Create(code, Scripting.ScriptEngine.BuildReferences());
        }

        var mutatingMembers = policy.MutatingMembers.Count > 0 && script != null
            ? Scripting.ScriptPolicy.RefineMutations(script.GetCompilation())
            : policy.MutatingMembers;
        result.DetectedMutatingMembers.AddRange(mutatingMembers);
        if (!allowMutations && mutatingMembers.Count > 0)
        {
            result.PolicyViolations.Add(Scripting.ScriptPolicy.FormatMutationViolation(mutatingMembers));
            result.Guidance = "Fix the policy violations and retry.";
            result.DurationMs = watch.ElapsedMilliseconds;
            return result;
        }

        var compilationSkipped = !hasDllDir;
        if (hasDllDir && script != null && references != null)
        {
            result.Stage = "compile";
            result.CompilationAttempted = true;
            result.CompileErrors.AddRange(Scripting.ScriptEngine.Compile(script));
            if (result.CompileErrors.Count > 0)
            {
                result.References.AddRange(references.Report);
                result.Guidance = Scripting.ScriptReferenceSelector.CompileFailureGuidance(references);
                result.DurationMs = watch.ElapsedMilliseconds;
                return result;
            }
            result.Compiled = true;
            if (compileOnly) result.References.AddRange(references.Report);
        }
        else
        {
            result.Guidance = "Compilation was SKIPPED (no Tekla DLLs on this machine — set " +
                              "TEKLA_MCP_SCRIPT_REF_DIR to a folder with Tekla.Structures*.dll to enable it). ";
        }

        result.Success = !compileOnly || result.Compiled;
        result.Guidance = (result.Guidance ?? "") +
                          (compileOnly
                              ? compilationSkipped
                                  ? "Compile-only policy check completed, but the source was NOT compiled. "
                                  : "Compile-only validation succeeded; the source was NOT executed. "
                              : "Mock backend: the script was validated but NOT executed — execution requires " +
                                "the real Tekla backend on Windows. Do not fabricate results from this run.");
        result.DurationMs = watch.ElapsedMilliseconds;
        return result;
    }

    private DrawingInfo? ResolveMockDrawing(string keyOrMark)
    {
        if (string.IsNullOrWhiteSpace(keyOrMark)) return null;
        var byKey = _drawings.Where(d => Eq(d.Key, keyOrMark)).Take(2).ToList();
        if (byKey.Count > 0) return byKey.Count == 1 ? byKey[0] : null;
        var byMark = _drawings.Where(d => Eq(d.Mark, keyOrMark)).Take(2).ToList();
        return byMark.Count == 1 ? byMark[0] : null;
    }

    private List<DrawingViewInfo> GetActiveMockDrawingViews()
    {
        if (string.IsNullOrWhiteSpace(_activeDrawingKey))
            return new List<DrawingViewInfo>();
        if (!_drawingViewsByDrawing.TryGetValue(_activeDrawingKey!, out var views))
        {
            views = new List<DrawingViewInfo>();
            _drawingViewsByDrawing[_activeDrawingKey!] = views;
        }
        return views;
    }

    private List<DrawingObjectInfo> GetActiveMockDrawingObjects()
    {
        if (string.IsNullOrWhiteSpace(_activeDrawingKey))
            return new List<DrawingObjectInfo>();
        if (!_drawingObjectsByDrawing.TryGetValue(_activeDrawingKey!, out var objects))
        {
            objects = new List<DrawingObjectInfo>();
            _drawingObjectsByDrawing[_activeDrawingKey!] = objects;
        }
        return objects;
    }

    private int NextMockViewId() =>
        _drawingViewsByDrawing.Values.SelectMany(rows => rows)
            .Select(view => view.ViewId).DefaultIfEmpty(11000).Max() + 1;

    private int NextMockDrawingObjectId() =>
        _drawingObjectsByDrawing.Values.SelectMany(rows => rows)
            .Select(obj => obj.ObjectId).DefaultIfEmpty(12000).Max() + 1;

    private static string ResolveMockPrintOutput(
        DrawingInfo drawing,
        DrawingPrintOptions options)
    {
        var template = options.OutputFile ?? "";
        if (string.IsNullOrWhiteSpace(template)) return drawing.PlotFileName ?? "";
        return template
            .Replace("{mark}", SafeMockFileToken(drawing.Mark))
            .Replace("{name}", SafeMockFileToken(drawing.Name));
    }

    private static string SafeMockFileToken(string? value)
    {
        var invalid = System.IO.Path.GetInvalidFileNameChars();
        return new string((value ?? "").Select(c => invalid.Contains(c) ? '_' : c).ToArray());
    }

    /// <summary>Mock writes to the open drawing since its last save (issue #41), like the live backend.</summary>
    private readonly DrawingSaveTracker _drawingSaves = new DrawingSaveTracker();

    private List<DrawingInfo> FindMockDrawings(DrawingQuery query, int limit)
    {
        query = query ?? new DrawingQuery();
        foreach (var drawing in _drawings)
            drawing.IsActive = string.Equals(drawing.Key, _activeDrawingKey, StringComparison.OrdinalIgnoreCase);

        IEnumerable<DrawingInfo> rows = _drawings;
        if (query.ActiveOnly) rows = rows.Where(d => d.IsActive);
        if (query.SelectedOnly) rows = rows.Take(Math.Min(2, _drawings.Count));
        if (query.KeyIn != null && query.KeyIn.Count > 0)
        {
            var validKeys = query.KeyIn.Where(k => !string.IsNullOrWhiteSpace(k)).ToList();
            if (validKeys.Count == 0) return new List<DrawingInfo>();
            var keys = new HashSet<string>(validKeys, StringComparer.OrdinalIgnoreCase);
            rows = rows.Where(d => keys.Contains(d.Key));
        }
        if (!string.IsNullOrWhiteSpace(query.Type))
            rows = rows.Where(d => DrawingTypeMatches(d.Type, query.Type!));
        if (!string.IsNullOrWhiteSpace(query.MarkContains))
            rows = rows.Where(d => Contains(d.Mark, query.MarkContains));
        if (!string.IsNullOrWhiteSpace(query.NameContains))
            rows = rows.Where(d => Contains(d.Name, query.NameContains));
        if (!string.IsNullOrWhiteSpace(query.TitleContains))
            rows = rows.Where(d => Contains(d.Title1 + "\n" + d.Title2 + "\n" + d.Title3, query.TitleContains));
        if (!string.IsNullOrWhiteSpace(query.AssociatedModelGuid))
            rows = rows.Where(d => Eq(d.AssociatedModelGuid, query.AssociatedModelGuid));
        if (!string.IsNullOrWhiteSpace(query.UpToDateStatusContains))
            rows = rows.Where(d => Contains(d.UpToDateStatus, query.UpToDateStatusContains));
        if (query.IsIssued.HasValue) rows = rows.Where(d => d.IsIssued == query.IsIssued.Value);
        if (query.IsLocked.HasValue) rows = rows.Where(d => d.IsLocked == query.IsLocked.Value);
        if (query.IsReadyForIssue.HasValue)
            rows = rows.Where(d => d.IsReadyForIssue == query.IsReadyForIssue.Value);

        return Limit(rows.ToList(), limit).ToList();
    }

    private DrawingInfo CloneDrawingWithUdas(
        DrawingInfo src,
        IReadOnlyList<string>? udaNames,
        bool includeMissingKeys = false)
    {
        Dictionary<string, string>? udas = null;
        if (udaNames != null && udaNames.Count > 0)
        {
            udas = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            _drawingUdasByKey.TryGetValue(src.Key, out var stored);
            foreach (var rawName in udaNames)
            {
                var name = (rawName ?? "").Trim();
                if (name.Length == 0) continue;
                if (stored != null && stored.TryGetValue(name, out var value))
                    udas[name] = value;
                else if (includeMissingKeys)
                    udas[name] = "";
            }
        }

        return new DrawingInfo
        {
            Key = src.Key,
            DrawingId = src.DrawingId,
            DrawingId2 = src.DrawingId2,
            DrawingGuid = src.DrawingGuid,
            Type = src.Type,
            Mark = src.Mark,
            Name = src.Name,
            Title1 = src.Title1,
            Title2 = src.Title2,
            Title3 = src.Title3,
            AssociatedModelGuid = src.AssociatedModelGuid,
            SheetNumber = src.SheetNumber,
            IsActive = src.IsActive,
            IsFrozen = src.IsFrozen,
            IsIssued = src.IsIssued,
            IsIssuedButModified = src.IsIssuedButModified,
            IsLocked = src.IsLocked,
            IsLockedBy = src.IsLockedBy,
            IsMasterDrawing = src.IsMasterDrawing,
            IsReadyForIssue = src.IsReadyForIssue,
            IsReadyForIssueBy = src.IsReadyForIssueBy,
            UpToDateStatus = src.UpToDateStatus,
            CreationDate = src.CreationDate,
            ModificationDate = src.ModificationDate,
            IssuingDate = src.IssuingDate,
            OutputDate = src.OutputDate,
            PlotFileName = src.PlotFileName,
            Udas = udas,
        };
    }

    private static DrawingWriteResult NewDrawingResult(string operation, bool apply) =>
        new DrawingWriteResult { Operation = operation, Applied = apply, Backend = BackendName };

    private static bool DrawingTypeMatches(string actual, string requested) =>
        Eq(actual, NormalizeDrawingType(requested));

    private static string NormalizeDrawingType(string? raw)
    {
        switch ((raw ?? "").Trim().Replace("-", "_").ToLowerInvariant())
        {
            case "assembly":
            case "assemblydrawing": return "AssemblyDrawing";
            case "single":
            case "single_part":
            case "singlepartdrawing": return "SinglePartDrawing";
            case "cast":
            case "cast_unit":
            case "castunitdrawing": return "CastUnitDrawing";
            case "ga":
            case "general_arrangement":
            case "gadrawing":
            case "generalarrangementdrawing": return "GeneralArrangementDrawing";
            default: return raw ?? "";
        }
    }

    private static string NormalizeViewType(string? raw)
    {
        switch ((raw ?? "").Trim().ToLowerInvariant())
        {
            case "front": return "FrontView";
            case "top": return "TopView";
            case "back": return "BackView";
            case "bottom": return "BottomView";
            case "3d":
            case "_3d": return "3DView";
            case "ga_model": return "GeneralArrangementView";
            case "section": return "SectionView";
            case "curved_section": return "CurvedSectionView";
            case "detail": return "DetailView";
            default: return raw ?? "";
        }
    }

    private static string NormalizeDrawingObjectType(string? raw)
    {
        var value = (raw ?? "").Trim().Replace("-", "_").ToLowerInvariant();
        switch (value)
        {
            case "straight_dimension":
            case "dimension": return "StraightDimensionSet";
            case "angle_dimension": return "AngleDimension";
            case "radius_dimension": return "RadiusDimension";
            case "curved_radial": return "CurvedDimensionSetRadial";
            case "curved_orthogonal": return "CurvedDimensionSetOrthogonal";
            case "level_mark": return "LevelMark";
            case "detail_mark": return "DetailMark";
            case "section_mark": return "SectionMark";
        }
        if (value.Length == 0) return "";
        return char.ToUpperInvariant(value[0]) + value.Substring(1).ToLowerInvariant();
    }

    private void ReindexMockDrawingObjects()
    {
        var objects = GetActiveMockDrawingObjects();
        for (var i = 0; i < objects.Count; i++) objects[i].Index = i;
    }

    private void ReindexMockDrawingViews()
    {
        var views = GetActiveMockDrawingViews();
        var objects = GetActiveMockDrawingObjects();
        for (var i = 0; i < views.Count; i++)
        {
            views[i].Index = i;
            foreach (var obj in objects.Where(item =>
                         item.ViewId == views[i].ViewId && item.ViewId2 == views[i].ViewId2))
                obj.ViewIndex = i;
        }
    }

    private void StampOrigin(string guid, string value)
    {
        if (!_udasByGuid.TryGetValue(guid, out var udas))
        {
            udas = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            _udasByGuid[guid] = udas;
        }
        udas["MCP_ORIGIN"] = value;
    }

    private static void SwapEnds(ModelObjectInfo o)
    {
        (o.StartX, o.EndX) = (o.EndX, o.StartX);
        (o.StartY, o.EndY) = (o.EndY, o.StartY);
        (o.StartZ, o.EndZ) = (o.EndZ, o.StartZ);
    }

    private static void Recenter(ModelObjectInfo o)
    {
        if (o.StartX.HasValue && o.EndX.HasValue) o.CenterX = (o.StartX + o.EndX) / 2.0;
        if (o.StartY.HasValue && o.EndY.HasValue) o.CenterY = (o.StartY + o.EndY) / 2.0;
        if (o.StartZ.HasValue && o.EndZ.HasValue) o.CenterZ = (o.StartZ + o.EndZ) / 2.0;
    }

    private ModelObjectInfo MakeInfoFromSpec(PartSpec spec, string guid, int id)
    {
        var kind = (spec.Kind ?? "beam").Trim().ToLowerInvariant();
        var info = new ModelObjectInfo
        {
            Guid = guid,
            Id = id,
            Type = kind == "plate" ? "ContourPlate" : (kind == "column" ? "Column" : "Beam"),
            Name = spec.Name ?? "",
            Class = spec.Class ?? "",
            Profile = spec.Profile ?? "",
            Material = spec.Material ?? "",
            Finish = "PAINT",
            Phase = spec.Phase ?? 1,
            PartPrefix = string.IsNullOrWhiteSpace(spec.PartPrefix) ? "P" : spec.PartPrefix!.Trim(),
            PartStartNumber = spec.PartStartNumber ?? 1,
            AssemblyPrefix = string.IsNullOrWhiteSpace(spec.AssemblyPrefix) ? (kind == "beam" ? "B" : "A") : spec.AssemblyPrefix!.Trim(),
            AssemblyStartNumber = spec.AssemblyStartNumber ?? 1,
            Position = ResolveMockPosition(
                spec.MatchPositionGuid,
                spec.Position,
                kind == "column" ? new PartPosition { Plane = "MIDDLE", Depth = "MIDDLE" } : null),
        };

        if (spec.Start != null && spec.End != null)
        {
            info.StartX = spec.Start.X; info.StartY = spec.Start.Y; info.StartZ = spec.Start.Z;
            info.EndX = spec.End.X; info.EndY = spec.End.Y; info.EndZ = spec.End.Z;
            var dx = spec.End.X - spec.Start.X;
            var dy = spec.End.Y - spec.Start.Y;
            var dz = spec.End.Z - spec.Start.Z;
            var len = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            info.LengthMm = Math.Round(len, 1);
            info.WeightKg = Math.Round(len / 1000.0 * 50.0, 1); // nominal synthetic density
            Recenter(info);
        }
        else if (spec.Contour != null && spec.Contour.Count > 0)
        {
            info.CenterX = spec.Contour.Average(p => p.X);
            info.CenterY = spec.Contour.Average(p => p.Y);
            info.CenterZ = spec.Contour.Average(p => p.Z);
            info.WeightKg = 25.0;
        }

        return info;
    }

    private PartPosition? ResolveMockPosition(
        string? matchGuid,
        PartPosition? explicitPosition,
        PartPosition? current = null)
    {
        PartPosition? basis = current;
        if (!string.IsNullOrWhiteSpace(matchGuid))
            basis = GetObjectByGuid(matchGuid!)?.Position;

        if (basis == null && explicitPosition == null) return null;
        return MergePosition(basis, explicitPosition);
    }

    private static PartPosition MergePosition(PartPosition? basis, PartPosition? overlay) =>
        new PartPosition
        {
            Plane = overlay?.Plane ?? basis?.Plane,
            PlaneOffset = overlay?.PlaneOffset ?? basis?.PlaneOffset,
            Rotation = overlay?.Rotation ?? basis?.Rotation,
            RotationOffset = overlay?.RotationOffset ?? basis?.RotationOffset,
            Depth = overlay?.Depth ?? basis?.Depth,
            DepthOffset = overlay?.DepthOffset ?? basis?.DepthOffset,
        };

    // ---------------------------------------------------------------- helpers ----

    private static void Bump(IDictionary<string, int> d, string key)
    {
        if (string.IsNullOrEmpty(key)) key = "(none)";
        d[key] = d.TryGetValue(key, out var c) ? c + 1 : 1;
    }

    private static bool Eq(string a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static bool Contains(string a, string? b) =>
        a.IndexOf(b ?? "", StringComparison.OrdinalIgnoreCase) >= 0;

    /// <summary>
    /// Type names that count as physical parts, mirroring the real backend's parts chain
    /// (which enumerates BEAM/POLYBEAM/CONTOURPLATE/... instead of walking all objects).
    /// </summary>
    private static readonly HashSet<string> PartTypeNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Beam", "Column", "PolyBeam", "ContourPlate", "BentPlate",
        "LoftedPlate", "SpiralBeam", "Brep", "CustomPart", "Plate",
    };

    /// <summary>Selection > parts filter > all, mirroring the real backend's scan scopes.</summary>
    private IEnumerable<ModelObjectInfo> ScopedObjects(bool useSelection, bool partsOnly)
    {
        IEnumerable<ModelObjectInfo> source = useSelection ? _selectedObjects : _objects;
        return partsOnly && !useSelection ? source.Where(o => PartTypeNames.Contains(o.Type)) : source;
    }

    /// <summary>
    /// Per-object equivalent of the <see cref="FindObjects"/> filter chain, for streaming
    /// scans (aggregation/discovery) that need cursor semantics over the raw source order.
    /// </summary>
    private bool MatchesFilters(ModelObjectInfo o, ObjectQuery query)
    {
        if (query.GuidIn != null && query.GuidIn.Count > 0 &&
            !query.GuidIn.Any(g => !string.IsNullOrWhiteSpace(g) && Eq(o.Guid, g)))
            return false;
        if (!string.IsNullOrWhiteSpace(query.Type) && !Eq(o.Type, query.Type)) return false;
        if (!string.IsNullOrWhiteSpace(query.Class) && !Eq(o.Class, query.Class)) return false;
        if (!string.IsNullOrWhiteSpace(query.Profile) && !Contains(o.Profile, query.Profile)) return false;
        if (!string.IsNullOrWhiteSpace(query.Material) && !Contains(o.Material, query.Material)) return false;
        if (!string.IsNullOrWhiteSpace(query.NameContains) && !Contains(o.Name, query.NameContains)) return false;
        if (query.Phase.HasValue && (o.Phase ?? 1) != query.Phase.Value) return false;
        if (query.BboxMin != null && query.BboxMax != null)
        {
            var minX = o.MinX ?? (o.StartX.HasValue && o.EndX.HasValue ? Math.Min(o.StartX.Value, o.EndX.Value) : o.CenterX);
            var maxX = o.MaxX ?? (o.StartX.HasValue && o.EndX.HasValue ? Math.Max(o.StartX.Value, o.EndX.Value) : o.CenterX);
            var minY = o.MinY ?? (o.StartY.HasValue && o.EndY.HasValue ? Math.Min(o.StartY.Value, o.EndY.Value) : o.CenterY);
            var maxY = o.MaxY ?? (o.StartY.HasValue && o.EndY.HasValue ? Math.Max(o.StartY.Value, o.EndY.Value) : o.CenterY);
            var minZ = o.MinZ ?? (o.StartZ.HasValue && o.EndZ.HasValue ? Math.Min(o.StartZ.Value, o.EndZ.Value) : o.CenterZ);
            var maxZ = o.MaxZ ?? (o.StartZ.HasValue && o.EndZ.HasValue ? Math.Max(o.StartZ.Value, o.EndZ.Value) : o.CenterZ);
            if (!minX.HasValue || !maxX.HasValue || !minY.HasValue || !maxY.HasValue || !minZ.HasValue || !maxZ.HasValue)
                return false;
            if (maxX.Value < query.BboxMin.X || minX.Value > query.BboxMax.X ||
                maxY.Value < query.BboxMin.Y || minY.Value > query.BboxMax.Y ||
                maxZ.Value < query.BboxMin.Z || minZ.Value > query.BboxMax.Z)
                return false;
        }
        if (!string.IsNullOrWhiteSpace(query.UdaName) && query.UdaIsEmpty)
        {
            if (_udasByGuid.TryGetValue(o.Guid, out var udas) &&
                udas.TryGetValue(query.UdaName!, out var current) &&
                !string.IsNullOrWhiteSpace(current))
                return false;
        }
        else if (!string.IsNullOrWhiteSpace(query.UdaName) && !string.IsNullOrWhiteSpace(query.UdaEquals))
        {
            if (!_udasByGuid.TryGetValue(o.Guid, out var udas)) return false;
            if (!udas.TryGetValue(query.UdaName!, out var value) ||
                !string.Equals(value, query.UdaEquals, StringComparison.OrdinalIgnoreCase))
                return false;
        }
        if (!string.IsNullOrWhiteSpace(query.AttributeName))
        {
            if (!TryGetAttributeValue(o, query.AttributeName!, out var value)) return false;
            if (!string.IsNullOrWhiteSpace(query.AttributeEquals) && !Eq(value, query.AttributeEquals)) return false;
            if (!string.IsNullOrWhiteSpace(query.AttributeContains) && !Contains(value, query.AttributeContains)) return false;
        }
        return true;
    }

    private string ReadGroupKey(ModelObjectInfo obj, GroupKeyMode mode, string keyName)
    {
        switch (mode)
        {
            case GroupKeyMode.All: return "(all)";
            case GroupKeyMode.Type: return obj.Type;
            case GroupKeyMode.Class: return obj.Class;
            case GroupKeyMode.Profile: return obj.Profile;
            case GroupKeyMode.Material: return obj.Material;
            case GroupKeyMode.Name: return obj.Name;
            case GroupKeyMode.Assembly: return obj.AssemblyPos ?? "";
            case GroupKeyMode.Uda:
                return _udasByGuid.TryGetValue(obj.Guid, out var udas) &&
                       udas.TryGetValue(keyName, out var udaValue)
                    ? udaValue
                    : "";
            case GroupKeyMode.Attribute:
                return TryGetAttributeValue(obj, keyName, out var attrValue) ? attrValue : "";
            default: return "";
        }
    }

    private bool TryGetAttributeValue(ModelObjectInfo obj, string attributeName, out string value)
    {
        value = "";
        if (obj == null || string.IsNullOrWhiteSpace(attributeName)) return false;

        switch (attributeName.Trim().ToUpperInvariant())
        {
            case "GUID": value = obj.Guid; return true;
            case "ID": value = obj.Id.ToString(); return true;
            case "TYPE": value = obj.Type; return true;
            case "NAME": value = obj.Name; return true;
            case "CLASS": value = obj.Class; return true;
            case "PROFILE": value = obj.Profile; return true;
            case "MATERIAL": value = obj.Material; return true;
            case "ASSEMBLY_POS": value = obj.AssemblyPos ?? ""; return !string.IsNullOrEmpty(value);
            case "FINISH": value = obj.Finish ?? ""; return !string.IsNullOrEmpty(value);
            case "WEIGHT": value = obj.WeightKg?.ToString() ?? ""; return obj.WeightKg.HasValue;
            case "LENGTH": value = obj.LengthMm?.ToString() ?? ""; return obj.LengthMm.HasValue;
            default:
                if (!_udasByGuid.TryGetValue(obj.Guid, out var udas)) return false;
                if (!udas.TryGetValue(attributeName, out value)) return false;
                value = value ?? "";
                return true;
        }
    }

    private IReadOnlyList<string> BuildAttributeCandidateList(IReadOnlyList<string>? requested)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var builtIn in DefaultAttributeCandidates)
            set.Add(builtIn);

        if (requested != null)
        {
            foreach (var candidate in requested)
                if (!string.IsNullOrWhiteSpace(candidate))
                    set.Add(candidate.Trim());
        }

        foreach (var udas in _udasByGuid.Values)
            foreach (var udaName in udas.Keys)
                set.Add(udaName);

        return set.ToList();
    }

    private static bool ValueMatches(string candidate, string value, bool exactMatch)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        return exactMatch ? Eq(candidate, value) : Contains(candidate, value);
    }

    private static void AddConnectionSignature(
        ModelObjectInfo beam,
        IReadOnlyList<ModelObjectInfo> all,
        double toleranceMm,
        bool startPoint,
        IDictionary<string, int> signatures)
    {
        var x = startPoint ? beam.StartX : beam.EndX;
        var y = startPoint ? beam.StartY : beam.EndY;
        var z = startPoint ? beam.StartZ : beam.EndZ;
        if (!x.HasValue || !y.HasValue || !z.HasValue) return;

        var neighbors = new List<string>();
        foreach (var obj in all)
        {
            if (string.Equals(obj.Guid, beam.Guid, StringComparison.OrdinalIgnoreCase)) continue;
            if (!IsNearPoint(obj, x.Value, y.Value, z.Value, toleranceMm)) continue;
            neighbors.Add(BuildNeighborLabel(obj));
        }

        if (neighbors.Count == 0) return;

        neighbors.Sort(StringComparer.OrdinalIgnoreCase);
        var signature = string.Join(" + ", neighbors.Distinct(StringComparer.OrdinalIgnoreCase));
        signatures[signature] = signatures.TryGetValue(signature, out var count) ? count + 1 : 1;
    }

    private static bool IsNearPoint(ModelObjectInfo obj, double x, double y, double z, double toleranceMm)
    {
        var expandedMinX = (obj.MinX ?? obj.CenterX ?? x) - toleranceMm;
        var expandedMinY = (obj.MinY ?? obj.CenterY ?? y) - toleranceMm;
        var expandedMinZ = (obj.MinZ ?? obj.CenterZ ?? z) - toleranceMm;
        var expandedMaxX = (obj.MaxX ?? obj.CenterX ?? x) + toleranceMm;
        var expandedMaxY = (obj.MaxY ?? obj.CenterY ?? y) + toleranceMm;
        var expandedMaxZ = (obj.MaxZ ?? obj.CenterZ ?? z) + toleranceMm;

        return x >= expandedMinX && x <= expandedMaxX &&
               y >= expandedMinY && y <= expandedMaxY &&
               z >= expandedMinZ && z <= expandedMaxZ;
    }

    private static string BuildNeighborLabel(ModelObjectInfo obj)
    {
        var profile = string.IsNullOrWhiteSpace(obj.Profile) ? "(none)" : obj.Profile;
        return (obj.Type ?? "") + ":" + profile;
    }

    private static IReadOnlyList<T> Limit<T>(List<T> src, int? limit)
    {
        if (limit is int n && n <= 0) return new List<T>();
        return limit is int cap && cap < src.Count ? src.GetRange(0, cap) : src;
    }

    private void SeedUdas()
    {
        foreach (var obj in _objects)
        {
            var baseMark = obj.Name == "COLUMN" ? "BK1" : (obj.Name == "BEAM" ? "BK2" : "");
            _udasByGuid[obj.Guid] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["MCP_TAG"] = "mock",
                ["MCP_TYPE"] = obj.Type,
                ["RU_FN1_MRK"] = baseMark,
                ["RU_OBJ_TYPE"] = obj.Name,
            };

            // Approval-status fixture on USER_FIELD_1 — the most common real-world UDA
            // (review workflows): columns approved, braces rejected, main beams partially,
            // everything else unset. Gives uda-grouping/discovery something realistic.
            var status = obj.Name == "COLUMN" ? "Approved"
                : obj.Name == "BRACE" ? "Rejected"
                : obj.Class == "3" ? "Partially approved"
                : "";
            if (status.Length > 0)
                _udasByGuid[obj.Guid]["USER_FIELD_1"] = status;
        }
    }

    private static List<DrawingInfo> BuildSampleDrawings() =>
        new List<DrawingInfo>
        {
            new DrawingInfo
            {
                Key = "AssemblyDrawing|00000000-0000-0000-0000-000000001000|1|A-1",
                DrawingId = 10001,
                Type = "AssemblyDrawing",
                Mark = "A-1",
                Name = "COLUMN ASSEMBLY",
                Title1 = "COLUMN C1",
                AssociatedModelGuid = "00000000-0000-0000-0000-000000001000",
                SheetNumber = 1,
                IsReadyForIssue = true,
                UpToDateStatus = "DrawingIsUpToDate",
                CreationDate = new DateTime(2026, 1, 10),
                ModificationDate = new DateTime(2026, 7, 20),
                PlotFileName = "A-1.pdf",
            },
            new DrawingInfo
            {
                Key = "GeneralArrangementDrawing|||G-101",
                DrawingId = 10002,
                Type = "GeneralArrangementDrawing",
                Mark = "G-101",
                Name = "PLAN +4000",
                Title1 = "STEEL FRAMING PLAN",
                IsIssued = true,
                IsIssuedButModified = true,
                UpToDateStatus = "PartsWereModified",
                CreationDate = new DateTime(2026, 2, 1),
                ModificationDate = new DateTime(2026, 7, 22),
                IssuingDate = new DateTime(2026, 7, 15),
                PlotFileName = "G-101.pdf",
            },
            new DrawingInfo
            {
                Key = "SinglePartDrawing|00000000-0000-0000-0000-000000001004|1|B-1",
                DrawingId = 10003,
                Type = "SinglePartDrawing",
                Mark = "B-1",
                Name = "BEAM",
                AssociatedModelGuid = "00000000-0000-0000-0000-000000001004",
                SheetNumber = 1,
                IsLocked = true,
                IsLockedBy = "mock-user",
                UpToDateStatus = "DrawingIsUpToDateButMayNeedChecking",
                CreationDate = new DateTime(2026, 3, 5),
                ModificationDate = new DateTime(2026, 7, 18),
                PlotFileName = "B-1.pdf",
            },
        };

    private static List<DrawingViewInfo> BuildSampleDrawingViews() =>
        new List<DrawingViewInfo>
        {
            new DrawingViewInfo
            {
                Index = 0,
                ViewId = 11001,
                Type = "FrontView",
                Name = "FRONT",
                Origin = new Point3D(40, 80, 0),
                FrameOrigin = new Point3D(0, 0, 0),
                Width = 180,
                Height = 120,
                Scale = 10,
                RestrictionMin = new Point3D(-1000, -500, -500),
                RestrictionMax = new Point3D(1000, 4500, 500),
                // Looks at the XZ plane: view X = global X, view Y = global Z.
                ViewCoordinateSystem = MockCoordinateSystem(0, 0, 1),
                DisplayCoordinateSystem = MockCoordinateSystem(0, 0, 1),
                ModelObjectCount = 8,
            },
            new DrawingViewInfo
            {
                Index = 1,
                ViewId = 11002,
                Type = "TopView",
                Name = "TOP",
                Origin = new Point3D(240, 80, 0),
                FrameOrigin = new Point3D(0, 0, 0),
                Width = 160,
                Height = 120,
                Scale = 10,
                RestrictionMin = new Point3D(-1000, -1000, -100),
                RestrictionMax = new Point3D(7000, 7000, 4100),
                // Plan: view X = global X, view Y = global Y.
                ViewCoordinateSystem = MockCoordinateSystem(0, 1, 0),
                DisplayCoordinateSystem = MockCoordinateSystem(0, 1, 0),
                ModelObjectCount = 18,
            },
        };

    /// <summary>Global-origin coordinate system with X = global X and the given Y axis.</summary>
    private static CoordinateSystemInfo MockCoordinateSystem(double yx, double yy, double yz) =>
        new CoordinateSystemInfo
        {
            Origin = new Point3D(0, 0, 0),
            AxisX = new Point3D(1, 0, 0),
            AxisY = new Point3D(yx, yy, yz),
        };

    private static List<DrawingObjectInfo> BuildSampleDrawingObjects() =>
        new List<DrawingObjectInfo>
        {
            new DrawingObjectInfo
            {
                Index = 0,
                ObjectId = 12001,
                ViewIndex = 0,
                ViewId = 11001,
                ViewName = "FRONT",
                Type = "Part",
                ModelGuid = "00000000-0000-0000-0000-000000001000",
                ModelId = 1000,
                IsHidden = false,
            },
            new DrawingObjectInfo
            {
                Index = 1,
                ObjectId = 12002,
                ViewIndex = 0,
                ViewId = 11001,
                ViewName = "FRONT",
                Type = "Text",
                Text = "TYP.",
                Points = new List<Point3D> { new Point3D(120, 60, 0) },
                BoundingMin = new Point3D(120, 60, 0),
                BoundingMax = new Point3D(145, 66, 0),
                IsHidden = false,
            },
            new DrawingObjectInfo
            {
                Index = 2,
                ObjectId = 12003,
                ViewIndex = 1,
                ViewId = 11002,
                ViewName = "TOP",
                Type = "Line",
                Points = new List<Point3D>
                {
                    new Point3D(0, 0, 0),
                    new Point3D(6000, 0, 0),
                },
                Bulge = 0,
                IsHidden = false,
            },
            new DrawingObjectInfo
            {
                Index = 3,
                ObjectId = 12004,
                ViewIndex = 0,
                ViewId = 11001,
                ViewName = "FRONT",
                Type = "StraightDimensionSet",
                Points = new List<Point3D>
                {
                    new Point3D(0, 0, 0),
                    new Point3D(0, 4000, 0),
                },
                IsHidden = false,
            },
        };

    /// <summary>Build a small, deterministic synthetic steel frame (~42 objects).</summary>
    private static List<ModelObjectInfo> BuildSampleModel()
    {
        var list = new List<ModelObjectInfo>();
        var id = 1000;

        void Add(string type, string name, string cls, string profile, string material,
                 double lengthMm, double weightKg, string pos,
                 double centerX, double centerY, double centerZ,
                 double? startX = null, double? startY = null, double? startZ = null,
                 double? endX = null, double? endY = null, double? endZ = null)
        {
            var minX = centerX - 100;
            var minY = centerY - 100;
            var minZ = centerZ - 100;
            var maxX = centerX + 100;
            var maxY = centerY + 100;
            var maxZ = centerZ + 100;
            list.Add(new ModelObjectInfo
            {
                Guid = $"00000000-0000-0000-0000-{id:D12}",
                Id = id,
                Type = type,
                Name = name,
                Class = cls,
                Profile = profile,
                Material = material,
                LengthMm = lengthMm > 0 ? lengthMm : null,
                WeightKg = Math.Round(weightKg, 1),
                Finish = "PAINT",
                AssemblyPos = pos,
                CenterX = centerX,
                CenterY = centerY,
                CenterZ = centerZ,
                StartX = startX,
                StartY = startY,
                StartZ = startZ,
                EndX = endX,
                EndY = endY,
                EndZ = endZ,
                MinX = minX,
                MinY = minY,
                MinZ = minZ,
                MaxX = maxX,
                MaxY = maxY,
                MaxZ = maxZ,
                Position = type == "Beam" || type == "ContourPlate"
                    ? new PartPosition
                    {
                        Plane = "MIDDLE",
                        PlaneOffset = 0,
                        Rotation = "FRONT",
                        RotationOffset = 0,
                        Depth = "MIDDLE",
                        DepthOffset = 0,
                    }
                    : null,
            });
            id++;
        }

        // Columns: HEA300 ~ 88.3 kg/m
        var columnPoints = new[]
        {
            new { X = 0.0, Y = 0.0 },
            new { X = 6000.0, Y = 0.0 },
            new { X = 0.0, Y = 6000.0 },
            new { X = 6000.0, Y = 6000.0 },
        };
        for (var i = 0; i < columnPoints.Length; i++)
        {
            var p = columnPoints[i];
            Add("Beam", "COLUMN", "2", "HEA300", "S355J2", 4000, 4.0 * 88.3, $"C{i + 1}",
                p.X, p.Y, 2000,
                p.X, p.Y, 0,
                p.X, p.Y, 4000);
        }

        // Main beams: IPE400 ~ 66.3 kg/m (at elevation 4000)
        Add("Beam", "BEAM", "3", "IPE400", "S355J2", 6000, 6.0 * 66.3, "B1", 3000, 0, 4000, 0, 0, 4000, 6000, 0, 4000);
        Add("Beam", "BEAM", "3", "IPE400", "S355J2", 6000, 6.0 * 66.3, "B2", 3000, 6000, 4000, 0, 6000, 4000, 6000, 6000, 4000);
        Add("Beam", "BEAM", "3", "IPE400", "S355J2", 6000, 6.0 * 66.3, "B3", 0, 3000, 4000, 0, 0, 4000, 0, 6000, 4000);
        Add("Beam", "BEAM", "3", "IPE400", "S355J2", 6000, 6.0 * 66.3, "B4", 6000, 3000, 4000, 6000, 0, 4000, 6000, 6000, 4000);
        Add("Beam", "BEAM", "3", "IPE400", "S355J2", 6000, 6.0 * 66.3, "B5", 3000, 3000, 4000, 0, 0, 4000, 6000, 6000, 4000);
        Add("Beam", "BEAM", "3", "IPE400", "S355J2", 6000, 6.0 * 66.3, "B6", 3000, 3000, 4000, 6000, 0, 4000, 0, 6000, 4000);

        // Secondary beams: IPE200 ~ 22.4 kg/m
        for (var i = 0; i < 8; i++)
        {
            var x = (i % 4) * 2000.0;
            var y = (i / 4) * 6000.0 + 1500.0;
            Add("Beam", "BEAM", "4", "IPE200", "S235JR", 3000, 3.0 * 22.4, $"B{i + 10}",
                x + 1500, y, 3000,
                x, y, 3000,
                x + 3000, y, 3000);
        }

        // Braces: L100*100*10 ~ 15.0 kg/m
        Add("Beam", "BRACE", "5", "L100*100*10", "S235JR", 4200, 4.2 * 15.0, "BR1", 3000, 0, 2000, 0, 0, 0, 6000, 0, 4000);
        Add("Beam", "BRACE", "5", "L100*100*10", "S235JR", 4200, 4.2 * 15.0, "BR2", 3000, 6000, 2000, 0, 6000, 0, 6000, 6000, 4000);
        Add("Beam", "BRACE", "5", "L100*100*10", "S235JR", 4200, 4.2 * 15.0, "BR3", 0, 3000, 2000, 0, 0, 0, 0, 6000, 4000);
        Add("Beam", "BRACE", "5", "L100*100*10", "S235JR", 4200, 4.2 * 15.0, "BR4", 6000, 3000, 2000, 6000, 0, 0, 6000, 6000, 4000);

        // Base plates: PL20*400, ~25 kg each
        for (var i = 0; i < columnPoints.Length; i++)
        {
            var p = columnPoints[i];
            Add("ContourPlate", "BASE PLATE", "7", "PL20*400", "S355J2", 400, 25.1, $"P{i + 1}",
                p.X, p.Y, 10);
        }

        // Bolts: M20 8.8, ~0.25 kg each
        for (var i = 0; i < 16; i++)
        {
            var p = columnPoints[i % columnPoints.Length];
            Add("Bolt", "M20", "0", "M20", "8.8", 0, 0.25, "BOLT",
                p.X + (i % 2 == 0 ? 60 : -60),
                p.Y + ((i / 2) % 2 == 0 ? 60 : -60),
                50);
        }

        // Curved member (issue #15): a PD168.3*6 tube arch over the Y=3000 line, modelled like a
        // Tekla curved beam — a PolyBeam whose apex carries CHAMFER_ARC_POINT (see
        // MockTeklaModelService.CurveGeometry.cs). Appended LAST so every older fixture keeps its
        // id and GUID. ~24.0 kg/m.
        Add("PolyBeam", "ARCH", "6", ArchProfile, "S355J2", ArchLength, ArchLength / 1000 * 24.02, "A1",
            3000, 3000, 4500,
            ArchStart.X, ArchStart.Y, ArchStart.Z,
            ArchEnd.X, ArchEnd.Y, ArchEnd.Z);
        var arch = list[list.Count - 1];
        arch.MinX = -50.49;
        arch.MaxX = 6050.49;
        arch.MinY = 3000 - ArchDiameter / 2;
        arch.MaxY = 3000 + ArchDiameter / 2;
        arch.MinZ = 3932.68;
        arch.MaxZ = ArchApex.Z + ArchDiameter / 2;
        arch.Position = new PartPosition
        {
            Plane = "MIDDLE",
            Rotation = "FRONT",
            Depth = "MIDDLE",
        };

        return list;
    }
}
