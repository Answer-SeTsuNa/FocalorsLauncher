/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using System.Collections.Concurrent;
using System.Net;
using FufuLauncher.Helpers;

namespace FufuLauncher.Services.EasterEgg;

public static class EasterEggMediaCache
{
    public static string CacheDirectory => Path.Combine(Path.GetTempPath(), "FufuLauncher", "EasterEgg");

    public static Task<string?> GetVideoAsync(CancellationToken cancellationToken = default) =>
        Cached("BgVideo.mp4", cancellationToken);
    public static Task<string?> GetMusicAsync(CancellationToken cancellationToken = default) =>
        Cached("BgMusic.wav", cancellationToken);
    private static Task<string?> Cached(string name, CancellationToken token)
    {
        var file = Path.Combine(CacheDirectory, name);
        return Task.FromResult(!token.IsCancellationRequested && IsUsableFile(file) ? file : null);
    }

    private static bool IsUsableFile(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists && info.Length > 0;
        }
        catch
        {
            return false;
        }
    }

}
