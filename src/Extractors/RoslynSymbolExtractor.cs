using System.Collections.Immutable;
using System.Xml;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging;
using ModSharpApiCatalog.Abstractions;
using ModSharpApiCatalog.Models;

namespace ModSharpApiCatalog.Extractors;

public sealed class RoslynSymbolExtractor : ISymbolExtractor
{
    private readonly ILogger<RoslynSymbolExtractor> _logger;

    private static readonly SymbolDisplayFormat FullNameFormat = new(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Omitted,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters);

    private static readonly SymbolDisplayFormat TypeRefFormat = new(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Omitted,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        miscellaneousOptions:
            SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers |
            SymbolDisplayMiscellaneousOptions.UseSpecialTypes);

    private static readonly SymbolDisplayFormat SignatureFormat = new(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Omitted,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters | SymbolDisplayGenericsOptions.IncludeTypeConstraints | SymbolDisplayGenericsOptions.IncludeVariance,
        memberOptions:
            SymbolDisplayMemberOptions.IncludeParameters |
            SymbolDisplayMemberOptions.IncludeType |
            SymbolDisplayMemberOptions.IncludeContainingType |
            SymbolDisplayMemberOptions.IncludeModifiers |
            SymbolDisplayMemberOptions.IncludeConstantValue |
            SymbolDisplayMemberOptions.IncludeRef,
        parameterOptions:
            SymbolDisplayParameterOptions.IncludeName |
            SymbolDisplayParameterOptions.IncludeType |
            SymbolDisplayParameterOptions.IncludeParamsRefOut |
            SymbolDisplayParameterOptions.IncludeDefaultValue |
            SymbolDisplayParameterOptions.IncludeOptionalBrackets,
        miscellaneousOptions:
            SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers |
            SymbolDisplayMiscellaneousOptions.UseSpecialTypes |
            SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    public RoslynSymbolExtractor(ILogger<RoslynSymbolExtractor> logger)
    {
        _logger = logger;
    }

    public async Task<ProjectGroup> ExtractAsync(Project project, string? sourceRoot, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Extracting symbols from {Project}", project.Name);

        var compilation = await project.GetCompilationAsync(cancellationToken);
        if (compilation is null)
        {
            _logger.LogWarning("No compilation for {Project}", project.Name);
            return new ProjectGroup { Name = project.Name, CsprojPath = project.FilePath ?? "" };
        }

        // Include Source Generator output: run generators explicitly if there are any
        // analyzer references carrying ISourceGenerators.
        var compilationWithGenerators = await EnsureGeneratorsAsync(project, compilation, cancellationToken);

        var types = new List<TypeInfoModel>();
        WalkNamespace(compilationWithGenerators.Assembly.GlobalNamespace, project.Name, sourceRoot, types, cancellationToken);

        var grouped = types
            .GroupBy(t => t.Namespace, StringComparer.Ordinal)
            .Select(g => new NamespaceGroup
            {
                Name = g.Key,
                Types = g.OrderBy(t => t.FullName, StringComparer.Ordinal).ToList(),
            })
            .OrderBy(ns => ns.Name, StringComparer.Ordinal)
            .ToList();

        return new ProjectGroup
        {
            Name = project.Name,
            CsprojPath = project.FilePath ?? string.Empty,
            Namespaces = grouped,
        };
    }

    private async Task<Compilation> EnsureGeneratorsAsync(Project project, Compilation compilation, CancellationToken ct)
    {
        try
        {
            var generators = project.AnalyzerReferences
                .SelectMany(r => r.GetGenerators(LanguageNames.CSharp))
                .ToImmutableArray();

            if (generators.IsEmpty)
            {
                return compilation;
            }

            _logger.LogInformation("Running {Count} source generator(s) for {Project}",
                generators.Length, project.Name);

            var driver = CSharpGeneratorDriver.Create(
                generators: generators,
                additionalTexts: project.AdditionalDocuments.Select(d => (Microsoft.CodeAnalysis.AdditionalText)new InMemoryAdditionalText(d)).ToImmutableArray(),
                parseOptions: (CSharpParseOptions)project.ParseOptions!);

            driver = (CSharpGeneratorDriver)driver.RunGeneratorsAndUpdateCompilation(
                compilation, out var updated, out var diagnostics, ct);

            foreach (var d in diagnostics.Where(x => x.Severity >= DiagnosticSeverity.Warning))
            {
                _logger.LogWarning("Generator: {Diag}", d.GetMessage());
            }

            return updated;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Source generator execution failed for {Project}; using original compilation",
                project.Name);
            return compilation;
        }
    }

