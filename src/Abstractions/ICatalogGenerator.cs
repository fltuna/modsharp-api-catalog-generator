using ModSharpApiCatalog.Cli;

namespace ModSharpApiCatalog.Abstractions;

public interface ICatalogGenerator
{
    Task<int> GenerateAsync(CliOptions options, CancellationToken cancellationToken);
}
