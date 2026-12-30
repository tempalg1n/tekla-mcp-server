using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TeklaMcp.Core;
using TeklaMcp.Core.Models;
using TSC = Tekla.Structures.Catalogs;
using TSM = Tekla.Structures.Model;

namespace TeklaMcp.Tekla;

/// <summary>
/// Live half of <c>tekla_create_component</c> (backlog §5): a plugin / custom / system component
/// with an ordered <c>ComponentInput</c> — the primitive component development was missing next to
/// <c>CreateConnections</c>. A plugin's Run is not observable through the Open API, so every
/// created component is re-selected after the commit and its children are counted: zero children
/// is reported as a warning, never as success. Inputs are GLOBAL mm (global work plane).
/// Compiles 2021–2026. TODO(windows): run live with a real plugin (insert → children, attribute
/// types, whether Run happens inside Insert() or at CommitChanges()).
/// </summary>
public sealed partial class TeklaModelService
{
    private const int MaxChildTypes = 20;

    public WriteResult CreateComponents(IReadOnlyList<ComponentSpec> specs, bool apply)
    {
        var result = new WriteResult { Operation = "create_components", Applied = apply, Backend = BackendName };
        var progress = new WriteProgress();
        if (specs == null || specs.Count == 0)
        {
            result.Message = "No component specs provided.";
            return Stamp(result, progress);
        }

        try
        {
            var model = GetConnectedModel();
            // Freshly created input parts must be selectable (same race as CreateConnections).
            if (apply && !model.CommitChanges())
                throw new InvalidOperationException("Tekla returned false from Model.CommitChanges() before inserting components.");

            var created = new List<TSM.BaseComponent>();
            InGlobalWorkPlane(model, () =>
            {
                foreach (var spec in specs)
                {
                    result.PlannedCount++;
                    var insertingWithPositions = false;
                    try
                    {
                        var errors = ComponentSpecs.Validate(spec);
                        if (errors.Count > 0) throw new InvalidOperationException(string.Join(" ", errors));

                        var kind = ComponentSpecs.NormalizeKind(spec.Kind);
                        if (kind == "system" && IsCatalogDetail(ComponentNumber(spec)))
                            throw new InvalidOperationException(
                                "The catalog classifies #" + spec.Number + " as a detail. Use kind='detail' with inputs [object, point].");
                        if (kind == "detail")
                        {
                            var (primary, refPoint) = BuildDetailInputs(model, spec);
                            var detailNumber = ComponentNumber(spec);
                            var detailPreview = new ComponentInfo
                            {
                                Guid = "(preview)",
                                Type = "Detail",
                                Name = spec.Name ?? "",
                                Number = detailNumber,
                                PrimaryGuid = ModelGuid(primary),
                            };
                            if (result.ComponentPreview.Count < 20) result.ComponentPreview.Add(detailPreview);
                            if (!apply) continue;

                            // Base plate 1004 uses Detail on Tekla 2026 SP5 (issue #49 F9).
                            var detail = new TSM.Detail { Name = spec.Name ?? "", Number = detailNumber };
                            if (!detail.SetPrimaryObject(primary))
                                throw new InvalidOperationException("Tekla rejected the detail primary object.");
                            if (!detail.SetReferencePoint(refPoint))
                                throw new InvalidOperationException("Tekla rejected the detail reference point.");
                            if (!string.IsNullOrWhiteSpace(spec.AttributesFile) &&
                                !detail.LoadAttributesFromFile(spec.AttributesFile!.Trim()))
                                throw new InvalidOperationException("Attributes file could not be loaded: " + spec.AttributesFile);
                            foreach (var attribute in spec.Attributes ?? new List<ComponentAttributeSpec>())
                                SetComponentAttribute(detail, attribute);

                            progress.BeginWrite();
                            if (!detail.Insert())
                                throw new InvalidOperationException(
                                    "Tekla rejected the detail insert (" + DescribeComponentSpec(spec) + "). Check the detail " +
                                    "number/name, primary part type, reference point and attribute types.");
                            result.CreatedCount++;
                            result.CreatedIds.Add(detail.Identifier.ID);
                            detail.SetUserProperty("MCP_ORIGIN", "mcp:create_component");
                            created.Add(detail);
                            continue;
                        }

                        var input = BuildComponentInput(model, spec, out var objectGuids);
                        var preview = new ComponentInfo
                        {
                            Guid = "(preview)",
                            Type = "Component",
                            Name = spec.Name ?? "",
                            Number = ComponentNumber(spec),
                            PrimaryGuid = objectGuids.FirstOrDefault() ?? "",
                            SecondaryGuids = objectGuids.Skip(1).ToList(),
                        };
                        if (result.ComponentPreview.Count < 20) result.ComponentPreview.Add(preview);
                        if (!apply) continue;

                        var component = new TSM.Component(input) { Name = spec.Name ?? "", Number = ComponentNumber(spec) };
                        if (!string.IsNullOrWhiteSpace(spec.AttributesFile) &&
                            !component.LoadAttributesFromFile(spec.AttributesFile!.Trim()))
                            throw new InvalidOperationException("Attributes file could not be loaded: " + spec.AttributesFile);
                        foreach (var attribute in spec.Attributes ?? new List<ComponentAttributeSpec>())
                            SetComponentAttribute(component, attribute);

                        progress.BeginWrite();
                        // A refused Component.Insert() can leave a control point in the model (2026 SP5).
                        insertingWithPositions = spec.Inputs.Any(item => ComponentSpecs.NormalizeInputType(item.Type) != "object");
                        if (!component.Insert())
                        {
                            var systemHint = kind == "system"
                                ? " Note: kind=system uses Tekla's Component class — for system connections (e.g. 144) " +
                                  "use tekla_create_connection, and for system details (e.g. 1004 Base plate) use " +
                                  "kind='detail' with inputs [object, point]."
                                : "";
                            throw new InvalidOperationException(
                                "Tekla rejected the component insert (" + DescribeComponentSpec(spec) + "). Check the name, the " +
                                "input order the component expects and the attribute types." + systemHint);
                        }
                        insertingWithPositions = false;
                        result.CreatedCount++;
                        result.CreatedIds.Add(component.Identifier.ID);
                        component.SetUserProperty("MCP_ORIGIN", "mcp:create_component");
                        created.Add(component);
                    }
                    catch (Exception exItem)
                    {
                        var error = DescribeComponentSpec(spec) + ": " + ErrorText.Flatten(exItem);
                        if (insertingWithPositions)
                        {
                            progress.Fail(exItem);
                            error += " Inspect control points at the supplied positions before retrying the component insert.";
                        }
                        else progress.ItemFailed(exItem);
                        result.Errors.Add(error);
                    }
                }
                return true;
            }, onRestoreFailed: msg => result.Message = AppendMessage(result.Message, msg));

            if (apply)
            {
                ModelWriteGuard.CommitChecked(() => model.CommitChanges(), progress, result.Operation);
                ReadBackComponents(created, result);
            }
        }
        catch (Exception ex)
        {
            progress.Fail(ex);
            result.Message = AppendMessage(result.Message, ErrorText.Flatten(ex));
        }
        return Stamp(result, progress);
    }

