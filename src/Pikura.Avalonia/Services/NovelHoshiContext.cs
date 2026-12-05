using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Pikura.Core.Models;

namespace Pikura.Avalonia.Services;

/// <summary>What Hoshi is given to read for a novel, shared by the novel reader and Hoshi chats about novels.</summary>
public static class NovelHoshiContext
{
    /// <summary>Hoshi sessions about a novel store <c>novel:{id}</c> as their image source.</summary>
    public const string SourcePrefix = "novel:";

    // A small local model has an 8K-token window, so long episodes are read part by part into notes first.
    private const int PartSize = 4500;
    private static readonly ConcurrentDictionary<string, IReadOnlyList<string>> Notes = new();

    public static string? NovelIdOf(string? imageSource) =>
        imageSource is { } s && s.StartsWith(SourcePrefix, StringComparison.Ordinal) && s.Length > SourcePrefix.Length
            ? s[SourcePrefix.Length..] : null;

    public static string Header(NovelText novel) =>
        $"Title: {novel.Title}\nAuthor: {novel.UserName}\n" +
        (string.IsNullOrEmpty(novel.SeriesTitle) ? "" : $"Series: {novel.SeriesTitle}\n") +
        (novel.Tags.Count > 0 ? $"Tags: {string.Join(", ", novel.Tags)}\n" : "");

    /// <summary>The episode's text when it's at most <paramref name="wholeTextMax"/> characters, otherwise
    /// notes on each part (read once per novel and reused).</summary>
    public static async Task<string> GetSourceAsync(NovelText novel, OllamaService ollama, int wholeTextMax,
        Action<int, int>? progress, CancellationToken ct)
    {
        var text = string.Join("\n", NovelTranslation.PrepareContent(novel.Content).Texts);
        if (text.Length <= wholeTextMax) return "Novel text:\n" + text;
        return "Notes on the episode, part by part:\n" +
               string.Join("\n\n", await GetNotesAsync(novel.Id, text, ollama, progress, ct));
    }

    private static async Task<IReadOnlyList<string>> GetNotesAsync(string novelId, string text, OllamaService ollama,
        Action<int, int>? progress, CancellationToken ct)
    {
        if (Notes.TryGetValue(novelId, out var cached)) return cached;
        var parts = new List<string>();
        var sb = new StringBuilder();
        foreach (var line in text.Split('\n'))
            foreach (var piece in NovelTranslation.SplitLong(line, PartSize))
            {
                if (sb.Length > 0 && sb.Length + piece.Length > PartSize) { parts.Add(sb.ToString()); sb.Clear(); }
                sb.Append(piece).Append('\n');
            }
        if (sb.Length > 0) parts.Add(sb.ToString());

        const string system = "You read one part of a novel and write concise notes in English for someone who will answer questions about it. " +
                              "Cover, in order: the events, every character named (who they are, what they do, relationships), and the mood or themes. " +
                              "At most 200 words. No introduction.";
        var notes = new List<string>();
        for (var i = 0; i < parts.Count; i++)
        {
            progress?.Invoke(i + 1, parts.Count);
            notes.Add($"Part {i + 1}: " + await ollama.CompleteAsync(system, parts[i], ct));
        }
        if (Notes.Count >= 50) Notes.Clear();
        Notes[novelId] = notes;
        return notes;
    }
}
