using System.Collections.Concurrent;
using System.Text.Json;
using Pikura.Core.Models;

namespace Pikura.Core.Services;

/// <summary>
/// Two-tier (in-memory + on-disk JSON) cache for Pixiv API metadata so reopening tabs,
/// revisiting artworks, and rebooting Pikura never re-request data we already fetched
/// (eliminating startup HTTP 429 rate-limit errors).
/// Stored under <c>%LOCALAPPDATA%\Pikura\metacache\</c>.
/// </summary>
public static class PixivMetadataCache
{
    public sealed record CachedArtistGallery(
        List<string> AllIds,
        List<ArtworkPreview> Previews,
        int TotalIds,
        int LoadedCount,
        bool CanMore,
        DateTimeOffset CachedAtUtc);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
    };

    private static readonly TimeSpan PagesTtl = TimeSpan.FromDays(14);
    private static readonly TimeSpan DetailTtl = TimeSpan.FromHours(24);
    private static readonly TimeSpan ArtistGalleryTtl = TimeSpan.FromHours(2);

    private static string _rootDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Pikura", "metacache");

    private static readonly ConcurrentDictionary<string, (IReadOnlyList<ArtworkPage> Pages, DateTimeOffset ExpiresUtc)> PagesMem = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, (ArtworkDetailBody Detail, DateTimeOffset ExpiresUtc)> DetailMem = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, (CachedArtistGallery Gallery, DateTimeOffset ExpiresUtc)> ArtistMem = new(StringComparer.Ordinal);

    /// <summary>Overrides the disk cache root directory (intended for unit tests).</summary>
    internal static void SetRootDirectoryForTests(string? directory)
    {
        _rootDir = string.IsNullOrWhiteSpace(directory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pikura", "metacache")
            : directory;
        PagesMem.Clear();
        DetailMem.Clear();
        ArtistMem.Clear();
    }

    /// <summary>Clears only the in-memory tier to simulate an app restart reading from disk.</summary>
    internal static void ClearMemoryOnlyForTests()
    {
        PagesMem.Clear();
        DetailMem.Clear();
        ArtistMem.Clear();
    }

    private static string SafeFileName(string key)
    {
        Span<char> buf = stackalloc char[Math.Min(key.Length, 128)];
        int len = 0;
        foreach (var ch in key)
        {
            if (len >= buf.Length) break;
            buf[len++] = char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_';
        }
        return len > 0 ? new string(buf[..len]) : "_";
    }

    private static string GetPath(string category, string key)
        => Path.Combine(_rootDir, category, SafeFileName(key) + ".json");

    private static T? TryReadDisk<T>(string path, TimeSpan ttl)
    {
        try
        {
            var fi = new FileInfo(path);
            if (!fi.Exists || fi.Length == 0) return default;
            if (DateTime.UtcNow - fi.LastWriteTimeUtc > ttl) return default;
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<T>(json, JsonOptions);
        }
        catch
        {
            return default;
        }
    }

    private static void TryWriteDisk<T>(string path, T value)
    {
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            var json = JsonSerializer.Serialize(value, JsonOptions);
            File.WriteAllText(tmp, json);
            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            // Best-effort disk cache — never fail caller on I/O error.
        }
    }

    // ─── Artwork Pages (immutable URLs, 14-day TTL) ─────────────────────────

    public static bool TryGetArtworkPages(string artworkId, out IReadOnlyList<ArtworkPage> pages)
    {
        pages = [];
        if (string.IsNullOrWhiteSpace(artworkId)) return false;

        var now = DateTimeOffset.UtcNow;
        if (PagesMem.TryGetValue(artworkId, out var mem) && mem.ExpiresUtc > now && mem.Pages.Count > 0)
        {
            pages = mem.Pages;
            return true;
        }

        var disk = TryReadDisk<List<ArtworkPage>>(GetPath("pages", artworkId), PagesTtl);
        if (disk is { Count: > 0 })
        {
            PagesMem[artworkId] = (disk, now.Add(PagesTtl));
            pages = disk;
            return true;
        }

        return false;
    }

    public static void SetArtworkPages(string artworkId, IReadOnlyList<ArtworkPage> pages)
    {
        if (string.IsNullOrWhiteSpace(artworkId) || pages.Count == 0) return;
        PagesMem[artworkId] = (pages, DateTimeOffset.UtcNow.Add(PagesTtl));
        var snapshot = pages.ToList();
        var path = GetPath("pages", artworkId);
        _ = Task.Run(() => TryWriteDisk(path, snapshot));
    }

    // ─── Artwork Detail (24-hour TTL) ───────────────────────────────────────

    public static bool TryGetArtworkDetail(string artworkId, out ArtworkDetailBody? detail)
    {
        detail = null;
        if (string.IsNullOrWhiteSpace(artworkId)) return false;

        var now = DateTimeOffset.UtcNow;
        if (DetailMem.TryGetValue(artworkId, out var mem) && mem.ExpiresUtc > now)
        {
            detail = mem.Detail;
            return true;
        }

        var disk = TryReadDisk<ArtworkDetailBody>(GetPath("detail", artworkId), DetailTtl);
        if (disk != null)
        {
            DetailMem[artworkId] = (disk, now.Add(DetailTtl));
            detail = disk;
            return true;
        }

        return false;
    }

    public static void SetArtworkDetail(string artworkId, ArtworkDetailBody detail)
    {
        if (string.IsNullOrWhiteSpace(artworkId) || detail == null) return;
        DetailMem[artworkId] = (detail, DateTimeOffset.UtcNow.Add(DetailTtl));
        var path = GetPath("detail", artworkId);
        _ = Task.Run(() => TryWriteDisk(path, detail));
    }

    // ─── Artist Gallery Snapshot (2-hour TTL) ───────────────────────────────

    public static bool TryGetArtistGallery(string userId, out CachedArtistGallery? gallery)
    {
        gallery = null;
        if (string.IsNullOrWhiteSpace(userId)) return false;

        var now = DateTimeOffset.UtcNow;
        if (ArtistMem.TryGetValue(userId, out var mem) && mem.ExpiresUtc > now)
        {
            gallery = mem.Gallery;
            return true;
        }

        var disk = TryReadDisk<CachedArtistGallery>(GetPath("artist", userId), ArtistGalleryTtl);
        if (disk is { Previews.Count: > 0 })
        {
            ArtistMem[userId] = (disk, now.Add(ArtistGalleryTtl));
            gallery = disk;
            return true;
        }

        return false;
    }

    public static void SetArtistGallery(string userId, CachedArtistGallery gallery)
    {
        if (string.IsNullOrWhiteSpace(userId) || gallery.Previews.Count == 0) return;
        ArtistMem[userId] = (gallery, DateTimeOffset.UtcNow.Add(ArtistGalleryTtl));
        var path = GetPath("artist", userId);
        _ = Task.Run(() => TryWriteDisk(path, gallery));
    }

    public static void InvalidateArtistGallery(string userId)
    {
        if (string.IsNullOrWhiteSpace(userId)) return;
        ArtistMem.TryRemove(userId, out _);
        try
        {
            var path = GetPath("artist", userId);
            if (File.Exists(path)) File.Delete(path);
        }
        catch { }
    }

    public static void ClearArtistGalleries()
    {
        ArtistMem.Clear();
        try
        {
            var dir = Path.Combine(_rootDir, "artist");
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        catch { }
    }
}
