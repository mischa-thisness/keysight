using KeySightWin.Engine;
using Xunit;

namespace KeySightWin.Tests;

/// <summary>The minimal-edit JSONC helper the rebind writers use on other apps' settings files.</summary>
public sealed class JsoncTextTests
{
    [Theory]
    [InlineData("[ 1, 2, ]")]
    [InlineData("// c\n{ \"a\": /* b */ [true, false, null, -1.5e3], }")]
    [InlineData("﻿{\"s\": \"x\\u0041\\n\"}")]
    public void ParsesJsonc(string text) => JsoncText.Parse(text);

    [Theory]
    [InlineData("")]
    [InlineData("[ 1 2 ]")]
    [InlineData("{ a: 1 }")]
    [InlineData("[ /* open ")]
    [InlineData("[1] [2]")]
    [InlineData("{ \"a\": 01 }")]
    public void RejectsInvalidText(string text)
    {
        Assert.Throws<FormatException>(() => JsoncText.Parse(text));
        Assert.False(JsoncText.TryParse(text, out _));
    }

    [Fact]
    public void DecodesStringsAndKeepsPositions()
    {
        const string text = "{ \"k\": \"a\\\"b\" }";
        var root = JsoncText.Parse(text);
        var v = root.Get("k")!;
        Assert.Equal("a\"b", v.StringValue);
        Assert.Equal("\"a\\\"b\"", JsoncText.Raw(text, v));
    }

    [Fact]
    public void QuoteEscapesOnlyWhatJsonRequires()
    {
        Assert.Equal("\"ctrl+k\"", JsoncText.Quote("ctrl+k"));
        Assert.Equal("\"a\\\"b\\\\c\\n\\u0001é\"", JsoncText.Quote("a\"b\\c\n\u0001é"));
    }

    [Theory]
    [InlineData("[]", "[\n    1\n]")]
    [InlineData("[\n]", "[\n    1\n]")]
    [InlineData("[ 0 ]", "[ 0, 1 ]")]
    [InlineData("[ 0, ]", "[ 0, 1, ]")]
    [InlineData("[\n  0\n]", "[\n  0,\n  1\n]")]
    [InlineData("[\n  0, // z\n]", "[\n  0, // z\n  1,\n]")]
    [InlineData("[\n  0 /* z */\n]", "[\n  0, /* z */\n  1\n]")]
    [InlineData("[\n  // only a comment\n]", "[\n  // only a comment\n    1\n]")]
    public void AppendItem(string before, string after)
    {
        var root = JsoncText.Parse(before);
        string result = JsoncText.AppendItem(before, root, "1");
        Assert.Equal(after, result);
        JsoncText.Parse(result);
    }

    [Fact]
    public void AppendItemKeepsCrLf()
    {
        const string before = "[\r\n    0\r\n]\r\n";
        Assert.Equal("[\r\n    0,\r\n    1\r\n]\r\n", JsoncText.AppendItem(before, JsoncText.Parse(before), "1"));
    }

    [Theory]
    [InlineData("[ 0, 1, 2 ]", 0, "[ 1, 2 ]")]
    [InlineData("[ 0, 1, 2 ]", 1, "[ 0, 2 ]")]
    [InlineData("[ 0, 1, 2 ]", 2, "[ 0, 1 ]")]
    [InlineData("[ 0 ]", 0, "[  ]")]
    [InlineData("[\n  0,\n  1,\n  2\n]", 1, "[\n  0,\n  2\n]")]
    [InlineData("[\n  0,\n  1\n]", 1, "[\n  0\n]")]
    [InlineData("[\n  0, // a\n  1 // b\n]", 1, "[\n  0 // a\n   // b\n]")]
    [InlineData("[\n  0,\n  1,\n]", 1, "[\n  0,\n]")]
    public void RemoveAt(string before, int index, string after)
    {
        var root = JsoncText.Parse(before);
        string result = JsoncText.RemoveAt(before, root, index);
        Assert.Equal(after, result);
        JsoncText.Parse(result);
    }

    [Fact]
    public void SetMemberReplacesOrAppends()
    {
        const string text = "{\n    // c\n    \"a\": 1\n}";
        var root = JsoncText.Parse(text);
        Assert.Equal("{\n    // c\n    \"a\": 2\n}", JsoncText.SetMember(text, root, "a", "2"));
        Assert.Equal("{\n    // c\n    \"a\": 1,\n    \"b\": \"x+y\"\n}", JsoncText.SetMember(text, root, "b", JsoncText.Quote("x+y")));
    }

    [Fact]
    public void IsBlankRecognisesCommentOnlyText()
    {
        Assert.True(JsoncText.IsBlank(""));
        Assert.True(JsoncText.IsBlank("  // c\n /* d */ \n"));
        Assert.False(JsoncText.IsBlank("[]"));
        Assert.False(JsoncText.IsBlank("/* open"));
    }
}
