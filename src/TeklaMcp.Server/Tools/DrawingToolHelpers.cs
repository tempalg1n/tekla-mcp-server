using System;
using System.Collections.Generic;
using ModelContextProtocol;
using TeklaMcp.Core;
using TeklaMcp.Core.Models;

namespace TeklaMcp.Server.Tools;

internal static class DrawingToolHelpers
{
    public static DrawingQuery BuildDrawingQuery(
        string? keyIn = null,
        string? type = null,
        string? markContains = null,
        string? nameContains = null,
        string? titleContains = null,
        string? associatedModelGuid = null,
        string? upToDateStatusContains = null,
        bool? isIssued = null,
        bool? isLocked = null,
        bool? isReadyForIssue = null,
        bool selectedOnly = false,
        bool activeOnly = false,
        string? udaNames = null)
    {
        if (!DrawingSelectors.TryParseTokenList(keyIn, "keyIn", out var keys, out var keyError))
            throw new McpException(keyError!);
        if (!DrawingSelectors.TryParseTokenList(udaNames, "udaNames", out var parsedUdas, out var udaError))
            throw new McpException(udaError!);
        return new DrawingQuery
        {
            KeyIn = keys,
            Type = EmptyToNull(type),
            MarkContains = EmptyToNull(markContains),
            NameContains = EmptyToNull(nameContains),
            TitleContains = EmptyToNull(titleContains),
            AssociatedModelGuid = EmptyToNull(associatedModelGuid),
            UpToDateStatusContains = EmptyToNull(upToDateStatusContains),
            IsIssued = isIssued,
            IsLocked = isLocked,
            IsReadyForIssue = isReadyForIssue,
            SelectedOnly = selectedOnly,
            ActiveOnly = activeOnly,
            UdaNames = parsedUdas,
        };
    }

    public static DrawingObjectQuery BuildObjectQuery(
        string? objectIds = null,
        string? indices = null,
        string? types = null,
        int? viewIndex = null,
        int? viewId = null,
        int? viewId2 = null,
        string? modelGuid = null,
        string? textContains = null,
        bool useSelection = false,
        bool recursive = true,
        bool includeGeometry = true,
        bool includeUdas = false,
        bool emptyMarksOnly = false)
    {
        if (!DrawingSelectors.TryParseIdentifiers(objectIds, out var parsedIds, out var idError))
            throw new McpException(idError!);
        if (!DrawingSelectors.TryParseInts(indices, "indices", out var parsedIndices, out var indexError))
            throw new McpException(indexError!);
        if (!DrawingSelectors.TryParseTokenList(types, "types", out var parsedTypes, out var typeError))
            throw new McpException(typeError!);
        return new DrawingObjectQuery
        {
            EmptyMarksOnly = emptyMarksOnly,
            // Model geometry and its filters are set by tekla_list_drawing_objects itself.
            ObjectIds = parsedIds,
            IndexIn = parsedIndices,
            TypeIn = parsedTypes,
            ViewIndex = viewIndex,
            ViewId = viewId,
            ViewId2 = viewId2,
            ModelGuid = EmptyToNull(modelGuid),
            TextContains = EmptyToNull(textContains),
            UseSelection = useSelection,
            Recursive = recursive,
            IncludeGeometry = includeGeometry,
            IncludeUdas = includeUdas,
        };
    }

    public static List<TeklaIdentifierInfo> ParseIdentifiers(string? raw)
    {
        if (!DrawingSelectors.TryParseIdentifiers(raw, out var result, out var error))
            throw new McpException(error!);
        return result;
    }

    public static List<int> ParseInts(string? raw)
    {
        if (!DrawingSelectors.TryParseInts(raw, "indices", out var result, out var error))
            throw new McpException(error!);
        return result;
    }

    private static string? EmptyToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;
}