    private static int ComponentNumber(ComponentSpec spec)
    {
        switch (ComponentSpecs.NormalizeKind(spec.Kind))
        {
            case "system": return spec.Number ?? 0;
            case "detail": return spec.Number is int n && n > 0 ? n : TSM.BaseComponent.CUSTOM_OBJECT_NUMBER;
            case "custom": return TSM.BaseComponent.CUSTOM_OBJECT_NUMBER;
            default: return TSM.BaseComponent.PLUGIN_OBJECT_NUMBER;
        }
    }

    private static string DescribeComponentSpec(ComponentSpec? spec)
    {
        if (spec == null) return "component";
        if (!string.IsNullOrWhiteSpace(spec.Name)) return spec.Name!.Trim();
        if (spec.Number.HasValue) return "#" + spec.Number.Value.ToString(CultureInfo.InvariantCulture);
        return ComponentSpecs.NormalizeKind(spec.Kind);
    }

    private static bool IsCatalogDetail(int number)
    {
        try
        {
            var item = new TSC.ComponentItem();
            return item.Select("", number) && item.Type == TSC.ComponentItem.ComponentTypeEnum.DETAIL;
        }
        catch (Exception ex) when (!ConnectionErrors.IsTeklaConnectionFailure(ex))
        {
            // An environment can supply a working component that its catalog cannot describe.
            return false;
        }
    }

    private static (TSM.ModelObject Primary, global::Tekla.Structures.Geometry3d.Point ReferencePoint) BuildDetailInputs(
        TSM.Model model, ComponentSpec spec)
    {
        TSM.ModelObject? primary = null;
        global::Tekla.Structures.Geometry3d.Point? refPoint = null;
        for (var i = 0; i < spec.Inputs.Count; i++)
        {
            var item = spec.Inputs[i];
            switch (ComponentSpecs.NormalizeInputType(item.Type))
            {
                case "object":
                    primary = TrySelectObjectByGuid(model, item.Guid ?? "");
                    if (primary is null) throw new InvalidOperationException($"inputs[{i}]: object not found: {item.Guid}");
                    break;
                case "point":
                    refPoint = ToPoint(item.Points[0]);
                    break;
            }
        }
        if (primary is null || refPoint is null)
            throw new InvalidOperationException("kind=detail requires one 'object' (primary part) and one 'point' (reference point).");
        return (primary, refPoint);
    }

