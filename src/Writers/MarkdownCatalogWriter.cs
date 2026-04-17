using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using ModSharpApiCatalog.Abstractions;
using ModSharpApiCatalog.Models;

namespace ModSharpApiCatalog.Writers;

public sealed class MarkdownCatalogWriter : ICatalogWriter
{
    private static readonly string[] PriorityProjects =
    {
        "Sharp.Shared",
        "Sharp.Core",
        "Sharp.Extensions",
        "Sharp.Modules",
    };

    private readonly ILogger<MarkdownCatalogWriter> _logger;

    public MarkdownCatalogWriter(ILogger<MarkdownCatalogWriter> logger)
    {
        _logger = logger;
    }

    public async Task WriteAsync(
        IReadOnlyList<ProjectGroup> projects,
        CatalogMetadata metadata,
        string outputDirectory,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(outputDirectory);
        var projectsDir = Path.Combine(outputDirectory, "projects");
        var indexesDir = Path.Combine(outputDirectory, "indexes");
        var metaDir = Path.Combine(outputDirectory, ".meta");

        Directory.CreateDirectory(projectsDir);
        Directory.CreateDirectory(indexesDir);
        Directory.CreateDirectory(metaDir);

        var ordered = OrderProjects(projects);

        await WriteTopIndexAsync(outputDirectory, ordered, metadata, cancellationToken);

        foreach (var project in ordered)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await WriteProjectAsync(projectsDir, project, cancellationToken);
        }

        await WriteIndexByAttributeAsync(indexesDir, ordered, cancellationToken);
        await WriteIndexByInterfaceAsync(indexesDir, ordered, cancellationToken);
        await WriteEntryPointsAsync(indexesDir, ordered, cancellationToken);
        await WriteGeneratedTypesAsync(indexesDir, ordered, cancellationToken);