    private void WalkNamespace(
        INamespaceSymbol ns,
        string projectName,
        string? sourceRoot,
        List<TypeInfoModel> sink,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        foreach (var member in ns.GetMembers())
        {
            switch (member)
            {
                case INamespaceSymbol child:
                    WalkNamespace(child, projectName, sourceRoot, sink, ct);
                    break;
                case INamedTypeSymbol type:
                    WalkType(type, projectName, sourceRoot, sink, ct);
                    break;
            }
        }
    }

    private void WalkType(
        INamedTypeSymbol type,
        string projectName,
        string? sourceRoot,
        List<TypeInfoModel> sink,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        if (!IsAccessible(type))
        {
            return;
        }

        if (type.TypeKind == TypeKind.Error)
        {
            return;
        }

        // Skip only if defined solely inside excluded paths; generator-emitted syntax
        // (which does not correspond to a disk file) is always kept.
        if (IsInExcludedPath(type))
        {
            return;
        }

        sink.Add(BuildTypeInfo(type, projectName, sourceRoot));

        foreach (var nested in type.GetTypeMembers())
        {
            WalkType(nested, projectName, sourceRoot, sink, ct);
        }
    }

    private static bool IsAccessible(INamedTypeSymbol type)
    {
        // public, protected, protected internal are visible to library consumers.
        return type.DeclaredAccessibility is Accessibility.Public
            or Accessibility.Protected
            or Accessibility.ProtectedOrInternal
            or Accessibility.ProtectedAndInternal;
    }

    private static bool IsAccessibleMember(ISymbol symbol)
    {
        return symbol.DeclaredAccessibility is Accessibility.Public
            or Accessibility.Protected
            or Accessibility.ProtectedOrInternal;
    }

