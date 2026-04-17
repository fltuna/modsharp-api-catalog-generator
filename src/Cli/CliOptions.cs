namespace ModSharpApiCatalog.Cli;

public sealed record CliOptions
{
    public string? SolutionPath { get; init; }
    public string? ScanDirectory { get; init; }
    public IReadOnlyList<string> ProjectPaths { get; init; } = Array.Empty<string>();
    public required string OutputDirectory { get; init; }
    public string? ConfigPath { get; init; }
    public string? SourceRoot { get; init; }
}
