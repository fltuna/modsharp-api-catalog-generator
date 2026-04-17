using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using ModSharpApiCatalog.Abstractions;
using ModSharpApiCatalog.Models;

namespace ModSharpApiCatalog.Diff;

public sealed class JsonSnapshotDiffDetector : IDiffDetector
{
    private readonly ILogger<JsonSnapshotDiffDetector> _logger;
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = false };

    public JsonSnapshotDiffDetector(ILogger<JsonSnapshotDiffDetector> logger)
    {
        _logger = logger;
    }

    public async Task<DiffResult> DetectAsync(
        string snapshotPath,
        IReadOnlyList<ProjectGroup> current,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(snapshotPath))
        {
            _logger.LogInformation("No prior snapshot; skipping diff");
            return new DiffResult();
        }

        var previous = await LoadSnapshotAsync(snapshotPath, cancellationToken);
        var currentSnapshot = BuildSnapshot(current);

        var added = new List<string>();
        var removed = new List<string>();
        var modified = new List<string>();

        foreach (var (fqn, hash) in currentSnapshot)
        {
            if (!previous.TryGetValue(fqn, out var prevHash))
            {
                added.Add(fqn);
            }
            else if (prevHash != hash)
            {
                modified.Add(fqn);
            }
        }

        foreach (var fqn in previous.Keys)
        {
            if (!currentSnapshot.ContainsKey(fqn))
            {
                removed.Add(fqn);
            }
        }

        added.Sort(StringComparer.Ordinal);
        removed.Sort(StringComparer.Ordinal);
        modified.Sort(StringComparer.Ordinal);

        return new DiffResult
        {
            AddedTypes = added,
            RemovedTypes = removed,
            ModifiedTypes = modified,
        };
    }

    public async Task SaveSnapshotAsync(
        string snapshotPath,
        IReadOnlyList<ProjectGroup> current,
        CancellationToken cancellationToken)
    {
        var dir = Path.GetDirectoryName(snapshotPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var snapshot = BuildSnapshot(current);
        var payload = new SnapshotFile
        {
            Version = 1,
            Types = snapshot.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                            .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal),
        };
        var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(snapshotPath, json, cancellationToken);
    }

    private static Dictionary<string, string> BuildSnapshot(IReadOnlyList<ProjectGroup> projects)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in projects)
        foreach (var ns in p.Namespaces)
        foreach (var t in ns.Types)
        {
            var key = $"{p.Name}::{t.FullName}";
            result[key] = HashType(t);
        }
        return result;
    }

    private static string HashType(TypeInfoModel t)
    {
        var sb = new StringBuilder();
        sb.Append(t.Kind).Append('|');
        foreach (var m in t.Modifiers.OrderBy(x => x, StringComparer.Ordinal)) sb.Append(m).Append(',');
        sb.Append('|').Append(t.BaseType).Append('|');
        foreach (var i in t.Interfaces) sb.Append(i).Append(',');
        sb.Append('|');
        foreach (var a in t.Attributes) sb.Append(a).Append(',');
        sb.Append('|');
        foreach (var tp in t.TypeParameters) sb.Append(tp).Append(',');
        sb.Append('|');
        foreach (var c in t.TypeParameterConstraints) sb.Append(c).Append(',');
        sb.Append('|');
        sb.Append(t.DelegateSignature).Append('|');
        foreach (var member in t.Members.OrderBy(m => m.Signature, StringComparer.Ordinal))
        {
            sb.Append(member.Kind).Append(':').Append(member.Signature).Append(';');
            foreach (var mod in member.Modifiers.OrderBy(x => x, StringComparer.Ordinal)) sb.Append(mod).Append(',');
            sb.Append(':');
            foreach (var a in member.Attributes) sb.Append(a).Append(',');
            sb.Append('|');
        }

        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        var hash = SHA256.HashData(bytes);
        return Convert.ToHexString(hash);
    }

    private static async Task<Dictionary<string, string>> LoadSnapshotAsync(string path, CancellationToken ct)
    {
        using var stream = File.OpenRead(path);
        var data = await JsonSerializer.DeserializeAsync<SnapshotFile>(stream, JsonOpts, ct);
        return data?.Types ?? new Dictionary<string, string>(StringComparer.Ordinal);
    }

    private sealed class SnapshotFile
    {
        public int Version { get; set; }
        public Dictionary<string, string> Types { get; set; } = new(StringComparer.Ordinal);
    }
}
