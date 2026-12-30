using System.Collections.Generic;

namespace TeklaMcp.Core.Models;

/// <summary>One running Tekla Structures OS process discovered by <c>tekla_list_instances</c> (issue #53).</summary>
public sealed class TeklaInstanceInfo
{
    public int Pid { get; set; }
    public string FileVersion { get; set; } = "";
    public int? MajorVersion { get; set; }
    public string? StartedAt { get; set; }
    public string WindowTitle { get; set; } = "";
    public string ExecutablePath { get; set; } = "";
    public bool MatchesBuildVersion { get; set; }
    public List<string> PublishedChannels { get; set; } = new List<string>();
    public bool IsCurrentTarget { get; set; }
    public bool SwitchingSupported { get; set; }
}

/// <summary>Result of <c>tekla_list_instances</c>.</summary>
public sealed class TeklaInstanceListResult
{
    public string? CurrentChannel { get; set; }
    public int? CurrentPid { get; set; }
    public string? CompiledTeklaVersion { get; set; }
    public bool SwitchingSupported { get; set; }
    public List<TeklaInstanceInfo> Instances { get; set; } = new List<TeklaInstanceInfo>();
    public string Backend { get; set; } = "";
    public string? Message { get; set; }
}

/// <summary>Result of <c>tekla_select_instance</c>.</summary>
public sealed class SelectInstanceResult
{
    public bool Selected { get; set; }
    public int? Pid { get; set; }
    public string? Channel { get; set; }
    public string? PreviousChannel { get; set; }
    public string ModelName { get; set; } = "";
    public string ModelPath { get; set; } = "";
    public string Backend { get; set; } = "";
    public string? Message { get; set; }
}
