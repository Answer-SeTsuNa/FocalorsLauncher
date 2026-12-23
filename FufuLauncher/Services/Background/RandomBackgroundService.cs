using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using FufuLauncher.Helpers;

namespace FufuLauncher.Services.Background;

public enum RandomBackgroundType
{
    All,
    Home,
    Cg
}

public static class RandomBackgroundService
{
    public const string PinnedSettingKey = "IsRandomBackgroundPinned";
    public static string Gallery => Path.Combine(AppPaths.DataDir, "Backgrounds");
    private const int MaxImageSize = 20 * 1024 * 1024;
    private static readonly object DisplayedImageLock = new();
    private static byte[]? _lastDisplayedBytes;
    private static string? _lastDisplayedPath;
    private static int _generation;

    public static string CacheDirectory => Path.Combine(AppPaths.CacheDir, "RandomBackground");

    public static string PinnedImagePath =>
        Path.Combine(AppPaths.DataDir, "RandomBackgroundPinned", "pinned.img");

    public static bool HasPinnedImage => File.Exists(PinnedImagePath);

    public static RandomBackgroundType ParseType(string? value) =>
        Enum.TryParse<RandomBackgroundType>(value, true, out var type) &&
        Enum.IsDefined(typeof(RandomBackgroundType), type)
            ? type
            : RandomBackgroundType.All;

    private static string GetCacheFilePath(RandomBackgroundType type)
    {
        var fileName = type switch
        {
            RandomBackgroundType.Home => "next_home.img",
            RandomBackgroundType.Cg => "next_cg.img",
            _ => "next_all.img"
        };
        return Path.Combine(CacheDirectory, fileName);
    }

    public static async Task<BackgroundRenderResult?> LoadCachedAsync(RandomBackgroundType type)
    {
        var path = GetCacheFilePath(type);
        if (!File.Exists(path)) return null;

        try
        {
            var image = await BackgroundImageLoader.LoadFileAsync(path);
            lock (DisplayedImageLock)
            {
                _lastDisplayedPath = path;
                _lastDisplayedBytes = null;
            }

            return new BackgroundRenderResult { ImageSource = image, IsVideo = false };
        }
        catch (Exception ex)
        {
            DebugLog.Info("RandomBackgroundService", $"[RandomBackground] Failed to load cache: {ex.Message}");
            TryDelete(path);
            return null;
        }
    }

    public static async Task<BackgroundRenderResult?> LoadPinnedAsync()
    {
        var path = PinnedImagePath;
        if (!File.Exists(path)) return null;

        try
        {
            var image = await BackgroundImageLoader.LoadFileAsync(path);
            lock (DisplayedImageLock)
            {
                _lastDisplayedPath = path;
                _lastDisplayedBytes = null;
            }

            return new BackgroundRenderResult { ImageSource = image, IsVideo = false };
        }
        catch (Exception ex)
        {
            DebugLog.Info("RandomBackgroundService", $"[RandomBackground] Failed to load pinned image: {ex.Message}");
            return null;
        }
    }

    public static async Task<bool> PinCurrentImageAsync()
    {
        byte[]? bytes;
        string? sourcePath;
        lock (DisplayedImageLock)
        {
            bytes = _lastDisplayedBytes;
            sourcePath = _lastDisplayedPath;
        }

        if (bytes == null && (sourcePath == null || !File.Exists(sourcePath)))
            return false;

        var directory = Path.GetDirectoryName(PinnedImagePath);
        if (string.IsNullOrEmpty(directory))
            return false;

        var temp = PinnedImagePath + ".tmp";
        try
        {
            Directory.CreateDirectory(directory);
            if (bytes != null)
                await File.WriteAllBytesAsync(temp, bytes);
            else
                File.Copy(sourcePath!, temp, true);

            File.Move(temp, PinnedImagePath, true);
            lock (DisplayedImageLock)
            {
                _lastDisplayedPath = PinnedImagePath;
                _lastDisplayedBytes = null;
            }

            return true;
        }
        catch (Exception ex)
        {
            DebugLog.Info("RandomBackgroundService", $"[RandomBackground] Failed to pin current image: {ex.Message}");
            TryDelete(temp);
            return false;
        }
    }

