using System.IO;
using System.Text.Json.Nodes;
using KeySightWin.Engine;
using KeySightWin.Models;
using Xunit;

namespace KeySightWin.Tests;

/// <summary>The C# codec against spec/qmk_golden.json, the file the Python and Swift tests also read.</summary>
public class QmkCodecGoldenTests
{
    private static readonly JsonObject Golden = JsonNode.Parse(File.ReadAllText(RepoFiles.Find(Path.Combine("spec", "qmk_golden.json"))))!.AsObject();

    private static ushort Hex(JsonNode? n) => Convert.ToUInt16(n!.GetValue<string>()[2..], 16);

    private static KeyModifiers Mods(JsonNode? arr)
    {
        var m = KeyModifiers.None;
        foreach (var n in arr?.AsArray() ?? new JsonArray())
        {
            m |= n!.GetValue<string>() switch
            {
                "Ctrl" => KeyModifiers.Control,
                "Alt" => KeyModifiers.Alt,
                "Shift" => KeyModifiers.Shift,
                "Win" => KeyModifiers.Win,
                var other => throw new InvalidDataException($"unknown modifier {other}")
            };
        }
        return m;
    }

    private static HashSet<string> Names(JsonNode? arr) =>
        (arr?.AsArray() ?? new JsonArray()).Select(n => n!.GetValue<string>()).ToHashSet();

    [Fact]
    public void BasicKeysDecodeAndEncode()
    {
        foreach (var c in Golden["keys"]!.AsArray())
        {
            ushort hid = Hex(c!["hid"]);
            string key = c["key"]!.GetValue<string>();
            Assert.Equal(key, QmkKeycodeCodec.Decode(hid).ShortLabel);
            Assert.Equal(hid, QmkKeycodeCodec.Encode(new KeyChord(KeyModifiers.None, key)));
        }
    }

    [Fact]
    public void EncodeCases()
    {
        foreach (var c in Golden["encode"]!.AsArray())
        {
            var chord = new KeyChord(Mods(c!["mods"]), c["key"]!.GetValue<string>());
            Assert.True(Hex(c["code"]) == QmkKeycodeCodec.Encode(chord), $"encode {c.ToJsonString()}");
        }
    }

    [Fact]
    public void DecodeCases()
    {
        foreach (var c in Golden["decode"]!.AsArray())
        {
            var d = QmkKeycodeCodec.Decode(Hex(c!["code"]));
            string kind = c["kind"]!.GetValue<string>();
            string ctx = c.ToJsonString();
            if (c["full_name"] is JsonNode fn) Assert.True(fn.GetValue<string>() == d.FullName, $"{ctx}: {d.FullName}");
            switch (kind)
            {
                case "basic":
                    Assert.Equal(c["key"]!.GetValue<string>(), d.ShortLabel);
                    break;
                case "chord":
                case "mod_tap":
                    Assert.True(c["key"]!.GetValue<string>() == d.Tokens[^1], ctx);
                    Assert.True(Names(c["mods"]).SetEquals(d.Tokens.Take(d.Tokens.Count - 1)), ctx);
                    Assert.True(d.IsCustomShortcutChord, ctx);
                    if (c["right"]?.GetValue<bool>() == true) Assert.StartsWith("Right-", d.FullName);
                    break;
                case "layer_tap":
                    Assert.Equal(new[] { $"L{c["layer"]!.GetValue<int>()}", c["key"]!.GetValue<string>() }, d.Tokens);
                    break;
                case "macro":
                    Assert.Equal($"M{c["index"]!.GetValue<int>()}", d.ShortLabel);
                    break;
            }
        }
    }

    [Fact]
    public void AgentAllowlist()
    {
        foreach (var c in Golden["agent_safe"]!["allowed"]!.AsArray())
            Assert.True(QmkKeycodeCodec.IsAgentSafeKeycode(Hex(c)), c!.GetValue<string>());
        foreach (var c in Golden["agent_safe"]!["blocked"]!.AsArray())
            Assert.False(QmkKeycodeCodec.IsAgentSafeKeycode(Hex(c)), c!.GetValue<string>());
    }
}

