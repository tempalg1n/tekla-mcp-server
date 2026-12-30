using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.ComponentModel;
using ModelContextProtocol.Server;
using TeklaMcp.Core;
using TeklaMcp.Core.Models;

namespace TeklaMcp.Server.Tools;

/// <summary>
/// High-level "what am I connected to / what's in the model" tools.
///
/// Each tool method receives <see cref="ITeklaModelService"/> as its first parameter;
/// the MCP SDK injects it from DI, so it is NOT exposed to the LLM as a tool argument.
/// Return values are serialized to JSON automatically.
/// </summary>
[McpServerToolType]
[Toolset(ToolExposure.Core)]
public static class ModelInfoTools
{
    [McpServerTool(Name = "tekla_get_connection_info", ReadOnly = true, OpenWorld = false)]
    [Description("Check whether a Tekla Structures model is open and reachable. Returns " +
                 "model name, path, the active backend (Mock or Tekla) and a status message, plus which " +
                 "server answered: server version/runtime/PID/start time, the Tekla version it was built " +
                 "for, where the Tekla assemblies load from, and the running Tekla processes. A server " +
                 "that started BEFORE the Tekla process it should talk to, or a build for another Tekla " +
                 "year, explains most connection failures. A non-empty assemblyLoadProblems is the cause " +
                 "whatever the message says: the Tekla installation's files could not be loaded, and " +
                 "restarting Tekla does not help. connected=true with modelOpen=false means Tekla runs " +
                 "with no model open: model tools refuse until one is, rather than reporting an empty " +
                 "model. Call this first to verify connectivity.")]
    public static ConnectionInfo GetConnectionInfo(ITeklaModelService model)
    {
        var info = model.GetConnectionInfo();
        AddServerIdentity(info);
        return info;
    }

