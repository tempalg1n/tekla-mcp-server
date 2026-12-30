using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TeklaMcp.Core;
using TeklaMcp.Core.Models;
using TS = Tekla.Structures;
using TSM = Tekla.Structures.Model;

namespace TeklaMcp.Tekla;

/// <summary>Live-Tekla implementation of component inspection/modify, reference inventory, ID resolver and base points (issue #25 §1/§3/§4).</summary>
public sealed partial class TeklaModelService
{
    public ComponentInspectResult InspectComponent(
        string guid, IReadOnlyList<string>? attributeNames, int childOffset, int childLimit)
    {
        var result = new ComponentInspectResult { Guid = guid ?? "", Backend = BackendName };
        var model = GetConnectedModel();
        RequireOpenModel();

        return InGlobalWorkPlane(model, () =>
        {
            if (!(TrySelectObjectByGuid(model, guid ?? "") is TSM.BaseComponent bc))
            {
                result.Message = "Component/Connection/Detail not found: " + guid;
                return result;
            }
            result.Found = true;
            result.Id = bc.Identifier.ID;
            result.Guid = ModelGuid(bc);
            result.Type = bc.GetType().Name;
            result.Name = bc.Name ?? "";
            result.Number = bc.Number;

            if (bc is TSM.Connection conn)
            {
                try { if (conn.GetPrimaryObject() is TSM.ModelObject p) result.PrimaryGuid = ModelGuid(p); } catch { }
                try
                {
                    var secs = conn.GetSecondaryObjects();
                    if (secs != null)
                        foreach (var s in secs.Cast<object>().OfType<TSM.ModelObject>())
                            result.SecondaryGuids.Add(ModelGuid(s));
                }
                catch { }
            }
            else if (bc is TSM.Detail det)
            {
                try { if (det.GetPrimaryObject() is TSM.ModelObject p) result.PrimaryGuid = ModelGuid(p); } catch { }
            }

            if (attributeNames != null)
            {
                foreach (var rawName in attributeNames.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    var key = (rawName ?? "").Trim();
                    if (key.Length == 0) continue;
                    string sVal = "";
                    int iVal = 0;
                    double dVal = 0;
                    if (bc.GetAttribute(key, ref sVal) && !string.IsNullOrEmpty(sVal))
                        result.Attributes[key] = sVal;
                    else if (bc.GetAttribute(key, ref iVal))
                        result.Attributes[key] = iVal.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    else if (bc.GetAttribute(key, ref dVal))
                        result.Attributes[key] = dVal.ToString(System.Globalization.CultureInfo.InvariantCulture);
                }
            }

            try
            {
                var children = bc.GetChildren();
                var skip = Math.Max(0, childOffset);
                var cap = Math.Max(0, Math.Min(childLimit, 500));
                var idx = 0;
                while (children.MoveNext())
                {
                    if (!(children.Current is TSM.ModelObject child)) continue;
                    result.ChildrenTotal++;
                    if (idx >= skip && result.Children.Count < cap)
                    {
                        var mapped = MapBasic(child);
                        if (mapped != null) result.Children.Add(mapped);
                    }
                    else if (idx >= skip + cap) result.Truncated = true;
                    idx++;
                }
            }
            catch (Exception ex)
            {
                result.Message = AppendMessage(result.Message, "Children: " + ErrorText.Flatten(ex));
            }
            return result;
        });
    }