    private static TSM.ComponentInput BuildComponentInput(TSM.Model model, ComponentSpec spec, out List<string> objectGuids)
    {
        objectGuids = new List<string>();
        var input = new TSM.ComponentInput();
        for (var i = 0; i < spec.Inputs.Count; i++)
        {
            var item = spec.Inputs[i];
            bool added;
            switch (ComponentSpecs.NormalizeInputType(item.Type))
            {
                case "object":
                    var mo = TrySelectObjectByGuid(model, item.Guid ?? "");
                    if (mo is null) throw new InvalidOperationException($"inputs[{i}]: object not found: {item.Guid}");
                    added = input.AddInputObject(mo);
                    objectGuids.Add(ModelGuid(mo));
                    break;
                case "object_group":
                    var group = new ArrayList();
                    foreach (var g in item.Guids ?? new List<string>())
                    {
                        if (string.IsNullOrWhiteSpace(g)) continue;
                        var member = TrySelectObjectByGuid(model, g);
                        if (member is null) throw new InvalidOperationException($"inputs[{i}]: object_group member not found: {g}");
                        group.Add(member);
                        objectGuids.Add(ModelGuid(member));
                    }
                    if (group.Count == 0) throw new InvalidOperationException($"inputs[{i}]: object_group resolved no objects.");
                    added = input.AddInputObjects(group);
                    break;
                case "point":
                    added = input.AddOneInputPosition(ToPoint(item.Points[0]));
                    break;
                case "two_points":
                    added = input.AddTwoInputPositions(ToPoint(item.Points[0]), ToPoint(item.Points[1]));
                    break;
                default: // polygon
                    var polygon = new TSM.Polygon();
                    foreach (var point in item.Points) polygon.Points.Add(ToPoint(point));
                    added = input.AddInputPolygon(polygon);
                    break;
            }
            if (!added) throw new InvalidOperationException($"inputs[{i}]: Tekla refused the {item.Type} input.");
        }
        return input;
    }

    private static void SetComponentAttribute(TSM.BaseComponent component, ComponentAttributeSpec attribute)
    {
        var name = attribute.Name.Trim();
        switch ((attribute.Type ?? "string").Trim().ToLowerInvariant())
        {
            case "int":
                component.SetAttribute(name, int.Parse(attribute.Value, NumberStyles.Integer, CultureInfo.InvariantCulture));
                break;
            case "double":
                component.SetAttribute(name, double.Parse(attribute.Value, NumberStyles.Float, CultureInfo.InvariantCulture));
                break;
            default:
                component.SetAttribute(name, attribute.Value ?? "");
                break;
        }
    }

    /// <summary>Replaces the previews with what the database holds, children included.</summary>
    private static void ReadBackComponents(List<TSM.BaseComponent> created, WriteResult result)
    {
        result.ComponentPreview.Clear();
        foreach (var component in created)
        {
            ComponentInfo info;
            try
            {
                TSM.BaseComponent fresh = component is TSM.Detail
                    ? (TSM.BaseComponent)new TSM.Detail { Identifier = component.Identifier }
                    : new TSM.Component { Identifier = component.Identifier };
                var source = fresh.Select() ? fresh : component;
                info = MapComponent(source, includeChildren: true);
                var guid = info.Guid;
                if (!string.IsNullOrWhiteSpace(guid)) result.CreatedGuids.Add(guid);

                if (!info.ChildCount.HasValue)
                    result.Errors.Add($"Component id {info.Id}: children could not be read after insert.");
                else if (info.ChildCount == 0)
                    result.Errors.Add(
                        $"Component {info.Name} (#{info.Number}, id {info.Id}) was inserted but created no objects — its Run " +
                        "probably failed (wrong input order/types, missing attribute). Check Tekla's session log, " +
                        "then fix or delete the component.");
            }
            catch (Exception ex)
            {
                info = new ComponentInfo { Id = component.Identifier.ID, Type = component.GetType().Name, Name = component.Name ?? "" };
                result.Errors.Add($"Component id {info.Id}: read-back failed: {ErrorText.Flatten(ex)}");
            }
            if (result.ComponentPreview.Count < 20) result.ComponentPreview.Add(info);
        }
    }

}
