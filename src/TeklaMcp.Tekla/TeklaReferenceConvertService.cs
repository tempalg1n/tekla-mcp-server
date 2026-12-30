using System;
using System.Collections.Generic;
using System.Linq;
using TeklaMcp.Core;
using TeklaMcp.Core.Ifc;
using TeklaMcp.Core.Models;
using TS = Tekla.Structures;
using TSM = Tekla.Structures.Model;
using TSMUI = Tekla.Structures.Model.UI;

namespace TeklaMcp.Tekla;

/// <summary>Live-Tekla implementation of <c>tekla_convert_reference_objects</c> (issue #54).</summary>
public sealed partial class TeklaModelService
{
    public ReferenceConvertResult ConvertReferenceObjects(ReferenceConvertRequest request, bool apply)
    {
        request = request ?? new ReferenceConvertRequest();
        var result = new ReferenceConvertResult { Applied = apply, Backend = BackendName };
        if (request.MappingRules == null || request.MappingRules.Count == 0)
        {
            result.Errors.Add("At least one mapping rule is required.");
            result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
            return result;
        }

        var model = GetConnectedModel();
        RequireOpenModel();
        var modelPath = model.GetInfo()?.ModelPath ?? "";
        var cap = Math.Max(1, Math.Min(request.Limit, 200));

        var refs = new List<TSM.ReferenceModelObject>();
        var seen = new HashSet<int>();
        InGlobalWorkPlane(model, () =>
        {
            if (request.ExternalGuids != null && request.ExternalGuids.Count > 0)
            {
                foreach (var ext in request.ExternalGuids.Distinct(StringComparer.OrdinalIgnoreCase).Take(cap))
                {
                    var found = FindByExternalGuid(model, ext, out _);
                    if (found != null && seen.Add(found.Identifier.ID)) refs.Add(found);
                }
            }
            else if (request.Ids != null && request.Ids.Count > 0)
            {
                foreach (var id in request.Ids.Distinct().Take(cap))
                    if (model.SelectModelObject(new TS.Identifier(id)) is TSM.ReferenceModelObject r && seen.Add(r.Identifier.ID))
                        refs.Add(r);
            }
            else if (request.UseSelection)
            {
                var en = new TSMUI.ModelObjectSelector().GetSelectedObjects();
                while (refs.Count < cap && en.MoveNext())
                    if (en.Current is TSM.ReferenceModelObject r && seen.Add(r.Identifier.ID))
                        refs.Add(r);
            }
            else
            {
                var en = model.GetModelObjectSelector().GetAllObjectsWithType(TSM.ModelObject.ModelObjectEnum.REFERENCE_MODEL_OBJECT);
                while (refs.Count < cap && en.MoveNext())
                    if (en.Current is TSM.ReferenceModelObject r && seen.Add(r.Identifier.ID))
                        refs.Add(r);
            }
            return 0;
        });

        var specsToCreate = new List<PartSpec>();
        var itemIndexForSpec = new List<int>();

        foreach (var r in refs)
        {
            result.ScannedCount++;
            var geom = InGlobalWorkPlane(model, () => MapReferenceGeometry(r, 100, 10000, modelPath));
            if (!string.IsNullOrWhiteSpace(request.ReferenceModelTitle) &&
                geom.ReferenceModelTitle.IndexOf(request.ReferenceModelTitle!.Trim(), StringComparison.OrdinalIgnoreCase) < 0)
                continue;
            if (!string.IsNullOrWhiteSpace(request.NameContains) &&
                geom.Name.IndexOf(request.NameContains!.Trim(), StringComparison.OrdinalIgnoreCase) < 0)
                continue;

            var rule = ReferenceConverter.MatchRule(geom, request.MappingRules);
            if (rule == null)
            {
                result.SkippedCount++;
                result.Items.Add(new ReferenceConvertItem
                {
                    SourceId = geom.Id,
                    ExternalGuid = geom.ExternalGuid,
                    SourceEntity = geom.Entity,
                    SourceName = geom.Name,
                    SkippedReason = "No mapping rule matched.",
                });
                continue;
            }

            result.MatchedCount++;
            if (ReferenceConverter.TryBuildSpec(geom, rule, out var spec, out var item) && spec != null)
            {
                itemIndexForSpec.Add(result.Items.Count);
                specsToCreate.Add(spec);
            }
            else
            {
                result.SkippedCount++;
            }
            result.Items.Add(item);
        }

        if (!apply || specsToCreate.Count == 0)
        {
            result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
            result.Message = $"Preview: {specsToCreate.Count} of {result.MatchedCount} matched reference object(s) ready to convert.";
            return result;
        }

        var write = CreateParts(specsToCreate, apply: true);
        result.CreatedCount = write.CreatedCount;
        result.Errors.AddRange(write.Errors);
        for (var i = 0; i < Math.Min(itemIndexForSpec.Count, write.CreatedGuids.Count); i++)
            result.Items[itemIndexForSpec[i]].CreatedGuid = write.CreatedGuids[i];
        result.Outcome = write.Outcome;
        result.Message = $"Converted {result.CreatedCount} of {specsToCreate.Count} reference object(s).";
        return result;
    }
}
