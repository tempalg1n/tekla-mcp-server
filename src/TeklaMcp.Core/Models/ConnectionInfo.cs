using System.Collections.Generic;

namespace TeklaMcp.Core.Models;

/// <summary>Result of probing the connection to a running Tekla Structures model.</summary>
public sealed class ConnectionInfo
{
    /// <summary>
    /// True when the Open API answered. Whether a model is open is <see cref="ModelOpen"/>: Tekla
    /// can run with no model, and then every model read would see an empty model.
    /// </summary>
    public bool Connected { get; set; }

    /// <summary>Explicit mirror of <see cref="Connected"/>: Open API answered (issue #25 §8).</summary>
    public bool ApiConnected { get; set; }

    /// <summary>
    /// True when a model is open in the connected Tekla (a model path and name). False with
    /// Connected=true means Tekla runs without a model; model tools refuse until one is open.
    /// </summary>
    public bool ModelOpen { get; set; }

    /// <summary>True when both <see cref="ApiConnected"/> and <see cref="ModelOpen"/> hold (issue #25 §8).</summary>
    public bool ModelReady { get; set; }

    /// <summary>Model name, e.g. "MyTower". Empty when not connected.</summary>
    public string ModelName { get; set; } = "";

    /// <summary>Absolute path to the model folder. Empty when not connected.</summary>
    public string ModelPath { get; set; } = "";

    /// <summary>Last write time (UTC ISO-8601) of the model's <c>.db1</c> database file, when readable.</summary>
    public string? ModelLastSavedUtc { get; set; }

    /// <summary>Size in bytes of the model's <c>.db1</c> database file, when readable.</summary>
    public long? ModelDbSizeBytes { get; set; }

    /// <summary>Cheap change fingerprint (<c>&lt;size&gt;:&lt;lastWriteUtcTicks&gt;</c>) of the model's <c>.db1</c> file.</summary>
    public string? ModelFingerprint { get; set; }

    /// <summary>Tekla Structures version reported by the running instance, if available.</summary>
    public string? TeklaVersion { get; set; }

    /// <summary>Which backend produced this answer: "Mock" or "Tekla".</summary>
    public string Backend { get; set; } = "";

    /// <summary>Human-readable note, e.g. why the connection failed.</summary>
    public string? Message { get; set; }

    // --- Which server answered. Field reports could not tell a stale server process from a
    // fresh one, or the 2021 build from the 2023 build; compare these with the Tekla processes.

    /// <summary>MCP server version (assembly informational version).</summary>
    public string ServerVersion { get; set; } = "";

    /// <summary>Runtime of the server process, e.g. ".NET Framework 4.8.9" or ".NET 8.0.10".</summary>
    public string ServerRuntime { get; set; } = "";

    /// <summary>OS process id of the MCP server.</summary>
    public int ServerProcessId { get; set; }

    /// <summary>Local start time of the MCP server process (ISO 8601 with offset).</summary>
    public string ServerStartedAt { get; set; } = "";

    /// <summary>
    /// True when the operator started the server read-only (TEKLA_MCP_READ_ONLY): only read tools are
    /// served and every write path refuses.
    /// </summary>
    public bool ServerReadOnly { get; set; }

    /// <summary>The toolsets this server serves (TEKLA_MCP_TOOLSETS); all of them unless the operator narrowed it.</summary>
    public List<string> ServerToolsets { get; set; } = new List<string>();

    /// <summary>True when the server runs in compact description mode (TEKLA_MCP_COMPACT=1; issue #48 §5).</summary>
    public bool ServerCompact { get; set; }

    /// <summary>Tekla Open API version this build was compiled for; only one Tekla year works. Null on Mock.</summary>
    public string? CompiledTeklaVersion { get; set; }

    /// <summary>Folder the Tekla assemblies are resolved from. Null on Mock or when not found.</summary>
    public string? TeklaBinDir { get; set; }

    /// <summary>How <see cref="TeklaBinDir"/> was found: env | process | registry | (not found).</summary>
    public string? TeklaBinDirSource { get; set; }

    /// <summary>
    /// Every folder Tekla assemblies are looked up in, in order: <see cref="TeklaBinDir"/>, then its
    /// <c>Net48Runtime</c> subfolder on installs that have one (Tekla 2026). Empty on Mock or when
    /// Tekla was not found.
    /// </summary>
    public List<string> TeklaAssemblyFolders { get; set; } = new List<string>();

    /// <summary>
    /// Assemblies the Tekla Open API asked for that the server could not load, with where it looked,
    /// e.g. "Trimble.Remoting 4.0.0.0 (needed by Tekla.Structures): not found in …". The Open API
    /// hides such a failure behind "not connected", so a non-empty list is the cause, not a detail.
    /// Empty when nothing failed (and on Mock).
    /// </summary>
    public List<string> AssemblyLoadProblems { get; set; } = new List<string>();

    /// <summary>Running TeklaStructures processes as "PID n started …"; empty on Mock or when none run.</summary>
    public List<string> TeklaProcesses { get; set; } = new List<string>();

    /// <summary>
    /// When the server last recreated its Tekla clients after a restart (and which), e.g.
    /// "2026-09-30 14:02:11 reconnected (Tekla was restarted): Tekla.Structures.Model, …". Null if never.
    /// </summary>
    public string? LastReconnect { get; set; }

    /// <summary>Optional session label from <c>TEKLA_MCP_SESSION_LABEL</c> (issue #48 §4).</summary>
    public string? SessionLabel { get; set; }

    /// <summary>In-flight MCP calls tracked by <see cref="OperationTracker"/> (issue #48 §4).</summary>
    public List<ActiveOperationInfo> ActiveOperations { get; set; } = new List<ActiveOperationInfo>();
}

/// <summary>One active MCP call reported in <see cref="ConnectionInfo.ActiveOperations"/>.</summary>
public sealed class ActiveOperationInfo
{
    public long CallId { get; set; }
    public string ToolName { get; set; } = "";
    public bool IsWrite { get; set; }
    public string StartedUtc { get; set; } = "";
    public string? SessionLabel { get; set; }
}
