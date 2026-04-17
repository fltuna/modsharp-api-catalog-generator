using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using ModSharpApiCatalog.Abstractions;
using ModSharpApiCatalog.Cli;
using ModSharpApiCatalog.Models;

namespace ModSharpApiCatalog.Generation;

public sealed class CatalogGenerator : ICatalogGenerator
{
    private readonly ISolutionLoader _loader;
    private readonly ISymbolExtractor _extractor;
    private readonly ICatalogWriter _writer;
    private readonly IDiffDetector _diff;
    private readonly ILogger<CatalogGenerator> _logger;

    public CatalogGenerator(
        ISolutionLoader loader,
        ISymbolExtractor extractor,
        ICatalogWriter writer,
        IDiffDetector diff,
        ILogger<CatalogGenerator> logger)
    {
        _loader = loader;
        _extractor = extractor;
        _writer = writer;
        _diff = diff;
        _logger = logger;
    }

    public async Task<int> GenerateAsync(CliOptions options, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(options.SolutionPath)
            && string.IsNullOrEmpty(options.ScanDirectory)
            && options.ProjectPaths.Count == 0)
        {
            _logger.LogError("One of --solution, --scan, or --project must be specified.");
            return 2;
        }

        Directory.CreateDirectory(options.OutputDirectory);

        var loadOpts = new LoadOptions
        {
            SolutionPath = options.SolutionPath,
            ScanDirectory = options.ScanDirectory,
            ProjectPaths = options.ProjectPaths,
        };

        var projects = await _loader.LoadAsync(loadOpts, cancellationToken);
        if (projects.Count == 0)
        {
            _logger.LogError("No projects loaded.");
            return 3;
        }

        var sourceRoot = options.SourceRoot
            ?? options.ScanDirectory
            ?? (options.SolutionPath is { } sln ? Path.GetDirectoryName(sln) : null);

        var groups = new List<ProjectGroup>();
        foreach (var project in projects)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var group = await _extractor.ExtractAsync(project, sourceRoot, cancellationToken);
                groups.Add(group);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Extraction failed for {Project}", project.Name);
            }
        }

        var metaDir = Path.Combine(options.OutputDirectory, ".meta");
        Directory.CreateDirectory(metaDir);
        var snapshotPath = Path.Combine(metaDir, "snapshot.json");

        var diffResult = await _diff.DetectAsync(snapshotPath, groups, cancellationToken);

        var metadata = BuildMetadata(groups, sourceRoot);

        await _writer.WriteAsync(groups, metadata, options.OutputDirectory, cancellationToken);

        await _diff.SaveSnapshotAsync(snapshotPath, groups, cancellationToken);

        if (diffResult.HasChanges)
        {
            await WriteChangelogAsync(options.OutputDirectory, diffResult, metadata, cancellationToken);
        }

        _logger.LogInformation(
            "Done. Projects: {Projects}, Types: {Types} (generated {Gen}). Diff: +{Added} -{Removed} ~{Modified}",
            groups.Count,
            groups.Sum(g => g.AllTypes.Count()),
            groups.Sum(g => g.AllTypes.Count(t => t.IsGenerated)),
            diffResult.AddedTypes.Count,
            diffResult.RemovedTypes.Count,
            diffResult.ModifiedTypes.Count);

        return 0;
    }

    private static CatalogMetadata BuildMetadata(IReadOnlyList<ProjectGroup> groups, string? sourceRoot)
    {
        var sourceCommit = ResolveCommit(sourceRoot);
        var sourceHash = ComputeSourceHash(groups);

        var stats = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["Projects"] = groups.Count,
            ["PublicTypes"] = groups.Sum(g => g.AllTypes.Count()),
            ["GeneratedTypes"] = groups.Sum(g => g.AllTypes.Count(t => t.IsGenerated)),
            ["PublicMethods"] = groups.Sum(g => g.AllTypes.Sum(t => t.Members.Count(m => m.Kind == MemberKindTag.Method))),
            ["Namespaces"] = groups.Sum(g => g.Namespaces.Count),
        };

        return new CatalogMetadata
        {
            SourceCommit = sourceCommit,
            GeneratedAtUtc = DateTime.UtcNow,
            SourceHash = sourceHash,
            Stats = stats,
        };
    }

    private static string ComputeSourceHash(IReadOnlyList<ProjectGroup> groups)
    {
        var sb = new StringBuilder();
        foreach (var g in groups.OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            sb.Append(g.Name).Append('|');
            foreach (var ns in g.Namespaces.OrderBy(n => n.Name, StringComparer.Ordinal))
            {
                sb.Append(ns.Name).Append('=');
                foreach (var t in ns.Types.OrderBy(t => t.FullName, StringComparer.Ordinal))
                {
                    sb.Append(t.FullName).Append(';');
                }
                sb.Append('|');
            }
        }
        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    private static string ResolveCommit(string? sourceRoot)
    {
        if (string.IsNullOrEmpty(sourceRoot) || !Directory.Exists(sourceRoot))
        {
            return "unknown";
        }
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "git",
                Arguments = "rev-parse HEAD",
                WorkingDirectory = sourceRoot,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var proc = System.Diagnostics.Process.Start(psi);
            if (proc is null) return "unknown";
            var output = proc.StandardOutput.ReadToEnd().Trim();
            proc.WaitForExit(3000);
            return string.IsNullOrEmpty(output) ? "unknown" : output;
        }
        catch
        {
            return "unknown";
        }
    }

    private static async Task WriteChangelogAsync(
        string outputDir,
        DiffResult diff,
        CatalogMetadata metadata,
        CancellationToken ct)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Changelog (last generation)");
        sb.AppendLine();
        sb.AppendLine($"Generated: {metadata.GeneratedAtUtc:yyyy-MM-ddTHH:mm:ssZ}");
        sb.AppendLine($"Source commit: {metadata.SourceCommit}");
        sb.AppendLine();

        if (diff.AddedTypes.Count > 0)
        {
            sb.AppendLine("## Added");
            sb.AppendLine();
            foreach (var fqn in diff.AddedTypes) sb.AppendLine($"- `{fqn}`");
            sb.AppendLine();
        }
        if (diff.RemovedTypes.Count > 0)
        {
            sb.AppendLine("## Removed");
            sb.AppendLine();
            foreach (var fqn in diff.RemovedTypes) sb.AppendLine($"- `{fqn}`");
            sb.AppendLine();
        }
        if (diff.ModifiedTypes.Count > 0)
        {
            sb.AppendLine("## Modified");
            sb.AppendLine();
            foreach (var fqn in diff.ModifiedTypes) sb.AppendLine($"- `{fqn}`");
            sb.AppendLine();
        }

        await File.WriteAllTextAsync(
            Path.Combine(outputDir, "_changelog.md"),
            sb.ToString(),
            ct);
    }
}
