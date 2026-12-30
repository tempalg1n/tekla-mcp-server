using System.Collections.Generic;
using TeklaMcp.Core;
using TeklaMcp.Core.Models;
using TeklaMcp.Mock;
using Xunit;

namespace TeklaMcp.Tests;

public class DrawingSelectorsTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Token_list_treats_null_or_whitespace_as_omitted(string? raw)
    {
        Assert.True(DrawingSelectors.TryParseTokenList(raw, "keyIn", out var values, out var error));
        Assert.Null(error);
        Assert.Empty(values);
    }

    [Theory]
    [InlineData(";")]
    [InlineData(", ;")]
    [InlineData(" , \n ; ")]
    public void Token_list_rejects_separator_only_input(string raw)
    {
        Assert.False(DrawingSelectors.TryParseTokenList(raw, "types", out var values, out var error));
        Assert.Empty(values);
        Assert.Contains("types", error);
    }

    [Fact]
    public void Identifiers_accept_single_id_pairs_and_trailing_separator()
    {
        Assert.True(DrawingSelectors.TryParseIdentifiers("12002; 12003:4;", out var ids, out var error));
        Assert.Null(error);
        Assert.Equal(2, ids.Count);
        Assert.Equal(12002, ids[0].Id);
        Assert.Equal(0, ids[0].Id2);
        Assert.Equal("12002:0", ids[0].Key);
        Assert.Equal(12003, ids[1].Id);
        Assert.Equal(4, ids[1].Id2);
        Assert.Equal("12003:4", ids[1].Key);
    }

    [Theory]
    [InlineData(";")]
    [InlineData("typo")]
    [InlineData("12002:typo")]
    [InlineData("12002:0; 12003:typo")]
    [InlineData("12002:0:1")]
    [InlineData(":5")]
    public void Identifiers_reject_entire_selector_on_any_invalid_entry(string raw)
    {
        Assert.False(DrawingSelectors.TryParseIdentifiers(raw, out var ids, out var error));
        Assert.Empty(ids);
        Assert.NotNull(error);
    }

    [Theory]
    [InlineData(";", false)]
    [InlineData("1, typo", false)]
    [InlineData("10; 20, 30", true)]
    public void Int_list_validates_strictly(string raw, bool expectedOk)
    {
        var ok = DrawingSelectors.TryParseInts(raw, "ids", out var values, out var error);
        Assert.Equal(expectedOk, ok);
        if (expectedOk)
        {
            Assert.Null(error);
            Assert.Equal(new[] { 10, 20, 30 }, values);
        }
        else
        {
            Assert.Empty(values);
            Assert.NotNull(error);
        }
    }

    [Fact]
    public void Key_value_pairs_support_empty_value_clear_and_reject_malformed_entries()
    {
        Assert.True(DrawingSelectors.TryParseKeyValuePairs(
            "ru_shifr_dop=ABC-1; ru_list= ; dr_note=x=y", "udaUpdates", out var pairs, out var error));
        Assert.Null(error);
        Assert.Equal("ABC-1", pairs["ru_shifr_dop"]);
        Assert.Equal("", pairs["ru_list"]);
        Assert.Equal("x=y", pairs["dr_note"]);

        Assert.False(DrawingSelectors.TryParseKeyValuePairs(";", "udaUpdates", out _, out _));
        Assert.False(DrawingSelectors.TryParseKeyValuePairs("ru_list", "udaUpdates", out _, out _));
        Assert.False(DrawingSelectors.TryParseKeyValuePairs("=123", "udaUpdates", out _, out _));
    }

    [Fact]
    public void Scope_checks_and_mock_refuse_blank_or_unscoped_mutations()
    {
        Assert.False(DrawingSelectors.HasDrawingScope(new DrawingQuery()));
        Assert.False(DrawingSelectors.HasDrawingScope(new DrawingQuery { KeyIn = new List<string> { " " } }));
        Assert.True(DrawingSelectors.HasDrawingScope(new DrawingQuery { ActiveOnly = true }));

        Assert.False(DrawingSelectors.HasDrawingObjectScope(new DrawingObjectQuery()));
        Assert.False(DrawingSelectors.HasDrawingObjectScope(new DrawingObjectQuery { TypeIn = new List<string> { "" } }));
        Assert.True(DrawingSelectors.HasDrawingObjectScope(new DrawingObjectQuery { UseSelection = true }));

        var mock = new MockTeklaModelService();
        Assert.Empty(mock.FindDrawings(new DrawingQuery { KeyIn = new List<string> { " " } }));
        Assert.Empty(mock.FindDrawingObjects(new DrawingObjectQuery { TypeIn = new List<string> { " " } }));

        var delDrawings = mock.OperateDrawings(new DrawingQuery(), "delete", null, apply: true);
        Assert.Equal(WriteOutcome.NotWritten, delDrawings.Outcome);
        Assert.Equal(0, delDrawings.DeletedCount);

        var modObjs = mock.ModifyDrawingObjects(
            new DrawingObjectQuery(), new DrawingObjectModification { Delete = true }, apply: true);
        Assert.Equal(WriteOutcome.NotWritten, modObjs.Outcome);
        Assert.Equal(0, modObjs.DeletedCount);

        var marks = mock.OperateDrawingMarks(new DrawingObjectQuery(), "merge", apply: true);
        Assert.Equal(WriteOutcome.NotWritten, marks.Outcome);
        Assert.Equal(0, marks.ModifiedCount);
    }
}