        await WriteMetadataAsync(metaDir, metadata, ordered, cancellationToken);
    }

    private static IReadOnlyList<ProjectGroup> OrderProjects(IReadOnlyList<ProjectGroup> projects)
    {
        int Priority(string name)
        {
            for (var i = 0; i < PriorityProjects.Length; i++)
            {
                if (name.StartsWith(PriorityProjects[i], StringComparison.Ordinal))
                {
                    return i;
                }
            }
            return int.MaxValue;
        }

        return projects
            .OrderBy(p => Priority(p.Name))
            .ThenBy(p => p.Name, StringComparer.Ordinal)
            .ToList();
    }

    private async Task WriteTopIndexAsync(
        string outputDir,
        IReadOnlyList<ProjectGroup> projects,
        CatalogMetadata metadata,
        CancellationToken ct)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# ModSharp API Catalog");
        sb.AppendLine();
        sb.AppendLine($"Source Commit: {metadata.SourceCommit}");
        sb.AppendLine();
        sb.AppendLine("> Generation timestamp is kept in `.meta/generated-at` (gitignored) to keep committed files stable across re-runs on the same source commit.");
        sb.AppendLine();
        sb.AppendLine("## For plugin authors (start here)");
        sb.AppendLine();
        sb.AppendLine("Start with Sharp.Shared when writing a plugin:");
        sb.AppendLine();
        sb.AppendLine("→ @projects/Sharp.Shared/_index.md");
        sb.AppendLine();
        sb.AppendLine("## Projects");
        sb.AppendLine();
        sb.AppendLine("| Project | Types | Generated | Details |");
        sb.AppendLine("|---|---|---|---|");

        foreach (var project in projects)
        {
            var typeCount = project.AllTypes.Count();
            var genCount = project.AllTypes.Count(t => t.IsGenerated);
            var bold = project.Name == "Sharp.Shared" ? "**" : "";
            sb.AppendLine($"| {bold}{project.Name}{bold} | {typeCount} | {genCount} | @projects/{project.Name}/_index.md |");
        }

        sb.AppendLine();
        sb.AppendLine("## Cross-cutting indexes");
        sb.AppendLine();
        sb.AppendLine("- By attribute: @indexes/by-attribute.md");
        sb.AppendLine("- By implemented interface: @indexes/by-interface.md");
        sb.AppendLine("- Entry points: @indexes/entry-points.md");
        sb.AppendLine("- Source-generator-emitted types: @indexes/generated-types.md");
        sb.AppendLine();
        sb.AppendLine("## Hand-maintained knowledge (outside this catalog)");
        sb.AppendLine();
        sb.AppendLine("- `../patterns/` — verified usage patterns");
        sb.AppendLine("- `../gotchas.md` — gotchas");
        sb.AppendLine();
        sb.AppendLine("## Statistics");
        sb.AppendLine();
        foreach (var (k, v) in metadata.Stats)
        {
            sb.AppendLine($"- {k}: {v}");
        }
        sb.AppendLine();

        await File.WriteAllTextAsync(
            Path.Combine(outputDir, "_index.md"),
            sb.ToString(),
            ct);
    }

    private async Task WriteProjectAsync(string projectsDir, ProjectGroup project, CancellationToken ct)
    {
        var projDir = Path.Combine(projectsDir, project.Name);
        Directory.CreateDirectory(projDir);
        var nsDir = Path.Combine(projDir, "namespaces");
        Directory.CreateDirectory(nsDir);

        var sb = new StringBuilder();
        sb.AppendLine($"# {project.Name}");
        sb.AppendLine();
        sb.AppendLine($"Csproj: `{project.CsprojPath}`");
        sb.AppendLine();
        sb.AppendLine($"- Namespaces: {project.Namespaces.Count}");
        sb.AppendLine($"- Public Types: {project.AllTypes.Count()}");
        sb.AppendLine($"- Generated Types: {project.AllTypes.Count(t => t.IsGenerated)}");
        sb.AppendLine();
        sb.AppendLine("## Namespaces");
        sb.AppendLine();
        foreach (var ns in project.Namespaces.OrderBy(n => n.Name, StringComparer.Ordinal))
        {
            var slug = SanitizeFileName(ns.Name.Length == 0 ? "_global" : ns.Name);
            var nsTypeCount = ns.Types.Count;
            var nsGenCount = ns.Types.Count(t => t.IsGenerated);
            sb.AppendLine($"- [{(ns.Name.Length == 0 ? "<global>" : ns.Name)}](namespaces/{slug}.md) · {nsTypeCount} types ({nsGenCount} generated)");
        }
        sb.AppendLine();

        await File.WriteAllTextAsync(
            Path.Combine(projDir, "_index.md"),
            sb.ToString(),
            ct);

        foreach (var ns in project.Namespaces)
        {
            var slug = SanitizeFileName(ns.Name.Length == 0 ? "_global" : ns.Name);
            var nsPath = Path.Combine(nsDir, slug + ".md");
            await File.WriteAllTextAsync(nsPath, BuildNamespaceMarkdown(project, ns), ct);
        }
    }

    private static string BuildNamespaceMarkdown(ProjectGroup project, NamespaceGroup ns)
    {
        var sb = new StringBuilder();
        var display = ns.Name.Length == 0 ? "<global>" : ns.Name;
        sb.AppendLine($"# {display}");
        sb.AppendLine();
        sb.AppendLine($"Project: {project.Name}");
        sb.AppendLine($"Types: {ns.Types.Count} ({ns.Types.Count(t => t.IsGenerated)} generated)");
        sb.AppendLine();

        foreach (var type in ns.Types)
        {
            AppendType(sb, type);
            sb.AppendLine();
        }

        return sb.ToString();
    }

    private static void AppendType(StringBuilder sb, TypeInfoModel t)
    {
        var kindWord = t.Kind switch
        {
            TypeKindTag.Class => "class",
            TypeKindTag.Interface => "interface",
            TypeKindTag.Struct => "struct",
            TypeKindTag.Enum => "enum",
            TypeKindTag.Record => "record",
            TypeKindTag.RecordStruct => "record struct",
            TypeKindTag.Delegate => "delegate",
            _ => "type",
        };

        var header = new StringBuilder();
        header.Append("### ").Append(kindWord).Append(' ').Append(t.Name);
        if (t.TypeParameters.Count > 0)
        {
            header.Append('<').Append(string.Join(", ", t.TypeParameters)).Append('>');
        }
        if (!string.IsNullOrEmpty(t.BaseType) || t.Interfaces.Count > 0)
        {
            var bases = new List<string>();
            if (!string.IsNullOrEmpty(t.BaseType)) bases.Add(t.BaseType!);
            bases.AddRange(t.Interfaces);
            header.Append(" : ").Append(string.Join(", ", bases));
        }
        sb.AppendLine(header.ToString());
        sb.AppendLine();

        sb.AppendLine($"- FullName: `{t.FullName}`");
        sb.AppendLine($"- Kind: {kindWord}");
        if (t.Modifiers.Count > 0)
        {
            sb.AppendLine($"- Modifiers: {string.Join(", ", t.Modifiers)}");
        }
        if (!string.IsNullOrEmpty(t.SourceFile))
        {
            var src = t.SourceLine.HasValue ? $"{t.SourceFile}:{t.SourceLine}" : t.SourceFile;
            sb.AppendLine($"- Source: {src}");
        }
        sb.AppendLine($"- Generated: {(t.IsGenerated ? "true" : "false")}");
        if (t.Attributes.Count > 0)
        {
            sb.AppendLine($"- Attributes: {string.Join(" ", t.Attributes.Select(a => $"`{a}`"))}");
        }
        if (t.TypeParameterConstraints.Count > 0)
        {
            foreach (var c in t.TypeParameterConstraints)
            {
                sb.AppendLine($"- Constraint: `{c}`");
            }
        }
        if (!string.IsNullOrEmpty(t.Summary))
        {
            sb.AppendLine($"- Summary: {t.Summary}");
        }
        if (!string.IsNullOrEmpty(t.DelegateSignature))
        {
            sb.AppendLine($"- Invoke: `{t.DelegateSignature}`");
        }
        sb.AppendLine();

        if (t.InheritanceChain.Count > 0)
        {
            var chain = string.Join(" → ", t.InheritanceChain.Append($"**{t.Name}**"));
            sb.AppendLine($"Inheritance: {chain}");
            sb.AppendLine();
        }

        var activeMembers = t.Members.Where(m => !m.IsObsolete).ToList();
        var obsoleteMembers = t.Members.Where(m => m.IsObsolete).ToList();

        AppendMemberSection(sb, "Constructors", activeMembers.Where(m => m.Kind == MemberKindTag.Constructor));
        AppendMemberSection(sb, "Fields", activeMembers.Where(m => m.Kind == MemberKindTag.Field));
        AppendMemberSection(sb, "Enum Members", activeMembers.Where(m => m.Kind == MemberKindTag.EnumMember));
        AppendMemberSection(sb, "Properties", activeMembers.Where(m => m.Kind == MemberKindTag.Property));
        AppendMemberSection(sb, "Indexers", activeMembers.Where(m => m.Kind == MemberKindTag.Indexer));
        AppendMemberSection(sb, "Methods", activeMembers.Where(m => m.Kind == MemberKindTag.Method));
        AppendMemberSection(sb, "Operators", activeMembers.Where(m => m.Kind == MemberKindTag.Operator));
        AppendMemberSection(sb, "Events", activeMembers.Where(m => m.Kind == MemberKindTag.Event));

        if (obsoleteMembers.Count > 0)
        {
            sb.AppendLine("#### Obsolete Members");
            foreach (var m in obsoleteMembers)
            {
                var line = m.SourceLine.HasValue ? $" [L:{m.SourceLine}]" : "";
                var msg = string.IsNullOrEmpty(m.ObsoleteMessage) ? "" : $" — {m.ObsoleteMessage}";
                sb.AppendLine($"- `{m.Signature}`{line}{msg}");
            }
            sb.AppendLine();
        }
    }

    private static void AppendMemberSection(StringBuilder sb, string title, IEnumerable<MemberInfoModel> members)
    {
        var list = members.ToList();
        if (list.Count == 0) return;

        sb.AppendLine($"#### {title}");
        foreach (var m in list)
        {
            var loc = m.SourceLine.HasValue ? $" [L:{m.SourceLine}]" : "";
            sb.AppendLine($"- `{m.Signature}`{loc}");
            if (m.Modifiers.Count > 0 && m.Modifiers.Any(mod => mod != "public"))
            {
                sb.AppendLine($"  - Modifiers: {string.Join(", ", m.Modifiers)}");
            }
            if (m.Attributes.Count > 0)
            {
                sb.AppendLine($"  - Attributes: {string.Join(" ", m.Attributes.Select(a => $"`{a}`"))}");
            }
            if (!string.IsNullOrEmpty(m.Summary))
            {
                sb.AppendLine($"  - Summary: {m.Summary}");
            }
        }
        sb.AppendLine();
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (var c in name)
        {
            sb.Append(invalid.Contains(c) ? '_' : c);
        }
        return sb.ToString();
    }

    private async Task WriteIndexByAttributeAsync(
        string indexesDir,
        IReadOnlyList<ProjectGroup> projects,
        CancellationToken ct)
    {
        var map = new SortedDictionary<string, List<(string Project, string Namespace, TypeInfoModel Type)>>(StringComparer.Ordinal);

        foreach (var p in projects)
        foreach (var ns in p.Namespaces)
        foreach (var t in ns.Types)
        foreach (var attr in t.Attributes)
        {
            if (!map.TryGetValue(attr, out var list))
            {
                list = new List<(string, string, TypeInfoModel)>();
                map[attr] = list;
            }
            list.Add((p.Name, ns.Name, t));
        }

        var sb = new StringBuilder();
        sb.AppendLine("# Index: by attribute");
        sb.AppendLine();
        sb.AppendLine("Types grouped by the attributes applied to them.");
        sb.AppendLine();

        foreach (var (attr, list) in map)
        {
            sb.AppendLine($"## `{attr}`");
            sb.AppendLine();
            foreach (var (proj, nsName, type) in list
                         .OrderBy(x => x.Project, StringComparer.Ordinal)
                         .ThenBy(x => x.Type.FullName, StringComparer.Ordinal))
            {
                var nsSlug = SanitizeFileName(nsName.Length == 0 ? "_global" : nsName);
                sb.AppendLine($"- `{type.FullName}` → @../projects/{proj}/namespaces/{nsSlug}.md");
            }
            sb.AppendLine();
        }

        await File.WriteAllTextAsync(Path.Combine(indexesDir, "by-attribute.md"), sb.ToString(), ct);
    }

    private async Task WriteIndexByInterfaceAsync(
        string indexesDir,
        IReadOnlyList<ProjectGroup> projects,
        CancellationToken ct)
    {
        var map = new SortedDictionary<string, List<(string Project, string Namespace, TypeInfoModel Type)>>(StringComparer.Ordinal);
        foreach (var p in projects)
        foreach (var ns in p.Namespaces)
        foreach (var t in ns.Types)
        foreach (var iface in t.Interfaces)
        {
            if (!map.TryGetValue(iface, out var list))
            {
                list = new List<(string, string, TypeInfoModel)>();
                map[iface] = list;
            }
            list.Add((p.Name, ns.Name, t));
        }

        var sb = new StringBuilder();
        sb.AppendLine("# Index: by implemented interface");
        sb.AppendLine();
        sb.AppendLine("Types grouped by each interface they implement.");
        sb.AppendLine();

        foreach (var (iface, list) in map)
        {
            sb.AppendLine($"## `{iface}`");
            sb.AppendLine();
            foreach (var (proj, nsName, type) in list
                         .OrderBy(x => x.Project, StringComparer.Ordinal)
                         .ThenBy(x => x.Type.FullName, StringComparer.Ordinal))
            {
                var nsSlug = SanitizeFileName(nsName.Length == 0 ? "_global" : nsName);
                sb.AppendLine($"- `{type.FullName}` → @../projects/{proj}/namespaces/{nsSlug}.md");
            }
            sb.AppendLine();
        }

        await File.WriteAllTextAsync(Path.Combine(indexesDir, "by-interface.md"), sb.ToString(), ct);
    }

    private async Task WriteEntryPointsAsync(
        string indexesDir,
        IReadOnlyList<ProjectGroup> projects,
        CancellationToken ct)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Entry points");
        sb.AppendLine();
        sb.AppendLine("Types that typically serve as the starting point for a plugin or module.");
        sb.AppendLine();

        // 1) Plugin/Service/Manager/Provider interfaces
        sb.AppendLine("## Plugin / Service / Manager / Provider Interfaces");
        sb.AppendLine();
        foreach (var p in projects)
        {
            var ifaces = p.AllTypes
                .Where(t => t.Kind == TypeKindTag.Interface)
                .Where(t => IsEntryPointInterface(t.Name))
                .OrderBy(t => t.FullName, StringComparer.Ordinal)
                .ToList();
            if (ifaces.Count == 0) continue;

            sb.AppendLine($"### {p.Name}");
            foreach (var i in ifaces)
            {
                var nsSlug = SanitizeFileName(i.Namespace.Length == 0 ? "_global" : i.Namespace);
                sb.AppendLine($"- `{i.FullName}` → @../projects/{p.Name}/namespaces/{nsSlug}.md");
            }
            sb.AppendLine();
        }

        // 2) PluginBase / ModuleBase-style
        sb.AppendLine("## Base Classes (PluginBase / ModuleBase etc.)");
        sb.AppendLine();
        foreach (var p in projects)
        {
            var bases = p.AllTypes
                .Where(t => t.Kind is TypeKindTag.Class)
                .Where(t => t.Name.EndsWith("Base", StringComparison.Ordinal)
                    && (t.Name.Contains("Plugin", StringComparison.Ordinal)
                        || t.Name.Contains("Module", StringComparison.Ordinal)))
                .OrderBy(t => t.FullName, StringComparer.Ordinal)
                .ToList();
            if (bases.Count == 0) continue;

            sb.AppendLine($"### {p.Name}");
            foreach (var b in bases)
            {
                var nsSlug = SanitizeFileName(b.Namespace.Length == 0 ? "_global" : b.Namespace);
                sb.AppendLine($"- `{b.FullName}` → @../projects/{p.Name}/namespaces/{nsSlug}.md");
            }
            sb.AppendLine();
        }

        // 3) Types with public static factory methods
        sb.AppendLine("## Types exposing public static factory methods");
        sb.AppendLine();
        foreach (var p in projects)
        {
            var factories = p.AllTypes
                .Where(HasStaticFactoryMethod)
                .OrderBy(t => t.FullName, StringComparer.Ordinal)
                .ToList();
            if (factories.Count == 0) continue;

            sb.AppendLine($"### {p.Name}");
            foreach (var f in factories)
            {
                var nsSlug = SanitizeFileName(f.Namespace.Length == 0 ? "_global" : f.Namespace);
                sb.AppendLine($"- `{f.FullName}` → @../projects/{p.Name}/namespaces/{nsSlug}.md");
            }
            sb.AppendLine();
        }

        await File.WriteAllTextAsync(Path.Combine(indexesDir, "entry-points.md"), sb.ToString(), ct);
    }

    private static bool IsEntryPointInterface(string name)
    {
        if (!name.StartsWith("I", StringComparison.Ordinal)) return false;
        if (name.Length < 3) return false;
        return name.EndsWith("Plugin", StringComparison.Ordinal)
            || name.EndsWith("Service", StringComparison.Ordinal)
            || name.EndsWith("Manager", StringComparison.Ordinal)
            || name.EndsWith("Provider", StringComparison.Ordinal)
            || name.EndsWith("Module", StringComparison.Ordinal);
    }

    private static bool HasStaticFactoryMethod(TypeInfoModel t)
    {
        if (t.Kind != TypeKindTag.Class && t.Kind != TypeKindTag.Struct && t.Kind != TypeKindTag.Record) return false;
        foreach (var m in t.Members)
        {
            if (m.Kind != MemberKindTag.Method) continue;
            if (!m.Modifiers.Contains("static", StringComparer.Ordinal)) continue;
            if (!m.Modifiers.Contains("public", StringComparer.Ordinal)) continue;
            if (m.Name.StartsWith("Create", StringComparison.Ordinal)
                || m.Name.StartsWith("From", StringComparison.Ordinal)
                || m.Name.StartsWith("Of", StringComparison.Ordinal)
                || m.Name.StartsWith("Build", StringComparison.Ordinal)
                || m.Name.StartsWith("New", StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    private async Task WriteGeneratedTypesAsync(
        string indexesDir,
        IReadOnlyList<ProjectGroup> projects,
        CancellationToken ct)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Source-generator-emitted types");
        sb.AppendLine();
        sb.AppendLine("Public types produced by ModSharp's Source Generators.");
        sb.AppendLine("Includes protobuf message stubs and entity metadata that plugins routinely consume.");
        sb.AppendLine();

        var total = 0;
        foreach (var p in projects)
        {
            var generated = p.AllTypes.Where(t => t.IsGenerated).ToList();
            if (generated.Count == 0) continue;
            total += generated.Count;

            sb.AppendLine($"## {p.Name} ({generated.Count})");
            sb.AppendLine();
            foreach (var nsGroup in generated
                         .GroupBy(t => t.Namespace)
                         .OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                var nsSlug = SanitizeFileName(nsGroup.Key.Length == 0 ? "_global" : nsGroup.Key);
                var nsName = nsGroup.Key.Length == 0 ? "<global>" : nsGroup.Key;
                sb.AppendLine($"### {nsName}");
                foreach (var t in nsGroup.OrderBy(t => t.FullName, StringComparer.Ordinal))
                {
                    sb.Append($"- `{t.FullName}` → @../projects/{p.Name}/namespaces/{nsSlug}.md");
                    if (!string.IsNullOrEmpty(t.Summary))
                    {
                        sb.Append($" — {t.Summary}");
                    }
                    sb.AppendLine();
                }
                sb.AppendLine();
            }
        }

        if (total == 0)
        {
            sb.AppendLine("(None found — ModSharp may not have been built before catalog generation.)");
            sb.AppendLine();
            _logger.LogWarning("No generated types found. Was ModSharp built before catalog generation?");
        }

        await File.WriteAllTextAsync(Path.Combine(indexesDir, "generated-types.md"), sb.ToString(), ct);
    }

    private async Task WriteMetadataAsync(
        string metaDir,
        CatalogMetadata metadata,
        IReadOnlyList<ProjectGroup> projects,
        CancellationToken ct)
    {
        await File.WriteAllTextAsync(
            Path.Combine(metaDir, "source-commit"),
            metadata.SourceCommit + "\n",
            ct);
        await File.WriteAllTextAsync(
            Path.Combine(metaDir, "source-hash"),
            metadata.SourceHash + "\n",
            ct);
        await File.WriteAllTextAsync(
            Path.Combine(metaDir, "generated-at"),
            metadata.GeneratedAtUtc.ToString("yyyy-MM-ddTHH:mm:ssZ") + "\n",
            ct);

        var stats = new Dictionary<string, object>(metadata.Stats);
        await File.WriteAllTextAsync(
            Path.Combine(metaDir, "stats.json"),
            JsonSerializer.Serialize(stats, new JsonSerializerOptions { WriteIndented = true }),
            ct);
    }
}
