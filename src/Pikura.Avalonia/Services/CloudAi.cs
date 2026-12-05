using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Pikura.Avalonia.Localization;
using Pikura.Core.Settings;

namespace Pikura.Avalonia.Services;

/// <summary>Claude, OpenAI and Gemini chat APIs, used by Hoshi and novel translation when the user picks one.</summary>
public static class CloudAi
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(3) };

    public static bool IsCloud(string? provider) => provider is "claude" or "openai" or "gemini";

    public static string DisplayName(string provider) => provider switch
    {
        "claude" => "Claude",
        "openai" => "ChatGPT",
        "gemini" => "Gemini",
        _ => provider,
    };

    public static string DefaultModel(string provider) => provider switch
    {
        "claude" => "claude-sonnet-4-5",
        "openai" => "gpt-4.1-mini",
        _ => "gemini-2.5-flash",
    };

    /// <summary>Suggested models for the Settings picker; any other model name can still be typed.</summary>
    public static IReadOnlyList<string> Models(string provider) => provider switch
    {
        "claude" => ["claude-sonnet-4-5", "claude-opus-4-5", "claude-haiku-4-5"],
        "openai" => ["gpt-4.1-mini", "gpt-4.1", "gpt-4o", "gpt-5-mini", "gpt-5"],
        _ => ["gemini-2.5-flash", "gemini-2.5-pro", "gemini-2.5-flash-lite"],
    };

    internal static (string? Key, string Model) Config(AppSettings s, string provider)
    {
        var (key, model) = provider switch
        {
            "claude" => (s.ClaudeApiKey, s.ClaudeModel),
            "openai" => (s.OpenAiApiKey, s.OpenAiModel),
            _ => (s.GeminiApiKey, s.GeminiModel),
        };
        return (string.IsNullOrWhiteSpace(key) ? null : key.Trim(),
                string.IsNullOrWhiteSpace(model) ? DefaultModel(provider) : model.Trim());
    }

    public static bool HasKey(AppSettings s, string provider) => Config(s, provider).Key != null;

    public static Task<string> CompleteAsync(string provider, string system, string user, CancellationToken ct) =>
        ChatAsync(provider, system, [], user, null, ct);

    /// <summary>One request with the system prompt, earlier turns ("user"/"assistant") and the new message,
    /// with an optional image (JPEG or PNG bytes). Returns the reply text.</summary>
    public static async Task<string> ChatAsync(string provider, string system, IReadOnlyList<(string Role, string Content)> history,
        string user, byte[]? image, CancellationToken ct)
    {
        var name = DisplayName(provider);
        var (key, model) = Config(AppServices.Get<SettingsService>().Current, provider);
        if (key == null) throw new InvalidOperationException(LocalizationService.F("Ai_NoApiKey", name));

        using var req = BuildRequest(provider, key, model, system, history, user, image);
        using var resp = await Http.SendAsync(req, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        switch ((int)resp.StatusCode)
        {
            case 401 or 403:
                throw new InvalidOperationException(LocalizationService.F("Ai_BadApiKey", name));
            case 429 or 503 or 529:
                throw new HttpRequestException(LocalizationService.F("Ai_RateLimited", name), null, HttpStatusCode.TooManyRequests);
        }
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException(LocalizationService.F("Ai_RequestFailed", name, ErrorMessage(body) ?? $"HTTP {(int)resp.StatusCode}"));
        return ParseReply(provider, body).Trim();
    }

    internal static HttpRequestMessage BuildRequest(string provider, string key, string model, string system,
        IReadOnlyList<(string Role, string Content)> history, string user, byte[]? image)
    {
        var imageB64 = image is { Length: > 0 } ? Convert.ToBase64String(image) : null;
        var mime = image is [0x89, 0x50, ..] ? "image/png" : "image/jpeg";
        string url;
        var json = Json(w =>
        {
            switch (provider)
            {
                case "claude":
                    w.WriteString("model", model);
                    w.WriteNumber("max_tokens", 4096);
                    w.WriteString("system", system);
                    w.WriteStartArray("messages");
                    foreach (var (role, content) in history) Message(w, role == "assistant" ? "assistant" : "user", content);
                    w.WriteStartObject();
                    w.WriteString("role", "user");
                    w.WriteStartArray("content");
                    if (imageB64 != null)
                    {
                        w.WriteStartObject();
                        w.WriteString("type", "image");
                        w.WriteStartObject("source");
                        w.WriteString("type", "base64");
                        w.WriteString("media_type", mime);
                        w.WriteString("data", imageB64);
                        w.WriteEndObject();
                        w.WriteEndObject();
                    }
                    w.WriteStartObject();
                    w.WriteString("type", "text");
                    w.WriteString("text", user);
                    w.WriteEndObject();
                    w.WriteEndArray();
                    w.WriteEndObject();
                    w.WriteEndArray();
                    break;
                case "openai":
                    w.WriteString("model", model);
                    w.WriteStartArray("messages");
                    Message(w, "system", system);
                    foreach (var (role, content) in history) Message(w, role == "assistant" ? "assistant" : "user", content);
                    w.WriteStartObject();
                    w.WriteString("role", "user");
                    w.WriteStartArray("content");
                    w.WriteStartObject();
                    w.WriteString("type", "text");
                    w.WriteString("text", user);
                    w.WriteEndObject();
                    if (imageB64 != null)
                    {
                        w.WriteStartObject();
                        w.WriteString("type", "image_url");
                        w.WriteStartObject("image_url");
                        w.WriteString("url", $"data:{mime};base64,{imageB64}");
                        w.WriteEndObject();
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    w.WriteEndObject();
                    w.WriteEndArray();
                    break;
                default:
                    w.WriteStartObject("system_instruction");
                    w.WriteStartArray("parts");
                    w.WriteStartObject();
                    w.WriteString("text", system);
                    w.WriteEndObject();
                    w.WriteEndArray();
                    w.WriteEndObject();
                    w.WriteStartArray("contents");
                    foreach (var (role, content) in history)
                    {
                        w.WriteStartObject();
                        w.WriteString("role", role == "assistant" ? "model" : "user");
                        w.WriteStartArray("parts");
                        w.WriteStartObject();
                        w.WriteString("text", content);
                        w.WriteEndObject();
                        w.WriteEndArray();
                        w.WriteEndObject();
                    }
                    w.WriteStartObject();
                    w.WriteString("role", "user");
                    w.WriteStartArray("parts");
                    if (imageB64 != null)
                    {
                        w.WriteStartObject();
                        w.WriteStartObject("inline_data");
                        w.WriteString("mime_type", mime);
                        w.WriteString("data", imageB64);
                        w.WriteEndObject();
                        w.WriteEndObject();
                    }
                    w.WriteStartObject();
                    w.WriteString("text", user);
                    w.WriteEndObject();
                    w.WriteEndArray();
                    w.WriteEndObject();
                    w.WriteEndArray();
                    break;
            }
        });
        url = provider switch
        {
            "claude" => "https://api.anthropic.com/v1/messages",
            "openai" => "https://api.openai.com/v1/chat/completions",
            _ => $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(model)}:generateContent",
        };
        var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        switch (provider)
        {
            case "claude":
                req.Headers.TryAddWithoutValidation("x-api-key", key);
                req.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
                break;
            case "openai":
                req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
                break;
            default:
                req.Headers.TryAddWithoutValidation("x-goog-api-key", key);
                break;
        }
        return req;
    }

    internal static string ParseReply(string provider, string body)
    {
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        var sb = new StringBuilder();
        switch (provider)
        {
            case "claude":
                foreach (var part in root.GetProperty("content").EnumerateArray())
                    if (part.TryGetProperty("type", out var t) && t.GetString() == "text") sb.Append(part.GetProperty("text").GetString());
                break;
            case "openai":
                var choices = root.GetProperty("choices");
                if (choices.GetArrayLength() > 0) sb.Append(choices[0].GetProperty("message").GetProperty("content").GetString());
                break;
            default:
                if (root.TryGetProperty("candidates", out var cands) && cands.GetArrayLength() > 0
                    && cands[0].TryGetProperty("content", out var content) && content.TryGetProperty("parts", out var parts))
                    foreach (var part in parts.EnumerateArray())
                        if (part.TryGetProperty("text", out var text)) sb.Append(text.GetString());
                break;
        }
        return sb.ToString();
    }

    private static string? ErrorMessage(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var e))
                return e.ValueKind == JsonValueKind.Object && e.TryGetProperty("message", out var m) ? m.GetString() : e.ToString();
        }
        catch (JsonException) { }
        return null;
    }

    private static void Message(Utf8JsonWriter w, string role, string content)
    {
        w.WriteStartObject();
        w.WriteString("role", role);
        w.WriteString("content", content);
        w.WriteEndObject();
    }

    private static string Json(Action<Utf8JsonWriter> write)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            write(w);
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
