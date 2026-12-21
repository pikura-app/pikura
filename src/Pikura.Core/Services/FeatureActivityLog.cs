using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Pikura.Core.Services;

public sealed record FeatureActivityEntry(DateTime TimeUtc, ActivityKind Kind, string? Label = null);

/// <summary>
/// Lightweight append-only activity log for features that don't already keep a per-event
/// timestamped history table (Collages, Collections, Dic repeat reads, Hoshi prompts,
/// Novel translations, and Searches). Respects Incognito mode at the caller.
/// </summary>
public sealed class FeatureActivityLog
{
    private const int MaxEntries = 5000;
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = false };
    private readonly object _gate = new();
    private readonly string _path;
    private List<FeatureActivityEntry> _entries;

    public FeatureActivityLog(string? path = null)
    {
        _path = path ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Pikura",
            "feature-activity.json");
        _entries = Load();
    }

    public IReadOnlyList<FeatureActivityEntry> GetAll()
    {
        lock (_gate) return _entries.ToList();
    }

    public void Record(ActivityKind kind, string? label = null, DateTime? utcNow = null)
    {
        var cleanLabel = string.IsNullOrWhiteSpace(label) ? null : label.Trim();
        lock (_gate)
        {
            _entries.Add(new FeatureActivityEntry(utcNow ?? DateTime.UtcNow, kind, cleanLabel));
            if (_entries.Count > MaxEntries)
                _entries = _entries.Skip(_entries.Count - MaxEntries).ToList();
            Save();
        }
    }

    public void ClearKind(ActivityKind kind)
    {
        lock (_gate)
        {
            if (_entries.RemoveAll(e => e.Kind == kind) > 0)
                Save();
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
            Save();
        }
    }

    private List<FeatureActivityEntry> Load()
    {
        try
        {
            if (!File.Exists(_path)) return [];
            return JsonSerializer.Deserialize<List<FeatureActivityEntry>>(File.ReadAllText(_path), JsonOpts) ?? [];
        }
        catch { return []; }
    }

    private void Save()
    {
        try
        {
            var dir = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_entries, JsonOpts));
            File.Move(tmp, _path, overwrite: true);
        }
        catch { /* non-fatal analytics persistence */ }
    }
}