    public ComponentModifyResult ModifyComponent(
        string guid, string? attributesFile, IReadOnlyList<ComponentAttributeSpec>? attributes, bool apply)
    {
        var result = new ComponentModifyResult { Guid = guid ?? "", Applied = apply, Backend = BackendName };
        var progress = new WriteProgress();
        try
        {
            var model = GetConnectedModel();
            RequireOpenModel();
            return InGlobalWorkPlane(model, () =>
            {
                if (!(TrySelectObjectByGuid(model, guid ?? "") is TSM.BaseComponent bc))
                {
                    result.Errors.Add("Component/Connection/Detail not found: " + guid);
                    result.Outcome = apply ? WriteOutcome.NotWritten : WriteOutcome.Planned;
                    return result;
                }
                result.Guid = ModelGuid(bc);
                result.Name = bc.Name ?? "";
                result.Number = bc.Number;
                result.ChildCountBefore = CountChildren(bc);

                if (!apply)
                {
                    result.Outcome = WriteOutcome.Planned;
                    result.Message = $"Preview: would update component '{result.Name}' (#{result.Number}).";
                    return result;
                }

                if (!string.IsNullOrWhiteSpace(attributesFile))
                {
                    if (!bc.LoadAttributesFromFile(attributesFile!.Trim()))
                        throw new InvalidOperationException("Attributes file could not be loaded: " + attributesFile);
                    result.AttributesApplied.Add("attributesFile:" + attributesFile!.Trim());
                }
                foreach (var attr in attributes ?? new List<ComponentAttributeSpec>())
                {
                    SetComponentAttribute(bc, attr);
                    result.AttributesApplied.Add(attr.Name.Trim());
                }

                progress.BeginWrite();
                if (!bc.Modify())
                    throw new InvalidOperationException("Tekla rejected BaseComponent.Modify().");
                bc.SetUserProperty("MCP_ORIGIN", OperationTracker.FormatOrigin("mcp:modify_component"));
                ModelWriteGuard.CommitChecked(() => model.CommitChanges(), progress, result.Operation);

                var fresh = model.SelectModelObject(bc.Identifier) as TSM.BaseComponent ?? bc;
                result.ChildCountAfter = CountChildren(fresh);
                result.Outcome = WriteOutcome.Committed;
                if (result.ChildCountAfter == 0)
                    result.Warnings.Add("Component has 0 children after modify; plugin execution is not directly observable via Open API.");
                return result;
            }, onRestoreFailed: msg => result.Message = AppendMessage(result.Message, msg));
        }
        catch (Exception ex)
        {
            progress.Fail(ex);
            result.Errors.Add(ErrorText.Flatten(ex));
            result.Outcome = progress.Outcome(apply, result.Outcome == WriteOutcome.Committed ? 1 : 0, result.Errors.Count);
            return result;
        }
    }

    private static int CountChildren(TSM.BaseComponent bc)
    {
        var count = 0;
        try
        {
            var en = bc.GetChildren();
            while (en.MoveNext()) count++;
        }
        catch { }
        return count;
    }

    public ReferenceModelInventoryResult ListReferenceModels(int limit)
    {
        var result = new ReferenceModelInventoryResult { Backend = BackendName };
        var model = GetConnectedModel();
        RequireOpenModel();
        var cap = Math.Max(1, Math.Min(limit, 500));

        return InGlobalWorkPlane(model, () =>
        {
            var en = model.GetModelObjectSelector().GetAllObjectsWithType(TSM.ModelObject.ModelObjectEnum.REFERENCE_MODEL);
            while (en.MoveNext())
            {
                if (!(en.Current is TSM.ReferenceModel rm)) continue;
                result.TotalCount++;
                if (result.Models.Count >= cap) { result.Truncated = true; continue; }

                var rmTitle = rm.GetType().GetProperty("Title")?.GetValue(rm, null) as string
                    ?? (string.IsNullOrWhiteSpace(rm.Filename) ? "" : Path.GetFileNameWithoutExtension(rm.Filename));
                var rmActive = rm.GetType().GetProperty("ActiveFilePath")?.GetValue(rm, null) as string ?? "";
                var rmBp = rm.GetType().GetProperty("BasePointGuid")?.GetValue(rm, null) is Guid bpGuid && bpGuid != Guid.Empty
                    ? bpGuid.ToString()
                    : "";
                var item = new ReferenceModelInventoryItem
                {
                    Id = rm.Identifier.ID,
                    Guid = ModelGuid(rm),
                    Title = rmTitle,
                    Filename = rm.Filename ?? "",
                    ActiveFilePath = rmActive,
                    Visibility = rm.Visibility == TSM.ReferenceModel.VisibilityEnum.VISIBLE,
                    Position = rm.Position != null ? ToPoint3D(rm.Position) : null,
                    Scale = rm.Scale,
                    Rotation = rm.GetType().GetProperty("Rotation")?.GetValue(rm, null) as double? ?? 0.0,
                    BasePointGuid = rmBp,
                };
                try { item.SourceFileExists = !string.IsNullOrWhiteSpace(item.Filename) && File.Exists(item.Filename); } catch { }
                try { item.ActiveFileExists = !string.IsNullOrWhiteSpace(item.ActiveFilePath) && File.Exists(item.ActiveFilePath); } catch { }
                try
                {
                    var revs = rm.GetRevisions();
                    if (revs != null)
                        foreach (var rev in revs)
                            item.Revisions.Add(new ReferenceModelRevisionInfo
                            {
                                Id = rev.Id,
                                FileName = rev.FileName ?? "",
                                Hash = rev.Hash ?? "",
                                Time = rev.Time.ToString("O"),
                                IsCurrentRevision = rev.IsCurrentRevision,
                            });
                }
                catch { }
                result.Models.Add(item);
            }
            return result;
        });
    }

