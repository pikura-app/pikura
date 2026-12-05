using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Pikura.Avalonia.Localization;
using Pikura.Core.Models;
using Pikura.Core.Settings;

namespace Pikura.Avalonia.Services;

/// <summary>Translates novel paragraphs with Google Translate, DeepL or Hoshi (local Ollama),
/// keeping one output line per input line.</summary>
public static class NovelTranslation
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    /// <summary>The saved translator setting as a provider id: "google", "deepl" or "hoshi".</summary>
    public static string Provider(string? setting) =>
        setting is "hoshi" or "deepl" || CloudAi.IsCloud(setting) ? setting! : "google";

    public static string DisplayName(string provider) => provider switch
    {
        "hoshi" => "Hoshi",
        "deepl" => "DeepL",
        "claude" or "openai" or "gemini" => CloudAi.DisplayName(provider),
        _ => "Google Translate",
    };

    /// <param name="parallel">Google batches sent at once; downloads use 1 so long series don't hit Google's rate limit.</param>
    /// <param name="googleAttempts">Requests per Google batch before giving up while it's limiting requests.</param>
    public static async Task<IReadOnlyList<string>> TranslateAsync(IReadOnlyList<string> lines, string provider, string targetLang, CancellationToken ct, int parallel = 3, int googleAttempts = 6)
    {
        var hoshi = provider == "hoshi";
        var deepl = provider == "deepl";
        // Long paragraphs are split into sentence pieces: Google's free endpoint stops partway
        // through very long input, and a small model loses track of long lines.
        var pieceMax = hoshi ? 600 : 1200;
        var cloud = CloudAi.IsCloud(provider);
        var budget = hoshi ? 1500 : deepl ? 6000 : cloud ? 4000 : 3000;
        // DeepL takes at most 50 texts per request.
        var maxPieces = deepl ? 50 : int.MaxValue;
        var pieces = new List<(int Line, string Text)>();
        for (var i = 0; i < lines.Count; i++)
            if (!string.IsNullOrWhiteSpace(lines[i]))
                foreach (var piece in SplitLong(lines[i], pieceMax)) pieces.Add((i, piece));

        var translated = new string[pieces.Count];
        var batches = new List<List<int>>();
        var current = new List<int>();
        var size = 0;
        for (var k = 0; k < pieces.Count; k++)
        {
            if (current.Count > 0 && (size + pieces[k].Text.Length > budget || current.Count >= maxPieces)) { batches.Add(current); current = []; size = 0; }
            current.Add(k);
            size += pieces[k].Text.Length + 1;
        }
        if (current.Count > 0) batches.Add(current);

        Task<List<string>> TranslateBatchAsync(List<string> input) =>
            hoshi ? HoshiAsync(input, targetLang, ct)
            : deepl ? DeepLAsync(input, targetLang, ct, googleAttempts)
            : cloud ? CloudTranslateAsync(input, provider, targetLang, ct)
            : GoogleAsync(input, targetLang, ct, googleAttempts);

        async Task RunBatchAsync(List<int> batch)
        {
            var input = batch.Select(k => pieces[k].Text).ToList();
            var output = await TranslateBatchAsync(input);
            if (output.Count == input.Count)
            {
                for (var j = 0; j < batch.Count; j++) translated[batch[j]] = output[j];
                return;
            }
            // Line count didn't survive: translate each piece on its own so nothing is left untranslated.
            for (var j = 0; j < batch.Count; j++)
            {
                var single = await TranslateBatchAsync([input[j]]);
                translated[batch[j]] = string.Join(" ", single);
            }
        }

        if (hoshi || parallel <= 1)
            for (var b = 0; b < batches.Count; b++)
            {
                if (b > 0 && !hoshi) await Task.Delay(300, ct);
                await RunBatchAsync(batches[b]);
            }
        else
        {
            using var gate = new SemaphoreSlim(parallel);
            await Task.WhenAll(batches.Select(async batch =>
            {
                await gate.WaitAsync(ct);
                try { await RunBatchAsync(batch); }
                finally { gate.Release(); }
            }));
        }

        var sep = targetLang is "ja" or "zh" ? "" : " ";
        var result = lines.ToArray();
        foreach (var group in pieces.Select((p, k) => (p.Line, Text: translated[k] ?? p.Text)).GroupBy(x => x.Line))
            result[group.Key] = string.Join(sep, group.Select(x => x.Text.Trim()));
        return result;
    }

    private static readonly Regex BlockTag = new(@"\[newpage\]|\[chapter:.*?\]|\[pixivimage:[0-9]+(?:-[0-9]+)?\]|\[uploadedimage:[0-9]+\]|\[jump:[0-9]+\]");
    private static readonly Regex InlineTag = new(@"\[\[rb:(.*?)>(.*?)\]\]|\[\[jumpuri:(.*?)>(.*?)\]\]");
    private static readonly char[] Space = [' ', '\t', '\u3000'];

    /// <summary>Translates a chapter's title and text, keeping page breaks, images, chapter headings,
    /// line breaks and indentation. Ruby and links become their plain text.</summary>
    public static async Task<NovelText> TranslateChapterAsync(NovelText chapter, string provider, string targetLang, CancellationToken ct)
    {
        var (texts, rebuild) = PrepareContent(chapter.Content);
        // Downloads give up quickly so the job can show its own countdown; batches translated before
        // the limit hit are cached, so the retry continues from there.
        var result = await TranslateAsync([.. texts, chapter.Title], provider, targetLang, ct, parallel: 1, googleAttempts: 2);
        var title = result[^1] is { Length: > 0 } t ? t : chapter.Title;
        return chapter with { Title = title, Content = rebuild(result.Take(texts.Count).ToList()) };
    }

    /// <summary>Splits pixiv novel markup into the text to translate, and a function that rebuilds the
    /// markup from the translations (an empty translation keeps the original).</summary>
    internal static (List<string> Texts, Func<IReadOnlyList<string>, string> Rebuild) PrepareContent(string content)
    {
        var texts = new List<string>();
        var pieces = new List<(string Literal, int Text, bool Heading)>();
        void AddText(string s, bool heading)
        {
            var plain = InlineTag.Replace(s, m => (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[3].Value).Trim());
            var body = plain.Trim(Space);
            if (body.Length == 0) { pieces.Add((plain, -1, false)); return; }
            var lead = plain[..(plain.Length - plain.TrimStart(Space).Length)];
            var trail = plain[plain.TrimEnd(Space).Length..];
            pieces.Add((lead, -1, false));
            pieces.Add(("", texts.Count, heading));
            texts.Add(body);
            pieces.Add((trail, -1, false));
        }
        var lines = content.Replace("\r\n", "\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0) pieces.Add(("\n", -1, false));
            var line = lines[i];
            var last = 0;
            foreach (Match m in BlockTag.Matches(line))
            {
                if (m.Index > last) AddText(line[last..m.Index], false);
                if (m.Value.StartsWith("[chapter:", StringComparison.Ordinal))
                {
                    pieces.Add(("[chapter:", -1, false));
                    AddText(m.Value[9..^1], true);
                    pieces.Add(("]", -1, false));
                }
                else pieces.Add((m.Value, -1, false));
                last = m.Index + m.Length;
            }
            if (last < line.Length) AddText(line[last..], false);
        }
        string Rebuild(IReadOnlyList<string> translated)
        {
            var sb = new StringBuilder(content.Length);
            foreach (var (literal, text, heading) in pieces)
            {
                if (text < 0) { sb.Append(literal); continue; }
                var t = text < translated.Count && translated[text] is { Length: > 0 } x ? x : texts[text];
                // A bracket in a translated heading would end the [chapter:] tag early.
                sb.Append(heading ? t.Replace('[', '［').Replace(']', '］') : t.Replace("\n", " "));
            }
            return sb.ToString();
        }
        return (texts, Rebuild);
    }

    /// <summary>Splits a paragraph into pieces of at most <paramref name="max"/> characters at sentence ends.</summary>
    internal static IEnumerable<string> SplitLong(string text, int max)
    {
        if (text.Length <= max) { yield return text; yield break; }
        var start = 0;
        while (start < text.Length)
        {
            if (text.Length - start <= max) { yield return text[start..]; yield break; }
            var cut = -1;
            for (var i = start + max - 1; i > start + max / 3; i--)
                if ("。！？!?.」』…\u3000 ".Contains(text[i])) { cut = i + 1; break; }
            if (cut < 0) cut = start + max;
            yield return text[start..cut];
            start = cut;
        }
    }

    private static readonly ConcurrentDictionary<string, List<string>> GoogleCache = new();

    private static async Task<List<string>> GoogleAsync(List<string> lines, string target, CancellationToken ct, int attempts)
    {
        var tl = target == "zh" ? "zh-CN" : target;
        var key = tl + "\u0001" + string.Join("\n", lines);
        if (GoogleCache.TryGetValue(key, out var hit)) return hit;
        string json;
        for (var attempt = 0; ; attempt++)
        {
            using var content = new FormUrlEncodedContent([new KeyValuePair<string, string>("q", string.Join("\n", lines))]);
            using var resp = await Http.PostAsync($"https://translate.googleapis.com/translate_a/single?client=gtx&sl=auto&tl={tl}&dt=t", content, ct);
            // Google's free endpoint answers 429 (or 405/503) when it's sent too much; wait and try again.
            if ((int)resp.StatusCode is 429 or 405 or 503)
            {
                if (attempt >= attempts - 1)
                    throw new HttpRequestException(LocalizationService.Instance["Novel_TranslateLimited"], null, resp.StatusCode);
                await Task.Delay(resp.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(3 << attempt), ct);
                continue;
            }
            resp.EnsureSuccessStatusCode();
            json = await resp.Content.ReadAsStringAsync(ct);
            break;
        }
        using var doc = JsonDocument.Parse(json);
        var sb = new StringBuilder();
        foreach (var seg in doc.RootElement[0].EnumerateArray())
            if (seg.ValueKind == JsonValueKind.Array && seg[0].ValueKind == JsonValueKind.String) sb.Append(seg[0].GetString());
        var output = Split(sb.ToString(), lines.Count);
        if (GoogleCache.Count >= 4000) GoogleCache.Clear();
        GoogleCache[key] = output;
        return output;
    }

    private static readonly ConcurrentDictionary<string, List<string>> DeepLCache = new();

    private static async Task<List<string>> DeepLAsync(List<string> lines, string target, CancellationToken ct, int attempts)
    {
        var apiKey = AppServices.Get<SettingsService>().Current.DeepLApiKey?.Trim();
        if (string.IsNullOrEmpty(apiKey)) throw new InvalidOperationException(LocalizationService.Instance["Novel_DeepLNoKey"]);
        var tl = target switch { "en" => "EN-US", "zh" => "ZH-HANS", "pt" => "PT-BR", _ => target.ToUpperInvariant() };
        var key = tl + "\u0001" + string.Join("\n", lines);
        if (DeepLCache.TryGetValue(key, out var hit)) return hit;
        // Free API keys end in ":fx" and use a separate host.
        var url = apiKey.EndsWith(":fx", StringComparison.Ordinal)
            ? "https://api-free.deepl.com/v2/translate" : "https://api.deepl.com/v2/translate";
        var body = BuildDeepLBody(lines, tl);
        string json;
        for (var attempt = 0; ; attempt++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            req.Headers.TryAddWithoutValidation("Authorization", "DeepL-Auth-Key " + apiKey);
            using var resp = await Http.SendAsync(req, ct);
            switch ((int)resp.StatusCode)
            {
                case 401 or 403:
                    throw new InvalidOperationException(LocalizationService.Instance["Novel_DeepLBadKey"]);
                case 456:
                    throw new InvalidOperationException(LocalizationService.Instance["Novel_DeepLQuota"]);
                case 429 or 503 or 529:
                    if (attempt >= attempts - 1)
                        throw new HttpRequestException(LocalizationService.Instance["Novel_DeepLLimited"], null, System.Net.HttpStatusCode.TooManyRequests);
                    await Task.Delay(resp.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(2 << attempt), ct);
                    continue;
            }
            resp.EnsureSuccessStatusCode();
            json = await resp.Content.ReadAsStringAsync(ct);
            break;
        }
        using var doc = JsonDocument.Parse(json);
        var output = doc.RootElement.GetProperty("translations").EnumerateArray()
            .Select(t => t.GetProperty("text").GetString()?.Replace("\r", "").Replace("\n", " ").Trim() ?? "").ToList();
        if (DeepLCache.Count >= 4000) DeepLCache.Clear();
        DeepLCache[key] = output;
        return output;
    }

    internal static string BuildDeepLBody(IReadOnlyList<string> lines, string targetLang)
    {
        using var stream = new System.IO.MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            w.WriteStartArray("text");
            foreach (var line in lines) w.WriteStringValue(line);
            w.WriteEndArray();
            w.WriteString("target_lang", targetLang);
            w.WriteBoolean("preserve_formatting", true);
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static readonly ConcurrentDictionary<string, List<string>> CloudCache = new();

    private static async Task<List<string>> CloudTranslateAsync(List<string> lines, string provider, string target, CancellationToken ct)
    {
        var key = provider + "\u0001" + target + "\u0001" + string.Join("\n", lines);
        if (CloudCache.TryGetValue(key, out var hit)) return hit;
        var output = Split(await CloudAi.CompleteAsync(provider, TranslatorPrompt(target), string.Join("\n", lines), ct), lines.Count);
        if (output.Count == lines.Count)
        {
            if (CloudCache.Count >= 4000) CloudCache.Clear();
            CloudCache[key] = output;
        }
        return output;
    }

    private static string TranslatorPrompt(string target) =>
        $"You are a literary translator. Translate the user's novel text into {new CultureInfo(target).EnglishName}. " +
        "Keep the meaning, tone and names. The input has one paragraph per line; output exactly one translated line per input line, " +
        "in the same order, with no numbering, notes or extra text.";

    private static async Task<List<string>> HoshiAsync(List<string> lines, string target, CancellationToken ct)
    {
        var ollama = AppServices.Get<OllamaService>();
        if (!ollama.IsReady) throw new InvalidOperationException(LocalizationService.Instance["Novel_HoshiOff"]);
        var language = new CultureInfo(target).EnglishName;
        var system = $"You are a literary translator. Translate the user's novel text into {language}. " +
                     "Keep the meaning, tone and names. The input has one paragraph per line; output exactly one translated line per input line, " +
                     "in the same order, with no numbering, notes or extra text.";
        var output = await ollama.CompleteAsync(system, string.Join("\n", lines), ct);
        return Split(output, lines.Count);
    }

    private static List<string> Split(string text, int expected)
    {
        var parts = text.Replace("\r", "").Split('\n').Select(s => s.Trim()).ToList();
        if (parts.Count != expected) parts = parts.Where(p => p.Length > 0).ToList();
        return parts;
    }
}
