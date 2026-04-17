using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Host.Mef;
using Microsoft.Extensions.Logging.Abstractions;
using ModSharpApiCatalog.Extractors;
using ModSharpApiCatalog.Models;
using Xunit;

namespace ModSharpApiCatalog.Tests;

public sealed class RoslynSymbolExtractorTests
{
    private static async Task<ProjectGroup> RunExtractorAsync(string code, string projectName = "Test")
    {
        var host = MefHostServices.Create(MefHostServices.DefaultAssemblies);
        using var workspace = new AdhocWorkspace(host);
        var projectId = ProjectId.CreateNewId();
        var documentId = DocumentId.CreateNewId(projectId);

        var solution = workspace.CurrentSolution
            .AddProject(projectId, projectName, projectName, LanguageNames.CSharp)
            .AddMetadataReference(projectId, MetadataReference.CreateFromFile(typeof(object).Assembly.Location))
            .AddMetadataReference(projectId, MetadataReference.CreateFromFile(typeof(Attribute).Assembly.Location))
            .AddMetadataReference(projectId, MetadataReference.CreateFromFile(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute).Assembly.Location))
            .AddDocument(documentId, "Source.cs", code)
            .WithProjectCompilationOptions(projectId, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .WithProjectParseOptions(projectId, new CSharpParseOptions(LanguageVersion.Preview));

        Assert.True(workspace.TryApplyChanges(solution));

        var extractor = new RoslynSymbolExtractor(NullLogger<RoslynSymbolExtractor>.Instance);
        var project = workspace.CurrentSolution.GetProject(projectId)!;
        return await extractor.ExtractAsync(project, sourceRoot: null, CancellationToken.None);
    }

    [Fact]
    public async Task ExtractsPublicClass()
    {
        const string code = """
        namespace Demo;
        public class Widget
        {
            public int Value { get; set; }
            public void Poke() { }
        }
        """;

        var result = await RunExtractorAsync(code);

        var widget = result.AllTypes.FirstOrDefault(t => t.Name == "Widget");
        Assert.NotNull(widget);
        Assert.Equal(TypeKindTag.Class, widget!.Kind);
        Assert.Contains("public", widget.Modifiers);
        Assert.Contains(widget.Members, m => m.Name == "Value" && m.Kind == MemberKindTag.Property);
        Assert.Contains(widget.Members, m => m.Name == "Poke" && m.Kind == MemberKindTag.Method);
    }

    [Fact]
    public async Task ExtractsInterface()
    {
        const string code = """
        namespace Demo;
        public interface IWidget
        {
            int Value { get; }
        }
        """;

        var result = await RunExtractorAsync(code);
        var widget = result.AllTypes.FirstOrDefault(t => t.Name == "IWidget");
        Assert.NotNull(widget);
        Assert.Equal(TypeKindTag.Interface, widget!.Kind);
    }

    [Fact]
    public async Task SkipsInternalTypes()
    {
        const string code = """
        namespace Demo;
        internal class Internal {}
        public class Public {}
        """;
        var result = await RunExtractorAsync(code);
        Assert.Contains(result.AllTypes, t => t.Name == "Public");
        Assert.DoesNotContain(result.AllTypes, t => t.Name == "Internal");
    }

    [Fact]
    public async Task GeneratedCodeAttributeTypeIsIncludedAndFlagged()
    {
        // Ensures [GeneratedCode] is NOT an exclusion criterion — only a metadata flag.
        const string code = """
        using System.CodeDom.Compiler;
        namespace Demo;
        [GeneratedCode("TestGen", "1.0")]
        public class GeneratedThing
        {
            public int Value { get; set; }
        }
        """;

        var result = await RunExtractorAsync(code);
        var gen = result.AllTypes.FirstOrDefault(t => t.Name == "GeneratedThing");
        Assert.NotNull(gen);
        Assert.True(gen!.IsGenerated, "GeneratedCode-attributed types must be marked IsGenerated = true");
    }

    [Fact]
    public async Task ExtractsSummaryFirstLine()
    {
        const string code = """
        namespace Demo;
        /// <summary>First line of the summary.
        /// Second line.</summary>
        public class Documented {}
        """;

        var result = await RunExtractorAsync(code);
        var t = result.AllTypes.FirstOrDefault(x => x.Name == "Documented");
        Assert.NotNull(t);
        Assert.Equal("First line of the summary.", t!.Summary);
    }

    [Fact]
    public async Task ExtractsDelegate()
    {
        const string code = """
        namespace Demo;
        public delegate void Handler(int x);
        """;
        var result = await RunExtractorAsync(code);
        var d = result.AllTypes.FirstOrDefault(t => t.Name == "Handler");
        Assert.NotNull(d);
        Assert.Equal(TypeKindTag.Delegate, d!.Kind);
        Assert.False(string.IsNullOrEmpty(d.DelegateSignature));
    }
}
