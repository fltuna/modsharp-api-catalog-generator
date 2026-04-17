# ModSharpApiCatalog

Roslyn-based tool that extracts ModSharp's public C# API into a Markdown catalog.

## Requirements
- .NET 10 SDK
- The target solution / csproj tree has ideally been built once beforehand
  so Source-Generator-emitted types are available

## Usage

```bash
# From a solution
dotnet run --project . -- --solution path/to/app.sln --output ./catalog

# By scanning a directory for csproj (ModSharp is used this way — it has no .sln)
dotnet run --project . -- --scan path/to/modsharp --output ./catalog

# Individual csproj paths (may be repeated)
dotnet run --project . -- --project a.csproj --project b.csproj --output ./catalog
```

### Options
| Flag | Description |
|---|---|
| `--solution <path>` | Path to a `.sln` file |
| `--scan <dir>` | Recursively scan a directory for `.csproj` files |
| `--project <path>` | Specific csproj (may be passed multiple times) |
| `--output <dir>` | **Required.** Catalog output directory |
| `--source-root <dir>` | Base path used when relativizing source locations (defaults to `--scan` dir) |
| `--config <path>` | Reserved for future YAML config; currently unused |

## Output layout

```
<output>/
├── _index.md
├── _changelog.md              (on subsequent runs when a diff is detected)
├── projects/<Project>/_index.md
├── projects/<Project>/namespaces/<Namespace>.md
├── indexes/
│   ├── by-attribute.md
│   ├── by-interface.md
│   ├── entry-points.md
│   └── generated-types.md
└── .meta/
    ├── source-commit
    ├── source-hash
    ├── generated-at           (ISO 8601; typically gitignored downstream)
    ├── stats.json
    └── snapshot.json          (signature snapshot used for diffing)
```

## Source Generator handling
- After `project.GetCompilationAsync()`, the tool collects every
  `ISourceGenerator` from `project.AnalyzerReferences` and runs them
  explicitly via `CSharpGeneratorDriver.RunGeneratorsAndUpdateCompilation`.
  Symbols are extracted from the resulting compilation.
- `.g.cs` / `.Generated.cs` file names and `[GeneratedCode]` attributes
  are retained as metadata (the catalog marks these types with
  `Generated: true`). They are **never used as exclusion criteria**.
- An aggregated list of generator-emitted public types lives in
  `catalog/indexes/generated-types.md`.

## Design
DI-composed pipeline; every stage is replaceable:

- `ISolutionLoader` (`MsBuildSolutionLoader`) — loads `.sln` / `.csproj`
- `ISymbolExtractor` (`RoslynSymbolExtractor`) — extracts public API symbols
- `ICatalogWriter` (`MarkdownCatalogWriter`) — writes Markdown output
- `IDiffDetector` (`JsonSnapshotDiffDetector`) — signature-based diff vs previous run
- `ICatalogGenerator` (`CatalogGenerator`) — overall orchestrator

## Limitations / constraints
- No LLM / AI API calls — local Roslyn analysis only
- Method bodies and implementation details are never emitted (signatures only)
- Paths containing `/Tests/`, `/test/`, `.Tests.`, `.Test.`, `/docfx/`, `/.asset/`, `/Engine/`, `/Loader/`, `/proto/` are skipped
- A successful `dotnet build` of the target tree is recommended so that
  source generators can resolve every reference they need

## Language policy
Tool output and comments are in English. New features, error messages,
log messages, and documentation should stay in English even if the
contributor's working language is different.

## License

This tool is released under the **MIT License** — see [`LICENSE`](./LICENSE).

The tool contains no code copied from ModSharp. It analyses whatever
solution or csproj tree you point it at via Roslyn and emits Markdown.
Using it against an AGPL-licensed codebase (ModSharp included) does
not make the tool itself a derivative work; however, the **output**
this tool produces from an AGPL source tree is a derivative of that
source and inherits its license.

### Third-party dependencies
All runtime dependencies use permissive licenses. None of them impose
copyleft obligations on this tool:

| Package | License |
|---|---|
| `Microsoft.Build.Locator` | MIT |
| `Microsoft.CodeAnalysis.CSharp` | MIT |
| `Microsoft.CodeAnalysis.CSharp.Workspaces` | MIT |
| `Microsoft.CodeAnalysis.Workspaces.MSBuild` | MIT |
| `Microsoft.Build` / `.Framework` / `.Tasks.Core` / `.Utilities.Core` | MIT |
| `Microsoft.Extensions.DependencyInjection` | MIT |
| `Microsoft.Extensions.Logging` / `.Console` | MIT |
| `System.CommandLine` | MIT |
| `YamlDotNet` | MIT |
| `xUnit` (test-only) | Apache-2.0 |
| `xunit.runner.visualstudio` (test-only) | Apache-2.0 |
| `Microsoft.NET.Test.Sdk` (test-only) | MIT |
