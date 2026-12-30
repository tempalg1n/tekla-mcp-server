using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;

namespace TeklaMcp.Core.Organizer;

/// <summary>
/// Read-only parser for exported Tekla Organizer <c>.propertytemplate</c> and <c>.category</c>
/// XML files (issue #24 Stage 1). Clearly distinguishes absent explicit membership from an empty
/// live category, and flags unsupported formula/non-report definitions instead of faking zeros.
/// </summary>
public static class OrganizerXmlParser
{
    public static OrganizerTemplateInfo ParsePropertyTemplate(string xml, string path = "")
    {
        var info = new OrganizerTemplateInfo { Path = path ?? "" };
        var doc = XDocument.Parse(xml);
        var root = doc.Root ?? throw new InvalidOperationException("Empty property template XML.");
        info.Name = ElementValue(root, "Name");

        var columnsEl = root.Elements().FirstOrDefault(e => e.Name.LocalName == "ColumnsArray");
        if (columnsEl == null)
        {
            info.Warnings.Add("No <ColumnsArray> element found in property template.");
            return info;
        }

        foreach (var colEl in columnsEl.Elements().Where(e => e.Name.LocalName == "ObjectBrowseColumn"))
        {
            var col = new OrganizerTemplateColumn
            {
                GroupBy = string.Equals(ElementValue(colEl, "GroupBy"), "true", StringComparison.OrdinalIgnoreCase),
                GroupByIndex = int.TryParse(ElementValue(colEl, "GroupByIndex"), out var gbi) ? gbi : -1,
            };

            var defs = colEl.Elements().FirstOrDefault(e => e.Name.LocalName == "PropertyDefinitionsList");
            if (defs != null)
            {
                foreach (var def in defs.Elements().Where(e => e.Name.LocalName == "ModelObjectPropertyDefinition"))
                {
                    var name = ElementValue(def, "Name");
                    var pres = ElementValue(def, "PresentationName");
                    if (col.Name.Length == 0) col.Name = pres.Length > 0 ? pres : name;
                    if (name.Length > 0) col.PropertyNames.Add(name);
                    if (col.PropertyType.Length == 0) col.PropertyType = ElementValue(def, "PropertyType");
                    if (col.ValueType.Length == 0) col.ValueType = ElementValue(def, "ValueType");
                    if (col.UnitType.Length == 0) col.UnitType = ElementValue(def, "UnitType");
                }
            }
            if (col.Name.Length == 0) col.Name = col.PropertyNames.FirstOrDefault() ?? "(unnamed)";

            var formula = ElementValue(colEl, "Formula");
            if (formula.Length > 0)
            {
                col.Supported = false;
                col.UnsupportedReason = "Formula columns are not evaluated by the read-only template reader.";
            }
            else if (col.PropertyNames.Count == 0)
            {
                col.Supported = false;
                col.UnsupportedReason = "No property definitions listed.";
            }
            else if (!string.IsNullOrEmpty(col.PropertyType) &&
                     col.PropertyType.IndexOf("ReportProperty", StringComparison.OrdinalIgnoreCase) < 0 &&
                     col.PropertyType.IndexOf("UserProperty", StringComparison.OrdinalIgnoreCase) < 0 &&
                     col.PropertyType.IndexOf("Custom", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                col.Supported = false;
                col.UnsupportedReason = "Unsupported PropertyType: " + col.PropertyType;
            }
            info.Columns.Add(col);
        }

        return info;
    }

    public static OrganizerCategoryTreeResult ParseCategoryXml(string xml, string path = "")
    {
        var result = new OrganizerCategoryTreeResult { Path = path ?? "" };
        var doc = XDocument.Parse(xml);
        var root = doc.Root ?? throw new InvalidOperationException("Empty category XML.");

        IEnumerable<XElement> nodes = root.Name.LocalName == "CategoryNodeSerialize"
            ? new[] { root }
            : root.Elements().Where(e => e.Name.LocalName == "CategoryNodeSerialize");

        foreach (var el in nodes)
            result.Roots.Add(ParseCategoryNode(el, result));

        if (result.TotalExplicitGuids == 0)
            result.Warnings.Add("No explicit object GUID membership was included in this .category export (do not treat as an empty live category).");
        return result;
    }

    private static OrganizerCategoryNode ParseCategoryNode(XElement el, OrganizerCategoryTreeResult agg)
    {
        agg.TotalCategories++;
        var node = new OrganizerCategoryNode
        {
            Name = ElementValue(el, "Name"),
            Identifier = ElementValue(el, "Identifier"),
            CategoryType = ElementValue(el, "CategoryType"),
            TemplateName = ElementValue(el, "ObjectBrowseTableName"),
            HasOnlyAssemblies = string.Equals(ElementValue(el, "HasOnlyAssemblies"), "true", StringComparison.OrdinalIgnoreCase),
        };

        var ruleEl = el.Elements().FirstOrDefault(e => e.Name.LocalName == "Rule");
        node.HasRules = ruleEl != null && ruleEl.Descendants().Any(d =>
            d.Name.LocalName.IndexOf("Filter", StringComparison.OrdinalIgnoreCase) >= 0 ||
            d.Name.LocalName == "ObjectAutomationVariant" ||
            d.Name.LocalName == "ModelScope");

        var guids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var guidEl in el.Descendants().Where(d =>
                     d.Name.LocalName == "ObjectGuid" ||
                     d.Name.LocalName == "Guid" ||
                     d.Name.LocalName == "string"))
        {
            if (guidEl.Parent != null &&
                guidEl.Parent.Name.LocalName != "ObjectGuids" &&
                guidEl.Parent.Name.LocalName != "IncludedObjects" &&
                guidEl.Parent.Name.LocalName != "ManuallyIncludedObjects" &&
                guidEl.Parent.Name.LocalName != "Objects" &&
                guidEl.Name.LocalName == "string")
                continue;
            var text = (guidEl.Value ?? "").Trim();
            if (Guid.TryParse(text, out var parsed) && parsed != Guid.Empty)
                guids.Add(parsed.ToString());
        }
        if (guids.Count > 0)
        {
            node.HasExplicitMembership = true;
            node.ExplicitGuids = guids.OrderBy(g => g, StringComparer.Ordinal).ToList();
            agg.TotalExplicitGuids += node.ExplicitGuids.Count;
        }

        var childrenEl = el.Elements().FirstOrDefault(e => e.Name.LocalName == "Children");
        if (childrenEl != null)
            foreach (var childEl in childrenEl.Elements().Where(e => e.Name.LocalName == "CategoryNodeSerialize"))
                node.Children.Add(ParseCategoryNode(childEl, agg));

        return node;
    }

    public static OrganizerCategoryNode? FindCategoryByName(OrganizerCategoryTreeResult tree, string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        foreach (var root in tree.Roots)
        {
            var found = FindNode(root, name!.Trim());
            if (found != null) return found;
        }
        return null;
    }

    private static OrganizerCategoryNode? FindNode(OrganizerCategoryNode node, string name)
    {
        if (string.Equals(node.Name, name, StringComparison.OrdinalIgnoreCase)) return node;
        foreach (var child in node.Children)
        {
            var found = FindNode(child, name);
            if (found != null) return found;
        }
        return null;
    }

    private static string ElementValue(XElement parent, string localName) =>
        (parent.Elements().FirstOrDefault(e => e.Name.LocalName == localName)?.Value ?? "").Trim();
}
