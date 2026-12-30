using System;

namespace TeklaMcp.Core;

/// <summary>
/// Tekla-free helpers for checking the Boolean returns of work-plane switches and
/// <c>Model.CommitChanges()</c> (issue #58). Keeps failed plane changes from running writes
/// in the wrong frame and failed commits from reporting <see cref="WriteOutcome.Committed"/>.
/// </summary>
public static class ModelWriteGuard
{
    public const string GlobalPlaneFailedMessage =
        "Tekla refused to switch to the global transformation plane; no model changes were attempted.";

    public const string RestorePlaneFailedMessage =
        "Could not restore the previous work plane after the operation.";

    public static T RunInGlobalWorkPlane<T>(
        Func<bool> setGlobal,
        Func<bool> restorePrevious,
        Func<T> action,
        Action<string>? onRestoreFailed = null)
    {
        if (!setGlobal())
            throw new InvalidOperationException(GlobalPlaneFailedMessage);

        try
        {
            return action();
        }
        finally
        {
            try
            {
                if (!restorePrevious())
                    onRestoreFailed?.Invoke(RestorePlaneFailedMessage);
            }
            catch (Exception ex) when (!ConnectionErrors.IsTeklaConnectionFailure(ex))
            {
                onRestoreFailed?.Invoke(RestorePlaneFailedMessage + " " + ErrorText.Flatten(ex));
            }
        }
    }

    public static void CommitChecked(
        Func<bool> commitChanges,
        WriteProgress progress,
        string operation)
    {
        if (!commitChanges())
            throw new InvalidOperationException(
                "Tekla returned false from Model.CommitChanges() during " + operation + ".");
        progress.Complete();
    }
}