public class KeyCodeMapTests
{
    [Fact]
    public void ParsesSimpleChord()
    {
        var chord = Assert.Single(KeyCodeMap.ParseChords(new[] { "Ctrl", "Alt", "K" }));
        Assert.Equal(KeyModifiers.Control | KeyModifiers.Alt, chord.Modifiers);
        Assert.Equal("K", chord.Key);
        Assert.Equal(0x4B, chord.VirtualKey);
    }

    [Fact]
    public void ParsesWinShiftChord()
    {
        var chord = Assert.Single(KeyCodeMap.ParseChords(new[] { "Win", "Shift", "S" }));
        Assert.Equal(KeyModifiers.Win | KeyModifiers.Shift, chord.Modifiers);
        Assert.Equal(0x53, chord.VirtualKey);
    }

    [Fact]
    public void ExpandsDigitRange()
    {
        var chords = KeyCodeMap.ParseChords(new[] { "Ctrl", "1", "–", "4" });
        Assert.Equal(new[] { "1", "2", "3", "4" }, chords.Select(c => c.Key));
        Assert.All(chords, c => Assert.Equal(KeyModifiers.Control, c.Modifiers));
    }

    [Theory]
    [InlineData("Ctrl", "K", "then", "Ctrl", "S")]
    [InlineData("Double-tap", "Win")]
    [InlineData("Ctrl", "Click")]
    public void NonChordSequencesGiveNoChords(params string[] tokens)
    {
        Assert.Empty(KeyCodeMap.ParseChords(tokens));
    }

    [Fact]
    public void EmptyInputGivesNoChords()
    {
        Assert.Empty(KeyCodeMap.ParseChords(Array.Empty<string>()));
    }

    [Theory]
    [InlineData("Ctrl+Shift+P", new[] { "Ctrl", "Shift", "P" })]
    [InlineData("cmd + option + k", new[] { "Win", "Alt", "K" })]
    [InlineData("Ctrl++", new[] { "Ctrl", "+" })]
    [InlineData("Ctrl + +", new[] { "Ctrl", "+" })]
    [InlineData("Ctrl + Shift + +", new[] { "Ctrl", "Shift", "+" })]
    [InlineData("Win +", new[] { "Win", "+" })]
    [InlineData("+", new[] { "+" })]
    [InlineData("Ctrl+ K", new[] { "Ctrl", "K" })]
    [InlineData("Ctrl+KP+", new[] { "Ctrl", "KP+" })]
    [InlineData("", new string[0])]
    public void ParsesChordStrings(string expr, string[] expected)
    {
        Assert.Equal(expected, KeyCodeMap.ParseStringChordToTokens(expr));
    }

    [Theory]
    [InlineData("Ctrl", "+")]
    [InlineData("Ctrl", "Shift", "+")]
    [InlineData("Ctrl", "Alt", "K")]
    [InlineData("Ctrl", "KP+")]
    [InlineData("Ctrl", "K", "then", "Ctrl", "S")]
    public void EditorTextRoundTrips(params string[] tokens)
    {
        // The shortcut editor shows tokens joined with " + " and parses the text back on save.
        Assert.Equal(tokens, KeyCodeMap.ParseStringChordToTokens(string.Join(" + ", tokens)));
    }

    [Theory]
    [InlineData("ctrl+k ctrl+s", new[] { "Ctrl", "K", "then", "Ctrl", "S" })]
    [InlineData("ctrl+k v", new[] { "Ctrl", "K", "then", "V" })]
    [InlineData("ctrl++ ctrl+k", new[] { "Ctrl", "+", "then", "Ctrl", "K" })]
    [InlineData("Ctrl + Shift + P", new[] { "Ctrl", "Shift", "P" })]
    [InlineData("ctrl+shift+p", new[] { "Ctrl", "Shift", "P" })]
    [InlineData("Ctrl K", new[] { "Ctrl", "K" })]
    public void ParsesKeySequences(string expr, string[] expected)
    {
        Assert.Equal(expected, KeyCodeMap.ParseKeySequenceToTokens(expr));
    }

    [Fact]
    public void KeySequencesNeverBecomeSingleChords()
    {
        // "ctrl+k ctrl+s" must not count as Ctrl+S (Save) in conflicts, usage or the trainer.
        Assert.Empty(KeyCodeMap.ParseChords(KeyCodeMap.ParseKeySequenceToTokens("ctrl+k ctrl+s")));
    }
}
