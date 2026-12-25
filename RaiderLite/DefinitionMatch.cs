using RaiderLite.Core.Definitions;

namespace RaiderLite;

/// <summary>A definition, and the file it is in.</summary>
public sealed record DefinitionMatch(DefinitionDocument Doc, RomDefinitionInfo Info);
