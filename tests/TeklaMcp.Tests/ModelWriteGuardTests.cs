using System;
using TeklaMcp.Core;
using Xunit;

namespace TeklaMcp.Tests;

public class ModelWriteGuardTests
{
    [Fact]
    public void Failed_global_plane_switch_runs_zero_writes_and_reports_not_written()
    {
        var progress = new WriteProgress();
        var actionCalled = false;

        var ex = Assert.Throws<InvalidOperationException>(() =>
            ModelWriteGuard.RunInGlobalWorkPlane(
                setGlobal: () => false,
                restorePrevious: () => true,
                action: () =>
                {
                    actionCalled = true;
                    progress.BeginWrite();
                    return 1;
                }));

        Assert.False(actionCalled);
        Assert.Contains("global transformation plane", ex.Message);
        Assert.Equal(WriteOutcome.NotWritten, progress.Outcome(apply: true, written: 0, failedItems: 0));
    }

    [Fact]
    public void Failed_restore_plane_invokes_callback_without_throwing_or_losing_result()
    {
        string? warning = null;
        var result = ModelWriteGuard.RunInGlobalWorkPlane(
            setGlobal: () => true,
            restorePrevious: () => false,
            action: () => 42,
            onRestoreFailed: msg => warning = msg);

        Assert.Equal(42, result);
        Assert.NotNull(warning);
        Assert.Contains("restore", warning!);
    }

    [Fact]
    public void Failed_commit_after_insert_leaves_outcome_unknown()
    {
        var progress = new WriteProgress();
        progress.BeginWrite();

        var ex = Assert.Throws<InvalidOperationException>(() =>
            ModelWriteGuard.CommitChecked(() => false, progress, "create"));
        progress.Fail(ex);

        Assert.Contains("CommitChanges()", ex.Message);
        Assert.Equal(WriteOutcome.Unknown, progress.Outcome(apply: true, written: 1, failedItems: 0));
    }

    [Fact]
    public void Successful_commit_after_insert_marks_outcome_committed()
    {
        var progress = new WriteProgress();
        progress.BeginWrite();
        ModelWriteGuard.CommitChecked(() => true, progress, "create");

        Assert.Equal(WriteOutcome.Committed, progress.Outcome(apply: true, written: 1, failedItems: 0));
    }
}
