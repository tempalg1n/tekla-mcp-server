using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TeklaMcp.Core;
using TeklaMcp.Core.Geometry;
using TeklaMcp.Core.Models;
using TS = Tekla.Structures;
using TSC = Tekla.Structures.Catalogs;
using TSM = Tekla.Structures.Model;
using TSMC = Tekla.Structures.Model.Collaboration;
using TSMI = Tekla.Structures.ModelInternal;
using TSMUI = Tekla.Structures.Model.UI;
using TSG = Tekla.Structures.Geometry3d;

namespace TeklaMcp.Tekla;

/// <summary>
/// REAL implementation of <see cref="ITeklaModelService"/> backed by the Tekla Open API.
///
/// Verification status: compiled against every supported Tekla version (2021–2026); read paths,
/// part/connection writes and the reconnect are exercised on live Tekla 2021/2023, while other
/// calls are only signature-checked. <c>// TODO(windows):</c> marks what still needs a live run,
/// and docs/tekla-api-notes.md is the per-call ledger — check it before trusting a call.
///
/// How the connection works: this runs as a STANDALONE process and connects to an
/// already-running Tekla Structures with a model open. <c>new TSM.Model()</c> establishes
/// that connection; <c>GetConnectionStatus()</c> reports whether it succeeded.
/// </summary>
public sealed partial class TeklaModelService : ITeklaModelService
{
    private const string BackendName = "Tekla";
    private static readonly string[] DefaultAttributeCandidates =
    {
        "ASSEMBLY_POS",
        "PART_POS",
        "PROFILE",
        "MATERIAL",
        "NAME",
        "CLASS",
        "PHASE",
        "USER_PHASE",
        "RU_FN1_MRK",
        // The generic user fields are the most common UDAs in real models (approval status,
        // checker names, ...) — their absence here made value searches return false negatives.
        "USER_FIELD_1",
        "USER_FIELD_2",
        "USER_FIELD_3",
        "USER_FIELD_4",
        "COMMENT",
    };

    private static bool _oneTimeInitDone;

    /// <param name="channel">The Open API client the caller is about to create (Model, or
    /// Drawing for the drawing tools) — the one whose channel must be published.</param>
    private static void EnsureTeklaReady(TeklaChannel channel = TeklaChannel.Model)
    {
        // Per-version build (issue #11): refuse to talk to a Tekla whose major version differs
        // from the one this build was compiled for — BEFORE any remoting call can fail with
        // something cryptic. Also catches binds the resolver never saw (e.g. a same-baseline
        // GAC copy on a machine running a different Tekla, the old issue #7 failure mode).
        TeklaAssemblyResolver.EnsureVersionMatch();

        // Align() caches its own result and keeps retrying while Tekla publishes no pipes yet,
        // so calling it per-operation makes "start server first, open Tekla later" work.
        TeklaRemotingChannel.Align();

        // ...but only if nothing dials a missing channel in the meantime: a proxy created then is
        // dead for the process. Throws a plain "not running, nothing touched" error instead.
        TeklaRemotingChannel.EnsurePublished(channel);

        if (_oneTimeInitDone) return;
        _oneTimeInitDone = true;

        // Process-wide switch (static): fetch object data in batches during enumeration instead
        // of one remoting round-trip per property read — the biggest speedup on large models
        // (issue #5).
        try { TSM.ModelObjectEnumerator.AutoFetch = true; }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[tekla] AutoFetch unavailable (continuing): " + ErrorText.Flatten(ex));
        }

