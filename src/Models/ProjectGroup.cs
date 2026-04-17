namespace ModSharpApiCatalog.Models;

public sealed record ProjectGroup
{
    public required string Name { get; init; }
    public required string CsprojPath { get; init; }
    public IReadOnlyList<NamespaceGroup> Namespaces { get; init; } = Array.Empty<NamespaceGroup>();

    public IEnumerable<TypeInfoModel> AllTypes => Namespaces.SelectMany(n => n.Types);
}
