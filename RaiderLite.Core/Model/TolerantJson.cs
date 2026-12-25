using System.Text.Json;

namespace RaiderLite.Core.Model;

/// <summary>
/// Reads a settings file property by property, so that a value that can't be used (an edited file,
/// or one from another version) only loses that value and not the rest of the file.
/// </summary>
public static class TolerantJson
{
    /// <summary>
    /// Reads the JSON object in <paramref name="text"/> with <paramref name="parse"/>, leaving out the
    /// properties it can't read. Those left out are added to <paramref name="ignored"/>.
    /// </summary>
    /// <param name="stringLists">
    /// Properties that hold a list of strings, or strings by name: in these, only the entries that
    /// aren't strings are left out.
    /// </param>
    /// <param name="parse">Reads an object from JSON; throws <see cref="JsonException"/> with the path of a value it can't read.</param>
    /// <exception cref="JsonException">The text isn't a JSON object, or can't be read whatever is left out.</exception>
    public static T Read<T>(string text, IReadOnlyCollection<string> stringLists, Func<string, T> parse, ICollection<string> ignored)
    {
        using var document = JsonDocument.Parse(text);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new JsonException("The text isn't a JSON object.");

        var kept = new List<(string Name, string Json)>();
        foreach (var property in document.RootElement.EnumerateObject())
        {
            var value = property.Value;
            if (value.ValueKind == JsonValueKind.Null)
            {
                ignored.Add(property.Name);
            }
            else if (stringLists.Contains(property.Name) && value.ValueKind is JsonValueKind.Array or JsonValueKind.Object)
            {
                kept.Add((property.Name, OnlyStrings(value, out int dropped)));
                if (dropped > 0)
                    ignored.Add($"{property.Name} ({dropped} {(dropped == 1 ? "entry" : "entries")})");
            }
            else
            {
                kept.Add((property.Name, value.GetRawText()));
            }
        }

        while (true)
        {
            try
            {
                return parse("{" + string.Join(",", kept.Select(p => Member(p.Name, p.Json))) + "}");
            }
            catch (JsonException ex)
            {
                var name = PropertyOf(ex.Path ?? "");
                if (kept.RemoveAll(p => p.Name == name) == 0)
                    throw;
                ignored.Add(name);
            }
        }
    }

    private static string Member(string name, string json) => $"\"{JsonEncodedText.Encode(name)}\":{json}";

    private static string OnlyStrings(JsonElement list, out int dropped)
    {
        if (list.ValueKind == JsonValueKind.Array)
        {
            var strings = list.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetRawText()).ToList();
            dropped = list.GetArrayLength() - strings.Count;
            return "[" + string.Join(",", strings) + "]";
        }
        var all = list.EnumerateObject().ToList();
        var members = all.Where(p => p.Value.ValueKind == JsonValueKind.String).Select(p => Member(p.Name, p.Value.GetRawText())).ToList();
        dropped = all.Count - members.Count;
        return "{" + string.Join(",", members) + "}";
    }

    /// <summary>The property of the whole object that a path like "$.Name.X" or "$.Name[2]" is in; empty if it is in none.</summary>
    private static string PropertyOf(string path)
    {
        if (!path.StartsWith("$.", StringComparison.Ordinal))
            return "";
        int end = path.IndexOfAny(['.', '['], 2);
        return end < 0 ? path[2..] : path[2..end];
    }
}
