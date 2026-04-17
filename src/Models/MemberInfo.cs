namespace ModSharpApiCatalog.Models;

public enum MemberKindTag
{
    Field,
    Property,
    Method,
    Event,
    Constructor,
    Indexer,
    Operator,
    EnumMember,
}

public sealed record MemberInfoModel
{
    public required string Name { get; init; }
    public required MemberKindTag Kind { get; init; }
    public required string Signature { get; init; }
    public IReadOnlyList<string> Modifiers { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Attributes { get; init; } = Array.Empty<string>();
    public string? Summary { get; init; }
    public int? SourceLine { get; init; }
    public bool IsObsolete { get; init; }
    public string? ObsoleteMessage { get; init; }
}
