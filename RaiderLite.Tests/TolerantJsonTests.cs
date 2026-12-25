using System.Text.Json;
using RaiderLite.Core.Model;

namespace RaiderLite.Tests;

public class TolerantJsonTests
{
    private sealed class Sample
    {
        public List<string> Files { get; set; } = ["default"];
        public Dictionary<string, string> Windows { get; set; } = [];
        public string Name { get; set; } = "default";
        public int Width { get; set; } = 48;
        public Place Place { get; set; }
    }

    private record struct Place(int X, int Y);

    private static Sample Read(string text, out List<string> ignored)
    {
        ignored = [];
        return TolerantJson.Read(text, [nameof(Sample.Files), nameof(Sample.Windows)],
            json => JsonSerializer.Deserialize<Sample>(json) ?? new Sample(), ignored);
    }

    [Fact]
    public void ReadsAGoodFileWhole()
    {
        var sample = Read("""{ "Files": ["C:\\a \"b\".xml", "\u00e9"], "Windows": { "x|y": "1,2" }, "Name": "n", "Width": 5, "Place": { "X": 1, "Y": 2 }, "Unknown": [1] }""", out var ignored);
        Assert.Empty(ignored);
        Assert.Equal(["C:\\a \"b\".xml", "\u00e9"], sample.Files);
        Assert.Equal("1,2", sample.Windows["x|y"]);
        Assert.Equal(("n", 5, new Place(1, 2)), (sample.Name, sample.Width, sample.Place));
    }

    [Theory]
    [InlineData("""{ "Width": "wide", "Name": "n" }""", "Width")]
    [InlineData("""{ "Width": 1e99, "Name": "n" }""", "Width")]
    [InlineData("""{ "Name": "n", "Place": { "X": 1, "Y": "low" } }""", "Place")]
    [InlineData("""{ "Name": "n", "Files": null }""", "Files")]
    [InlineData("""{ "Name": "n", "Files": "a.xml" }""", "Files")]
    [InlineData("""{ "Files": 3, "Width": null, "Name": "n", "Place": [] }""", "Width,Files,Place")]
    public void OnlyTheBadValuesAreLeftOut(string text, string expected)
    {
        var sample = Read(text, out var ignored);
        Assert.Equal(expected.Split(',').Order(), ignored.Order());
        Assert.Equal("n", sample.Name);
        Assert.Equal(48, sample.Width);
        Assert.Equal(["default"], sample.Files);
        Assert.Equal(default, sample.Place);
    }

    [Fact]
    public void OnlyTheBadEntriesOfAListAreLeftOut()
    {
        var sample = Read("""{ "Files": ["a", null, 3, "b"], "Windows": { "x": "1", "y": null, "z\"": "2" } }""", out var ignored);
        Assert.Equal(["a", "b"], sample.Files);
        Assert.Equal(["x", "z\""], sample.Windows.Keys);
        Assert.Equal(["Files (2 entries)", "Windows (1 entry)"], ignored);
    }

    [Fact]
    public void TheLastOfTwoEqualNamesCounts()
    {
        var sample = Read("""{ "Width": 1, "Width": 2, "Windows": { "x": "1", "x": "2" } }""", out var ignored);
        Assert.Empty(ignored);
        Assert.Equal(2, sample.Width);
        Assert.Equal("2", sample.Windows["x"]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("""{ "Width": 5, "Na""")]
    [InlineData("\0\0\0\0")]
    public void WhatIsNotAnObjectIsRefused(string text) =>
        Assert.ThrowsAny<JsonException>(() => Read(text, out _));

    [Fact]
    public void AnErrorThatNoPropertyCausesIsPassedOn() =>
        Assert.Throws<JsonException>(() => TolerantJson.Read<Sample>("""{ "Width": 5 }""", [], _ => throw new JsonException("no"), []));
}
