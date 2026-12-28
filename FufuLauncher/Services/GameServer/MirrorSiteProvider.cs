/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using System.Text.Json;
using System.Text.Json.Serialization;
using FufuLauncher.Helpers;

namespace FufuLauncher.Services.GameServer;

internal sealed class MirrorSiteConfig
{
    [JsonPropertyName("Mirrors")]
    public List<string> Mirrors
    {
        get;
        set;
    } = new();
}

internal static class MirrorSiteProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly string ConfigPath =
        Path.Combine(AppContext.BaseDirectory, "Assets", "mirrors.json");

    public static MirrorSiteConfig LoadConfig()
    {
        try
        {
            if (!File.Exists(ConfigPath))
            {
                DebugLog.Info("MirrorSiteProvider", $"[MirrorSiteProvider] mirrors.json not found: {ConfigPath}");
                return new MirrorSiteConfig();
            }

            var config = JsonSerializer.Deserialize<MirrorSiteConfig>(File.ReadAllText(ConfigPath), JsonOptions);
            config ??= new MirrorSiteConfig();
            DebugLog.Info("MirrorSiteProvider",
                $"[MirrorSiteProvider] Loaded {config.Mirrors.Count} mirror(s)");
            return config;
        }
        catch (Exception ex)
        {
            DebugLog.Info("MirrorSiteProvider", $"[MirrorSiteProvider] Failed to load mirrors.json: {ex.Message}");
            return new MirrorSiteConfig();
        }
    }
}
