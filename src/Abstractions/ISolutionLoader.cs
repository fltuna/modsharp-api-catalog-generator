using Microsoft.CodeAnalysis;

namespace ModSharpApiCatalog.Abstractions;

public sealed record LoadOptions
{
    public string? SolutionPath { get; init; }
    public string? ScanDirectory { get; init; }
    public IReadOnlyList<string>? ProjectPaths { get; init; }
}

public interface ISolutionLoader
{
    Task<IReadOnlyList<Project>> LoadAsync(LoadOptions options, CancellationToken cancellationToken);
}
