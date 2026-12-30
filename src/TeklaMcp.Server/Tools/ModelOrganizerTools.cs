using System.ComponentModel;
using ModelContextProtocol.Server;
using TeklaMcp.Core;
using TeklaMcp.Core.Organizer;

namespace TeklaMcp.Server.Tools;

/// <summary>Read-only Organizer XML template/category interoperability (issue #24 Stage 1).</summary>
[McpServerToolType]
[Toolset(ToolExposure.Analytics)]
public static class ModelOrganizerTools
{
    [McpServerTool(Name = "tekla_read_organizer_template", ReadOnly = true, OpenWorld = false)]
    [Description("Parse an exported Tekla Object Browser .propertytemplate XML file (under " +
                 "TEKLA_MCP_FILE_ROOT, the model's ProjectOrganizerData folder, or Tekla environments). " +
                 "Returns columns, units, grouping, and flags unsupported formulas (issue #24).")]
    public static OrganizerTemplateInfo ReadOrganizerTemplate(
        ITeklaModelService model,
        [Description("Absolute path to a .propertytemplate or .xml file.")] string path)
        => model.ReadOrganizerTemplate(path);

    [McpServerTool(Name = "tekla_read_organizer_category", ReadOnly = true, OpenWorld = false)]
    [Description("Parse an exported Tekla Organizer .category XML file. Reports hierarchy, rules " +
                 "presence, and explicit object GUID membership — never treats missing membership " +
                 "as an empty live category (issue #24).")]
    public static OrganizerCategoryTreeResult ReadOrganizerCategory(
        ITeklaModelService model,
        [Description("Absolute path to a .category or .xml file.")] string path)
        => model.ReadOrganizerCategory(path);

    [McpServerTool(Name = "tekla_analyze_organizer_scope", ReadOnly = true, OpenWorld = false)]
    [Description("Evaluate an exported .propertytemplate XML against live Model API data for an " +
                 "explicit GUID set, a .category export's explicit GUIDs, or current UI selection. " +
                 "Stamps source='model-api-via-template', freshness='live-model-read', and " +
                 "modelFingerprint (issue #24). Never modifies or synchronizes Organizer.")]
    public static OrganizerAnalysisResult AnalyzeOrganizerScope(
        ITeklaModelService model,
        [Description("Absolute path to a .propertytemplate XML file.")] string templatePath,
        [Description("Optional .category XML path for explicit GUID membership.")] string? categoryPath = null,
        [Description("Optional category node name inside categoryPath.")] string? categoryName = null,
        [Description("Optional explicit object GUIDs (comma/semicolon separated).")] string? guids = null,
        [Description("Analyze currently selected objects. Default false.")] bool useSelection = false,
        [Description("Maximum objects to evaluate (max 5000). Default 500.")] int limit = 500)
        => model.AnalyzeOrganizerScope(new OrganizerAnalysisRequest
        {
            TemplatePath = templatePath,
            CategoryPath = categoryPath,
            CategoryName = categoryName,
            Guids = ToolHelpers.ParseList(guids),
            UseSelection = useSelection,
            Limit = limit < 1 ? 1 : (limit > 5000 ? 5000 : limit),
        });
}
