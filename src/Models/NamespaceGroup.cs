namespace ModSharpApiCatalog.Models;

public sealed record NamespaceGroup
{
    public required string Name { get; init; }
    public IReadOnlyList<TypeInfoModel> Types { get; init; } = Array.Empty<TypeInfoModel>();
}
