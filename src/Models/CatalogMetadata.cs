namespace ModSharpApiCatalog.Models;

public sealed record CatalogMetadata
{
    public required string SourceCommit { get; init; }
    public required DateTime GeneratedAtUtc { get; init; }
    public required string SourceHash { get; init; }
    public required IReadOnlyDictionary<string, object> Stats { get; init; }
}
