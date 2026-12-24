using System.Drawing;
using RaiderLite.Core.Layout;

namespace RaiderLite.Tests;

public class SectionLayoutTests
{
    private static List<Rectangle> Packed(IReadOnlyList<Size> sizes, int width, int gap) =>
        SectionLayout.Pack(sizes, width, gap).Select((p, i) => new Rectangle(p, sizes[i])).ToList();

    private static void AssertApart(IReadOnlyList<Rectangle> rects, int gap)
    {
        for (int i = 0; i < rects.Count; i++)
        {
            for (int j = i + 1; j < rects.Count; j++)
            {
                var spaced = rects[i];
                spaced.Width += gap;
                spaced.Height += gap;
                var other = rects[j];
                other.Width += gap;
                other.Height += gap;
                Assert.False(spaced.IntersectsWith(other), $"{rects[i]} is less than {gap} from {rects[j]}");
            }
        }
    }

    // ----- lists -----

    [Fact]
    public void ListsReadDownEachColumn()
    {
        var places = SectionLayout.Columns(5, 2);
        Assert.Equal([(0, 0), (0, 1), (0, 2), (1, 0), (1, 1)], places.Select(p => (p.Column, p.Line)));
        Assert.All(places, p => Assert.Equal(0, p.Band));
    }

    [Fact]
    public void LongListsAreSplitIntoBands()
    {
        int perBand = 3 * SectionLayout.BandLines;
        var places = SectionLayout.Columns(perBand + 4, 3);
        Assert.Equal(new SectionLayout.ListPlace(0, 0, 0), places[0]);
        Assert.Equal(new SectionLayout.ListPlace(2, SectionLayout.BandLines - 1, 0), places[perBand - 1]);
        // The rest goes below, in even columns.
        Assert.Equal(new SectionLayout.ListPlace(0, SectionLayout.BandLines, 1), places[perBand]);
        Assert.Equal(new SectionLayout.ListPlace(1, SectionLayout.BandLines + 1, 1), places[perBand + 3]);
        Assert.Equal(places.Count, places.Select(p => (p.Column, p.Line)).Distinct().Count());
    }

    [Fact]
    public void AnEmptyListHasNoPlaces() => Assert.Empty(SectionLayout.Columns(0, 4));

    // ----- blocks -----

    [Fact]
    public void BlocksReadLeftToRightThenDown()
    {
        var rects = Packed([new(300, 50), new(300, 50), new(300, 50)], 700, 10);
        Assert.Equal([new Point(0, 0), new Point(310, 0), new Point(0, 60)], rects.Select(r => r.Location));
    }

    [Fact]
    public void SmallBlocksFillTheRoomBesideALargeOne()
    {
        // A tall map with two short ones stacked beside it, not one per row.
        var rects = Packed([new(400, 400), new(200, 180), new(200, 180)], 640, 10);
        Assert.Equal([new Point(0, 0), new Point(410, 0), new Point(410, 190)], rects.Select(r => r.Location));
    }

    [Fact]
    public void ABlockWiderThanThePageGoesBelowEverythingAtTheLeft()
    {
        var rects = Packed([new(100, 40), new(100, 80), new(900, 30), new(100, 40)], 500, 10);
        Assert.Equal(new Point(0, 90), rects[2].Location);
        AssertApart(rects, 10);
    }

    [Fact]
    public void ManyBlocksStayApartAndOnThePage()
    {
        var random = new Random(1);
        var sizes = Enumerable.Range(0, 200).Select(_ => new Size(random.Next(40, 700), random.Next(20, 400))).ToList();
        var rects = Packed(sizes, 1000, 12);
        AssertApart(rects, 12);
        Assert.All(rects, r => Assert.True(r.Left >= 0 && r.Top >= 0 && r.Right <= 1000, r.ToString()));
        // Dense: well over half of the page is used.
        double used = sizes.Sum(s => (double)s.Width * s.Height);
        Assert.True(used / (1000.0 * rects.Max(r => r.Bottom)) > 0.6);
    }

    // ----- names -----

    [Theory]
    [InlineData("idle", 6, "idle: air decay", "idle: comp ac")]
    [InlineData("Idle", 6, "idle: air", "IDLE: comp")]
    [InlineData("idle", 5, "idle air", "idle comp")]
    [InlineData("idle", 7, "idle - air", "idle - comp")]
    [InlineData("Ignition Timing", 16, "Ignition Timing Base", "Ignition Timing Advance")]
    [InlineData("obd \u203a P0101", 5, "obd: ii P0101 fail", "obd: ii P0101 pass")]
    public void NamesDropTheSectionsOwnName(string title, int expected, params string[] names)
    {
        Assert.Equal(expected, SectionLayout.RepeatedPrefix(title, names));
    }

    [Theory]
    [InlineData("idle", "idle: air", "fuel: pump")]         // not shared
    [InlineData("idle", "idle: air", "idle:")]              // nothing would be left
    [InlineData("idle", "idle speed", "idler speed")]       // not the same word
    [InlineData("fuel", "pump a", "pump b")]                // shared, but the title doesn't say it
    [InlineData("idle", "idle: air", "idle - comp")]        // different separators
    [InlineData("idle", "idle", "idle")]
    public void NamesAreKeptWholeOtherwise(string title, params string[] names)
    {
        Assert.Equal(0, SectionLayout.RepeatedPrefix(title, names));
    }

    [Fact]
    public void BracketsAreNotCutInHalf()
    {
        Assert.Equal(5, SectionLayout.RepeatedPrefix("idle", ["idle (cold)", "idle (warm)"]));
        Assert.Equal(5, SectionLayout.RepeatedPrefix("idle", ["idle -5", "idle -10"]));
    }

    // ----- arrow keys -----

    [Fact]
    public void ArrowsGoToTheNearestInThatDirection()
    {
        // 0 1
        // 2   3 (3 is lower and further right)
        Rectangle[] rects = [new(0, 0, 50, 20), new(50, 0, 50, 20), new(0, 20, 50, 20), new(120, 60, 50, 20)];
        int From(int i, Direction d)
        {
            var others = rects.Select((r, j) => j == i ? new Rectangle(-10000, -10000, 0, 0) : r).ToList();
            int found = SectionLayout.Neighbour(rects[i], d, [.. others.Where((_, j) => j != i)]);
            return found < 0 ? -1 : found >= i ? found + 1 : found;
        }
        Assert.Equal(1, From(0, Direction.Right));
        Assert.Equal(2, From(0, Direction.Down));
        Assert.Equal(-1, From(0, Direction.Up));
        Assert.Equal(-1, From(0, Direction.Left));
        Assert.Equal(0, From(1, Direction.Left));
        // Nothing is level with these, so the corner one goes before the one further away.
        Assert.Equal(1, From(2, Direction.Right));
        Assert.Equal(2, From(1, Direction.Down));
        Assert.Equal(1, From(3, Direction.Up));
    }

    [Fact]
    public void ArrowsPreferWhatIsLevel()
    {
        // To the right: one that is level but further, and one that is closer but a row down.
        Rectangle[] candidates = [new(60, 40, 50, 20), new(110, 0, 50, 20)];
        Assert.Equal(1, SectionLayout.Neighbour(new Rectangle(0, 0, 50, 20), Direction.Right, candidates));
    }
}
