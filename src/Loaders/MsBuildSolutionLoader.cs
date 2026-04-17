using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.MSBuild;
using Microsoft.Extensions.Logging;
using ModSharpApiCatalog.Abstractions;

namespace ModSharpApiCatalog.Loaders;

public sealed class MsBuildSolutionLoader : ISolutionLoader
{
    private readonly ILogger<MsBuildSolutionLoader> _logger;

    public MsBuildSolutionLoader(ILogger<MsBuildSolutionLoader> logger)
    {
        _logger = logger;
    }

    public async Task<IReadOnlyList<Project>> LoadAsync(LoadOptions options, CancellationToken cancellationToken)
    {
        var workspace = MSBuildWorkspace.Create();
        workspace.WorkspaceFailed += (_, e) =>
        {
            if (e.Diagnostic.Kind == WorkspaceDiagnosticKind.Failure)
            {
                _logger.LogWarning("Workspace failure: {Message}", e.Diagnostic.Message);
            }
        };

        if (!string.IsNullOrEmpty(options.SolutionPath))
        {
            _logger.LogInformation("Loading solution: {Solution}", options.SolutionPath);
            await workspace.OpenSolutionAsync(options.SolutionPath, cancellationToken: cancellationToken);
        }

        var projectPaths = (options.ProjectPaths ?? Array.Empty<string>()).ToList();

        if (!string.IsNullOrEmpty(options.ScanDirectory))
        {
            _logger.LogInformation("Scanning for csproj in: {Dir}", options.ScanDirectory);
            var scanned = EnumerateCsproj(options.ScanDirectory).ToList();
            _logger.LogInformation("Found {Count} csproj files", scanned.Count);
            projectPaths.AddRange(scanned);
        }

        foreach (var path in projectPaths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (workspace.CurrentSolution.Projects.Any(p =>
                    string.Equals(NormalizePath(p.FilePath), NormalizePath(path), StringComparison.OrdinalIgnoreCase)))
            {
                _logger.LogDebug("Already loaded transitively: {Path}", path);
                continue;
            }

            try
            {
                var proj = await workspace.OpenProjectAsync(path, cancellationToken: cancellationToken);
                _logger.LogInformation("Loaded project: {Name}", proj.Name);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to load project: {Path}", path);
            }
        }

        // Return every project currently in the workspace — including those that were
        // brought in transitively via ProjectReference (Sharp.Shared, Sharp.Generator etc).
        var all = workspace.CurrentSolution.Projects.ToList();
        _logger.LogInformation("Total projects in workspace: {Count}", all.Count);
        return all;
    }

    private static string NormalizePath(string? path) =>
        string.IsNullOrEmpty(path) ? string.Empty : Path.GetFullPath(path).Replace('\\', '/');

    private static IEnumerable<string> EnumerateCsproj(string root)
    {
        foreach (var path in Directory.EnumerateFiles(root, "*.csproj", SearchOption.AllDirectories))
        {
            var normalized = path.Replace('\\', '/');
            if (normalized.Contains("/bin/", StringComparison.OrdinalIgnoreCase)) continue;
            if (normalized.Contains("/obj/", StringComparison.OrdinalIgnoreCase)) continue;
            if (normalized.Contains("/docfx/", StringComparison.OrdinalIgnoreCase)) continue;
            if (normalized.Contains("/Engine/", StringComparison.OrdinalIgnoreCase)) continue;
            if (normalized.Contains("/Loader/", StringComparison.OrdinalIgnoreCase)) continue;
            if (normalized.Contains("/proto/", StringComparison.OrdinalIgnoreCase)) continue;
            if (normalized.Contains("/.asset/", StringComparison.OrdinalIgnoreCase)) continue;
            yield return path;
        }
    }
}