    public static async Task<BackgroundRenderResult?> FetchAndCacheAsync(RandomBackgroundType type)
    {
        var generation = Volatile.Read(ref _generation);
        byte[]? first = null, second = null;
        try
        {
            Directory.CreateDirectory(Gallery);
            var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            var selected = type == RandomBackgroundType.All ? Gallery : Path.Combine(Gallery, type.ToString());
            IEnumerable<string> Images(string path) => Directory.Exists(path)
                ? Directory.EnumerateFiles(path, "*", options)
                    .Where(x => Path.GetExtension(x).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp")
                : Enumerable.Empty<string>();
            var candidates = Images(selected);
            if (type == RandomBackgroundType.All)
                candidates = candidates.Concat(Images(Path.Combine(Gallery,"Home"))).Concat(Images(Path.Combine(Gallery,"Cg")));
            else if (!candidates.Any()) candidates = Images(Gallery);
            foreach (var path in candidates.OrderBy(_ => Random.Shared.Next()).Take(12))
            {
                try
                {
                    if (new FileInfo(path).Length is <= 0 or > MaxImageSize) continue;
                    var data = await File.ReadAllBytesAsync(path);
                    if (first is null) first = data;
                    else { second = data; break; }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex) { DebugLog.Info("LocalGallery", ex.GetType().Name); }
        if (first is null) return null; // keep the pinned image, existing cache or built-in fallback
        if (generation != Volatile.Read(ref _generation))
            return null;

        var display = await CreateResultAsync(first);
        byte[]? displayBytes;
        byte[]? cache;
        if (display != null)
        {
            displayBytes = first;
            cache = second ?? first;
        }
        else
        {
            display = await CreateResultAsync(second);
            displayBytes = second;
            cache = second;
        }

        if (display == null || displayBytes == null || cache == null || cache.Length == 0)
            return null;

        lock (DisplayedImageLock)
        {
            _lastDisplayedBytes = displayBytes;
            _lastDisplayedPath = null;
        }

        await SaveNextCacheAsync(cache, type, generation);
        return display;
    }

    private static async Task<BackgroundRenderResult?> CreateResultAsync(byte[]? bytes)
    {
        if (bytes is not { Length: > 0 })
            return null;

        var temp = Path.Combine(CacheDirectory, $"display_{Guid.NewGuid():N}.img");
        try
        {
            Directory.CreateDirectory(CacheDirectory);
            await File.WriteAllBytesAsync(temp, bytes);
            var image = await BackgroundImageLoader.LoadFileAsync(temp);
            return new BackgroundRenderResult { ImageSource = image, IsVideo = false };
        }
        catch (Exception ex)
        {
            DebugLog.Info("RandomBackgroundService", $"[RandomBackground] Image decode failed: {ex.Message}");
            return null;
        }
        finally
        {
            TryDelete(temp);
        }
    }

    private static async Task SaveNextCacheAsync(byte[] bytes, RandomBackgroundType type, int generation)
    {
        try
        {
            Directory.CreateDirectory(CacheDirectory);
            var temp = Path.Combine(CacheDirectory, $"next_{Guid.NewGuid():N}.tmp");
            await File.WriteAllBytesAsync(temp, bytes);

            if (generation != Volatile.Read(ref _generation))
            {
                TryDelete(temp);
                return;
            }

            var cachePath = GetCacheFilePath(type);
            File.Move(temp, cachePath, true);

            if (generation != Volatile.Read(ref _generation))
                TryDelete(cachePath);
        }
        catch (Exception ex)
        {
            if (generation == Volatile.Read(ref _generation))
                DebugLog.Info("RandomBackgroundService", $"[RandomBackground] Failed to write cache: {ex.Message}");
        }
    }

    public static void ClearCache()
    {
        Interlocked.Increment(ref _generation);
        try
        {
            if (Directory.Exists(CacheDirectory))
                Directory.Delete(CacheDirectory, true);
        }
        catch (Exception ex)
        {
            DebugLog.Info("RandomBackgroundService", $"[RandomBackground] Failed to clean cache: {ex.Message}");
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
        }
    }
}