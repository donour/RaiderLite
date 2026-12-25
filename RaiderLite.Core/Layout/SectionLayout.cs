using System.Drawing;
using System.Text.RegularExpressions;

namespace RaiderLite.Core.Layout;

public enum Direction
{
    Left,
    Right,
    Up,
    Down,
}

/// <summary>
/// Places the tables of a section on one page (the section window), and finds the way between
/// them with the arrow keys.
/// </summary>
public static partial class SectionLayout
{
    /// <summary>
    /// Lines in a full band of columns. A long list is read down each column of one band and then
    /// on in the band below it, instead of down a column many screens tall and back up.
    /// </summary>
    public const int BandLines = 25;

    /// <summary>Where a line of a list goes: its column, its line from the top of the list, and the band it is in.</summary>
    public readonly record struct ListPlace(int Column, int Line, int Band);

    /// <summary>
    /// Lays out <paramref name="count"/> lines down <paramref name="columns"/> columns, in bands of
    /// <see cref="BandLines"/>. The last band's columns are of even length.
    /// </summary>
    public static IReadOnlyList<ListPlace> Columns(int count, int columns)
    {
        columns = Math.Max(1, columns);
        var places = new ListPlace[count];
        int perBand = columns * BandLines;
        for (int i = 0; i < count; i++)
        {
            int band = i / perBand;
            int lines = (Math.Min(perBand, count - band * perBand) + columns - 1) / columns;
            int inBand = i % perBand;
            places[i] = new ListPlace(inBand / lines, band * BandLines + inBand % lines, band);
        }
        return places;
    }

    /// <summary>
    /// Packs blocks into <paramref name="width"/>, <paramref name="gap"/> apart: each in turn goes
    /// in the highest place it fits, leftmost if there are several, so small blocks fill the room
    /// beside large ones while the order still reads left to right and down. A block wider than
    /// the page goes at the left, below everything before it.
    /// </summary>
    public static IReadOnlyList<Point> Pack(IReadOnlyList<Size> sizes, int width, int gap)
    {
        var places = new Point[sizes.Count];
        // The lower edge of what's placed so far: stretches of the width and how far down each is used.
        var edge = new List<(int X, int Right, int Y)> { (0, int.MaxValue, 0) };
        for (int i = 0; i < sizes.Count; i++)
        {
            var size = sizes[i];
            // The left end of the page always counts, so there is a place for every block.
            var place = new Point(0, int.MaxValue);
            foreach (var (x, _, _) in edge)
            {
                if (x > 0 && x + size.Width > width)
                    break;
                int y = edge.Where(s => s.X < x + size.Width + gap && s.Right > x).Max(s => s.Y);
                if (y < place.Y)
                    place = new Point(x, y);
            }
            places[i] = place;

            int left = place.X, right = left + size.Width + gap;
            var next = new List<(int X, int Right, int Y)>();
            foreach (var s in edge)
            {
                if (s.X < left)
                    next.Add((s.X, Math.Min(s.Right, left), s.Y));
                if (s.Right > right)
                    next.Add((Math.Max(s.X, right), s.Right, s.Y));
            }
            next.Add((left, right, place.Y + size.Height + gap));
            next.Sort((a, b) => a.X.CompareTo(b.X));
            edge = next;
        }
        return places;
    }

    /// <summary>
    /// How many characters at the start of every name only repeat the section's title: 6 for
    /// "idle: air decay" and "idle: comp ac" in "idle". Zero unless every name starts with them and
    /// has something left after them.
    /// </summary>
    public static int RepeatedPrefix(string title, IReadOnlyList<string> names)
    {
        int length = 0;
        if (names.Count == 0)
            return length;
        foreach (Match word in Word().Matches(title))
        {
            var separator = Separator().Match(names[0], Math.Min(names[0].Length, length + word.Length));
            var repeated = word.Value + separator.Value;
            if (!separator.Success || !names.All(n => n.Length > length + repeated.Length &&
                    string.Compare(n, length, repeated, 0, repeated.Length, StringComparison.OrdinalIgnoreCase) == 0))
                break;
            length += repeated.Length;
        }
        return length;
    }

    [GeneratedRegex(@"\w+")]
    private static partial Regex Word();

    /// <summary>What may stand between a word and the next: "idle: a", "idle - a", "idle a".</summary>
    [GeneratedRegex(@"\G[^\w\s(]*\s+(?:[-\u2013\u2014:|/]\s+)?")]
    private static partial Regex Separator();

    /// <summary>
    /// The index of the rectangle an arrow key goes to from <paramref name="from"/>: the nearest in
    /// that direction, much preferring ones level with it. -1 if there is none.
    /// </summary>
    public static int Neighbour(Rectangle from, Direction direction, IReadOnlyList<Rectangle> candidates)
    {
        int best = -1;
        (long Distance, long Off) bestScore = (long.MaxValue, long.MaxValue);
        for (int i = 0; i < candidates.Count; i++)
        {
            var to = candidates[i];
            int ahead = direction switch
            {
                Direction.Left => from.Left - to.Right,
                Direction.Right => to.Left - from.Right,
                Direction.Up => from.Top - to.Bottom,
                _ => to.Top - from.Bottom,
            };
            if (ahead < 0)
                continue;
            bool sideways = direction is Direction.Left or Direction.Right;
            int aside = sideways
                ? Math.Max(0, Math.Max(to.Top - from.Bottom, from.Top - to.Bottom))
                : Math.Max(0, Math.Max(to.Left - from.Right, from.Left - to.Right));
            long off = sideways
                ? Math.Abs(2L * to.Top + to.Height - 2L * from.Top - from.Height)
                : Math.Abs(2L * to.Left + to.Width - 2L * from.Left - from.Width);
            // Touching edges only is not being level with it.
            bool level = sideways
                ? to.Top < from.Bottom && to.Bottom > from.Top
                : to.Left < from.Right && to.Right > from.Left;
            var score = (ahead + 4L * aside + (level ? 0 : 1), off);
            if (score.CompareTo(bestScore) < 0)
                (best, bestScore) = (i, score);
        }
        return best;
    }
}
