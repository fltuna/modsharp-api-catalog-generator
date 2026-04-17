namespace ModSharpApiCatalog.Models;

public enum TypeKindTag
{
    Class,
    Interface,
    Struct,
    Enum,
    Record,
    RecordStruct,
    Delegate,
}

public sealed record TypeInfoModel
{
    public required string FullName { get; init; }
    public required string Name { get; init; }
    public required string Namespace { get; init; }
    public required string ProjectName { get; init; }
    public required TypeKindTag Kind { get; init; }
    public IReadOnlyList<string> Modifiers { get; init; } = Array.Empty<string>();
    public string? BaseType { get; init; }
    public IReadOnlyList<string> Interfaces { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Attributes { get; init; } = Array.Empty<string>();
    public string? Summary { get; init; }
    public string? SourceFile { get; init; }
    public int? SourceLine { get; init; }
    public bool IsGenerated { get; init; }
    public IReadOnlyList<MemberInfoModel> Members { get; init; } = Array.Empty<MemberInfoModel>();
    public IReadOnlyList<string> TypeParameters { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> TypeParameterConstraints { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> InheritanceChain { get; init; } = Array.Empty<string>();
    public string? DelegateSignature { get; init; }
}
