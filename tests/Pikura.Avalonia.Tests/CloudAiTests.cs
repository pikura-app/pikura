using System.Text.Json;
using Pikura.Avalonia.Services;
using Xunit;

namespace Pikura.Avalonia.Tests;

public class CloudAiTests
{
    [Theory]
    [InlineData("claude", "https://api.anthropic.com/v1/messages", "x-api-key")]
    [InlineData("openai", "https://api.openai.com/v1/chat/completions", "Authorization")]
    [InlineData("gemini", "https://generativelanguage.googleapis.com/v1beta/models/m:generateContent", "x-goog-api-key")]
    public async Task RequestGoesToTheProviderWithItsKeyHeader(string provider, string url, string header)
    {
        using var req = CloudAi.BuildRequest(provider, "k", "m", "sys", [("user", "hi"), ("assistant", "hello")], "next", null);

        Assert.Equal(url, req.RequestUri!.ToString());
        Assert.True(req.Headers.Contains(header));
        var body = await req.Content!.ReadAsStringAsync();
        Assert.Contains("next", body);
        Assert.Contains("hello", body);
        Assert.Contains("sys", body);
    }

    [Fact]
    public async Task ClaudeImageGoesBeforeTheText()
    {
        using var req = CloudAi.BuildRequest("claude", "k", "m", "sys", [], "what is this", [0xFF, 0xD8, 0xFF]);
        using var doc = JsonDocument.Parse(await req.Content!.ReadAsStringAsync());
        var content = doc.RootElement.GetProperty("messages")[0].GetProperty("content");
        Assert.Equal("image", content[0].GetProperty("type").GetString());
        Assert.Equal("image/jpeg", content[0].GetProperty("source").GetProperty("media_type").GetString());
        Assert.Equal("text", content[1].GetProperty("type").GetString());
    }

    [Theory]
    [InlineData("claude", """{"content":[{"type":"text","text":"A"},{"type":"text","text":"B"}]}""", "AB")]
    [InlineData("openai", """{"choices":[{"message":{"role":"assistant","content":"A"}}]}""", "A")]
    [InlineData("gemini", """{"candidates":[{"content":{"parts":[{"text":"A"},{"text":"B"}]}}]}""", "AB")]
    public void RepliesAreRead(string provider, string body, string expected) =>
        Assert.Equal(expected, CloudAi.ParseReply(provider, body));

    [Theory]
    [InlineData("claude", "claude")]
    [InlineData("gemini", "gemini")]
    [InlineData("openai", "openai")]
    public void CloudTranslatorsAreKept(string setting, string expected) =>
        Assert.Equal(expected, NovelTranslation.Provider(setting));
}
