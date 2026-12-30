using System;
using System.Collections.Generic;
using System.Linq;
using TeklaMcp.Core.Models;

namespace TeklaMcp.Core;

/// <summary>Represents one in-flight MCP tool call tracked by <see cref="OperationTracker"/>.</summary>
public sealed class ActiveOperation
{
    internal ActiveOperation(long callId, string toolName, bool isWrite, DateTime startedUtc, string? sessionLabel)
    {
        CallId = callId;
        ToolName = toolName;
        IsWrite = isWrite;
        StartedUtc = startedUtc;
        SessionLabel = sessionLabel;
    }

    public long CallId { get; }
    public string ToolName { get; }
    public bool IsWrite { get; }
    public DateTime StartedUtc { get; }
    public string? SessionLabel { get; }
}

/// <summary>
/// Thread-safe registry of active MCP tool invocations (issue #48 §4). Concurrent reads are
/// allowed; overlapping write calls are rejected immediately with a <c>busy</c> error instead of
/// racing Tekla's shared work plane, selection, or remoting channel.
/// </summary>
public static class OperationTracker
{
    public const string SessionLabelVariable = "TEKLA_MCP_SESSION_LABEL";

    private static readonly object Gate = new object();
    private static readonly Dictionary<long, ActiveOperation> Active = new Dictionary<long, ActiveOperation>();
    private static long _nextId;

    /// <summary>Optional operator label identifying which chat/client launched this server.</summary>
    public static string? SessionLabel
    {
        get
        {
            var raw = Environment.GetEnvironmentVariable(SessionLabelVariable);
            return string.IsNullOrWhiteSpace(raw) ? null : raw!.Trim();
        }
    }

    /// <summary>Appends <c>:&lt;SessionLabel&gt;</c> to an <c>MCP_ORIGIN</c> tag when configured.</summary>
    public static string FormatOrigin(string baseOrigin)
    {
        var label = SessionLabel;
        return string.IsNullOrEmpty(label) ? baseOrigin : baseOrigin + ":" + label;
    }

    /// <summary>
    /// Registers a tool call. Returns <c>false</c> when <paramref name="isWrite"/> is true and
    /// another write tool is already running (reporting it in <paramref name="blockingWrite"/>).
    /// </summary>
    public static bool TryBegin(
        string toolName,
        bool isWrite,
        out ActiveOperation? operation,
        out ActiveOperation? blockingWrite)
    {
        lock (Gate)
        {
            if (isWrite)
            {
                var existing = Active.Values.FirstOrDefault(op => op.IsWrite);
                if (existing != null)
                {
                    operation = null;
                    blockingWrite = existing;
                    return false;
                }
            }

            var id = ++_nextId;
            operation = new ActiveOperation(id, toolName ?? "", isWrite, DateTime.UtcNow, SessionLabel);
            Active[id] = operation;
            blockingWrite = null;
            return true;
        }
    }

    /// <summary>Removes an operation started by <see cref="TryBegin"/>.</summary>
    public static void End(ActiveOperation? operation)
    {
        if (operation == null) return;
        lock (Gate) Active.Remove(operation.CallId);
    }

    /// <summary>Point-in-time snapshot of all in-flight operations for <c>tekla_get_connection_info</c>.</summary>
    public static List<ActiveOperationInfo> Snapshot()
    {
        lock (Gate)
        {
            return Active.Values
                .OrderBy(op => op.CallId)
                .Select(op => new ActiveOperationInfo
                {
                    CallId = op.CallId,
                    ToolName = op.ToolName,
                    IsWrite = op.IsWrite,
                    StartedUtc = op.StartedUtc.ToString("O"),
                    SessionLabel = op.SessionLabel,
                })
                .ToList();
        }
    }

    /// <summary>Clears all active operations (used by unit tests).</summary>
    public static void ResetForTests()
    {
        lock (Gate) Active.Clear();
    }
}