    private static readonly Lazy<(int Pid, string StartedAt)> ServerProcess = new(() =>
    {
        try
        {
            using var p = Process.GetCurrentProcess();
            return (p.Id, p.StartTime.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture));
        }
        catch
        {
            return (0, "");
        }
    });

    private static void AddServerIdentity(ConnectionInfo info)
    {
        // The operator's switches explain a missing tool or a refused write: not garnish, set first.
        info.ApiConnected = info.Connected;
        info.ModelReady = info.Connected && info.ModelOpen;
        info.SessionLabel = OperationTracker.SessionLabel;
        info.ActiveOperations = OperationTracker.Snapshot()
            .Where(o => !string.Equals(o.ToolName, "tekla_get_connection_info", StringComparison.OrdinalIgnoreCase))
            .ToList();
        info.ServerReadOnly = ServerMode.ReadOnly;
        info.ServerToolsets = (ServerMode.Toolsets ?? ToolExposure.AllToolsets).ToList();
        info.ServerCompact = ServerMode.Compact;
        try
        {
            var asm = typeof(ModelInfoTools).Assembly;
            info.ServerVersion =
                asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? asm.GetName().Version?.ToString() ?? "";
            info.ServerRuntime = RuntimeInformation.FrameworkDescription;
            (info.ServerProcessId, info.ServerStartedAt) = ServerProcess.Value;
        }
        catch
        {
            // Identity is diagnostic garnish; never fail the connectivity probe over it.
        }
    }

    [McpServerTool(Name = "tekla_get_model_summary", ReadOnly = true, OpenWorld = false)]
    [Description("Return aggregated statistics for the whole model: total object count, " +
                 "total weight in kg, and counts grouped by type, class, profile and material. " +
                 "Use this for a high-level overview before drilling into individual objects. " +
                 "On very large models (100k+ objects) set includeWeights=false and/or maxObjects " +
                 "to keep the call fast; a capped result is marked truncated.")]
    public static ModelSummary GetModelSummary(
        ITeklaModelService model,
        [Description("Include per-object weight totals (one extra property read per part — the slow part on huge models). Default true.")]
        bool includeWeights = true,
        [Description("Stop after scanning this many objects; 0 = scan everything. A capped result has truncated=true.")]
        int maxObjects = 0)
        => model.GetModelSummary(includeWeights, maxObjects > 0 ? maxObjects : (int?)null);

    [McpServerTool(Name = "tekla_get_numbering_status", ReadOnly = true, Destructive = false,
        Idempotent = true, OpenWorld = false)]
    [Description("READ-ONLY numbering status: whether numbering of the whole model is up to date " +
                 "(Operation.IsNumberingUpToDateAll — every assembly, part and rebar) and, for up to " +
                 "200 parts/assemblies given by GUID, each one's own status plus its current " +
                 "PART_POS/ASSEMBLY_POS. Never numbers, saves or changes anything, so it needs no " +
                 "approval. Use it before trusting marks in an audit: visible marks without '?' do " +
                 "not prove numbering is current. Running the numbering is a separate, user-approved " +
                 "action in Tekla.")]
    public static NumberingStatus GetNumberingStatus(
        ITeklaModelService model,
        [Description("Optional part/assembly GUIDs to check individually (separated by ',', ';' or new lines; max 200).")]
        string? guids = null)
        => model.GetNumberingStatus(ToolHelpers.ParseList(guids));

    [McpServerTool(Name = "tekla_get_project_info", ReadOnly = true, OpenWorld = false)]
    [Description("Read Tekla model project properties (Model.GetProjectInfo(): project number, name, " +
                 "builder, designer, description, location, dates, info1/info2, GUID) plus optional " +
                 "project UDAs. Handy for populating drawing title blocks without scripting.")]
    public static ProjectInfoDto GetProjectInfo(
        ITeklaModelService model,
        [Description("Optional project UDA names (comma/semicolon separated).")] string? udaNames = null)
        => model.GetProjectInfo(ToolHelpers.ParseList(udaNames));

    [McpServerTool(Name = "tekla_describe_tool", ReadOnly = true, OpenWorld = false)]
    [Description("Return full documentation, annotations, toolset, and parameter descriptions for one " +
                 "served tool. Useful when the server runs in compact mode (TEKLA_MCP_COMPACT=1).")]
    public static object DescribeTool(
        [Description("Exact tool name, e.g. 'tekla_create_beam'.")] string name)
        => ToolRegistration.Describe(name);

    [McpServerTool(Name = "tekla_list_instances", ReadOnly = true, OpenWorld = false)]
    [Description("List running Tekla Structures OS processes with PID, version, window title, " +
                 "published IPC channels (2021–2023), current target flag, and whether in-process " +
                 "switching is supported (issue #53).")]
    public static TeklaInstanceListResult ListInstances(ITeklaModelService model)
        => model.ListInstances();

    [McpServerTool(Name = "tekla_select_instance", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Switch this server's bound Tekla instance by PID or Model channel name (Tekla " +
                 "2021–2023 named-pipe builds; returns an honest refusal on Tekla 2024+ Trimble.Remoting). " +
                 "Optionally validates expectedModelPath after switching (issues #53, #20).")]
    public static SelectInstanceResult SelectInstance(
        ITeklaModelService model,
        [Description("Target Tekla process ID from tekla_list_instances.")] int? pid = null,
        [Description("Exact published Model channel name (optional alternative to pid).")] string? channel = null,
        [Description("Optional expected open model path to verify after switching.")] string? expectedModelPath = null)
    {
        ServerMode.ThrowIfReadOnly("tekla_select_instance");
        return model.SelectInstance(pid, channel, expectedModelPath);
    }

    [McpServerTool(Name = "tekla_list_base_points", ReadOnly = true, OpenWorld = false)]
    [Description("List all Tekla project base points (ProjectInfo.GetBasePoints()) with global/local " +
                 "coordinates, elevation, angle to north, and project/current flags (issue #25 §4).")]
    public static BasePointListResult ListBasePoints(ITeklaModelService model)
        => model.ListBasePoints();
}
