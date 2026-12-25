using System.Text.Json;
using System.Text.Json.Serialization;

namespace RaiderLite.Core.Tunes;

/// <summary>Why a revision can't be edited in place.</summary>
public enum LockReason { None, First, HasChildren }

/// <summary>Whether a revision's image is still the one RaiderLite last saved or imported.</summary>
public enum ImageState { Ok, Missing, Changed }

/// <summary>
/// One complete image of a car, with its notes and files, in its own folder of the car. Revisions
/// are changed through their <see cref="Car"/>, which saves its index after every change.
/// </summary>
public sealed class Revision
{
    /// <summary><see cref="Parent"/> of a revision that isn't based on another.</summary>
    public const int NoParent = -1;

    private Car? _car;

    [JsonConstructor]
    internal Revision()
    {
    }

    /// <summary>Unique within the car, in order of creation; 0 is stock.</summary>
    [JsonInclude]
    public int Number { get; internal set; }

    /// <summary>The revision's folder name, inside the car's folder.</summary>
    [JsonInclude]
    public string Folder { get; internal set; } = "";

    /// <summary>The image's file name, inside <see cref="Folder"/>.</summary>
    [JsonInclude]
    public string Image { get; internal set; } = "";

    /// <summary>SHA-256 of the image as last saved or imported (lower-case hex).</summary>
    [JsonInclude]
    public string Sha256 { get; internal set; } = "";

    [JsonInclude]
    public DateTime Created { get; internal set; }

    /// <summary>The number of the revision this one was based on, or <see cref="NoParent"/> (stock).</summary>
    [JsonIgnore]
    public int Parent { get; internal set; } = NoParent;

    /// <summary><see cref="Parent"/> as the index has it: left out when there is none.</summary>
    [JsonInclude]
    [JsonPropertyName("parent")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    internal IndexedParent StoredParent
    {
        get => Parent == NoParent ? default : new IndexedParent(true, Parent);
        set => Parent = value.Exists ? value.Number : NoParent;
    }

    [JsonInclude]
    public string Label { get; internal set; } = "";

    /// <summary>The reason it was rejected ("too lean"), or null.</summary>
    [JsonInclude]
    public string? Rejected { get; internal set; }

    [JsonInclude]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Hidden { get; internal set; }

    /// <summary>Where an imported revision came from, relative to the imported folder.</summary>
    [JsonInclude]
    public string? ImportedFrom { get; internal set; }

    [JsonIgnore]
    public Car Car
    {
        get => _car ?? throw new InvalidOperationException($"Revision {Number} has no car yet.");
        internal set => _car = value;
    }

    [JsonIgnore]
    public string FolderPath => Path.Combine(Car.Folder, Folder);

    [JsonIgnore]
    public string ImagePath => Path.Combine(FolderPath, Image);

    [JsonIgnore]
    public string NotesPath => Path.Combine(FolderPath, Car.NotesFileName);

    public override string ToString() => string.IsNullOrEmpty(Label) ? $"{Number:000}" : $"{Number:000} {Label}";
}

/// <summary>A parent's number in the index. The default is "none", which isn't written (0 is stock, a real parent).</summary>
[JsonConverter(typeof(Converter))]
internal readonly record struct IndexedParent(bool Exists, int Number)
{
    private sealed class Converter : JsonConverter<IndexedParent>
    {
        public override bool HandleNull => true;

        public override IndexedParent Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.Null ? default : new IndexedParent(true, reader.GetInt32());

        public override void Write(Utf8JsonWriter writer, IndexedParent value, JsonSerializerOptions options) =>
            writer.WriteNumberValue(value.Number);
    }
}
