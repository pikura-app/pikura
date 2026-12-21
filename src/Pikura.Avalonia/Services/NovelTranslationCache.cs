using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Pikura.Core.Models;

namespace Pikura.Avalonia.Services;

/// <summary>Keeps translated novel episodes on disk so they come back after closing the tab or
/// restarting. One small JSON file per novel, translator and target language.</summary>
public static class NovelTranslationCache
{
    public sealed class Entry
    {
        public int PageCount { get; set; }
        /// <summary>Whether the reader was showing the translation.</summary>
        public bool On { get; set; }
        public string? Title { get; set; }
        public string? Series { get; set; }
        /// <summary>Page index → block index → translated text.</summary>
        public Dictionary<int, Dictionary<int, string>> Pages { get; set; } = new();
    }

    private const int MaxFiles = 500;
    private static readonly SemaphoreSlim s_gate = new(1, 1);

    public static string Dir { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pikura", "novel-translations");

    private static string FileFor(string novelId, string provider, string language)
    {
        var name = string.Concat($"{novelId}_{provider}_{language}".Select(c => char.IsLetterOrDigit(c) || c is '_' or '-' ? c : '_'));
        return Path.Combine(Dir, name + ".json");
    }

    public static Entry? Load(string novelId, string provider, string language)
    {
        try
        {
            var path = FileFor(novelId, provider, language);
            return File.Exists(path) ? JsonSerializer.Deserialize<Entry>(File.ReadAllText(path)) : null;
        }
        catch { return null; }
    }

    public static async Task SaveAsync(string novelId, string provider, string language, Entry entry)
    {
        await s_gate.WaitAsync().ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(Dir);
            var path = FileFor(novelId, provider, language);
            var tmp = path + ".tmp";
            await File.WriteAllTextAsync(tmp, JsonSerializer.Serialize(entry)).ConfigureAwait(false);
            File.Move(tmp, path, overwrite: true);
            if (entry.Pages.Count > 0)
                AppServices.RecordFeatureActivity(Pikura.Core.Services.ActivityKind.Translation, $"{provider} → {language}");
            var files = new DirectoryInfo(Dir).GetFiles("*.json");
            if (files.Length > MaxFiles)
                foreach (var old in files.OrderBy(f => f.LastWriteTimeUtc).Take(files.Length - MaxFiles))
                    old.Delete();
        }
        catch { /* the translation still shows; it just isn't kept */ }
        finally { s_gate.Release(); }
    }

    private static bool IsText(NovelBlock b) => b.Kind is NovelBlockKind.Text or NovelBlockKind.Chapter;

    /// <summary>The translated text of each text block that differs from the original page.</summary>
    public static Dictionary<int, string> Extract(IReadOnlyList<NovelBlock> original, IReadOnlyList<NovelBlock> translated)
    {
        var texts = new Dictionary<int, string>();
        for (var i = 0; i < Math.Min(original.Count, translated.Count); i++)
        {
            if (!IsText(original[i])) continue;
            var t = string.Concat(translated[i].Spans.Select(s => s.Text));
            if (t != string.Concat(original[i].Spans.Select(s => s.Text))) texts[i] = t;
        }
        return texts;
    }

    /// <summary>Rebuilds a translated page, or null when the saved text doesn't fit this page.</summary>
    public static IReadOnlyList<NovelBlock>? Apply(IReadOnlyList<NovelBlock> page, IReadOnlyDictionary<int, string> texts)
    {
        var blocks = page.ToList();
        foreach (var (i, text) in texts)
        {
            if (i < 0 || i >= blocks.Count || !IsText(blocks[i])) return null;
            blocks[i] = blocks[i] with { Spans = [new NovelSpan(text)] };
        }
        return blocks;
    }
}
