using System.CommandLine;
using Microsoft.Build.Locator;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModSharpApiCatalog.Abstractions;
using ModSharpApiCatalog.Cli;

namespace ModSharpApiCatalog;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        // MUST be the very first thing we do. Registering MSBuild defaults has to
        // happen before any Microsoft.Build or MSBuildWorkspace type is JIT-loaded.
        if (!MSBuildLocator.IsRegistered)
        {
            MSBuildLocator.RegisterDefaults();
        }

        return await RunAsync(args);
    }

    private static async Task<int> RunAsync(string[] args)
    {
        var solutionOpt = new Option<string?>(
            name: "--solution",
            description: "Path to a .sln file (optional).");

        var scanOpt = new Option<string?>(
            name: "--scan",
            description: "Directory to scan recursively for .csproj files (optional).");

        var projectOpt = new Option<string[]>(
            name: "--project",
            description: "Specific csproj path (may be repeated).")
        {
            AllowMultipleArgumentsPerToken = false,
        };

        var outputOpt = new Option<string>(
            name: "--output",
            description: "Output directory for the catalog.")
        { IsRequired = true };

        var sourceRootOpt = new Option<string?>(
            name: "--source-root",
            description: "Source root used to produce relative paths (defaults to --scan dir).");

        var configOpt = new Option<string?>(
            name: "--config",
            description: "Optional YAML config file.");

        var root = new RootCommand("ModSharp API Catalog generator")
        {
            solutionOpt,
            scanOpt,
            projectOpt,
            outputOpt,
            sourceRootOpt,
            configOpt,
        };

        var exitCode = 0;

        root.SetHandler(async (string? solution, string? scan, string[] projects, string output, string? sourceRoot, string? config) =>
        {
            using var cts = new CancellationTokenSource();
            Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

            var services = BuildServices();
            await using var sp = services.BuildServiceProvider();

            var generator = sp.GetRequiredService<ICatalogGenerator>();
            var opts = new CliOptions
            {
                SolutionPath = solution,
                ScanDirectory = scan,
                ProjectPaths = projects ?? Array.Empty<string>(),
                OutputDirectory = output,
                SourceRoot = sourceRoot,
                ConfigPath = config,
            };

            exitCode = await generator.GenerateAsync(opts, cts.Token);
        },
        solutionOpt, scanOpt, projectOpt, outputOpt, sourceRootOpt, configOpt);

        var parseExit = await root.InvokeAsync(args);
        return parseExit != 0 ? parseExit : exitCode;
    }

    private static IServiceCollection BuildServices()
    {
        var services = new ServiceCollection();
        services.AddLogging(b => b
            .AddSimpleConsole(c =>
            {
                c.SingleLine = true;
                c.TimestampFormat = "HH:mm:ss ";
            })
            .SetMinimumLevel(LogLevel.Information));

        services.AddSingleton<ISolutionLoader, Loaders.MsBuildSolutionLoader>();
        services.AddSingleton<ISymbolExtractor, Extractors.RoslynSymbolExtractor>();
        services.AddSingleton<ICatalogWriter, Writers.MarkdownCatalogWriter>();
        services.AddSingleton<IDiffDetector, Diff.JsonSnapshotDiffDetector>();
        services.AddSingleton<ICatalogGenerator, Generation.CatalogGenerator>();

        return services;
    }
}
