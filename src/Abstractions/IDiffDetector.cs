using ModSharpApiCatalog.Models;

namespace ModSharpApiCatalog.Abstractions;

public sealed record DiffResult
{
    public IReadOnlyList<string> AddedTypes { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> RemovedTypes { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> ModifiedTypes { get; init; } = Array.Empty<string>();

    public bool HasChanges => AddedTypes.Count > 0 || RemovedTypes.Count > 0 || ModifiedTypes.Count > 0;
}

public interface IDiffDetector
{
    Task<DiffResult> DetectAsync(
        string snapshotPath,
        IReadOnlyList<ProjectGroup> current,
        CancellationToken cancellationToken);

    Task SaveSnapshotAsync(
        string snapshotPath,
        IReadOnlyList<ProjectGroup> current,
        CancellationToken cancellationToken);
}