    private static bool IsInExcludedPath(INamedTypeSymbol type)
    {
        if (type.DeclaringSyntaxReferences.IsDefaultOrEmpty)
        {
            return false; // metadata type or generator without tree; keep
        }

        foreach (var reference in type.DeclaringSyntaxReferences)
        {
            var path = reference.SyntaxTree.FilePath ?? string.Empty;
            var norm = path.Replace('\\', '/');
            if (norm.Contains("/Tests/", StringComparison.OrdinalIgnoreCase)
                || norm.Contains("/test/", StringComparison.OrdinalIgnoreCase)
                || norm.Contains(".Tests.", StringComparison.Ordinal)
                || norm.Contains(".Test.", StringComparison.Ordinal)
                || norm.Contains("/docfx/", StringComparison.OrdinalIgnoreCase)
                || norm.Contains("/.asset/", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            return false;
        }
        return type.DeclaringSyntaxReferences.Length > 0;
    }

    private TypeInfoModel BuildTypeInfo(INamedTypeSymbol type, string projectName, string? sourceRoot)
    {
        var (file, line) = GetPrimaryLocation(type);
        var isGenerated = DetermineIsGenerated(type, file);

        var members = new List<MemberInfoModel>();
        foreach (var m in type.GetMembers())
        {
            // Skip compiler-synthesized members (default ctors without source, enum value__,
            // record-clone helpers). These have IsImplicitlyDeclared = true because the
            // compiler synthesized them with no syntax reference — NOT because they came
            // from a Source Generator. Source Generator output has real syntax and is kept.
            if (m.IsImplicitlyDeclared)
            {
                continue;
            }

            if (!IsAccessibleMember(m))
            {
                continue;
            }

            var mi = BuildMemberInfo(m);
            if (mi != null) members.Add(mi);
        }

        members.Sort(static (a, b) =>
        {
            var k = a.Kind.CompareTo(b.Kind);
            if (k != 0) return k;
            return string.CompareOrdinal(a.Signature, b.Signature);
        });

        var kind = MapKind(type);
        var baseType = type.BaseType is { SpecialType: not SpecialType.System_Object } bt
            ? bt.ToDisplayString(TypeRefFormat)
            : null;

        var interfaces = type.Interfaces
            .Select(i => i.ToDisplayString(TypeRefFormat))
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToList();

        var attributes = type.GetAttributes()
            .Select(FormatAttribute)
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToList();

        var modifiers = GetTypeModifiers(type);

        var typeParams = type.TypeParameters.Select(tp => tp.Name).ToList();
        var constraints = type.TypeParameters
            .Select(FormatTypeParameterConstraint)
            .Where(s => !string.IsNullOrEmpty(s))
            .Select(s => s!)
            .ToList();

        var chain = new List<string>();
        var cur = type.BaseType;
        while (cur is not null)
        {
            chain.Add(cur.ToDisplayString(TypeRefFormat));
            if (cur.SpecialType == SpecialType.System_Object) break;
            cur = cur.BaseType;
        }
        chain.Reverse();

        string? delegateSig = null;
        if (type.TypeKind == TypeKind.Delegate && type.DelegateInvokeMethod is { } inv)
        {
            delegateSig = inv.ToDisplayString(SignatureFormat);
        }

        return new TypeInfoModel
        {
            FullName = type.ToDisplayString(FullNameFormat),
            Name = type.Name,
            Namespace = (type.ContainingNamespace is null || type.ContainingNamespace.IsGlobalNamespace)
                ? string.Empty
                : type.ContainingNamespace.ToDisplayString(),
            ProjectName = projectName,
            Kind = kind,
            Modifiers = modifiers,
            BaseType = baseType,
            Interfaces = interfaces,
            Attributes = attributes,
            Summary = ExtractSummary(type),
            SourceFile = RelativePath(file, sourceRoot),
            SourceLine = line,
            IsGenerated = isGenerated,
            Members = members,
            TypeParameters = typeParams,
            TypeParameterConstraints = constraints,
            InheritanceChain = chain,
            DelegateSignature = delegateSig,
        };
    }

    private static MemberInfoModel? BuildMemberInfo(ISymbol member)
    {
        var (_, line) = GetPrimaryLocationSymbol(member);
        var attrs = member.GetAttributes().Select(FormatAttribute).OrderBy(s => s, StringComparer.Ordinal).ToList();
        var isObsolete = member.GetAttributes().Any(a => a.AttributeClass?.Name is "ObsoleteAttribute");
        string? obsoleteMsg = null;
        if (isObsolete)
        {
            var attr = member.GetAttributes().FirstOrDefault(a => a.AttributeClass?.Name is "ObsoleteAttribute");
            obsoleteMsg = attr?.ConstructorArguments.FirstOrDefault().Value as string;
        }

        return member switch
        {
            IFieldSymbol f when !f.IsImplicitlyDeclared && !f.IsBackingField() => new MemberInfoModel
            {
                Name = f.Name,
                Kind = f.ContainingType.TypeKind == TypeKind.Enum ? MemberKindTag.EnumMember : MemberKindTag.Field,
                Signature = f.ToDisplayString(SignatureFormat),
                Modifiers = GetMemberModifiers(f),
                Attributes = attrs,
                Summary = ExtractSummary(f),
                SourceLine = line,
                IsObsolete = isObsolete,
                ObsoleteMessage = obsoleteMsg,
            },
            IPropertySymbol p => new MemberInfoModel
            {
                Name = p.IsIndexer ? "this[]" : p.Name,
                Kind = p.IsIndexer ? MemberKindTag.Indexer : MemberKindTag.Property,
                Signature = p.ToDisplayString(SignatureFormat),
                Modifiers = GetMemberModifiers(p),
                Attributes = attrs,
                Summary = ExtractSummary(p),
                SourceLine = line,
                IsObsolete = isObsolete,
                ObsoleteMessage = obsoleteMsg,
            },
            IMethodSymbol m when m.MethodKind is MethodKind.Ordinary
                or MethodKind.UserDefinedOperator or MethodKind.Conversion
                or MethodKind.LocalFunction => new MemberInfoModel
            {
                Name = m.Name,
                Kind = m.MethodKind is MethodKind.UserDefinedOperator or MethodKind.Conversion
                    ? MemberKindTag.Operator
                    : MemberKindTag.Method,
                Signature = m.ToDisplayString(SignatureFormat),
                Modifiers = GetMemberModifiers(m),
                Attributes = attrs,
                Summary = ExtractSummary(m),
                SourceLine = line,
                IsObsolete = isObsolete,
                ObsoleteMessage = obsoleteMsg,
            },
            IMethodSymbol m when m.MethodKind is MethodKind.Constructor or MethodKind.StaticConstructor => new MemberInfoModel
            {
                Name = m.ContainingType.Name,
                Kind = MemberKindTag.Constructor,
                Signature = m.ToDisplayString(SignatureFormat),
                Modifiers = GetMemberModifiers(m),
                Attributes = attrs,
                Summary = ExtractSummary(m),
                SourceLine = line,
                IsObsolete = isObsolete,
                ObsoleteMessage = obsoleteMsg,
            },
            IEventSymbol e => new MemberInfoModel
            {
                Name = e.Name,
                Kind = MemberKindTag.Event,
                Signature = e.ToDisplayString(SignatureFormat),
                Modifiers = GetMemberModifiers(e),
                Attributes = attrs,
                Summary = ExtractSummary(e),
                SourceLine = line,
                IsObsolete = isObsolete,
                ObsoleteMessage = obsoleteMsg,
            },
            _ => null,
        };
    }

    private static TypeKindTag MapKind(INamedTypeSymbol t) => t.TypeKind switch
    {
        TypeKind.Interface => TypeKindTag.Interface,
        TypeKind.Enum => TypeKindTag.Enum,
        TypeKind.Delegate => TypeKindTag.Delegate,
        TypeKind.Struct when t.IsRecord => TypeKindTag.RecordStruct,
        TypeKind.Struct => TypeKindTag.Struct,
        TypeKind.Class when t.IsRecord => TypeKindTag.Record,
        _ => TypeKindTag.Class,
    };

    private static IReadOnlyList<string> GetTypeModifiers(INamedTypeSymbol t)
    {
        var list = new List<string>();
        list.Add(AccessibilityString(t.DeclaredAccessibility));
        if (t.IsStatic) list.Add("static");
        if (t.IsAbstract && t.TypeKind != TypeKind.Interface) list.Add("abstract");
        if (t.IsSealed && t.TypeKind != TypeKind.Enum && t.TypeKind != TypeKind.Struct) list.Add("sealed");
        if (t.IsReadOnly) list.Add("readonly");
        if (t.IsRefLikeType) list.Add("ref");
        if (IsPartial(t)) list.Add("partial");
        return list;
    }

    private static IReadOnlyList<string> GetMemberModifiers(ISymbol s)
    {
        var list = new List<string>();
        list.Add(AccessibilityString(s.DeclaredAccessibility));
        if (s.IsStatic) list.Add("static");
        if (s.IsAbstract) list.Add("abstract");
        if (s.IsVirtual) list.Add("virtual");
        if (s.IsOverride) list.Add("override");
        if (s.IsSealed) list.Add("sealed");
        if (s is IMethodSymbol m)
        {
            if (m.IsAsync) list.Add("async");
            if (m.IsExtensionMethod) list.Add("this");
            if (m.IsReadOnly) list.Add("readonly");
        }
        if (s is IPropertySymbol p && p.IsReadOnly) list.Add("readonly");
        if (s is IFieldSymbol f)
        {
            if (f.IsReadOnly) list.Add("readonly");
            if (f.IsConst) list.Add("const");
            if (f.IsVolatile) list.Add("volatile");
        }
        return list;
    }

    private static bool IsPartial(INamedTypeSymbol t)
    {
        // Heuristic: multiple declaring syntax refs means it was declared partial.
        return t.DeclaringSyntaxReferences.Length > 1;
    }

    private static string AccessibilityString(Accessibility a) => a switch
    {
        Accessibility.Public => "public",
        Accessibility.Protected => "protected",
        Accessibility.Internal => "internal",
        Accessibility.ProtectedOrInternal => "protected internal",
        Accessibility.ProtectedAndInternal => "private protected",
        Accessibility.Private => "private",
        _ => "",
    };

    private static string FormatAttribute(AttributeData a)
    {
        var name = a.AttributeClass?.Name ?? "?";
        if (name.EndsWith("Attribute", StringComparison.Ordinal))
        {
            name = name[..^"Attribute".Length];
        }

        var args = new List<string>();
        foreach (var arg in a.ConstructorArguments)
        {
            args.Add(FormatConstant(arg));
        }
        foreach (var named in a.NamedArguments)
        {
            args.Add($"{named.Key} = {FormatConstant(named.Value)}");
        }

        if (args.Count == 0)
        {
            return $"[{name}]";
        }
        return $"[{name}({string.Join(", ", args)})]";
    }

    private static string FormatConstant(TypedConstant c)
    {
        if (c.IsNull) return "null";
        if (c.Kind == TypedConstantKind.Array)
        {
            var items = c.Values.Select(FormatConstant);
            return "{ " + string.Join(", ", items) + " }";
        }
        if (c.Value is string s) return "\"" + s.Replace("\"", "\\\"") + "\"";
        if (c.Value is bool b) return b ? "true" : "false";
        return c.Value?.ToString() ?? "";
    }

    private static string FormatTypeParameterConstraint(ITypeParameterSymbol tp)
    {
        var parts = new List<string>();
        if (tp.HasReferenceTypeConstraint) parts.Add("class");
        if (tp.HasValueTypeConstraint) parts.Add("struct");
        if (tp.HasUnmanagedTypeConstraint) parts.Add("unmanaged");
        if (tp.HasNotNullConstraint) parts.Add("notnull");
        foreach (var t in tp.ConstraintTypes)
        {
            parts.Add(t.ToDisplayString(TypeRefFormat));
        }
        if (tp.HasConstructorConstraint) parts.Add("new()");

        return parts.Count == 0 ? "" : $"where {tp.Name} : {string.Join(", ", parts)}";
    }

    private static (string? file, int? line) GetPrimaryLocation(INamedTypeSymbol type)
    {
        return GetPrimaryLocationSymbol(type);
    }

    private static (string? file, int? line) GetPrimaryLocationSymbol(ISymbol symbol)
    {
        var loc = symbol.Locations.FirstOrDefault(l => l.IsInSource);
        if (loc is null) return (null, null);
        var line = loc.GetLineSpan().StartLinePosition.Line + 1;
        return (loc.SourceTree?.FilePath, line);
    }

    private static bool DetermineIsGenerated(INamedTypeSymbol type, string? file)
    {
        if (!string.IsNullOrEmpty(file))
        {
            var norm = file.Replace('\\', '/').ToLowerInvariant();
            if (norm.EndsWith(".g.cs", StringComparison.Ordinal)
                || norm.EndsWith(".generated.cs", StringComparison.Ordinal)
                || norm.Contains("/generated/", StringComparison.Ordinal))
            {
                return true;
            }
        }

        foreach (var a in type.GetAttributes())
        {
            var n = a.AttributeClass?.Name;
            if (n is "GeneratedCodeAttribute" or "CompilerGeneratedAttribute")
            {
                return true;
            }
        }

        // Heuristic: symbol with no DeclaringSyntaxReferences file typically comes from
        // a source generator output path. Leave unmarked if file-less but present in source.
        return false;
    }

    private static string? RelativePath(string? file, string? sourceRoot)
    {
        if (string.IsNullOrEmpty(file)) return null;
        if (string.IsNullOrEmpty(sourceRoot)) return file;
        try
        {
            var rel = Path.GetRelativePath(Path.GetFullPath(sourceRoot), Path.GetFullPath(file));
            return rel.Replace('\\', '/');
        }
        catch
        {
            return file;
        }
    }

    private static string? ExtractSummary(ISymbol symbol)
    {
        var xml = symbol.GetDocumentationCommentXml(expandIncludes: false);
        if (string.IsNullOrWhiteSpace(xml)) return null;
        try
        {
            var doc = new XmlDocument();
            doc.LoadXml(xml);
            var node = doc.SelectSingleNode("//summary");
            if (node is null) return null;
            var text = node.InnerText.Trim();
            // First non-empty line only.
            var line = text.Split('\n')
                .Select(l => l.Trim())
                .FirstOrDefault(l => !string.IsNullOrEmpty(l));
            return string.IsNullOrEmpty(line) ? null : line;
        }
        catch
        {
            return null;
        }
    }
}

internal static class FieldSymbolExtensions
{
    public static bool IsBackingField(this IFieldSymbol f)
    {
        if (f.AssociatedSymbol is IPropertySymbol) return true;
        if (f.AssociatedSymbol is IEventSymbol) return true;
        return false;
    }
}

internal sealed class InMemoryAdditionalText : AdditionalText
{
    private readonly TextDocument _doc;
    public InMemoryAdditionalText(TextDocument doc) { _doc = doc; }
    public override string Path => _doc.FilePath ?? _doc.Name;
    public override SourceText? GetText(CancellationToken cancellationToken = default)
        => _doc.GetTextAsync(cancellationToken).GetAwaiter().GetResult();
}
