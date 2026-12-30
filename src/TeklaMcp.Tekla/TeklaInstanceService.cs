using TeklaMcp.Core.Models;

namespace TeklaMcp.Tekla;

/// <summary>Live-Tekla implementation of <c>tekla_list_instances</c> and <c>tekla_select_instance</c> (issues #53, #20).</summary>
public sealed partial class TeklaModelService
{
    public TeklaInstanceListResult ListInstances() => TeklaRemotingChannel.ListInstances();

    public SelectInstanceResult SelectInstance(int? pid, string? channel, string? expectedModelPath) =>
        TeklaRemotingChannel.SelectInstance(pid, channel, expectedModelPath);
}
