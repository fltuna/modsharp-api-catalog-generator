using Microsoft.CodeAnalysis;
using ModSharpApiCatalog.Models;

namespace ModSharpApiCatalog.Abstractions;

public interface ISymbolExtractor
{
    Task<ProjectGroup> ExtractAsync(Project project, string? sourceRoot, CancellationToken cancellationToken);
}
