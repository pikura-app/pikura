using System;
using System.IO;

namespace Pikura.Avalonia.Services;

/// <summary>
/// WebView2 keeps its profile next to the exe by default, which isn't writable when Pikura is
/// installed under Program Files. Keep it in %LocalAppData%\Pikura\WebView2 instead.
/// </summary>
public static class WebViewDataFolder
{
    public static string Path { get; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pikura", "WebView2");

    /// <summary>Sets WEBVIEW2_USER_DATA_FOLDER for every WebView this process creates. Call at startup.</summary>
    public static void ApplyToProcess()
    {
        if (!OperatingSystem.IsWindows() ||
            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER"))) return;
        try
        {
            Directory.CreateDirectory(Path);
            Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", Path);
        }
        catch { }
    }

    /// <summary>Points a NativeWebView's EnvironmentRequested args at the writable folder (WebView2 only).</summary>
    public static void Apply(object environmentRequestedArgs)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            Directory.CreateDirectory(Path);
            environmentRequestedArgs.GetType().GetProperty("UserDataFolder")?.SetValue(environmentRequestedArgs, Path);
        }
        catch { }
    }
}
