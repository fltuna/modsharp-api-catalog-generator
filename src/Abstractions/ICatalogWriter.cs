using ModSharpApiCatalog.Models;

namespace ModSharpApiCatalog.Abstractions;

public interface ICatalogWriter
{
    Task WriteAsync(
        IReadOnlyList<ProjectGroup> projects,
        CatalogMetadata metadata,
        string outputDirectory,
        CancellationToken cancellationToken);
}
