using Microsoft.Extensions.Logging.Abstractions;
using ModSharpApiCatalog.Diff;
using ModSharpApiCatalog.Models;
using Xunit;

namespace ModSharpApiCatalog.Tests;

public sealed class JsonSnapshotDiffDetectorTests
{
    private static IReadOnlyList<ProjectGroup> MakeProjects(params (string proj, string fqn, string sig)[] entries)
    {
        var byProj = entries.GroupBy(e => e.proj);
        var result = new List<ProjectGroup>();
        foreach (var g in byProj)
        {
            var types = g.Select(e => new TypeInfoModel
            {
                FullName = e.fqn,
                Name = e.fqn.Split('.').Last(),
                Namespace = string.Join('.', e.fqn.Split('.').SkipLast(1)),
                ProjectName = g.Key,
                Kind = TypeKindTag.Class,
                Modifiers = new[] { "public" },
                Members = new[]
                {
                    new MemberInfoModel
                    {
                        Name = "Foo",
                        Kind = MemberKindTag.Method,
                        Signature = e.sig,
                        Modifiers = new[] { "public" },
                    }
                }
            }).ToList();
            var ns = types.GroupBy(t => t.Namespace)
                .Select(tg => new NamespaceGroup { Name = tg.Key, Types = tg.ToList() })
                .ToList();
            result.Add(new ProjectGroup { Name = g.Key, CsprojPath = "", Namespaces = ns });
        }
        return result;
    }

    [Fact]
    public async Task NoSnapshotReturnsEmptyDiff()
    {
        var detector = new JsonSnapshotDiffDetector(NullLogger<JsonSnapshotDiffDetector>.Instance);
        var result = await detector.DetectAsync(
            Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json"),
            MakeProjects(("P", "Demo.A", "int Foo()")),
            CancellationToken.None);
        Assert.False(result.HasChanges);
    }

    [Fact]
    public async Task DetectsAddedRemovedModified()
    {
        var snapshotPath = Path.Combine(Path.GetTempPath(), "snap-" + Guid.NewGuid() + ".json");
        try
        {
            var detector = new JsonSnapshotDiffDetector(NullLogger<JsonSnapshotDiffDetector>.Instance);

            var before = MakeProjects(
                ("P", "Demo.A", "int Foo()"),
                ("P", "Demo.B", "int Foo()"));

            await detector.SaveSnapshotAsync(snapshotPath, before, CancellationToken.None);

            var after = MakeProjects(
                ("P", "Demo.A", "int Foo()"),            // unchanged
                ("P", "Demo.C", "int Foo()"),            // added
                ("P", "Demo.B", "int Foo(int x)"));      // modified signature

            var diff = await detector.DetectAsync(snapshotPath, after, CancellationToken.None);

            Assert.Contains("P::Demo.C", diff.AddedTypes);
            Assert.Contains("P::Demo.B", diff.ModifiedTypes);
            Assert.Empty(diff.RemovedTypes);
        }
        finally
        {
            if (File.Exists(snapshotPath)) File.Delete(snapshotPath);
        }
    }
}