        // A GAC-sourced bind is harmless with per-version builds — a strong-named bind needs
        // the exact compiled version, which is protocol-compatible by definition — but log it,
        // as it means the running Tekla's own (possibly service-packed) DLLs were bypassed.
        var asm = typeof(TSM.Model).Assembly;
        if (asm.GlobalAssemblyCache)
            Console.Error.WriteLine(
                $"[tekla] note: Tekla.Structures.Model {asm.GetName().Version} was loaded from the GAC " +
                $"(same version as this build), not from {TeklaAssemblyResolver.BinDir ?? "the Tekla bin"}.");
    }

    static TeklaModelService()
    {
        // Intentionally empty — touching Tekla types here (Align / AutoFetch) can recurse
        // through AssemblyResolve while TeklaMcp.Tekla is still loading and overflow the stack.
        // All Tekla-touching init lives in EnsureTeklaReady(), called lazily per operation.
    }

    public ConnectionInfo GetConnectionInfo()
    {
        ConnectionInfo info;
        try
        {
            info = ProbeConnection();
        }
        catch (Exception ex)
        {
            // ProbeConnection catches everything it RUNS; this catches what fails before it runs.
            // Compiling it binds the Open API, so an assembly the resolver cannot supply surfaces at
            // this call — on Tekla 2026 a bare FileNotFoundException reached the agent (issue #17).
            info = new ConnectionInfo
            {
                Connected = false,
                Backend = BackendName,
                Message = TeklaRemotingChannel.DiagnoseConnectionFailure(ex),
            };
        }
        return WithTeklaIdentity(info);
    }

    public WriteTarget GetWriteTarget()
    {
        var model = GetConnectedModel();
        var info = model.GetInfo();
        var target = new WriteTarget
        {
            ModelName = info.ModelName ?? "",
            ModelPath = info.ModelPath ?? "",
        };
        TeklaRemotingChannel.IdentifyInstance(target);
        return target;
    }

    /// <summary>Build/binding facts the tool layer cannot know; filled on every outcome.</summary>
    private static ConnectionInfo WithTeklaIdentity(ConnectionInfo info)
    {
        try { info.CompiledTeklaVersion = TeklaAssemblyResolver.CompiledVersion?.ToString(); } catch { }
        try
        {
            info.TeklaBinDir = TeklaAssemblyResolver.BinDir;
            info.TeklaBinDirSource = TeklaAssemblyResolver.Source;
            info.TeklaAssemblyFolders = TeklaAssemblyResolver.ProbeDirectories.ToList();
            info.AssemblyLoadProblems = TeklaAssemblyResolver.LoadProblems.ToList();
        }
        catch { }
        info.TeklaProcesses = TeklaRemotingChannel.ListTeklaProcesses();
        return info;
    }

    private static ConnectionInfo ProbeConnection()
    {
        try
        {
            ConnectModel(out var info); // reconnects after a Tekla restart, like every other tool
            var open = ModelPaths.IsOpenModel(info.ModelName, info.ModelPath);
            string? fingerprint = null, lastSavedUtc = null;
            long? dbSizeBytes = null;
            if (open)
                ModelPaths.TryReadModelFingerprint(
                    info.ModelPath, info.ModelName, out fingerprint, out lastSavedUtc, out dbSizeBytes);
            return new ConnectionInfo
            {
                Connected = true,
                ApiConnected = true,
                ModelOpen = open,
                ModelReady = open,
                Backend = BackendName,
                ModelName = info.ModelName ?? "",
                ModelPath = info.ModelPath ?? "",
                ModelLastSavedUtc = lastSavedUtc,
                ModelDbSizeBytes = dbSizeBytes,
                ModelFingerprint = fingerprint,
                Message = open ? null : ModelPaths.NoOpenModelMessage(info.ModelName, info.ModelPath),
                LastReconnect = TeklaRemotingChannel.LastReconnect,
            };
        }
        catch (Exception ex)
        {
            // GetConnectionStatus() is only a local null check on the proxy, so a Tekla restart
            // surfaces here, as a RemotingException from GetInfo(). Say what broke and what the
            // user must restart instead of echoing the raw IPC error (field report MCP-SCF-011).
            return new ConnectionInfo
            {
                Connected = false,
                Backend = BackendName,
                Message = TeklaRemotingChannel.DiagnoseConnectionFailure(ex),
                LastReconnect = TeklaRemotingChannel.LastReconnect,
            };
        }
    }

    public NumberingStatus GetNumberingStatus(IReadOnlyList<string>? guids)
    {
        // A lost connection propagates (the tool-error filter diagnoses it): never "unknown".
        var model = ConnectModel(out var info);
        var status = new NumberingStatus
        {
            Backend = BackendName,
            ModelName = info.ModelName ?? "",
            ModelPath = info.ModelPath ?? "",
        };
        status.Notes.Add(
            "Status queries only (Operation.IsNumberingUpToDateAll / IsNumberingUpToDate): nothing " +
            "was numbered, saved or changed. Marks without '?' are not proof of current numbering.");

        try
        {
            status.UpToDateAll = TSM.Operations.Operation.IsNumberingUpToDateAll();
        }
        catch (Exception ex) when (!ConnectionErrors.IsTeklaConnectionFailure(ex))
        {
            status.Message = "IsNumberingUpToDateAll failed: " + ErrorText.Flatten(ex);
        }

        var requested = (guids ?? new List<string>()).Where(g => !string.IsNullOrWhiteSpace(g)).ToList();
        status.NotChecked = Math.Max(0, requested.Count - NumberingStatus.ObjectLimit);
        foreach (var guid in requested.Take(NumberingStatus.ObjectLimit))
        {
            var row = new NumberingObjectStatus { Guid = guid.Trim() };
            status.Objects.Add(row);
            var mo = TrySelectObjectByGuid(model, row.Guid);
            if (mo is null)
            {
                status.NotFound++;
                continue;
            }
            row.Found = true;
            row.Type = mo.GetType().Name;
            try
            {
                row.UpToDate = TSM.Operations.Operation.IsNumberingUpToDate(mo);
            }
            catch (Exception ex) when (!ConnectionErrors.IsTeklaConnectionFailure(ex))
            {
                row.Error = ErrorText.Flatten(ex);
            }
            var partPos = "";
            if (mo.GetReportProperty("PART_POS", ref partPos) && partPos.Length > 0) row.PartPos = partPos;
            var assemblyPos = "";
            if (mo.GetReportProperty("ASSEMBLY_POS", ref assemblyPos) && assemblyPos.Length > 0) row.AssemblyPos = assemblyPos;
        }
        if (status.NotChecked > 0)
            status.Message = Aggregation.Append(status.Message,
                $"Only the first {NumberingStatus.ObjectLimit} GUIDs were checked; {status.NotChecked} were not.");
        return status;
    }

    public ModelSummary GetModelSummary(bool includeWeights = true, int? maxObjects = null)
    {
        var model = GetConnectedModel();
        RequireOpenModel();
        var summary = new ModelSummary { Backend = BackendName };
        var totalWeight = 0.0;

        // Streaming aggregation over cheap reads only: type + direct Part properties and
        // (optionally) the WEIGHT report property. No Map(), no solids, no LENGTH/ASSEMBLY_POS —
        // on large models those made this tool run past the MCP client's timeout (issue #5).
        var en = model.GetModelObjectSelector().GetAllObjects();
        while (en.MoveNext())
        {
            var mo = en.Current;
            if (mo is null) continue;

            if (maxObjects is int cap && cap > 0 && summary.TotalObjects >= cap)
            {
                summary.Truncated = true;
                summary.Message = $"Scan stopped after {cap} objects (maxObjects); all counts are partial.";
                break;
            }

            summary.TotalObjects++;
            Bump(summary.CountByType, mo.GetType().Name);

            if (mo is TSM.Part part)
            {
                var material = part.Material?.MaterialString ?? "";
                Bump(summary.CountByClass, part.Class ?? "");
                Bump(summary.CountByProfile, part.Profile?.ProfileString ?? "");
                Bump(summary.CountByMaterial, material);

                if (includeWeights)
                {
                    double weight = 0;
                    if (part.GetReportProperty("WEIGHT", ref weight))
                    {
                        totalWeight += weight;
                        summary.WeightByMaterialKg[Key(material)] =
                            summary.WeightByMaterialKg.TryGetValue(Key(material), out var cur) ? cur + weight : weight;
                    }
                }
            }
            else
            {
                Bump(summary.CountByClass, "");
                Bump(summary.CountByProfile, "");
                Bump(summary.CountByMaterial, "");
            }
        }

        if (!includeWeights)
            summary.Message = (summary.Message + " Weights skipped (includeWeights=false).").TrimStart();
        // null (not 0) when weights were skipped — 0 kg would read as a real measurement.
        summary.TotalWeightKg = includeWeights ? Math.Round(totalWeight, 1) : (double?)null;
        return summary;
    }

    public int CountObjects(ObjectQuery query)
    {
        var model = GetConnectedModel();
        RequireOpenModel();
        query = query ?? new ObjectQuery();

        // Completely unfiltered whole-model count: the enumerator knows its size — no walk.
        if (!query.UseSelection && IsUnfiltered(query))
            return model.GetModelObjectSelector().GetAllObjects().GetSize();

        // Filtered count: match on cheap direct properties only — never Map() (no report
        // properties, no solids). UDA/attribute reads happen only when the query uses them.
        var count = 0;
        foreach (var mo in EnumerateSource(model, query))
        {
            var info = MapBasic(mo);
            if (info is null || !Matches(info, query) || !MatchesUda(mo, query)) continue;
            count++;
        }
        return count;
    }

    private static bool IsUnfiltered(ObjectQuery q) =>
        (q.GuidIn is null || q.GuidIn.Count == 0) &&
        string.IsNullOrWhiteSpace(q.Type) &&
        string.IsNullOrWhiteSpace(q.Class) &&
        string.IsNullOrWhiteSpace(q.Profile) &&
        string.IsNullOrWhiteSpace(q.Material) &&
        string.IsNullOrWhiteSpace(q.NameContains) &&
        string.IsNullOrWhiteSpace(q.UdaName) &&
        string.IsNullOrWhiteSpace(q.AttributeName) &&
        q.BboxMin == null &&
        q.BboxMax == null &&
        !q.Phase.HasValue;

    public IReadOnlyList<ModelObjectInfo> GetAllObjects(int? limit = null)
    {
        var model = GetConnectedModel();
        RequireOpenModel();
        return InGlobalWorkPlane(model, () =>
        {
            var result = new List<ModelObjectInfo>();
            var en = model.GetModelObjectSelector().GetAllObjects();
            while (en.MoveNext())
            {
                var info = Map(en.Current);
                if (info is null) continue;
                result.Add(info);
                if (limit is int n && result.Count >= n) break;
            }
            return (IReadOnlyList<ModelObjectInfo>)result;
        });
    }

    public IReadOnlyList<ModelObjectInfo> FindObjects(ObjectQuery query, int? limit = null)
    {
        var model = GetConnectedModel();
        return InGlobalWorkPlane(model, () =>
        {
            var result = new List<ModelObjectInfo>();
            foreach (var mo in EnumerateSource(model, query))
            {
                // Cheap-first: match on directly readable properties, then pay for report
                // properties + solid only on the objects that matched (bounded by limit).
                var info = MapBasic(mo);
                if (info is null || !Matches(info, query) || !MatchesUda(mo, query)) continue;
                Enrich(mo, info, includeSolid: true);
                result.Add(info);
                if (limit is int n && result.Count >= n) break;
            }
            return (IReadOnlyList<ModelObjectInfo>)result;
        });
    }

    public ObjectUdaResult GetProperties(string guid, IReadOnlyList<string> names)
    {
        var result = new ObjectUdaResult { Guid = guid ?? "", Backend = BackendName };

        try
        {
            var model = GetConnectedModel();
            var mo = TrySelectObjectByGuid(model, guid ?? "");
            if (mo is null)
            {
                result.Message = "Object not found.";
                return result;
            }

            result.Guid = mo.Identifier.GUID.ToString();
            result.Id = mo.Identifier.ID;
            result.Type = mo.GetType().Name;

            foreach (var name in names)
            {
                if (string.IsNullOrWhiteSpace(name)) continue;
                if (TryGetAttributeValue(mo, name, out var value)) result.Udas[name] = value;
                else result.NotFound.Add(name);
            }

            if (result.NotFound.Count > 0 && result.Udas.Count == 0)
                result.Message =
                    "None of the requested names resolved on this " + result.Type +
                    ". Report-property names are template names (VOLUME, AREA, ASSEMBLY_POS); " +
                    "use tekla_find_attributes_by_value to discover where a known value lives.";
        }
        catch (Exception ex)
        {
            result.Message = ErrorText.Flatten(ex);
        }

        return result;
    }

    public ModelObjectInfo? GetObjectByGuid(string guid)
    {
        var model = GetConnectedModel();
        if (!Guid.TryParse(guid, out var g)) return null;

        return InGlobalWorkPlane(model, () =>
        {
            var identifier = new global::Tekla.Structures.Identifier(g);
            var mo = model.SelectModelObject(identifier);
            return mo is null ? null : Map(mo);
        });
    }

    public IReadOnlyList<ModelObjectInfo> GetSelectedObjects()
    {
        var model = GetConnectedModel();
        return InGlobalWorkPlane(model, () =>
        {
            var result = new List<ModelObjectInfo>();
            var selector = new TSMUI.ModelObjectSelector();
            var en = selector.GetSelectedObjects();
            while (en.MoveNext())
            {
                var info = Map(en.Current);
                if (info != null) result.Add(info);
            }
            return (IReadOnlyList<ModelObjectInfo>)result;
        });
    }

    public IReadOnlyList<ReferenceGeometryInfo> GetReferenceGeometry(
        IReadOnlyList<int> ids,
        bool useSelection = false,
        int maxObjects = 20,
        int maxFacesPerObject = 100,
        int maxTotalFaces = 1000,
        int maxTotalPoints = 20000,
        IReadOnlyList<string>? externalGuids = null)
    {
        var result = new List<ReferenceGeometryInfo>();
        maxObjects = Math.Max(0, Math.Min(maxObjects, 100));
        maxFacesPerObject = Math.Max(0, Math.Min(maxFacesPerObject, 1000));
        maxTotalFaces = Math.Max(0, Math.Min(maxTotalFaces, 5000));
        maxTotalPoints = Math.Max(0, Math.Min(maxTotalPoints, 100000));
        if (maxObjects == 0) return result;

        try
        {
            var model = GetConnectedModel();
            var modelPath = "";
            try { modelPath = model.GetInfo()?.ModelPath ?? ""; }
            catch { /* used only to resolve relative reference-model paths */ }
            var objects = new List<TSM.ReferenceModelObject>();

            if (externalGuids != null && externalGuids.Count > 0)
            {
                foreach (var externalGuid in externalGuids
                             .Where(g => !string.IsNullOrWhiteSpace(g))
                             .Distinct()
                             .Take(maxObjects))
                {
                    var found = FindByExternalGuid(model, externalGuid, out var lookupMessage);
                    if (found != null) objects.Add(found);
                    else
                        result.Add(new ReferenceGeometryInfo
                        {
                            ExternalGuid = externalGuid,
                            Message = lookupMessage ?? "No reference object with this IFC GUID.",
                        });
                }
            }
            else if (useSelection)
            {
                var selected = new TSMUI.ModelObjectSelector().GetSelectedObjects();
                while (objects.Count < maxObjects && selected.MoveNext())
                    if (selected.Current is TSM.ReferenceModelObject selectedReference)
                        objects.Add(selectedReference);
            }
            else
            {
                foreach (var id in (ids ?? new List<int>()).Distinct().Take(maxObjects))
                {
                    try
                    {
                        var selected = model.SelectModelObject(new TS.Identifier(id));
                        if (selected is TSM.ReferenceModelObject reference)
                            objects.Add(reference);
                        else
                            result.Add(new ReferenceGeometryInfo
                            {
                                Id = id,
                                Message = selected == null
                                    ? "Reference model object not found."
                                    : "Object is " + selected.GetType().Name + ", not ReferenceModelObject.",
                            });
                    }
                    catch (Exception exItem)
                    {
                        result.Add(new ReferenceGeometryInfo { Id = id, Message = ErrorText.Flatten(exItem) });
                    }
                }
            }

            var facesLeft = maxTotalFaces;
            var pointsLeft = maxTotalPoints;
            foreach (var reference in objects.Take(Math.Max(0, maxObjects - result.Count)))
            {
                var allowedFaces = Math.Min(maxFacesPerObject, facesLeft);
                var info = InGlobalWorkPlane(
                    model,
                    () => MapReferenceGeometry(reference, allowedFaces, pointsLeft, modelPath));
                facesLeft -= info.Faces.Count;
                pointsLeft -= info.Faces.Sum(face => face.Points.Count);
                if (maxFacesPerObject > 0 &&
                    (allowedFaces == 0 || pointsLeft <= 0 || facesLeft <= 0))
                {
                    info.Truncated = true;
                    info.Message = AppendMessage(
                        info.Message, "Global face/point response budget reached.");
                }
                result.Add(info);
            }
        }
        catch (Exception ex)
        {
            result.Add(new ReferenceGeometryInfo { Message = ErrorText.Flatten(ex) });
        }

        return result;
    }

    public SelectionResult SelectObjects(ObjectQuery query, int? limit = null)
    {
        try
        {
            var model = GetConnectedModel();
            return InGlobalWorkPlane(model, () =>
            {
                var toSelect = new ArrayList();
                var preview = new List<ModelObjectInfo>();

                foreach (var mo in EnumerateSource(model, query))
                {
                    var info = MapBasic(mo);
                    if (info is null || !Matches(info, query) || !MatchesUda(mo, query)) continue;

                    toSelect.Add(mo);
                    if (preview.Count < 20)
                    {
                        Enrich(mo, info, includeSolid: true);
                        preview.Add(info);
                    }
                    if (limit is int n && n > 0 && toSelect.Count >= n) break;
                }

                var uiSelector = new TSMUI.ModelObjectSelector();
                uiSelector.Select(toSelect);

                return new SelectionResult
                {
                    SelectedCount = toSelect.Count,
                    Preview = preview,
                    Backend = BackendName,
                };
            });
        }
        catch
        {
            return new SelectionResult { SelectedCount = 0, Backend = BackendName };
        }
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
        var result = new Dictionary<string, AttributeValueMatch>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(value))
        {
            search.Message = "Empty search value — nothing scanned.";
            return search;
        }

        try
        {
            var model = GetConnectedModel();
            var candidates = BuildAttributeCandidateList(candidateAttributeNames);
            search.CandidatesTried = candidates.Count;
            var query = new ObjectQuery { UseSelection = useSelection };
            var stoppedEarly = false;

            foreach (var mo in EnumerateSource(model, query, partsFallback: partsOnly))
            {
                if (objectLimit is int maxObjects && maxObjects > 0 && search.ScannedObjects >= maxObjects)
                {
                    stoppedEarly = true;
                    break;
                }
                search.ScannedObjects++;

                foreach (var attrName in candidates)
                {
                    if (!TryGetAttributeValue(mo, attrName, out var attrValue)) continue;
                    if (!ValueMatches(attrValue, value, exactMatch)) continue;

                    if (!result.TryGetValue(attrName, out var row))
                    {
                        row = new AttributeValueMatch { AttributeName = attrName };
                        result[attrName] = row;
                    }

                    row.MatchCount++;
                    if (!row.MatchedValues.Exists(v => string.Equals(v, attrValue, StringComparison.OrdinalIgnoreCase)) &&
                        row.MatchedValues.Count < 5)
                        row.MatchedValues.Add(attrValue);
                    if (row.SampleGuids.Count < 5)
                        row.SampleGuids.Add(mo.Identifier.GUID.ToString());
                }
            }

            search.Truncated = stoppedEarly;
            var scope = useSelection ? "current UI selection" : (partsOnly ? "parts" : "all objects");
            search.Message = search.Truncated
                ? $"Scanned the first {search.ScannedObjects} {scope} (objectLimit) against {search.CandidatesTried} candidate names; " +
                  "an empty result means NOT FOUND IN THIS SAMPLE, not absent — raise objectLimit or narrow the query to be sure."
                : $"Scanned all {search.ScannedObjects} {scope} against {search.CandidatesTried} candidate names.";
            if (result.Count == 0 && !search.Truncated)
                search.Message += " The value is absent from the tried candidates in this scope — " +
                                  "tekla_discover_udas can enumerate the fields that actually exist.";
        }
        catch (Exception ex)
        {
            // A failed scan must never masquerade as "value not found".
            search.Message = "Scan failed: " + ErrorText.Flatten(ex);
        }

        var ordered = new List<AttributeValueMatch>(result.Values);
        ordered.Sort((a, b) =>
        {
            var cmp = b.MatchCount.CompareTo(a.MatchCount);
            return cmp != 0 ? cmp : string.Compare(a.AttributeName, b.AttributeName, StringComparison.OrdinalIgnoreCase);
        });

        if (resultLimit is int maxRows && maxRows > 0 && ordered.Count > maxRows)
            ordered = ordered.GetRange(0, maxRows);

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

        try
        {
            var model = GetConnectedModel();
            query = query ?? new ObjectQuery();
            // count, weightSum, withWeight per group key.
            var agg = new Dictionary<string, double[]>(StringComparer.Ordinal);
            long skipped = 0;
            var stoppedEarly = false;

            foreach (var mo in EnumerateSource(model, query, partsFallback: partsOnly))
            {
                // Cursor skip: consume the enumerator without touching any property — on live
                // Tekla a bare MoveNext is ~50x cheaper than a property-reading iteration.
                if (skipped < skip) { skipped++; continue; }

                if (maxObjects is int cap && cap > 0 && result.ScannedObjects >= cap)
                {
                    stoppedEarly = true;
                    break;
                }
                result.ScannedObjects++;

                var info = MapBasic(mo);
                if (info is null || !Matches(info, query) || !MatchesUda(mo, query)) continue;
                result.MatchedObjects++;

                var key = Aggregation.NormalizeKey(ReadGroupKey(mo, info, mode, keyName));
                double weight = 0;
                var hasWeight = mo.GetReportProperty("WEIGHT", ref weight);

                Aggregation.Accumulate(agg, key, hasWeight ? weight : (double?)null);
                if (hasWeight)
                {
                    result.ObjectsWithWeight++;
                    result.TotalWeightKg += weight;
                }
            }

            result.TotalWeightKg = Math.Round(result.TotalWeightKg, 2);
            result.Rows = Aggregation.BuildRows(agg, limit, result);
            result.Truncated = stoppedEarly;
            if (stoppedEarly)
            {
                result.NextCursor = (skip + result.ScannedObjects).ToString(CultureInfo.InvariantCulture);
                result.Message = AppendMessage(result.Message,
                    $"Partial page: stopped after {result.ScannedObjects} source objects (maxObjects). " +
                    "Repeat the call with cursor=NextCursor and the SAME filters, then merge rows by key — pages cover disjoint slices.");
            }
            else if (skip > 0 && result.ScannedObjects == 0)
            {
                result.Message = AppendMessage(result.Message,
                    "Cursor points at or beyond the end of the source — nothing left to scan.");
            }
        }
        catch (Exception ex)
        {
            result.Message = AppendMessage(result.Message, "Aggregation failed: " + ErrorText.Flatten(ex));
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

        try
        {
            var model = GetConnectedModel();
            query = query ?? new ObjectQuery();
            var valueCounts = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
            var readFailures = 0;

            // Reading all UDAs of one object is a single expensive remoting call (~100+ ms on
            // live models), so the scan is strictly sample-bounded. When the scan covers the
            // whole model, sample round-robin across part types so empty buckets never waste
            // budget (issue #49) while non-empty types stay evenly represented.
            var chunked = !query.UseSelection && string.IsNullOrWhiteSpace(query.Type) && partsOnly;
            var sources = chunked
                ? PartTypeEnums.Select(t => (IEnumerable<TSM.ModelObject>)Drain(
                      model.GetModelObjectSelector().GetAllObjectsWithType(t))).ToList()
                : new List<IEnumerable<TSM.ModelObject>>
                  {
                      EnumerateSource(model, query, partsFallback: partsOnly),
                  };

            var sampled = Aggregation.SampleRoundRobin(
                sources,
                sampleSize,
                mo =>
                {
                    var info = MapBasic(mo);
                    return info != null && Matches(info, query) && MatchesUda(mo, query);
                },
                out var truncated);
            result.Truncated = truncated;
            result.SampledObjects = sampled.Count;

            foreach (var mo in sampled)
            {
                var udas = new Hashtable();
                try
                {
                    mo.GetAllUserProperties(ref udas);
                }
                catch
                {
                    readFailures++;
                    continue;
                }

                foreach (DictionaryEntry entry in udas)
                {
                    var name = entry.Key?.ToString() ?? "";
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    var value = FormatUdaValue(entry.Value);
                    if (value.Length == 0) continue; // empty string = unset field

                    if (!valueCounts.TryGetValue(name, out var counts))
                    {
                        counts = new Dictionary<string, int>(StringComparer.Ordinal);
                        valueCounts[name] = counts;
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

            var scope = query.UseSelection ? "current UI selection"
                : chunked ? $"parts, budget split across {PartTypeEnums.Length} part types"
                : partsOnly ? "parts" : "all objects";
            result.Message = $"Sampled {result.SampledObjects} objects ({scope}).";
            if (result.Truncated)
                result.Message += " SAMPLE ONLY — fields carried exclusively by unsampled objects are invisible here; " +
                                  "verify a specific field with a filtered count before concluding it is absent.";
            if (readFailures > 0)
                result.Message += $" {readFailures} object(s) failed the UDA read and were skipped.";
        }
        catch (Exception ex)
        {
            result.Message = "Discovery failed: " + ErrorText.Flatten(ex);
        }

        return result;
    }

    private static string ReadGroupKey(
        TSM.ModelObject mo, ModelObjectInfo info, GroupKeyMode mode, string keyName)
    {
        switch (mode)
        {
            case GroupKeyMode.All: return "(all)";
            case GroupKeyMode.Type: return info.Type;
            case GroupKeyMode.Class: return info.Class;
            case GroupKeyMode.Profile: return info.Profile;
            case GroupKeyMode.Material: return info.Material;
            case GroupKeyMode.Name: return info.Name;
            case GroupKeyMode.Assembly:
                var pos = "";
                mo.GetReportProperty("ASSEMBLY_POS", ref pos);
                return pos ?? "";
            case GroupKeyMode.Uda:
                return TryGetUserPropertyAsString(mo, keyName, out var udaValue) ? udaValue : "";
            case GroupKeyMode.Attribute:
                return TryGetAttributeValue(mo, keyName, out var attrValue) ? attrValue : "";
            default: return "";
        }
    }

    private static string FormatUdaValue(object? value)
    {
        switch (value)
        {
            case null: return "";
            case string s: return s.Trim();
            case double d: return d.ToString("G", CultureInfo.InvariantCulture);
            case int i: return i.ToString(CultureInfo.InvariantCulture);
            default: return value.ToString() ?? "";
        }
    }

    public ProfileConnectionSummary AnalyzeConnectionsForProfile(string profile, double toleranceMm = 50, int? limit = 1000)
    {
        var summary = new ProfileConnectionSummary
        {
            SourceProfile = profile ?? "",
            ToleranceMm = toleranceMm,
        };

        try
        {
            var source = FindObjects(
                new ObjectQuery { Type = "Beam", Profile = profile },
                limit);
            var all = GetAllObjects(null);
            var signatures = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (var beam in source)
            {
                if (!HasLineData(beam)) continue;
                AddConnectionSignature(beam, all, toleranceMm, true, signatures);
                AddConnectionSignature(beam, all, toleranceMm, false, signatures);
            }

            var rows = signatures
                .Select(kv => new ProfileConnectionType
                {
                    Signature = kv.Key,
                    Occurrences = kv.Value,
                })
                .OrderByDescending(r => r.Occurrences)
                .ThenBy(r => r.Signature, StringComparer.OrdinalIgnoreCase)
                .ToList();

            summary.SourceObjects = source.Count;
            summary.UniqueConnectionTypes = rows.Count;
            summary.ConnectionTypes = rows;
        }
        catch
        {
            // Best-effort analysis; return partial/empty data on runtime failures.
        }

        return summary;
    }

    public ObjectUdaResult GetObjectUdas(string guid, IReadOnlyList<string> udaNames)
    {
        guid = guid ?? "";
        var result = new ObjectUdaResult
        {
            Guid = guid,
            Backend = BackendName,
        };

        try
        {
            var model = GetConnectedModel();
            var mo = TrySelectObjectByGuid(model, guid);
            if (mo is null)
            {
                result.Message = "Object not found.";
                return result;
            }

            result.Guid = mo.Identifier.GUID.ToString();
            result.Id = mo.Identifier.ID;
            result.Type = mo.GetType().Name;

            foreach (var udaName in udaNames)
            {
                if (string.IsNullOrWhiteSpace(udaName)) continue;
                if (TryGetUserPropertyAsString(mo, udaName, out var value))
                    result.Udas[udaName] = value;
            }
        }
        catch (Exception ex)
        {
            result.Message = ErrorText.Flatten(ex);
        }

        return result;
    }

    public UdaOperationResult SetObjectUdas(string guid, IReadOnlyDictionary<string, string> updates, bool apply)
    {
        var result = new UdaOperationResult
        {
            Applied = apply,
            Backend = BackendName,
        };
        var progress = new WriteProgress();

        try
        {
            var model = GetConnectedModel();
            var mo = TrySelectObjectByGuid(model, guid);
            if (mo is null)
            {
                result.Message = "Object not found.";
                return Stamp(result, progress);
            }

            var preview = Map(mo);
            if (preview != null) result.Preview.Add(preview);
            result.MatchedObjects = 1;

            var typeProblems = CheckUdaUpdateTypes(updates);
            if (typeProblems.Count > 0)
            {
                result.Message = (apply ? "Nothing was written: " : "These values cannot be written: ") +
                                 string.Join(" ", typeProblems);
                if (apply) result.MatchedObjects = 0;
                return Stamp(result, progress);
            }

            if (!apply) return Stamp(result, progress);

            progress.BeginWrite(); // SetUserProperty writes straight to the model
            if (ApplyUdaUpdates(mo, updates, out var changedFields))
            {
                result.UpdatedObjects = 1;
                result.UpdatedFields = changedFields;
            }
            progress.Complete();
        }
        catch (Exception ex)
        {
            progress.Fail(ex);
            result.Message = ErrorText.Flatten(ex);
        }

        return Stamp(result, progress);
    }

    public UdaOperationResult SetUdas(
        ObjectQuery query,
        IReadOnlyDictionary<string, string> updates,
        bool apply,
        int? limit = null)
    {
        var result = new UdaOperationResult
        {
            Applied = apply,
            Backend = BackendName,
        };
        var progress = new WriteProgress();

        try
        {
            var model = GetConnectedModel();
            var typeProblems = CheckUdaUpdateTypes(updates);
            if (typeProblems.Count > 0)
            {
                result.Message = "Nothing was matched or written: " + string.Join(" ", typeProblems);
                return Stamp(result, progress);
            }

            foreach (var mo in EnumerateSource(model, query))
            {
                var info = MapBasic(mo);
                if (info is null || !Matches(info, query) || !MatchesUda(mo, query)) continue;

                if (limit is int n && n > 0 && result.MatchedObjects >= n) break;
                result.MatchedObjects++;
                if (result.Preview.Count < 20)
                {
                    Enrich(mo, info, includeSolid: true);
                    result.Preview.Add(info);
                }

                if (!apply) continue;
                progress.BeginWrite();
                if (ApplyUdaUpdates(mo, updates, out var changedFields))
                {
                    result.UpdatedObjects++;
                    result.UpdatedFields += changedFields;
                }
            }
            progress.Complete();
        }
        catch (Exception ex)
        {
            progress.Fail(ex);
            result.Message = ErrorText.Flatten(ex);
        }

        return Stamp(result, progress);
    }

    // -- Write outcomes (backlog §4): every result says what happened, see WriteProgress ------

    private static UdaOperationResult Stamp(UdaOperationResult result, WriteProgress progress)
    {
        // An object that matched but accepted none of its values counts as a refused item.
        var refused = result.Applied ? Math.Max(0, result.MatchedObjects - result.UpdatedObjects) : 0;
        result.Outcome = progress.Outcome(result.Applied, result.UpdatedObjects, refused);
        return result;
    }

    private static WriteResult Stamp(WriteResult result, WriteProgress progress)
    {
        result.Outcome = progress.Outcome(
            result.Applied,
            result.CreatedCount + result.ModifiedCount + result.DeletedCount,
            result.Errors.Count);
        if (result.Outcome == WriteOutcome.Unknown)
            result.Message = (string.IsNullOrWhiteSpace(result.Message) ? "" : result.Message + " ") +
                "The call failed after writing began, and Tekla does not roll back: the model may hold " +
                "some, all or none of these changes. Read the targets back before retrying.";
        return result;
    }

    // -- Geometry / grids ---------------------------------------------------------------
    //
    // Real labels (LabelX/LabelY/LabelZ), each grid's own origin and axes
    // (GetCoordinateSystem) and Tekla's semantics — X/Y spacings, Z absolute levels — parsed by
    // Core's GridMath (ReadGridDefinitions lives in TeklaSchematicService.cs). Verified live on
    // Tekla 2023 (model 3219, 2026-09-29); see docs/tekla-api-notes.md.

    public IReadOnlyList<GridLineInfo> GetGrids()
    {
        // Outside the try: no connection is a tool error, never an empty grid list (seen in the
        // §1 acceptance run — tekla_list_grids answered [] while Tekla was closed).
        var model = GetConnectedModel();
        try
        {
            return InGlobalWorkPlane(model,
                () => (IReadOnlyList<GridLineInfo>)GridMath.Flatten(ReadGridDefinitions(model, null)));
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[tekla] grids unavailable: " + ErrorText.Flatten(ex));
            return new List<GridLineInfo>();
        }
    }

    public PointResult ResolvePoint(string axisXLabel, string axisYLabel, double z) =>
        GridMath.Resolve(GetGrids(), axisXLabel, axisYLabel, z);

    private static bool TryParseInvariantDouble(string token, out double value)
        => double.TryParse(token.Replace(",", "."), NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    // -- Mutations (create / modify / delete) -------------------------------------------
    //
    // ⚠️ UNTESTED. Preview (apply == false) never touches Tekla. On apply we force the GLOBAL
    //    transformation plane (so coordinates are interpreted as global model mm), insert/
    //    modify/delete, stamp MCP_ORIGIN, then CommitChanges once. Verify on the live model.

    private static TSG.Point ToPoint(Point3D p) => new TSG.Point(p.X, p.Y, p.Z);

    public WriteResult CreateParts(IReadOnlyList<PartSpec> specs, bool apply)
    {
        var result = new WriteResult { Operation = "create", Applied = apply, Backend = BackendName };
        var progress = new WriteProgress();
        if (specs == null || specs.Count == 0) { result.Message = "No specs provided."; return Stamp(result, progress); }

        if (!apply)
        {
            foreach (var spec in specs)
            {
                result.PlannedCount++;
                if (result.Preview.Count < 20) result.Preview.Add(PreviewInfo(spec));
            }
            return Stamp(result, progress);
        }

        try
        {
            var model = GetConnectedModel();
            return InGlobalWorkPlane(model, () =>
            {
                foreach (var spec in specs)
                {
                    result.PlannedCount++;
                    try
                    {
                        progress.BeginWrite(); // CreateOne inserts
                        var created = CreateOne(model, spec);
                        if (created is null) { result.Errors.Add("Create failed for kind=" + spec.Kind); continue; }
                        // Counted right after the insert: anything failing below must not make
                        // an object that IS in the model look uncreated.
                        result.CreatedCount++;
                        if (spec.Phase.HasValue && !created.SetPhase(new TSM.Phase(spec.Phase.Value)))
                            result.Errors.Add("SetPhase(" + spec.Phase.Value + ") returned false for created object (phase " + spec.Phase.Value + " may not exist in the model — only existing phases can be assigned).");
                        created.SetUserProperty("MCP_ORIGIN", OperationTracker.FormatOrigin("mcp:create"));
                        var info = Map(created);
                        if (info != null)
                        {
                            result.CreatedGuids.Add(info.Guid);
                            if (result.Preview.Count < 20) result.Preview.Add(info);
                        }
                    }
                    catch (Exception exItem)
                    {
                        progress.ItemFailed(exItem);
                        result.Errors.Add(ErrorText.Flatten(exItem));
                    }
                }
                ModelWriteGuard.CommitChecked(() => model.CommitChanges(), progress, result.Operation);
                return Stamp(result, progress);
            }, onRestoreFailed: msg => result.Message = AppendMessage(result.Message, msg));
        }
        catch (Exception ex)
        {
            progress.Fail(ex);
            result.Message = AppendMessage(result.Message, ErrorText.Flatten(ex));
            return Stamp(result, progress);
        }
    }

    public WriteResult ModifyParts(IReadOnlyList<PartModification> modifications, bool apply)
    {
        var result = new WriteResult { Operation = "modify", Applied = apply, Backend = BackendName };
        var progress = new WriteProgress();
        if (modifications == null || modifications.Count == 0) { result.Message = "No modifications provided."; return Stamp(result, progress); }

        try
        {
            var model = GetConnectedModel();
            return InGlobalWorkPlane(model, () =>
            {
                if (!apply)
                {
                    var found = 0;
                    foreach (var mod in modifications)
                    {
                        result.PlannedCount++;
                        var moPrev = TrySelectObjectByGuid(model, mod.Guid);
                        if (moPrev is null) { result.Errors.Add("Not found: " + mod.Guid); continue; }
                        PartPosition? matchedPos = null;
                        if (!string.IsNullOrWhiteSpace(mod.MatchPositionGuid))
                        {
                            var sourcePart = TrySelectObjectByGuid(model, mod.MatchPositionGuid!) as TSM.Part;
                            if (sourcePart == null)
                            {
                                result.Errors.Add("Position source part not found: " + mod.MatchPositionGuid);
                                continue;
                            }
                            matchedPos = Map(sourcePart)?.Position;
                        }
                        found++;
                        if (result.Preview.Count >= 20) continue;
                        var info = Map(moPrev);
                        if (info != null) result.Preview.Add(PartWriteCheck.ApplyPreview(info, mod, matchedPos));
                    }
                    SetPreviewCoverage(result, found);
                    return Stamp(result, progress);
                }

                var written = new List<WrittenPart>();
                foreach (var mod in modifications)
                {
                    result.PlannedCount++;
                    var mo = TrySelectObjectByGuid(model, mod.Guid);
                    if (mo is null) { result.Errors.Add("Not found: " + mod.Guid); continue; }
                    Point3D? expectedStart = null, expectedEnd = null;
                    if (mo is TSM.Beam original)
                        PartWriteCheck.ExpectedEnds(
                            mod, ToPoint3D(original.StartPoint), ToPoint3D(original.EndPoint),
                            out expectedStart, out expectedEnd);
                    try
                    {
                        if (mo is TSM.Part part)
                        {
                            if (!string.IsNullOrWhiteSpace(mod.Profile)) part.Profile.ProfileString = mod.Profile;
                            if (!string.IsNullOrWhiteSpace(mod.Material)) part.Material.MaterialString = mod.Material;
                            if (!string.IsNullOrWhiteSpace(mod.Class)) part.Class = mod.Class;
                            if (!string.IsNullOrWhiteSpace(mod.Name)) part.Name = mod.Name;
                            if (!string.IsNullOrWhiteSpace(mod.PartPrefix)) part.PartNumber.Prefix = mod.PartPrefix!.Trim();
                            if (mod.PartStartNumber.HasValue) part.PartNumber.StartNumber = mod.PartStartNumber.Value;
                            if (!string.IsNullOrWhiteSpace(mod.AssemblyPrefix)) part.AssemblyNumber.Prefix = mod.AssemblyPrefix!.Trim();
                            if (mod.AssemblyStartNumber.HasValue) part.AssemblyNumber.StartNumber = mod.AssemblyStartNumber.Value;
                            ApplyMatchedAndExplicitPosition(
                                model, part, mod.MatchPositionGuid, mod.Position);
                        }
                        if (mo is TSM.Beam beam)
                        {
                            if (mod.SwapHandles)
                            {
                                var tmp = beam.StartPoint;
                                beam.StartPoint = beam.EndPoint;
                                beam.EndPoint = tmp;
                            }
                            if (mod.NewStart != null) beam.StartPoint = ToPoint(mod.NewStart);
                            if (mod.NewEnd != null) beam.EndPoint = ToPoint(mod.NewEnd);
                        }
                        progress.BeginWrite(); // SetUserProperty writes straight to the model
                        mo.SetUserProperty("MCP_ORIGIN", "mcp:modify");
                        // The return value used to be ignored, so a refused Modify() counted as a
                        // modification. TODO(windows): confirm live that a no-op Modify() of an
                        // unchanged part still returns true.
                        if (!mo.Modify())
                            throw new InvalidOperationException(
                                "Tekla rejected Modify() for " + mod.Guid + " — the geometry/properties were not changed.");
                        if (mod.Phase.HasValue && !mo.SetPhase(new TSM.Phase(mod.Phase.Value)))
                            throw new InvalidOperationException(
                                "Tekla rejected SetPhase(" + mod.Phase.Value + ") for " + mod.Guid + " (phase " + mod.Phase.Value + " may not exist in the model — only existing phases can be assigned).");
                        result.ModifiedCount++;
                        written.Add(new WrittenPart
                        {
                            Modification = mod,
                            Guid = ModelGuid(mo),
                            ExpectedStart = expectedStart,
                            ExpectedEnd = expectedEnd,
                        });
                    }
                    catch (Exception exItem)
                    {
                        progress.ItemFailed(exItem);
                        result.Errors.Add(ErrorText.Flatten(exItem));
                    }
                }
                ModelWriteGuard.CommitChecked(() => model.CommitChanges(), progress, result.Operation);

                // Report what the DATABASE holds, not the object we just wrote to. Tekla
                // canonicalizes Position on commit — TOP+180° comes back as BELOW+0°, LEFT
                // flips to RIGHT (verified live, Tekla 2023) — so echoing the in-memory object
                // would hand the caller values the model does not actually agree with, and a
                // follow-up read looks like the write was lost. EVERY written part is compared
                // with the request (issue #22: Modify() returned true, Class stayed 14 instead
                // of 50); only the preview stays capped at 20.
                var check = new PartWriteCheck.Batch();
                foreach (var part in written)
                {
                    ModelObjectInfo? stored = null;
                    try
                    {
                        var fresh = string.IsNullOrWhiteSpace(part.Guid) ? null : TrySelectObjectByGuid(model, part.Guid);
                        if (fresh != null)
                        {
                            stored = MapBasic(fresh);
                            if (stored != null) Enrich(fresh, stored, includeSolid: false);
                        }
                        if (fresh != null && result.Preview.Count < 20)
                        {
                            var info = Map(fresh);
                            if (info != null) result.Preview.Add(info);
                        }
                    }
                    catch
                    {
                        // Counted as unread below; the commit itself already happened.
                    }
                    check.Add(part.Modification, stored, part.ExpectedStart, part.ExpectedEnd);
                }
                result.Verification = check.Build();
                result.Errors.AddRange(check.Errors);
                SetPreviewCoverage(result, written.Count);
                return Stamp(result, progress);
            }, onRestoreFailed: msg => result.Message = AppendMessage(result.Message, msg));
        }
        catch (Exception ex)
        {
            progress.Fail(ex);
            result.Message = AppendMessage(result.Message, ErrorText.Flatten(ex));
            return Stamp(result, progress);
        }
    }

    private sealed class WrittenPart
    {
        public PartModification Modification { get; set; } = null!;
        public string Guid { get; set; } = "";
        public Point3D? ExpectedStart { get; set; }
        public Point3D? ExpectedEnd { get; set; }
    }

    private static void SetPreviewCoverage(WriteResult result, int total)
    {
        result.PreviewTotal = total;
        result.PreviewTruncated = result.Preview.Count < total;
    }

    public WriteResult DeleteObjects(ObjectQuery query, bool apply, int? limit = null)
    {
        var result = new WriteResult { Operation = "delete", Applied = apply, Backend = BackendName };
        var progress = new WriteProgress();
        try
        {
            var model = GetConnectedModel();
            return InGlobalWorkPlane(model, () =>
            {
                var matched = new List<TSM.ModelObject>();
                foreach (var mo in EnumerateSource(model, query))
                {
                    var info = MapBasic(mo);
                    if (info is null || !Matches(info, query) || !MatchesUda(mo, query)) continue;
                    matched.Add(mo);
                    if (result.Preview.Count < 20)
                    {
                        Enrich(mo, info, includeSolid: true);
                        result.Preview.Add(info);
                    }
                    if (limit is int n && n > 0 && matched.Count >= n) break;
                }

                result.PlannedCount = matched.Count;
                SetPreviewCoverage(result, matched.Count);
                if (!apply) return Stamp(result, progress);

                foreach (var mo in matched)
                {
                    try
                    {
                        progress.BeginWrite();
                        if (mo.Delete()) result.DeletedCount++;
                        else result.Errors.Add("Tekla refused to delete " + ModelGuid(mo) + " (" + mo.GetType().Name + ").");
                    }
                    catch (Exception exItem)
                    {
                        progress.ItemFailed(exItem);
                        result.Errors.Add(ErrorText.Flatten(exItem));
                    }
                }
                ModelWriteGuard.CommitChecked(() => model.CommitChanges(), progress, result.Operation);
                return Stamp(result, progress);
            }, onRestoreFailed: msg => result.Message = AppendMessage(result.Message, msg));
        }
        catch (Exception ex)
        {
            progress.Fail(ex);
            result.Message = AppendMessage(result.Message, ErrorText.Flatten(ex));
            return Stamp(result, progress);
        }
    }

    public IReadOnlyList<ComponentInfo> GetConnections(string partGuid, bool includeChildren = true)
    {
        var result = new List<ComponentInfo>();
        var model = GetConnectedModel();
        return InGlobalWorkPlane(model, () =>
        {
            var part = TrySelectObjectByGuid(model, partGuid) as TSM.Part;
            if (part == null) return (IReadOnlyList<ComponentInfo>)result;

            var components = part.GetComponents();
            while (components.MoveNext())
            {
                if (components.Current is TSM.BaseComponent component)
                    result.Add(MapComponent(component, includeChildren));
            }
            return result;
        });
    }

    public void ReadConnectionChildren(IReadOnlyList<ComponentInfo> components)
    {
        if (components.Count == 0) return;
        var model = GetConnectedModel();
        foreach (var info in components)
        {
            var identifier = Guid.TryParse(info.Guid, out var guid) && guid != Guid.Empty
                ? new TS.Identifier(guid) : new TS.Identifier(info.Id);
            try
            {
                if (model.SelectModelObject(identifier) is TSM.BaseComponent component)
                    ReadComponentChildren(component, info);
            }
            catch (Exception ex) when (!ConnectionErrors.IsTeklaConnectionFailure(ex))
            {
                // A component can disappear between filtering and enrichment.
            }
        }
    }

    public WriteResult CreateConnections(IReadOnlyList<ConnectionSpec> specs, bool apply)
    {
        var result = new WriteResult
        {
            Operation = "create_connections",
            Applied = apply,
            Backend = BackendName,
        };
        var progress = new WriteProgress();
        if (specs == null || specs.Count == 0)
        {
            result.Message = "No connection specs provided.";
            return Stamp(result, progress);
        }

        try
        {
            var model = GetConnectedModel();
            return InGlobalWorkPlane(model, () =>
            {
                // A geometry CommitChanges before component insertion closes the common workflow
                // race where freshly-created primary/secondary parts are not selectable yet.
                if (apply && !model.CommitChanges())
                    throw new InvalidOperationException("Tekla returned false from Model.CommitChanges() before inserting connections.");

                var plannedReplacements = 0;
                foreach (var spec in specs)
                {
                    result.PlannedCount++;
                    try
                    {
                        var primary = TrySelectObjectByGuid(model, spec.PrimaryGuid);
                        if (primary == null)
                        {
                            result.Errors.Add("Primary not found: " + spec.PrimaryGuid);
                            continue;
                        }

                        var secondaries = new ArrayList();
                        foreach (var guid in spec.SecondaryGuids ?? new List<string>())
                        {
                            var secondary = TrySelectObjectByGuid(model, guid);
                            if (secondary == null)
                                throw new InvalidOperationException("Secondary not found: " + guid);
                            secondaries.Add(secondary);
                        }
                        if (secondaries.Count == 0)
                            throw new InvalidOperationException("At least one secondary object is required.");

                        // Tekla refuses a SECOND connection on a primary/secondary pair that already
                        // carries one (verified live, Tekla 2023), so swapping a node type is a
                        // delete + insert rather than an insert.
                        var doomed = spec.ReplaceExisting
                            ? FindComponentsOnPair(primary, secondaries)
                            : new List<TSM.BaseComponent>();
                        plannedReplacements += doomed.Count;

                        var preview = new ComponentInfo
                        {
                            Guid = "(preview)",
                            Type = "Connection",
                            Name = spec.Name ?? "",
                            Number = spec.Number,
                            PrimaryGuid = ModelGuid(primary),
                            SecondaryGuids = secondaries.Cast<TSM.ModelObject>()
                                .Select(ModelGuid).ToList(),
                            UpVector = spec.UpVector,
                            AutoDirection = NormalizeAutoDirection(spec.AutoDirection),
                        };
                        if (result.ComponentPreview.Count < 20)
                            result.ComponentPreview.Add(preview);
                        if (!apply) continue;

                        progress.BeginWrite(); // replace-mode deletes, then the insert
                        foreach (var existing in doomed)
                        {
                            if (existing.Delete()) result.DeletedCount++;
                            else result.Errors.Add(
                                "Could not delete existing component id " +
                                existing.Identifier.ID + " occupying this pair.");
                        }
                        // The pair must be free in the DATABASE before the replacement is inserted.
                        if (doomed.Count > 0 && !model.CommitChanges())
                            throw new InvalidOperationException(
                                "Tekla returned false from Model.CommitChanges() after deleting existing connections.");

                        var connection = new TSM.Connection
                        {
                            Name = spec.Name ?? "",
                            Number = spec.Number < 0
                                ? TSM.BaseComponent.CUSTOM_OBJECT_NUMBER
                                : spec.Number,
                        };
                        if (!connection.SetPrimaryObject(primary))
                            throw new InvalidOperationException(
                                "Tekla rejected the connection primary object.");
                        if (!connection.SetSecondaryObjects(secondaries))
                            throw new InvalidOperationException(
                                "Tekla rejected one or more connection secondary objects.");

                        if (spec.UpVector != null)
                            connection.UpVector = new TSG.Vector(
                                spec.UpVector.X, spec.UpVector.Y, spec.UpVector.Z);

                        connection.AutoDirectionType = ParseAutoDirection(spec.AutoDirection);
                        if (!string.IsNullOrWhiteSpace(spec.AttributesFile) &&
                            !connection.LoadAttributesFromFile(spec.AttributesFile))
                            throw new InvalidOperationException(
                                "Connection attributes file could not be loaded: " + spec.AttributesFile);

                        if (!connection.Insert())
                            throw new InvalidOperationException(
                                "Tekla rejected connection insert: " + (spec.Name ?? ""));

                        connection.SetUserProperty("MCP_ORIGIN", "mcp:create_connection");
                        connection.Modify();
                        result.CreatedCount++;
                        result.CreatedIds.Add(connection.Identifier.ID);
                        var createdGuid = ModelGuid(connection);
                        if (!string.IsNullOrWhiteSpace(createdGuid))
                            result.CreatedGuids.Add(createdGuid);

                        var mapped = MapComponent(connection);
                        if (result.ComponentPreview.Count > 0 &&
                            result.ComponentPreview[result.ComponentPreview.Count - 1].Guid == "(preview)")
                            result.ComponentPreview[result.ComponentPreview.Count - 1] = mapped;
                        else if (result.ComponentPreview.Count < 20)
                            result.ComponentPreview.Add(mapped);
                    }
                    catch (Exception exItem)
                    {
                        progress.ItemFailed(exItem);
                        result.Errors.Add(ErrorText.Flatten(exItem));
                    }
                }

                if (apply)
                {
                    ModelWriteGuard.CommitChecked(() => model.CommitChanges(), progress, result.Operation);
                    RefreshComponentPreview(model, result);
                }

                if (plannedReplacements > 0)
                    result.Message = apply
                        ? "Replace mode: deleted " + result.DeletedCount +
                          " existing component(s) on the targeted pair(s) before inserting."
                        : "Replace mode: " + plannedReplacements +
                          " existing component(s) on the targeted pair(s) would be deleted first.";
                return Stamp(result, progress);
            }, onRestoreFailed: msg => result.Message = AppendMessage(result.Message, msg));
        }
        catch (Exception ex)
        {
            progress.Fail(ex);
            result.Message = AppendMessage(result.Message, ErrorText.Flatten(ex));
            return Stamp(result, progress);
        }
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
        var progress = new WriteProgress();
        if (modifications == null || modifications.Count == 0)
        {
            result.Message = "No connection modifications provided.";
            return Stamp(result, progress);
        }

        try
        {
            var model = GetConnectedModel();
            return InGlobalWorkPlane(model, () =>
            {
                var writtenGuids = new List<string>();

                foreach (var mod in modifications)
                {
                    result.PlannedCount++;
                    try
                    {
                        var component = TrySelectComponent(model, mod.Guid, mod.Id);
                        if (component == null)
                        {
                            result.Errors.Add(
                                "Connection not found: " +
                                (string.IsNullOrWhiteSpace(mod.Guid)
                                    ? "id " + (mod.Id ?? 0)
                                    : mod.Guid));
                            continue;
                        }

                        if (!apply)
                        {
                            if (result.ComponentPreview.Count < 20)
                                result.ComponentPreview.Add(PlanComponentChange(component, mod));
                            continue;
                        }

                        ApplyConnectionModification(component, mod);
                        progress.BeginWrite(); // SetUserProperty writes straight to the model
                        component.SetUserProperty("MCP_ORIGIN", "mcp:modify_connection");
                        if (!component.Modify())
                            throw new InvalidOperationException(
                                "Tekla rejected the connection modify.");

                        result.ModifiedCount++;
                        var guid = ModelGuid(component);
                        if (!string.IsNullOrWhiteSpace(guid) && writtenGuids.Count < 20)
                            writtenGuids.Add(guid);
                    }
                    catch (Exception exItem)
                    {
                        progress.ItemFailed(exItem);
                        result.Errors.Add(ErrorText.Flatten(exItem));
                    }
                }

                if (apply)
                {
                    ModelWriteGuard.CommitChecked(() => model.CommitChanges(), progress, result.Operation);
                    // Same reason as ModifyParts: read back the committed component so the caller
                    // sees the orientation Tekla actually stored, not the one we asked for.
                    foreach (var guid in writtenGuids)
                    {
                        if (TrySelectObjectByGuid(model, guid) is TSM.BaseComponent fresh)
                            result.ComponentPreview.Add(MapComponent(fresh, includeChildren: true));
                    }
                }
                return Stamp(result, progress);
            }, onRestoreFailed: msg => result.Message = AppendMessage(result.Message, msg));
        }
        catch (Exception ex)
        {
            progress.Fail(ex);
            result.Message = AppendMessage(result.Message, ErrorText.Flatten(ex));
            return Stamp(result, progress);
        }
    }

    /// <summary>
    /// Apply an orientation/attribute change to a live component.
    ///
    /// Tekla only PERSISTS an explicitly written <c>UpVector</c> when the component's
    /// auto-direction is <c>AUTODIR_NA</c>. Verified live (Tekla 2023): under
    /// <c>AUTODIR_BASIC</c> the write is silently discarded even though <c>Modify()</c>
    /// returns true; the identical write under <c>AUTODIR_NA</c> sticks. So an explicit
    /// vector switches the mode unless the caller named one.
    /// </summary>
    private static void ApplyConnectionModification(
        TSM.BaseComponent component, ConnectionModification mod)
    {
        if (component is TSM.Connection connection)
        {
            if (!string.IsNullOrWhiteSpace(mod.AutoDirection))
                connection.AutoDirectionType = ParseAutoDirection(mod.AutoDirection);
            else if (mod.UpVector != null)
                connection.AutoDirectionType = TS.AutoDirectionTypeEnum.AUTODIR_NA;

            if (mod.UpVector != null)
                connection.UpVector = new TSG.Vector(
                    mod.UpVector.X, mod.UpVector.Y, mod.UpVector.Z);
        }
        else if (mod.UpVector != null || !string.IsNullOrWhiteSpace(mod.AutoDirection))
        {
            throw new InvalidOperationException(
                "Up vector / auto direction can only be set on a Connection; this component is a " +
                component.GetType().Name + ".");
        }

        if (!string.IsNullOrWhiteSpace(mod.AttributesFile) &&
            !component.LoadAttributesFromFile(mod.AttributesFile))
            throw new InvalidOperationException(
                "Connection attributes file could not be loaded: " + mod.AttributesFile);
    }

    /// <summary>Preview DTO showing the intended post-change orientation, without writing.</summary>
    private static ComponentInfo PlanComponentChange(
        TSM.BaseComponent component, ConnectionModification mod)
    {
        var info = MapComponent(component);
        if (mod.UpVector != null) info.UpVector = mod.UpVector;
        if (!string.IsNullOrWhiteSpace(mod.AutoDirection))
            info.AutoDirection = NormalizeAutoDirection(mod.AutoDirection);
        else if (mod.UpVector != null)
            info.AutoDirection = "AUTODIR_NA";
        return info;
    }

    private static TSM.BaseComponent? TrySelectComponent(TSM.Model model, string? guid, int? id)
    {
        if (!string.IsNullOrWhiteSpace(guid) &&
            TrySelectObjectByGuid(model, guid!) is TSM.BaseComponent byGuid)
            return byGuid;

        if (id.HasValue && id.Value != 0)
        {
            try
            {
                return model.SelectModelObject(
                    new global::Tekla.Structures.Identifier(id.Value)) as TSM.BaseComponent;
            }
            catch
            {
                // Fall through to "not found" — the caller reports it per item.
            }
        }
        return null;
    }

    /// <summary>
    /// Components already attached to <paramref name="primary"/> that share at least one of
    /// <paramref name="secondaries"/> — i.e. the ones occupying the pair we want to insert on.
    /// </summary>
    private static List<TSM.BaseComponent> FindComponentsOnPair(
        TSM.ModelObject primary, ArrayList secondaries)
    {
        var hits = new List<TSM.BaseComponent>();
        if (!(primary is TSM.Part part)) return hits;

        var primaryGuid = ModelGuid(primary);
        var secondaryGuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in secondaries)
        {
            if (!(item is TSM.ModelObject secondary)) continue;
            var guid = ModelGuid(secondary);
            if (!string.IsNullOrWhiteSpace(guid)) secondaryGuids.Add(guid);
        }
        if (string.IsNullOrWhiteSpace(primaryGuid) || secondaryGuids.Count == 0) return hits;

        try
        {
            var components = part.GetComponents();
            while (components.MoveNext())
            {
                if (!(components.Current is TSM.BaseComponent component)) continue;
                if (!(component is TSM.Connection connection)) continue;
                if (!string.Equals(
                        ModelGuid(connection.GetPrimaryObject()),
                        primaryGuid,
                        StringComparison.OrdinalIgnoreCase)) continue;

                foreach (var item in connection.GetSecondaryObjects())
                {
                    if (!(item is TSM.ModelObject secondary)) continue;
                    if (!secondaryGuids.Contains(ModelGuid(secondary))) continue;
                    hits.Add(component);
                    break;
                }
            }
        }
        catch
        {
            // A part that cannot enumerate its components simply has nothing to replace.
        }
        return hits;
    }

    /// <summary>Replace committed component previews with a fresh read from the database.</summary>
    private static void RefreshComponentPreview(TSM.Model model, WriteResult result)
    {
        for (var i = 0; i < result.ComponentPreview.Count; i++)
        {
            var guid = result.ComponentPreview[i].Guid;
            if (string.IsNullOrWhiteSpace(guid) || guid == "(preview)") continue;
            if (TrySelectObjectByGuid(model, guid) is TSM.BaseComponent fresh)
                result.ComponentPreview[i] = MapComponent(fresh, includeChildren: true);
        }
    }

    // -- Script escape hatch --------------------------------------------------------------

    /// <summary>
    /// Validate → compile → EXECUTE an agent-authored script against the live model.
    /// The script connects itself (<c>var model = new Model();</c>); Tekla references come
    /// from the assemblies already loaded in this process (resolved by TeklaAssemblyResolver,
    /// so they always match the running Tekla version).
    /// </summary>
    // Verified on live Tekla 2023 (2026-07-08): read-only scripts compile and execute, Print +
    // JSON return value work, results match the dedicated tools. Mutation path and the timeout
    // abort remain unverified — see docs/tekla-api-notes.md.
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
        try
        {
            // A compile-only check is intentionally remoting-free: it is safe before user
            // approval and can work even when no model is open. Live execution connects first —
            // guard, alignment and a reconnect after a Tekla restart — so the script's own
            // `new Model()` gets a live client.
            if (compileOnly)
                TeklaAssemblyResolver.EnsureVersionMatch();
            else
                GetConnectedModel();

            var policy = Scripting.ScriptPolicy.Analyze(code, allowMutations);
            if (policy.HardViolations.Count > 0)
            {
                result.DetectedMutatingMembers.AddRange(policy.MutatingMembers);
                result.PolicyViolations.AddRange(policy.HardViolations);
                result.Guidance = "Fix the policy violations and retry.";
                return result;
            }

            var references = SelectScriptReferences();
            result.ReferenceSummary = references.Summary;
            var script = Scripting.ScriptEngine.Create(
                code, Scripting.ScriptEngine.BuildReferences(teklaDllPaths: references.Paths));

            // Semantic refinement (issue #46): drops harmless BCL calls like List<T>.Insert
            // while staying fail-closed on Tekla types and unresolved symbols. Compilation
            // never executes the script.
            var mutatingMembers = policy.MutatingMembers.Count > 0
                ? Scripting.ScriptPolicy.RefineMutations(script.GetCompilation())
                : policy.MutatingMembers;
            result.DetectedMutatingMembers.AddRange(mutatingMembers);
            if (!allowMutations && mutatingMembers.Count > 0)
            {
                result.PolicyViolations.Add(Scripting.ScriptPolicy.FormatMutationViolation(mutatingMembers));
                result.Guidance = "Fix the policy violations and retry.";
                return result;
            }

            result.Stage = "compile";
            result.CompilationAttempted = true;
            result.CompileErrors.AddRange(Scripting.ScriptEngine.Compile(script));
            if (result.CompileErrors.Count > 0)
            {
                result.References.AddRange(references.Report);
                result.Guidance = Scripting.ScriptReferenceSelector.CompileFailureGuidance(references);
                return result;
            }
            result.Compiled = true;

            if (compileOnly)
            {
                result.References.AddRange(references.Report);
                result.Success = true;
                result.Guidance =
                    "Compile-only validation succeeded. The script was NOT executed and no Tekla model/drawing " +
                    "changes were made. Use the reported codeSha256 when presenting a mutation for approval.";
                return result;
            }

            var globals = new Scripting.ScriptGlobals();
            Scripting.ScriptEngine.Run(script, globals, timeoutSeconds, result);
            // Printed output survives even a timeout/exception — the globals object is ours.
            result.PrintedOutput.AddRange(globals.SnapshotOutput());
        }
        catch (Exception ex)
        {
            result.Error = ErrorText.Flatten(ex);
        }
        finally
        {
            result.DurationMs = watch.ElapsedMilliseconds;
        }
        return result;
    }

    /// <summary>
    /// Tekla references for script compilation. The assemblies this process has actually loaded
    /// are authoritative — they are what the live connection binds, possibly from the GAC — and
    /// the resolver's Open API folders only add what nobody loaded yet (Drawing, Dialog,
    /// Datatype, Plugins, …). ScriptReferenceSelector drops non-managed files, duplicates and
    /// other Tekla years, and records every decision for tekla_check_csharp. (The folder used to
    /// be the ONLY source whenever it held any Tekla.Structures*.dll, which broke every script on
    /// Tekla 2021 with the folder at nt\bin — DEV-005 field report.)
    /// </summary>
    private static Scripting.ScriptReferenceSelection SelectScriptReferences()
    {
        var loaded = new List<string>();
        void AddLoaded(System.Reflection.Assembly? assembly)
        {
            try
            {
                if (assembly != null && !assembly.IsDynamic && !string.IsNullOrEmpty(assembly.Location))
                    loaded.Add(assembly.Location);
            }
            catch
            {
                // no usable location — cannot be a metadata reference
            }
        }

        // The core API first: typeof() binds it (metadata only, no remoting) even when no tool
        // has touched Tekla yet, e.g. a compile-only check right after startup.
        AddLoaded(typeof(TSM.Model).Assembly);
        AddLoaded(typeof(global::Tekla.Structures.Identifier).Assembly);
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            var name = assembly.GetName().Name ?? "";
            if (name.StartsWith("Tekla.Structures", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("Tekla.Dialog", StringComparison.OrdinalIgnoreCase))
                AddLoaded(assembly);
        }

        var folderFiles = new List<string>();
        // Every resolver folder, BinDir first: Tekla 2026 keeps Tekla.Structures.dll in
        // bin\Net48Runtime (issue #17).
        foreach (var dir in TeklaAssemblyResolver.ProbeDirectories)
        {
            try
            {
                folderFiles.AddRange(System.IO.Directory
                    .GetFiles(dir, "Tekla.Structures*.dll", System.IO.SearchOption.TopDirectoryOnly)
                    .Concat(System.IO.Directory
                        .GetFiles(dir, "Tekla.Dialog*.dll", System.IO.SearchOption.TopDirectoryOnly))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(path => path, StringComparer.OrdinalIgnoreCase));
            }
            catch
            {
                // TODO(windows): a locked/protected Tekla folder degrades to the loaded assemblies.
            }
        }

        return Scripting.ScriptReferenceSelector.Select(
            loaded, folderFiles, TeklaAssemblyResolver.CompiledVersion?.Major);
    }

    private static TSM.ModelObject? CreateOne(TSM.Model model, PartSpec spec)
    {
        var kind = (spec.Kind ?? "beam").Trim().ToLowerInvariant();

        if (kind == "plate")
        {
            if (spec.Contour is null || spec.Contour.Count < 3) return null;
            var plate = new TSM.ContourPlate();
            for (var i = 0; i < spec.Contour.Count; i++)
            {
                var chamferSpec = spec.Chamfers?.FirstOrDefault(c => c.Index == i);
                TSM.Chamfer? chamfer = null;
                if (chamferSpec != null)
                {
                    chamfer = new TSM.Chamfer(chamferSpec.X, chamferSpec.Y, ParseChamferType(chamferSpec.Type))
                    {
                        DZ1 = chamferSpec.DZ1,
                        DZ2 = chamferSpec.DZ2,
                    };
                }
                plate.AddContourPoint(new TSM.ContourPoint(ToPoint(spec.Contour[i]), chamfer));
            }
            if (!string.IsNullOrWhiteSpace(spec.Profile)) plate.Profile.ProfileString = spec.Profile;
            if (!string.IsNullOrWhiteSpace(spec.Material)) plate.Material.MaterialString = spec.Material;
            if (!string.IsNullOrWhiteSpace(spec.Class)) plate.Class = spec.Class;
            if (!string.IsNullOrWhiteSpace(spec.Name)) plate.Name = spec.Name;
            ApplyNumberingSeries(plate, spec);
            ApplyMatchedAndExplicitPosition(
                model, plate, spec.MatchPositionGuid, spec.Position);
            return plate.Insert() ? plate : null;
        }

        if (spec.Start is null || spec.End is null) return null;
        var beam = kind == "column"
            ? new TSM.Beam(TSM.Beam.BeamTypeEnum.COLUMN)
              {
                  StartPoint = ToPoint(spec.Start),
                  EndPoint = ToPoint(spec.End),
              }
            : new TSM.Beam(ToPoint(spec.Start), ToPoint(spec.End));
        if (kind == "column")
        {
            // Center vertical columns on their grid intersection by default (issue #49).
            // Explicit spec.Position / MatchPositionGuid below still overrides this.
            beam.Position.Plane = TSM.Position.PlaneEnum.MIDDLE;
            beam.Position.Depth = TSM.Position.DepthEnum.MIDDLE;
        }
        if (!string.IsNullOrWhiteSpace(spec.Profile)) beam.Profile.ProfileString = spec.Profile;
        if (!string.IsNullOrWhiteSpace(spec.Material)) beam.Material.MaterialString = spec.Material;
        if (!string.IsNullOrWhiteSpace(spec.Class)) beam.Class = spec.Class;
        if (!string.IsNullOrWhiteSpace(spec.Name)) beam.Name = spec.Name;
        ApplyNumberingSeries(beam, spec);
        ApplyMatchedAndExplicitPosition(
            model, beam, spec.MatchPositionGuid, spec.Position);
        return beam.Insert() ? beam : null;
    }

    private static void ApplyNumberingSeries(TSM.Part part, PartSpec spec)
    {
        if (!string.IsNullOrWhiteSpace(spec.PartPrefix)) part.PartNumber.Prefix = spec.PartPrefix!.Trim();
        if (spec.PartStartNumber.HasValue) part.PartNumber.StartNumber = spec.PartStartNumber.Value;
        if (!string.IsNullOrWhiteSpace(spec.AssemblyPrefix)) part.AssemblyNumber.Prefix = spec.AssemblyPrefix!.Trim();
        if (spec.AssemblyStartNumber.HasValue) part.AssemblyNumber.StartNumber = spec.AssemblyStartNumber.Value;
    }

    private static TSM.Chamfer.ChamferTypeEnum ParseChamferType(string? raw)
    {
        switch ((raw ?? "line").Trim().Replace('-', '_').ToLowerInvariant())
        {
            case "none": return TSM.Chamfer.ChamferTypeEnum.CHAMFER_NONE;
            case "rounding": return TSM.Chamfer.ChamferTypeEnum.CHAMFER_ROUNDING;
            case "arc": return TSM.Chamfer.ChamferTypeEnum.CHAMFER_ARC;
            case "arc_point": return TSM.Chamfer.ChamferTypeEnum.CHAMFER_ARC_POINT;
            case "square": return TSM.Chamfer.ChamferTypeEnum.CHAMFER_SQUARE;
            case "square_parallel": return TSM.Chamfer.ChamferTypeEnum.CHAMFER_SQUARE_PARALLEL;
            case "line_and_arc": return TSM.Chamfer.ChamferTypeEnum.CHAMFER_LINE_AND_ARC;
            default: return TSM.Chamfer.ChamferTypeEnum.CHAMFER_LINE;
        }
    }

    /// <summary>Build a believable preview DTO from a spec WITHOUT touching Tekla.</summary>
    private static ModelObjectInfo PreviewInfo(PartSpec spec)
    {
        var kind = (spec.Kind ?? "beam").Trim().ToLowerInvariant();
        var info = new ModelObjectInfo
        {
            Guid = "(preview)",
            Type = kind == "plate" ? "ContourPlate" : (kind == "column" ? "Column" : "Beam"),
            Name = spec.Name ?? "",
            Class = spec.Class ?? "",
            Profile = spec.Profile ?? "",
            Material = spec.Material ?? "",
            Position = spec.Position,
        };
        if (spec.Start != null && spec.End != null)
        {
            info.StartX = spec.Start.X; info.StartY = spec.Start.Y; info.StartZ = spec.Start.Z;
            info.EndX = spec.End.X; info.EndY = spec.End.Y; info.EndZ = spec.End.Z;
            info.CenterX = (spec.Start.X + spec.End.X) / 2.0;
            info.CenterY = (spec.Start.Y + spec.End.Y) / 2.0;
            info.CenterZ = (spec.Start.Z + spec.End.Z) / 2.0;
            var dx = spec.End.X - spec.Start.X;
            var dy = spec.End.Y - spec.Start.Y;
            var dz = spec.End.Z - spec.Start.Z;
            info.LengthMm = Math.Round(Math.Sqrt(dx * dx + dy * dy + dz * dz), 1);
        }
        return info;
    }

    private static void ApplyMatchedAndExplicitPosition(
        TSM.Model model,
        TSM.Part target,
        string? matchPositionGuid,
        PartPosition? explicitPosition)
    {
        if (!string.IsNullOrWhiteSpace(matchPositionGuid))
        {
            var source = TrySelectObjectByGuid(model, matchPositionGuid!) as TSM.Part;
            if (source == null)
                throw new InvalidOperationException(
                    "Position source part not found: " + matchPositionGuid);
            CopyPosition(source.Position, target.Position);
        }

        if (explicitPosition == null) return;
        if (!string.IsNullOrWhiteSpace(explicitPosition.Plane))
            target.Position.Plane = ParseEnum<TSM.Position.PlaneEnum>(
                explicitPosition.Plane!, "plane");
        if (explicitPosition.PlaneOffset.HasValue)
            target.Position.PlaneOffset = explicitPosition.PlaneOffset.Value;
        if (!string.IsNullOrWhiteSpace(explicitPosition.Rotation))
            target.Position.Rotation = ParseEnum<TSM.Position.RotationEnum>(
                explicitPosition.Rotation!, "rotation");
        if (explicitPosition.RotationOffset.HasValue)
            target.Position.RotationOffset = explicitPosition.RotationOffset.Value;
        if (!string.IsNullOrWhiteSpace(explicitPosition.Depth))
            target.Position.Depth = ParseEnum<TSM.Position.DepthEnum>(
                explicitPosition.Depth!, "depth");
        if (explicitPosition.DepthOffset.HasValue)
            target.Position.DepthOffset = explicitPosition.DepthOffset.Value;
    }

    private static void CopyPosition(TSM.Position source, TSM.Position target)
    {
        target.Plane = source.Plane;
        target.PlaneOffset = source.PlaneOffset;
        target.Rotation = source.Rotation;
        target.RotationOffset = source.RotationOffset;
        target.Depth = source.Depth;
        target.DepthOffset = source.DepthOffset;
    }

    private static TEnum ParseEnum<TEnum>(string value, string field)
        where TEnum : struct
    {
        TEnum parsed;
        if (Enum.TryParse(value.Trim(), true, out parsed)) return parsed;
        throw new ArgumentException(
            "Invalid " + field + " value '" + value + "'. Allowed: " +
            string.Join(", ", Enum.GetNames(typeof(TEnum))));
    }

    private static TS.AutoDirectionTypeEnum ParseAutoDirection(string? value)
    {
        var normalized = NormalizeAutoDirection(value);
        return ParseEnum<TS.AutoDirectionTypeEnum>(normalized, "autoDirection");
    }

    private static string NormalizeAutoDirection(string? value)
    {
        var normalized = string.IsNullOrWhiteSpace(value) ? "AUTODIR_NA" : value!.Trim();
        if (!normalized.StartsWith("AUTODIR_", StringComparison.OrdinalIgnoreCase))
            normalized = "AUTODIR_" + normalized;
        return normalized.ToUpperInvariant();
    }

    private static string ModelGuid(TSM.ModelObject? modelObject)
    {
        if (modelObject == null) return "";
        var guid = modelObject.Identifier.GUID;
        return guid == Guid.Empty ? "" : guid.ToString();
    }

    private static ComponentInfo MapComponent(TSM.BaseComponent component, bool includeChildren = false)
    {
        var info = new ComponentInfo
        {
            Guid = ModelGuid(component),
            Id = component.Identifier.ID,
            Type = component.GetType().Name,
            Name = component.Name ?? "",
            Number = component.Number,
        };

        if (component is TSM.Connection connection)
        {
            info.PrimaryGuid = ModelGuid(connection.GetPrimaryObject());
            foreach (var item in connection.GetSecondaryObjects())
                if (item is TSM.ModelObject secondary)
                    info.SecondaryGuids.Add(ModelGuid(secondary));
            if (connection.UpVector != null)
                info.UpVector = new Point3D(
                    connection.UpVector.X, connection.UpVector.Y, connection.UpVector.Z);
            info.AutoDirection = connection.AutoDirectionType.ToString();
            info.Status = connection.Status.ToString();
        }
        else if (component is TSM.Detail detail)
        {
            info.PrimaryGuid = ModelGuid(detail.GetPrimaryObject());
            if (detail.UpVector != null)
                info.UpVector = new Point3D(
                    detail.UpVector.X, detail.UpVector.Y, detail.UpVector.Z);
            info.AutoDirection = detail.AutoDirectionType.ToString();
            info.Status = detail.Status.ToString();
        }
        else if (component is TSM.Seam seam)
        {
            info.PrimaryGuid = ModelGuid(seam.GetPrimaryObject());
            foreach (var item in seam.GetSecondaryObjects())
                if (item is TSM.ModelObject secondary)
                    info.SecondaryGuids.Add(ModelGuid(secondary));
            if (seam.UpVector != null)
                info.UpVector = new Point3D(
                    seam.UpVector.X, seam.UpVector.Y, seam.UpVector.Z);
            info.AutoDirection = seam.AutoDirectionType.ToString();
            info.Status = seam.Status.ToString();
        }

        if (includeChildren)
            ReadComponentChildren(component, info);
        return info;
    }

    private static void ReadComponentChildren(TSM.BaseComponent component, ComponentInfo info)
    {
        try
        {
            var count = 0;
            var types = new SortedSet<string>(StringComparer.Ordinal);
            var children = component.GetChildren();
            if (children == null) return;
            while (children.MoveNext())
            {
                if (children.Current is null) continue;
                count++;
                if (types.Count < MaxChildTypes) types.Add(children.Current.GetType().Name);
            }
            info.ChildCount = count;
            info.ChildTypes = types.ToList();
        }
        catch (Exception ex) when (!ConnectionErrors.IsTeklaConnectionFailure(ex))
        {
            // Best-effort: leave ChildCount/ChildTypes null rather than reporting a misleading empty list.
        }
    }

    private static ReferenceGeometryInfo MapReferenceGeometry(
        TSM.ReferenceModelObject reference,
        int maxFaces,
        int maxPoints,
        string modelPath = "")
    {
        var info = new ReferenceGeometryInfo
        {
            Id = reference.Identifier.ID,
            Guid = ModelGuid(reference),
        };
        var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        TSM.ReferenceModel? referenceModel = null;
        TeklaMcp.Core.Ifc.ReferencePlacementTransform? transform = null;
        try
        {
            referenceModel = reference.GetReferenceModel();
            if (referenceModel != null)
            {
                info.ReferenceModelFile = referenceModel.Filename ?? "";
                var titleProperty = referenceModel.GetType().GetProperty("Title");
                info.ReferenceModelTitle =
                    titleProperty?.GetValue(referenceModel, null) as string ??
                    System.IO.Path.GetFileNameWithoutExtension(info.ReferenceModelFile) ?? "";
                transform = BuildOverlayTransform(referenceModel);
                info.OverlayTransform = transform.ToDto();
                if (!string.IsNullOrWhiteSpace(transform.Warning))
                    info.Message = AppendMessage(info.Message, transform.Warning!);
            }
        }
        catch (Exception ex)
        {
            info.Message = AppendMessage(info.Message, "Reference model: " + ErrorText.Flatten(ex));
        }

        try
        {
            var enumerator = new TSMC.ReferenceModelObjectAttributeEnumerator(reference);
            while (enumerator.MoveNext())
            {
                var attribute = enumerator.Current as TSMC.ReferenceModelObjectAttribute;
                if (attribute == null) continue;
                if (string.IsNullOrWhiteSpace(info.Name)) info.Name = attribute.Name ?? "";
                if (string.IsNullOrWhiteSpace(info.Description))
                    info.Description = attribute.Description ?? "";
                if (string.IsNullOrWhiteSpace(info.ObjectType))
                    info.ObjectType = attribute.ObjectType ?? "";
                AddAttribute(attributes, "Name", attribute.Name);
                AddAttribute(attributes, "Description", attribute.Description);
                AddAttribute(attributes, "ObjectType", attribute.ObjectType);
                AddAttribute(attributes, "ProfileName", attribute.ProfileName);
            }
        }
        catch (Exception ex)
        {
            info.Message = AppendMessage(info.Message, "Parametric attributes: " + ErrorText.Flatten(ex));
        }

        try
        {
            var rows = ReadCustomAttributeRows(reference.Identifier.ID);
            if (rows != null)
            {
                foreach (var pair in rows.Take(100))
                    AddAttribute(attributes, pair.Key, pair.Value);
                if (rows.Count > 100) info.Truncated = true;
            }
            else
            {
                // Internal surface unavailable (other Tekla version): fall back to the public
                // wrapper. It throws ArgumentException when an IFC object carries duplicate
                // attribute names (Tekla's own Dictionary.Add) — caught and surfaced below.
                var customMethod = typeof(TSMI.Operation).GetMethod(
                    "GetReferenceModelObjectCustomAttributes",
                    new[] { typeof(int) });
                var custom = customMethod?.Invoke(null, new object[] { reference.Identifier.ID })
                    as IDictionary<string, string>;
                if (custom != null)
                    foreach (var pair in custom.Take(100))
                        AddAttribute(attributes, pair.Key, pair.Value);
                if (custom != null && custom.Count > 100) info.Truncated = true;
            }
        }
        catch (Exception ex)
        {
            info.Message = AppendMessage(info.Message, "Custom attributes: " + ErrorText.Flatten(ex));
        }

        foreach (var key in new[]
                 {
                     "EXTERNAL_GUID", "ExternalGuid", "GlobalId", "GLOBALID", "IFC_GUID",
                     "IFC_GLOBAL_ID", "IfcGuid", "GUID",
                 })
            if (TryAttributeBySuffix(attributes, key, out var value))
            {
                info.ExternalGuid = value;
                break;
            }
        if (string.IsNullOrWhiteSpace(info.ExternalGuid))
            info.ExternalGuid = ReadReferenceString(reference, "EXTERNAL.GUID", "IFC_GUID", "GlobalId");

        foreach (var key in new[] { "ENTITY", "Entity", "IFC_ENTITY", "EntityType" })
            if (TryAttributeBySuffix(attributes, key, out var value))
            {
                info.Entity = value;
                break;
            }
        if (string.IsNullOrWhiteSpace(info.Entity))
            info.Entity = ReadReferenceString(reference, "ENTITY", "IFC_ENTITY", "ENTITY_TYPE");
        if (string.IsNullOrWhiteSpace(info.Entity) &&
            info.ObjectType.StartsWith("IFC", StringComparison.OrdinalIgnoreCase))
            info.Entity = info.ObjectType;

        info.OverallWidth = ReadReferenceDouble(
            reference, attributes, "OverallWidth", "OVERALL_WIDTH", "WIDTH");
        info.OverallHeight = ReadReferenceDouble(
            reference, attributes, "OverallHeight", "OVERALL_HEIGHT", "HEIGHT");

        if (maxFaces > 0)
        {
            try
            {
                // TODO(windows): verify that returned face points are in global model
                // coordinates for rotated/scaled/base-point reference models.
                var cappedMethod = typeof(TSMI.Operation).GetMethod(
                    "GetReferenceModelObjectFaces",
                    new[] { typeof(TS.Identifier), typeof(int) });
                var faces = cappedMethod != null
                    ? cappedMethod.Invoke(
                        null, new object[] { reference.Identifier, maxFaces + 1 })
                        as List<List<TSG.Point>>
                    : TSMI.Operation.GetReferenceModelObjectFaces(reference.Identifier);
                if (faces != null)
                {
                    info.Truncated |= faces.Count > maxFaces;
                    var pointsLeft = Math.Max(0, maxPoints);
                    foreach (var face in faces.Take(maxFaces))
                    {
                        if (face.Count > pointsLeft)
                        {
                            info.Truncated = true;
                            info.Message = AppendMessage(
                                info.Message, "Face-vertex response budget reached.");
                            break;
                        }
                        var mapped = new ReferenceFaceInfo();
                        foreach (var point in face)
                        {
                            var p = new Point3D(
                                Math.Round(point.X, 2),
                                Math.Round(point.Y, 2),
                                Math.Round(point.Z, 2));
                            mapped.Points.Add(p);
                            ExtendBounds(info, p);
                        }
                        info.Faces.Add(mapped);
                        pointsLeft -= mapped.Points.Count;
                    }
                }
            }
            catch (Exception ex)
            {
                info.Message = AppendMessage(info.Message, "Faces: " + ErrorText.Flatten(ex));
            }
        }
        if (info.MinX.HasValue) info.AabbSource = "tekla-faces";
        else TryFillReportBoundingBox(reference, info);

        // Field report: the internal face query fails for IFC overlay objects while the IFC
        // file itself carries correct placements. Parse the file directly — placement origin +
        // axes (and OverallWidth/Height) are enough to place фахверк members around openings.
        if (referenceModel != null && transform != null)
            TryFillFromIfcFile(referenceModel, transform, info, modelPath);

        info.Attributes = new Dictionary<string, string>(attributes);
        info.GeometryStatus = info.Faces.Count > 0
            ? "faces"
            : info.AabbSource == "tekla-report-bbox"
                ? "report-bbox-only"
                : info.AabbSource == "ifc-placement-estimate"
                    ? "ifc-placement-estimate"
                    : "empty";
        return info;
    }

    /// <summary>
    /// Best-effort fallback/enrichment from the reference IFC file on disk: world placement
    /// (origin + axes in GLOBAL mm, honoring the reference model's Position/Scale/Rotation),
    /// entity/name/dimensions when Tekla did not deliver them, and an estimated AABB when no
    /// exact face geometry is available.
    /// </summary>
    private static void TryFillFromIfcFile(
        TSM.ReferenceModel referenceModel,
        TeklaMcp.Core.Ifc.ReferencePlacementTransform transform,
        ReferenceGeometryInfo info,
        string modelPath)
    {
        if (string.IsNullOrWhiteSpace(info.ExternalGuid)) return;
        try
        {
            var paths = ResolveReferenceFiles(referenceModel, modelPath);
            if (paths.Count == 0)
            {
                info.Message = AppendMessage(
                    info.Message,
                    "IFC fallback: reference file not found on disk (" +
                    (referenceModel.Filename ?? "") + ").");
                return;
            }

            // Field report: the GlobalId may be resolvable in only one of the copies (e.g. the
            // .ifczip cache holds the displayed revision, the original .ifc a newer one) — try
            // each candidate until the entity is found.
            TeklaMcp.Core.Ifc.IfcEntityPlacement? placement = null;
            var errors = new List<string>();
            foreach (var path in paths)
            {
                placement = ReadIfcPlacementCached(path, info.ExternalGuid, out var error);
                if (placement != null) break;
                if (!string.IsNullOrWhiteSpace(error)) errors.Add(error!);
            }
            if (placement is null)
            {
                info.Message = AppendMessage(
                    info.Message, "IFC fallback: " + string.Join(" ", errors.Distinct()));
                return;
            }

            var scale = transform.Scale;
            var basePoint = ReadOptionalGuid(referenceModel, "BasePointGuid");
            if (basePoint.HasValue && basePoint.Value != Guid.Empty)
            {
                try
                {
                    var bp = TSM.ProjectInfo.GetBasePointByGuid(basePoint.Value);
                    if (bp != null)
                        info.Message = AppendMessage(
                            info.Message,
                            $"IFC fallback: reference model uses base point '{bp.Name}' (model offset {bp.LocationInModelX:F1}, {bp.LocationInModelY:F1}, {bp.LocationInModelZ:F1} mm, angleToNorth {bp.AngleToNorth:F4}).");
                    else
                        info.Message = AppendMessage(
                            info.Message,
                            "IFC fallback: reference model uses a base point; placement may be offset.");
                }
                catch
                {
                    info.Message = AppendMessage(
                        info.Message,
                        "IFC fallback: reference model uses a base point; placement may be offset.");
                }
            }

            info.PlacementOrigin = transform.TransformPoint(placement.Origin);
            info.PlacementXAxis = transform.TransformDirection(placement.AxisX);
            info.PlacementYAxis = transform.TransformDirection(placement.AxisY);
            info.PlacementZAxis = transform.TransformDirection(placement.AxisZ);
            info.PlacementSource = "ifc-file";

            // The report-property path can yield junk like "Auto"; the STEP keyword from the
            // file (e.g. IFCWINDOW) is authoritative for IFC overlays.
            if (!string.IsNullOrWhiteSpace(placement.EntityType) &&
                (string.IsNullOrWhiteSpace(info.Entity) ||
                 !info.Entity.StartsWith("IFC", StringComparison.OrdinalIgnoreCase)))
                info.Entity = placement.EntityType;
            if (string.IsNullOrWhiteSpace(info.Name)) info.Name = placement.Name;
            if (string.IsNullOrWhiteSpace(info.ObjectType)) info.ObjectType = placement.ObjectType;
            if (!info.OverallWidth.HasValue && placement.OverallWidth.HasValue)
                info.OverallWidth = Math.Round(placement.OverallWidth.Value * scale, 2);
            if (!info.OverallHeight.HasValue && placement.OverallHeight.HasValue)
                info.OverallHeight = Math.Round(placement.OverallHeight.Value * scale, 2);
            if (!string.IsNullOrWhiteSpace(placement.Warning))
                info.Message = AppendMessage(info.Message, "IFC fallback: " + placement.Warning);

            // No exact solid available? Estimate the AABB from the placement rectangle
            // (IfcWindow/IfcDoor convention: width along local X, height along local Z).
            // Correct position and in-wall extent, zero thickness — clearly labeled as such.
            if (!info.MinX.HasValue && info.OverallWidth.HasValue && info.OverallHeight.HasValue)
            {
                var o = info.PlacementOrigin!;
                var x = info.PlacementXAxis!;
                var z = info.PlacementZAxis!;
                var w = info.OverallWidth.Value;
                var h = info.OverallHeight.Value;
                foreach (var corner in new[]
                         {
                             o,
                             new Point3D(o.X + x.X * w, o.Y + x.Y * w, o.Z + x.Z * w),
                             new Point3D(o.X + z.X * h, o.Y + z.Y * h, o.Z + z.Z * h),
                             new Point3D(
                                 o.X + x.X * w + z.X * h,
                                 o.Y + x.Y * w + z.Y * h,
                                 o.Z + x.Z * w + z.Z * h),
                         })
                    ExtendBounds(info, corner);
                info.AabbSource = "ifc-placement-estimate";
            }
        }
        catch (Exception ex)
        {
            info.Message = AppendMessage(info.Message, "IFC fallback: " + ErrorText.Flatten(ex));
        }
    }

    /// <summary>
    /// Duplicate-tolerant read of reference-object custom attributes. Tekla's own
    /// TSMI.Operation.GetReferenceModelObjectCustomAttributes Dictionary.Add()s "key;value"
    /// rows from the remoting buffer and throws ArgumentException when an IFC object carries
    /// the same attribute name twice — e.g. one property present in several psets (v0.7.0
    /// field report). Replays the same internal sequence reflectively (confirmed by
    /// decompiling Tekla 2023: DelegateProxy.Delegate.GetReferenceModelObjectCustomAttributes
    /// → ListExporter.ImportStringList) and keeps every row instead. Returns null when the
    /// internal surface is unavailable, so the caller can fall back to the public wrapper.
    /// </summary>
    private static List<KeyValuePair<string, string>>? ReadCustomAttributeRows(int referenceObjectId)
    {
        try
        {
            var assembly = typeof(TSMI.Operation).Assembly;
            var proxyType = assembly.GetType("Tekla.Structures.ModelInternal.DelegateProxy");
            var interfaceType = assembly.GetType("Tekla.Structures.ModelInternal.ICDelegate");
            var clientIdType = assembly.GetType("Tekla.Structures.ModelInternal.dotClientId_t");
            var exporterType = assembly.GetType("Tekla.Structures.ModelInternal.ListExporter");
            var listType = assembly.GetType("Tekla.Structures.ModelInternal.StringList");
            const System.Reflection.BindingFlags anyStatic =
                System.Reflection.BindingFlags.Public |
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Static;
            var delegateInstance = proxyType?.GetProperty("Delegate", anyStatic)?.GetValue(null, null);
            var getClientId = clientIdType?.GetMethod("GetClientId", anyStatic);
            var call = interfaceType != null && clientIdType != null
                ? interfaceType.GetMethod(
                    "GetReferenceModelObjectCustomAttributes",
                    new[] { typeof(int), clientIdType.MakeByRefType() })
                : null;
            var import = exporterType?.GetMethod("ImportStringList", anyStatic);
            if (delegateInstance == null || getClientId == null || call == null ||
                import == null || listType == null)
                return null;

            var status = call.Invoke(
                delegateInstance,
                new[] { (object)referenceObjectId, getClientId.Invoke(null, null) });
            var rows = new List<KeyValuePair<string, string>>();
            if (!(status is int ok) || ok <= 0) return rows;

            var stringList = Activator.CreateInstance(listType);
            import.Invoke(null, new[] { stringList });
            foreach (var item in (System.Collections.IEnumerable)stringList!)
            {
                var row = item as string;
                if (string.IsNullOrEmpty(row)) continue;
                // The first ';' separates the name. Tekla's own parser drops rows whose value
                // contains ';' entirely (Split + length==2 check) — keep the full tail instead.
                var separator = row!.IndexOf(';');
                if (separator <= 0) continue;
                rows.Add(new KeyValuePair<string, string>(
                    row.Substring(0, separator), row.Substring(separator + 1)));
            }
            return rows;
        }
        catch
        {
            return null; // internal surface changed — fall back to the public wrapper
        }
    }

    /// <summary>Result cache for IFC placement lookups, keyed by path + mtime + guid.</summary>
    private static readonly object IfcCacheGate = new object();
    private static readonly Dictionary<string, (TeklaMcp.Core.Ifc.IfcEntityPlacement? Placement, string? Error)>
        IfcCache = new Dictionary<string, (TeklaMcp.Core.Ifc.IfcEntityPlacement?, string?)>();

    private static TeklaMcp.Core.Ifc.IfcEntityPlacement? ReadIfcPlacementCached(
        string path, string externalGuid, out string? error)
    {
        var key = path + "|" + System.IO.File.GetLastWriteTimeUtc(path).Ticks + "|" + externalGuid;
        lock (IfcCacheGate)
        {
            if (IfcCache.TryGetValue(key, out var cached))
            {
                error = cached.Error;
                return cached.Placement;
            }
        }
        var placement = TeklaMcp.Core.Ifc.IfcPlacementReader.TryRead(path, externalGuid, out error);
        lock (IfcCacheGate)
        {
            if (IfcCache.Count > 512) IfcCache.Clear();
            IfcCache[key] = (placement, error);
        }
        return placement;
    }

    /// <summary>
    /// Existing on-disk copies of the reference model, most-authoritative first: the active
    /// revision copy (usually Tekla's .ifczip cache under DataStorage\ref — the snapshot the
    /// model actually displays, now parseable), then Filename (the originally inserted file;
    /// may be relative to the model folder).
    /// </summary>
    private static List<string> ResolveReferenceFiles(TSM.ReferenceModel referenceModel, string modelPath)
    {
        var found = new List<string>();
        var candidates = new List<string?>
        {
            ReadOptionalString(referenceModel, "ActiveFilePath"),
            referenceModel.Filename,
        };
        foreach (var candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate)) continue;
            var raw = candidate!.Trim();
            // Path.Combine keeps ".\x" and "..\x" semantics intact (unlike trimming leading
            // dots) and returns raw unchanged when it is already rooted.
            var resolved = System.IO.File.Exists(raw)
                ? raw
                : (!string.IsNullOrWhiteSpace(modelPath) &&
                   System.IO.File.Exists(System.IO.Path.Combine(modelPath, raw))
                    ? System.IO.Path.Combine(modelPath, raw)
                    : null);
            if (resolved is null) continue;
            try { resolved = System.IO.Path.GetFullPath(resolved); }
            catch { /* keep the un-normalized form */ }
            if (!found.Contains(resolved, StringComparer.OrdinalIgnoreCase)) found.Add(resolved);
        }
        return found;
    }

    private static TeklaMcp.Core.Ifc.ReferencePlacementTransform BuildOverlayTransform(
        TSM.ReferenceModel referenceModel)
    {
        Point3D? pos = null;
        try
        {
            if (referenceModel.Position != null)
                pos = new Point3D(referenceModel.Position.X, referenceModel.Position.Y, referenceModel.Position.Z);
        }
        catch { /* default origin */ }

        double scale = 1.0;
        try { scale = referenceModel.Scale; } catch { }
        var rotationDegrees = ReadOptionalDouble(referenceModel, "Rotation") ?? 0.0;

        Point3D? r3x = null, r3y = null, r3z = null;
        try
        {
            // TODO(windows): live-verify ReferenceModel.Rotation3D across rotated 2021-2026 overlays (issue #44).
            var rot3D = referenceModel.Rotation3D;
            if (rot3D != null)
            {
                if (rot3D.AxisX != null) r3x = new Point3D(rot3D.AxisX.X, rot3D.AxisX.Y, rot3D.AxisX.Z);
                if (rot3D.AxisY != null) r3y = new Point3D(rot3D.AxisY.X, rot3D.AxisY.Y, rot3D.AxisY.Z);
                if (rot3D.AxisZ != null) r3z = new Point3D(rot3D.AxisZ.X, rot3D.AxisZ.Y, rot3D.AxisZ.Z);
            }
        }
        catch
        {
            // Fall back to scalar Rotation if Rotation3D cannot be read.
        }

        return TeklaMcp.Core.Ifc.ReferencePlacementTransform.Create(
            pos, scale, rotationDegrees, r3x, r3y, r3z);
    }

    private static void TryFillReportBoundingBox(TSM.ReferenceModelObject reference, ReferenceGeometryInfo info)
    {
        try
        {
            // TODO(windows): live-verify BOUNDING_BOX_* report properties on ReferenceModelObject (issue #44).
            double minX = 0, minY = 0, minZ = 0, maxX = 0, maxY = 0, maxZ = 0;
            if (!reference.GetReportProperty("BOUNDING_BOX_MIN_X", ref minX) ||
                !reference.GetReportProperty("BOUNDING_BOX_MIN_Y", ref minY) ||
                !reference.GetReportProperty("BOUNDING_BOX_MIN_Z", ref minZ) ||
                !reference.GetReportProperty("BOUNDING_BOX_MAX_X", ref maxX) ||
                !reference.GetReportProperty("BOUNDING_BOX_MAX_Y", ref maxY) ||
                !reference.GetReportProperty("BOUNDING_BOX_MAX_Z", ref maxZ))
                return;

            if (double.IsNaN(minX) || double.IsNaN(minY) || double.IsNaN(minZ) ||
                double.IsNaN(maxX) || double.IsNaN(maxY) || double.IsNaN(maxZ) ||
                double.IsInfinity(minX) || double.IsInfinity(minY) || double.IsInfinity(minZ) ||
                double.IsInfinity(maxX) || double.IsInfinity(maxY) || double.IsInfinity(maxZ))
                return;

            if (minX > maxX || minY > maxY || minZ > maxZ) return;
            if ((maxX - minX) + (maxY - minY) + (maxZ - minZ) <= 1e-6) return;

            info.MinX = Math.Round(minX, 2);
            info.MinY = Math.Round(minY, 2);
            info.MinZ = Math.Round(minZ, 2);
            info.MaxX = Math.Round(maxX, 2);
            info.MaxY = Math.Round(maxY, 2);
            info.MaxZ = Math.Round(maxZ, 2);
            info.AabbSource = "tekla-report-bbox";
        }
        catch
        {
            // Best-effort: older Tekla versions or empty reference objects fall through to IFC estimate.
        }
    }

    /// <summary>Optional Tekla API members (absent on older versions) are read reflectively.</summary>
    private static double? ReadOptionalDouble(object source, string propertyName)
    {
        try
        {
            var value = source.GetType().GetProperty(propertyName)?.GetValue(source, null);
            return value is double d ? d : (double?)null;
        }
        catch { return null; }
    }

    private static string? ReadOptionalString(object source, string propertyName)
    {
        try
        {
            return source.GetType().GetProperty(propertyName)?.GetValue(source, null) as string;
        }
        catch { return null; }
    }

    private static Guid? ReadOptionalGuid(object source, string propertyName)
    {
        try
        {
            var value = source.GetType().GetProperty(propertyName)?.GetValue(source, null);
            return value is Guid g ? g : (Guid?)null;
        }
        catch { return null; }
    }

    /// <summary>
    /// Finds a ReferenceModelObject by its IFC GlobalId across all reference models, via the
    /// (newer) ReferenceModel.GetReferenceModelObjectByExternalGuid API when available.
    /// </summary>
    private static TSM.ReferenceModelObject? FindByExternalGuid(
        TSM.Model model, string externalGuid, out string? message)
    {
        message = null;
        var sawLookupApi = false;
        try
        {
            var enumerator = model.GetModelObjectSelector().GetAllObjectsWithType(
                TSM.ModelObject.ModelObjectEnum.REFERENCE_MODEL);
            while (enumerator.MoveNext())
            {
                if (!(enumerator.Current is TSM.ReferenceModel referenceModel)) continue;
                var lookup = referenceModel.GetType().GetMethod(
                    "GetReferenceModelObjectByExternalGuid", new[] { typeof(string) });
                if (lookup is null) continue;
                sawLookupApi = true;
                try
                {
                    if (lookup.Invoke(referenceModel, new object[] { externalGuid })
                        is TSM.ReferenceModelObject found)
                        return found;
                }
                catch (Exception exLookup)
                {
                    message = AppendMessage(message, ErrorText.Flatten(exLookup));
                }
            }
            if (!sawLookupApi)
                message = AppendMessage(
                    message,
                    "This Tekla version has no GetReferenceModelObjectByExternalGuid API; " +
                    "address the object by integer id or selection instead.");
        }
        catch (Exception ex)
        {
            message = AppendMessage(message, ErrorText.Flatten(ex));
        }
        return null;
    }

    private static void AddAttribute(
        IDictionary<string, string> attributes,
        string? name,
        string? value)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(value)) return;
        attributes[name!] = value!;
    }

    private static bool TryAttribute(
        IDictionary<string, string> attributes,
        string name,
        out string value)
    {
        if (attributes.TryGetValue(name, out value!)) return true;
        value = "";
        return false;
    }

    private static bool TryAttributeBySuffix(
        IDictionary<string, string> attributes,
        string name,
        out string value)
    {
        if (TryAttribute(attributes, name, out value)) return true;
        foreach (var pair in attributes)
        {
            if (pair.Key.EndsWith("." + name, StringComparison.OrdinalIgnoreCase) ||
                pair.Key.EndsWith(":" + name, StringComparison.OrdinalIgnoreCase) ||
                pair.Key.EndsWith("/" + name, StringComparison.OrdinalIgnoreCase))
            {
                value = pair.Value;
                return true;
            }
        }
        value = "";
        return false;
    }

    private static string ReadReferenceString(
        TSM.ReferenceModelObject reference,
        params string[] names)
    {
        foreach (var name in names)
        {
            var value = "";
            try
            {
                if (reference.GetReportProperty(name, ref value) &&
                    !string.IsNullOrWhiteSpace(value))
                    return value;
            }
            catch
            {
                // Try the next commonly-used reference property name.
            }
        }
        return "";
    }

    private static double? ReadReferenceDouble(
        TSM.ReferenceModelObject reference,
        IDictionary<string, string> attributes,
        params string[] names)
    {
        foreach (var name in names)
        {
            if (TryAttributeBySuffix(attributes, name, out var raw) &&
                TryParseInvariantDouble(raw, out var parsed))
                return parsed;
            double value = 0;
            try
            {
                if (reference.GetReportProperty(name, ref value)) return value;
            }
            catch
            {
                // Try the next candidate.
            }
        }
        return null;
    }

    private static void ExtendBounds(ReferenceGeometryInfo info, Point3D point)
    {
        info.MinX = !info.MinX.HasValue ? point.X : Math.Min(info.MinX.Value, point.X);
        info.MinY = !info.MinY.HasValue ? point.Y : Math.Min(info.MinY.Value, point.Y);
        info.MinZ = !info.MinZ.HasValue ? point.Z : Math.Min(info.MinZ.Value, point.Z);
        info.MaxX = !info.MaxX.HasValue ? point.X : Math.Max(info.MaxX.Value, point.X);
        info.MaxY = !info.MaxY.HasValue ? point.Y : Math.Max(info.MaxY.Value, point.Y);
        info.MaxZ = !info.MaxZ.HasValue ? point.Z : Math.Max(info.MaxZ.Value, point.Z);
    }

    private static string AppendMessage(string? current, string next) =>
        string.IsNullOrWhiteSpace(current) ? next : current + " " + next;

    // ---------------------------------------------------------------- internals ----

    private static TSM.Model GetConnectedModel() => ConnectModel(out _);

    /// <summary>What the last <see cref="ConnectModel"/> saw; scans refuse when no model was open.</summary>
    private static TSM.ModelInfo? LastConnectedInfo;

    /// <summary>
    /// Model reads that would answer "nothing" for a closed model refuse instead (issue #25 §8:
    /// a closed model gave connected=true and a zero-object summary). Called by
    /// <see cref="EnumerateSource"/> and the whole-model scans, after the call connected.
    /// </summary>
    private static void RequireOpenModel()
    {
        var info = LastConnectedInfo;
        if (info != null && !ModelPaths.IsOpenModel(info.ModelName, info.ModelPath))
            throw new InvalidOperationException(ModelPaths.NoOpenModelMessage(info.ModelName, info.ModelPath));
    }

    /// <summary>
    /// A Model client that has just answered a real call. <c>GetConnectionStatus()</c> is only a
    /// local null check, so a Tekla restart used to surface as a RemotingException in the middle of
    /// a tool; now one cheap <c>GetInfo()</c> at the start of every call finds it, and the stale
    /// clients are recreated once (backlog §1) — BEFORE the tool reads or writes anything, so no
    /// write is ever repeated. A second failure propagates and is diagnosed by the tool-error filter.
    /// </summary>
    private static TSM.Model ConnectModel(out TSM.ModelInfo info)
    {
        EnsureTeklaReady();
        var model = new TSM.Model();
        if (!model.GetConnectionStatus())
        {
            // A null client: created while Tekla was down (2021), or never connected.
            if (!TeklaRemotingChannel.TryReconnect("the client had no connection", out var why))
                throw new InvalidOperationException(
                    TeklaRemotingChannel.NotConnectedMessage(TeklaChannel.Model) + " Reconnect attempt: " + why);
            model = new TSM.Model();
        }

        try
        {
            info = model.GetInfo();
        }
        catch (Exception ex) when (ConnectionErrors.IsTeklaConnectionFailure(ex))
        {
            if (!TeklaRemotingChannel.TryReconnect("Tekla was restarted", out var why))
                throw new InvalidOperationException(
                    TeklaRemotingChannel.DiagnoseConnectionFailure(ex) + " Reconnect attempt: " + why, ex);
            model = new TSM.Model();
            info = model.GetInfo();
        }

        // Another model has another UDA catalog.
        UdaKinds.ResetIfScopeChanged(info.ModelPath + "|" + info.ModelName);
        LastConnectedInfo = info;

        // First successful connection = the only moment we KNOW the channels are aligned and
        // Tekla is up — initialize the write-path proxies (ModuleManager base channel) now,
        // instead of letting the first Insert/Modify trigger them at an arbitrary later time.
        TeklaRemotingChannel.WarmUpWriteProxies();
        return model;
    }

    private static T InGlobalWorkPlane<T>(
        TSM.Model model,
        Func<T> action,
        Action<string>? onRestoreFailed = null)
    {
        var handler = model.GetWorkPlaneHandler();
        var previous = handler.GetCurrentTransformationPlane();
        return ModelWriteGuard.RunInGlobalWorkPlane(
            () => handler.SetCurrentTransformationPlane(new TSM.TransformationPlane()),
            () => handler.SetCurrentTransformationPlane(previous),
            action,
            onRestoreFailed);
    }

    /// <summary>
    /// Known object-type names → Tekla enumeration values, for API-level pre-filtering.
    /// Conservative: only types whose class name maps 1:1 to an enum value. Anything else
    /// falls back to a full scan (Matches() verifies the exact type name either way).
    /// </summary>
    private static readonly Dictionary<string, TSM.ModelObject.ModelObjectEnum> TypeEnumMap =
        new Dictionary<string, TSM.ModelObject.ModelObjectEnum>(StringComparer.OrdinalIgnoreCase)
        {
            ["Beam"] = TSM.ModelObject.ModelObjectEnum.BEAM,
            ["PolyBeam"] = TSM.ModelObject.ModelObjectEnum.POLYBEAM,
            ["ContourPlate"] = TSM.ModelObject.ModelObjectEnum.CONTOURPLATE,
            ["BentPlate"] = TSM.ModelObject.ModelObjectEnum.BENT_PLATE,
            ["LoftedPlate"] = TSM.ModelObject.ModelObjectEnum.LOFTED_PLATE,
            ["SpiralBeam"] = TSM.ModelObject.ModelObjectEnum.SPIRAL_BEAM,
            ["Brep"] = TSM.ModelObject.ModelObjectEnum.BREP,
            ["CustomPart"] = TSM.ModelObject.ModelObjectEnum.CUSTOM_PART,
            ["Assembly"] = TSM.ModelObject.ModelObjectEnum.ASSEMBLY,
            ["BoltArray"] = TSM.ModelObject.ModelObjectEnum.BOLT_ARRAY,
            ["BoltCircle"] = TSM.ModelObject.ModelObjectEnum.BOLT_CIRCLE,
            ["BoltXYList"] = TSM.ModelObject.ModelObjectEnum.BOLT_XYLIST,
            ["Weld"] = TSM.ModelObject.ModelObjectEnum.WELD,
            ["PolygonWeld"] = TSM.ModelObject.ModelObjectEnum.POLYGON_WELD,
            ["Connection"] = TSM.ModelObject.ModelObjectEnum.CONNECTION,
            ["Component"] = TSM.ModelObject.ModelObjectEnum.COMPONENT,
            ["Detail"] = TSM.ModelObject.ModelObjectEnum.DETAIL,
            ["Seam"] = TSM.ModelObject.ModelObjectEnum.SEAM,
            ["Fitting"] = TSM.ModelObject.ModelObjectEnum.FITTING,
            ["Grid"] = TSM.ModelObject.ModelObjectEnum.GRID,
            ["ControlLine"] = TSM.ModelObject.ModelObjectEnum.CONTROL_LINE,
            ["ControlPoint"] = TSM.ModelObject.ModelObjectEnum.CONTROL_POINT,
            ["ReferenceModel"] = TSM.ModelObject.ModelObjectEnum.REFERENCE_MODEL,
            ["ReferenceModelObject"] = TSM.ModelObject.ModelObjectEnum.REFERENCE_MODEL_OBJECT,
        };

    /// <summary>
    /// Every enum value that materializes as a physical <see cref="TSM.Part"/>. Enumerating
    /// these type-by-type replaces a full-model walk: on a live 470k-object model that is the
    /// difference between ~5 s (parts chain) and ~52 s (GetAllObjects) before any property is
    /// read. A GetAllObjectsWithType(System.Type[]) overload does exist (2021 included — an
    /// earlier note here said it did not); the chain stays because it is the measured path.
    /// </summary>
    private static readonly TSM.ModelObject.ModelObjectEnum[] PartTypeEnums =
    {
        TSM.ModelObject.ModelObjectEnum.BEAM,
        TSM.ModelObject.ModelObjectEnum.POLYBEAM,
        TSM.ModelObject.ModelObjectEnum.CONTOURPLATE,
        TSM.ModelObject.ModelObjectEnum.BENT_PLATE,
        TSM.ModelObject.ModelObjectEnum.LOFTED_PLATE,
        TSM.ModelObject.ModelObjectEnum.SPIRAL_BEAM,
        TSM.ModelObject.ModelObjectEnum.BREP,
        TSM.ModelObject.ModelObjectEnum.CUSTOM_PART,
    };

    /// <summary>
    /// Yield the objects a query should operate on: the current UI selection
    /// (<see cref="ObjectQuery.UseSelection"/>), the type-filtered subset when the queried
    /// type maps to a Tekla enum (lets Tekla skip non-candidates), the physical-parts chain
    /// when the caller opted into <paramref name="partsFallback"/>, or every object.
    /// AutoFetch (enabled process-wide in the static constructor) batches object data during
    /// enumeration instead of one remoting round-trip per property read.
    /// </summary>
    private static IEnumerable<TSM.ModelObject> EnumerateSource(
        TSM.Model model, ObjectQuery query, bool partsFallback = false)
    {
        RequireOpenModel();
        if (query != null && query.UseSelection)
            return Drain(new TSMUI.ModelObjectSelector().GetSelectedObjects());
        if (query?.GuidIn != null && query.GuidIn.Count > 0)
            return SelectByGuids(model, query.GuidIn);
        if (query?.BboxMin != null && query.BboxMax != null)
        {
            // Native spatial index lookup (#60 A1). Materialize eagerly while global plane is active.
            return InGlobalWorkPlane(model, () =>
            {
                var min = ToPoint(query.BboxMin);
                var max = ToPoint(query.BboxMax);
                var en = model.GetModelObjectSelector().GetObjectsByBoundingBox(min, max);
                return Drain(en).ToList();
            });
        }
        if (query != null && !string.IsNullOrWhiteSpace(query.Type) &&
            TypeEnumMap.TryGetValue(query.Type!.Trim(), out var objectType))
            return Drain(model.GetModelObjectSelector().GetAllObjectsWithType(objectType));
        if (partsFallback && (query is null || string.IsNullOrWhiteSpace(query.Type)))
            return EnumerateParts(model);
        return Drain(model.GetModelObjectSelector().GetAllObjects());
    }

    /// <summary>
    /// The objects a GuidIn filter names, selected directly. The filter used to be applied after
    /// a whole-model scan: deleting one beam by GUID took ~60 s on a 443k-object model (live Tekla
    /// 2021) — past the MCP client's timeout, so the delete happened and its answer was lost.
    /// Malformed and unknown GUIDs are skipped; Matches still applies the other filters.
    /// </summary>
    private static IEnumerable<TSM.ModelObject> SelectByGuids(TSM.Model model, IEnumerable<string> guids)
    {
        foreach (var text in guids.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Guid.TryParse((text ?? "").Trim(), out var guid)) continue;
            var mo = model.SelectModelObject(new TS.Identifier(guid));
            if (mo != null) yield return mo;
        }
    }

    /// <summary>Chain the per-type enumerators for every physical part type.</summary>
    private static IEnumerable<TSM.ModelObject> EnumerateParts(TSM.Model model)
    {
        foreach (var partType in PartTypeEnums)
            foreach (var mo in Drain(model.GetModelObjectSelector().GetAllObjectsWithType(partType)))
                yield return mo;
    }

    private static IEnumerable<TSM.ModelObject> Drain(TSM.ModelObjectEnumerator en)
    {
        while (en.MoveNext())
        {
            if (en.Current != null) yield return en.Current;
        }
    }

    /// <summary>
    /// Convert a Tekla <c>ModelObject</c> into our flat DTO — full fidelity (report
    /// properties + solid bounding box). For scans over many objects, use
    /// <see cref="MapBasic"/> to filter first and <see cref="Enrich"/> only the matches:
    /// report properties and especially <c>GetSolid()</c> are per-object remoting calls
    /// that dominated whole-model scans (issue #5).
    /// </summary>
    private static ModelObjectInfo? Map(TSM.ModelObject mo)
    {
        var info = MapBasic(mo);
        if (info != null) Enrich(mo, info, includeSolid: true);
        return info;
    }

    /// <summary>
    /// Cheap part of the mapping: identity, type and the Part properties that are readable
    /// without extra remoting round-trips (with AutoFetch on). Fills everything the query
    /// filters (<see cref="Matches"/>) look at. Returns null to skip.
    /// </summary>
    private static ModelObjectInfo? MapBasic(TSM.ModelObject mo)
    {
        if (mo is null) return null;

        var info = new ModelObjectInfo
        {
            Id = mo.Identifier.ID,
            Guid = mo.Identifier.GUID.ToString(),
            Type = mo.GetType().Name,
        };

        // Parts (Beam, Column, ContourPlate, PolyBeam, ...) carry the rich properties.
        if (mo is TSM.Part part)
        {
            info.Name = part.Name ?? "";
            info.Class = part.Class ?? "";
            info.Profile = part.Profile?.ProfileString ?? "";
            info.Material = part.Material?.MaterialString ?? "";
            info.Finish = part.Finish;
            info.Position = new PartPosition
            {
                Plane = part.Position.Plane.ToString(),
                PlaneOffset = Math.Round(part.Position.PlaneOffset, 2),
                Rotation = part.Position.Rotation.ToString(),
                RotationOffset = Math.Round(part.Position.RotationOffset, 2),
                Depth = part.Position.Depth.ToString(),
                DepthOffset = Math.Round(part.Position.DepthOffset, 2),
            };

            if (mo is TSM.Beam beam)
            {
                info.StartX = Math.Round(beam.StartPoint.X, 2);
                info.StartY = Math.Round(beam.StartPoint.Y, 2);
                info.StartZ = Math.Round(beam.StartPoint.Z, 2);
                info.EndX = Math.Round(beam.EndPoint.X, 2);
                info.EndY = Math.Round(beam.EndPoint.Y, 2);
                info.EndZ = Math.Round(beam.EndPoint.Z, 2);
                info.CenterX = Math.Round((beam.StartPoint.X + beam.EndPoint.X) / 2.0, 2);
                info.CenterY = Math.Round((beam.StartPoint.Y + beam.EndPoint.Y) / 2.0, 2);
                info.CenterZ = Math.Round((beam.StartPoint.Z + beam.EndPoint.Z) / 2.0, 2);
            }
        }
        else if (mo is TSM.ControlLine controlLine && controlLine.Line != null)
        {
            info.StartX = Math.Round(controlLine.Line.Point1.X, 2);
            info.StartY = Math.Round(controlLine.Line.Point1.Y, 2);
            info.StartZ = Math.Round(controlLine.Line.Point1.Z, 2);
            info.EndX = Math.Round(controlLine.Line.Point2.X, 2);
            info.EndY = Math.Round(controlLine.Line.Point2.Y, 2);
            info.EndZ = Math.Round(controlLine.Line.Point2.Z, 2);
            info.CenterX = Math.Round((controlLine.Line.Point1.X + controlLine.Line.Point2.X) / 2.0, 2);
            info.CenterY = Math.Round((controlLine.Line.Point1.Y + controlLine.Line.Point2.Y) / 2.0, 2);
            info.CenterZ = Math.Round((controlLine.Line.Point1.Z + controlLine.Line.Point2.Z) / 2.0, 2);
        }
        else if (mo is TSM.ReferenceModel referenceModel)
        {
            try
            {
                var filename = referenceModel.Filename;
                var activePath = referenceModel.ActiveFilePath;
                var title = ReadOptionalString(referenceModel, "Title");
                if (!string.IsNullOrWhiteSpace(filename)) info.ReferenceFilename = filename;
                if (!string.IsNullOrWhiteSpace(activePath)) info.ReferenceActiveFilePath = activePath;
                info.Name = !string.IsNullOrWhiteSpace(title)
                    ? title!
                    : (!string.IsNullOrWhiteSpace(filename) ? System.IO.Path.GetFileName(filename) : "");
            }
            catch
            {
                // Reference model metadata is best-effort.
            }
        }

        return info;
    }

    /// <summary>
    /// Expensive part of the mapping: report properties (ASSEMBLY_POS, WEIGHT, LENGTH) and,
    /// when <paramref name="includeSolid"/>, the solid bounding box. Each is a per-object
    /// remoting call — only enrich objects that are actually returned to the caller.
    /// </summary>
    private static void Enrich(TSM.ModelObject mo, ModelObjectInfo info, bool includeSolid)
    {
        if (mo is TSM.ReferenceModelObject reference)
        {
            var referenceInfo = MapReferenceGeometry(reference, 0, 0);
            info.ExternalGuid = referenceInfo.ExternalGuid;
            info.ExternalEntity = referenceInfo.Entity;
            info.Name = referenceInfo.Name;
            return;
        }
        if (!(mo is TSM.Part part)) return;

        // Report properties are the reliable cross-object way to read derived values.
        var pos = "";
        if (part.GetReportProperty("ASSEMBLY_POS", ref pos) && !string.IsNullOrEmpty(pos))
            info.AssemblyPos = pos;

        if (part.GetPhase(out var phase))
            info.Phase = phase.PhaseNumber;
        if (part.PartNumber != null)
        {
            info.PartPrefix = part.PartNumber.Prefix;
            info.PartStartNumber = part.PartNumber.StartNumber;
        }
        if (part.AssemblyNumber != null)
        {
            info.AssemblyPrefix = part.AssemblyNumber.Prefix;
            info.AssemblyStartNumber = part.AssemblyNumber.StartNumber;
        }

        double weight = 0;
        if (part.GetReportProperty("WEIGHT", ref weight))
            info.WeightKg = Math.Round(weight, 2);

        double length = 0;
        if (part.GetReportProperty("LENGTH", ref length))
            info.LengthMm = Math.Round(length, 1);

        if (!includeSolid) return;
        try
        {
            var solid = part.GetSolid();
            if (solid != null)
            {
                info.MinX = Math.Round(solid.MinimumPoint.X, 2);
                info.MinY = Math.Round(solid.MinimumPoint.Y, 2);
                info.MinZ = Math.Round(solid.MinimumPoint.Z, 2);
                info.MaxX = Math.Round(solid.MaximumPoint.X, 2);
                info.MaxY = Math.Round(solid.MaximumPoint.Y, 2);
                info.MaxZ = Math.Round(solid.MaximumPoint.Z, 2);

                if (!info.CenterX.HasValue)
                {
                    info.CenterX = Math.Round((solid.MinimumPoint.X + solid.MaximumPoint.X) / 2.0, 2);
                    info.CenterY = Math.Round((solid.MinimumPoint.Y + solid.MaximumPoint.Y) / 2.0, 2);
                    info.CenterZ = Math.Round((solid.MinimumPoint.Z + solid.MaximumPoint.Z) / 2.0, 2);
                }
            }
        }
        catch
        {
            // TODO(windows): verify solid extraction reliability for all model object types.
        }
    }

    private static bool Matches(ModelObjectInfo o, ObjectQuery q)
    {
        if (q.GuidIn != null && q.GuidIn.Count > 0 &&
            !q.GuidIn.Exists(g => string.Equals(g, o.Guid, StringComparison.OrdinalIgnoreCase)))
            return false;
        if (!string.IsNullOrWhiteSpace(q.Type) &&
            !string.Equals(o.Type, q.Type, StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.IsNullOrWhiteSpace(q.Class) &&
            !string.Equals(o.Class, q.Class, StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.IsNullOrWhiteSpace(q.Profile) &&
            o.Profile.IndexOf(q.Profile, StringComparison.OrdinalIgnoreCase) < 0) return false;
        if (!string.IsNullOrWhiteSpace(q.Material) &&
            o.Material.IndexOf(q.Material, StringComparison.OrdinalIgnoreCase) < 0) return false;
        if (!string.IsNullOrWhiteSpace(q.NameContains) &&
            o.Name.IndexOf(q.NameContains, StringComparison.OrdinalIgnoreCase) < 0) return false;
        return true;
    }

    private static bool MatchesUda(TSM.ModelObject mo, ObjectQuery q)
    {
        if (q.Phase.HasValue)
        {
            if (!mo.GetPhase(out var phase) || phase.PhaseNumber != q.Phase.Value)
                return false;
        }
        if (!string.IsNullOrWhiteSpace(q.UdaName) && q.UdaIsEmpty)
        {
            // "Not processed yet": the UDA is absent or blank. Distinct from UdaEquals, which
            // ignores a blank expected value and so could never express this.
            if (TryGetUserPropertyAsString(mo, q.UdaName!, out var current) &&
                !string.IsNullOrWhiteSpace(current))
                return false;
        }
        else if (!string.IsNullOrWhiteSpace(q.UdaName) && !string.IsNullOrWhiteSpace(q.UdaEquals))
        {
            var udaName = q.UdaName!;
            if (!TryGetUserPropertyAsString(mo, udaName, out var udaValue))
                return false;
            if (!string.Equals(udaValue, q.UdaEquals, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        if (!string.IsNullOrWhiteSpace(q.AttributeName))
        {
            var attributeName = q.AttributeName!;
            if (!TryGetAttributeValue(mo, attributeName, out var attrValue))
                return false;
            if (!string.IsNullOrWhiteSpace(q.AttributeEquals) &&
                !string.Equals(attrValue, q.AttributeEquals, StringComparison.OrdinalIgnoreCase))
                return false;
            if (!string.IsNullOrWhiteSpace(q.AttributeContains) &&
                attrValue.IndexOf(q.AttributeContains, StringComparison.OrdinalIgnoreCase) < 0)
                return false;
        }

        return true;
    }

    private static void Bump(IDictionary<string, int> d, string key)
    {
        key = Key(key);
        d[key] = d.TryGetValue(key, out var c) ? c + 1 : 1;
    }

    private static string Key(string s) => string.IsNullOrEmpty(s) ? "(none)" : s;

    private static TSM.ModelObject? TrySelectObjectByGuid(TSM.Model model, string guid)
    {
        if (!Guid.TryParse(guid, out var parsed)) return null;
        try
        {
            var identifier = new global::Tekla.Structures.Identifier(parsed);
            return model.SelectModelObject(identifier);
        }
        catch (Exception ex) when (!ConnectionErrors.IsTeklaConnectionFailure(ex))
        {
            return null;
        }
    }

    /// <summary>UDA types of the connected model (reset in <see cref="ConnectModel"/>).</summary>
    private static readonly UdaKindCache UdaKinds = new UdaKindCache();

    /// <summary>
    /// One UDA of one object, read by its type (issue #21): Tekla 2021's string getter answers
    /// "" for a number, so the old "first getter that succeeds" exported integers as blanks.
    /// </summary>
    private static bool TryGetUserPropertyAsString(TSM.ModelObject mo, string udaName, out string value)
    {
        var found = UdaValues.TryRead(
            UdaKindOf(udaName), new TeklaUdaGetters(mo, udaName), out value, out var learned);
        UdaKinds.Learn(udaName, learned);
        return found;
    }

    /// <summary>
    /// The declared type from the UDA catalog, looked up once per name and model
    /// (<c>UserPropertyItem.Select()</c>, ~6 ms on Tekla 2021; the whole catalog would take ~5 s),
    /// or what an earlier read learned. Callers are inside a tool call, after
    /// <see cref="GetConnectedModel"/>.
    /// </summary>
    private static UdaValueKind UdaKindOf(string udaName)
    {
        if (UdaKinds.TryGet(udaName, out var kind)) return kind;
        kind = UdaValueKind.Unknown;
        try
        {
            var item = new TSC.UserPropertyItem { Name = udaName };
            if (item.Select()) kind = UdaValues.FromCatalogType(item.Type.ToString());
        }
        catch
        {
            // Catalog unreachable: the read falls back to what Tekla stored on the object.
        }
        UdaKinds.SetDeclared(udaName, kind);
        return kind;
    }

    private sealed class TeklaUdaGetters : IUdaGetters
    {
        private readonly TSM.ModelObject _mo;
        private readonly string _name;

        public TeklaUdaGetters(TSM.ModelObject mo, string name)
        {
            _mo = mo;
            _name = name;
        }

        public bool TryGetString(out string value)
        {
            value = "";
            var ok = _mo.GetUserProperty(_name, ref value);
            value ??= "";
            return ok;
        }

        public bool TryGetInteger(out int value)
        {
            value = 0;
            return _mo.GetUserProperty(_name, ref value);
        }

        public bool TryGetDouble(out double value)
        {
            value = 0;
            return _mo.GetUserProperty(_name, ref value);
        }

        public UdaValueKind ReadStoredKind()
        {
            try
            {
                var all = new Hashtable();
                return _mo.GetAllUserProperties(ref all) && all.ContainsKey(_name)
                    ? UdaValues.FromStoredValue(all[_name])
                    : UdaValueKind.Unknown;
            }
            catch
            {
                return UdaValueKind.Unknown;
            }
        }
    }

    private static bool TryGetAttributeValue(TSM.ModelObject mo, string attributeName, out string value)
    {
        value = "";
        if (string.IsNullOrWhiteSpace(attributeName)) return false;

        var key = attributeName.Trim().ToUpperInvariant();
        switch (key)
        {
            case "GUID":
                value = mo.Identifier.GUID.ToString();
                return true;
            case "ID":
                value = mo.Identifier.ID.ToString(CultureInfo.InvariantCulture);
                return true;
        }

        if (TryGetUserPropertyAsString(mo, attributeName, out value))
            return true;

        var reportString = "";
        if (mo.GetReportProperty(attributeName, ref reportString) && !string.IsNullOrWhiteSpace(reportString))
        {
            value = reportString;
            return true;
        }

        var reportInt = 0;
        if (mo.GetReportProperty(attributeName, ref reportInt))
        {
            value = reportInt.ToString(CultureInfo.InvariantCulture);
            return true;
        }

        var reportDouble = 0.0;
        if (mo.GetReportProperty(attributeName, ref reportDouble))
        {
            value = reportDouble.ToString("G", CultureInfo.InvariantCulture);
            return true;
        }

        if (mo is TSM.Part part)
        {
            switch (key)
            {
                case "NAME": value = part.Name ?? ""; return !string.IsNullOrWhiteSpace(value);
                case "CLASS": value = part.Class ?? ""; return !string.IsNullOrWhiteSpace(value);
                case "PROFILE": value = part.Profile?.ProfileString ?? ""; return !string.IsNullOrWhiteSpace(value);
                case "MATERIAL": value = part.Material?.MaterialString ?? ""; return !string.IsNullOrWhiteSpace(value);
                case "FINISH": value = part.Finish ?? ""; return !string.IsNullOrWhiteSpace(value);
            }
        }

        return false;
    }

    private static IReadOnlyList<string> BuildAttributeCandidateList(IReadOnlyList<string>? provided)
    {
        var set = new HashSet<string>(DefaultAttributeCandidates, StringComparer.OrdinalIgnoreCase);
        if (provided != null)
        {
            foreach (var candidate in provided)
                if (!string.IsNullOrWhiteSpace(candidate))
                    set.Add(candidate.Trim());
        }
        return set.ToList();
    }

    private static bool ValueMatches(string candidate, string expected, bool exactMatch)
    {
        if (string.IsNullOrWhiteSpace(expected)) return false;
        if (exactMatch) return string.Equals(candidate, expected, StringComparison.OrdinalIgnoreCase);
        return candidate.IndexOf(expected, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static bool HasLineData(ModelObjectInfo beam) =>
        beam.StartX.HasValue && beam.StartY.HasValue && beam.StartZ.HasValue &&
        beam.EndX.HasValue && beam.EndY.HasValue && beam.EndZ.HasValue;

    private static void AddConnectionSignature(
        ModelObjectInfo beam,
        IReadOnlyList<ModelObjectInfo> all,
        double toleranceMm,
        bool useStartPoint,
        IDictionary<string, int> signatures)
    {
        var x = useStartPoint ? beam.StartX : beam.EndX;
        var y = useStartPoint ? beam.StartY : beam.EndY;
        var z = useStartPoint ? beam.StartZ : beam.EndZ;
        if (!x.HasValue || !y.HasValue || !z.HasValue) return;

        var neighbors = new List<string>();
        foreach (var obj in all)
        {
            if (string.Equals(obj.Guid, beam.Guid, StringComparison.OrdinalIgnoreCase)) continue;
            if (!IsNearPoint(obj, x.Value, y.Value, z.Value, toleranceMm)) continue;
            neighbors.Add(BuildNeighborLabel(obj));
        }

        if (neighbors.Count == 0) return;
        var signature = string.Join(" + ", neighbors
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(v => v, StringComparer.OrdinalIgnoreCase));

        signatures[signature] = signatures.TryGetValue(signature, out var cur) ? cur + 1 : 1;
    }

    private static bool IsNearPoint(ModelObjectInfo obj, double x, double y, double z, double toleranceMm)
    {
        var minX = (obj.MinX ?? obj.CenterX ?? x) - toleranceMm;
        var minY = (obj.MinY ?? obj.CenterY ?? y) - toleranceMm;
        var minZ = (obj.MinZ ?? obj.CenterZ ?? z) - toleranceMm;
        var maxX = (obj.MaxX ?? obj.CenterX ?? x) + toleranceMm;
        var maxY = (obj.MaxY ?? obj.CenterY ?? y) + toleranceMm;
        var maxZ = (obj.MaxZ ?? obj.CenterZ ?? z) + toleranceMm;

        return x >= minX && x <= maxX &&
               y >= minY && y <= maxY &&
               z >= minZ && z <= maxZ;
    }

    private static string BuildNeighborLabel(ModelObjectInfo obj)
    {
        var profile = string.IsNullOrWhiteSpace(obj.Profile) ? "(none)" : obj.Profile;
        return (obj.Type ?? "") + ":" + profile;
    }

    /// <summary>
    /// The UDA values that cannot be written as their declared type ("abc" into an integer
    /// attribute), one message each; empty when all can. Checked BEFORE the first write.
    /// </summary>
    private static List<string> CheckUdaUpdateTypes(IEnumerable<KeyValuePair<string, string>> updates)
    {
        var problems = new List<string>();
        foreach (var kv in updates)
        {
            var key = (kv.Key ?? "").Trim();
            if (key.Length == 0) continue;
            if (!UdaValues.TryConvertForWrite(UdaKindOf(key), key, kv.Value, out _, out var error))
                problems.Add(error!);
        }
        return problems;
    }

    private static bool ApplyUdaUpdates(
        TSM.ModelObject mo,
        IReadOnlyDictionary<string, string> updates,
        out int changedFields)
    {
        changedFields = 0;
        foreach (var kv in updates)
        {
            var key = (kv.Key ?? "").Trim();
            if (string.IsNullOrWhiteSpace(key)) continue;

            // Written as the declared type: a string attribute keeps "123" a string (it used to
            // become an integer, which the string getter then reads as ""). Callers check the
            // types first; a mismatch here is skipped, never written as another type.
            if (!UdaValues.TryConvertForWrite(UdaKindOf(key), key, kv.Value, out var typed, out _))
                continue;
            bool ok;
            switch (typed)
            {
                case int intVal: ok = mo.SetUserProperty(key, intVal); break;
                case double doubleVal: ok = mo.SetUserProperty(key, doubleVal); break;
                default: ok = mo.SetUserProperty(key, (string)typed); break;
            }

            if (ok) changedFields++;
        }

        if (changedFields <= 0) return false;
        try
        {
            mo.Modify();
        }
        catch
        {
            // TODO(windows): verify whether Modify() is required for all object types.
        }

        return true;
    }
}