    public IdResolutionResult ResolveIds(IReadOnlyList<int> ids)
    {
        var result = new IdResolutionResult { Backend = BackendName };
        var model = GetConnectedModel();
        RequireOpenModel();
        var distinct = (ids ?? new List<int>()).Distinct().Take(200).ToList();
        result.RequestedCount = distinct.Count;

        foreach (var id in distinct)
        {
            var item = new ResolvedIdItem { Id = id };
            try
            {
                var mo = model.SelectModelObject(new TS.Identifier(id));
                if (mo != null)
                {
                    item.Found = true;
                    item.Guid = ModelGuid(mo);
                    item.Type = mo.GetType().Name;
                    item.Name = mo is TSM.Part p ? (p.Name ?? "") : (mo is TSM.BaseComponent bc ? (bc.Name ?? "") : "");
                    result.ResolvedCount++;
                }
            }
            catch { }
            result.Items.Add(item);
        }
        return result;
    }

    public BasePointListResult ListBasePoints()
    {
        var result = new BasePointListResult { Backend = BackendName };
        var model = GetConnectedModel();
        RequireOpenModel();
        var bps = TSM.ProjectInfo.GetBasePoints();
        if (bps != null)
        {
            foreach (var bp in bps)
            {
                var guidStr = bp.Guid.ToString();
                if (bp.IsProjectBasePoint) result.ProjectBasePointGuid = guidStr;
                if (bp.IsCurrentBasePoint) result.CurrentBasePointGuid = guidStr;
                result.BasePoints.Add(new BasePointInfo
                {
                    Id = bp.Id,
                    Guid = guidStr,
                    Name = bp.Name ?? "",
                    Description = bp.Description ?? "",
                    CoordinateSystem = bp.CoordinateSystem ?? "",
                    NorthSouth = bp.NorthSouth,
                    EastWest = bp.EastWest,
                    Elevation = bp.Elevation,
                    Latitude = bp.Latitude,
                    Longitude = bp.Longitude,
                    LocationInModelX = bp.LocationInModelX,
                    LocationInModelY = bp.LocationInModelY,
                    LocationInModelZ = bp.LocationInModelZ,
                    AngleToNorth = bp.AngleToNorth,
                    IsProjectBasePoint = bp.IsProjectBasePoint,
                    IsCurrentBasePoint = bp.IsCurrentBasePoint,
                    IsLocked = bp.GetType().GetProperty("IsLocked")?.GetValue(bp, null) as bool? ?? false,
                });
            }
        }
        return result;
    }
}
