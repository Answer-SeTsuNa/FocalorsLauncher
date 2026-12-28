/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using FufuLauncher.Contracts.Services;
using FufuLauncher.Helpers;

namespace FufuLauncher.Services
{
    public partial class LightweightPluginService
    {
        public const string SettingKey = "IsLightweightMode";

        public const string LitePluginFolderName = "YuanShen-UnlockerLite";
        public const string LitePluginDllName = "YuanShen-UnlockerLite.dll";
        public const string LitePluginConfigName = "Config.ini";
        public const string MainPluginFolderName = "FuFuPlugin";
        public const string MainPluginDllName = "FufuLauncher.UnlockerIsland.dll";

        private readonly ILocalSettingsService _localSettings;
        private readonly object _stateLock = new();
        private bool _initialized;
        private bool _isLightweightMode;

        public LightweightPluginService(ILocalSettingsService localSettings)
        {
            _localSettings = localSettings;
        }

        public static string PluginsDir => Path.Combine(AppContext.BaseDirectory, "Plugins");

        public static string LitePluginDir => Path.Combine(PluginsDir, LitePluginFolderName);
        public static string LitePluginDllPath => Path.Combine(LitePluginDir, LitePluginDllName);
        public static string LitePluginDisabledPath => LitePluginDllPath + ".disabled";

        public static string LitePluginShortDisabledPath => Path.Combine(LitePluginDir,
            Path.GetFileNameWithoutExtension(LitePluginDllName) + ".disabled");

        public static string LitePluginConfigPath => Path.Combine(LitePluginDir, LitePluginConfigName);

        public static string MainPluginDir => Path.Combine(PluginsDir, MainPluginFolderName);
        public static string MainPluginDllPath => Path.Combine(MainPluginDir, MainPluginDllName);
        public static string MainPluginDisabledPath => MainPluginDllPath + ".disabled";

        public static string MainPluginShortDisabledPath => Path.Combine(MainPluginDir,
            Path.GetFileNameWithoutExtension(MainPluginDllName) + ".disabled");

        public static string? FindLitePluginDisabledPath()
        {
            if (File.Exists(LitePluginDisabledPath)) return LitePluginDisabledPath;
            if (File.Exists(LitePluginShortDisabledPath)) return LitePluginShortDisabledPath;
            return null;
        }

        public static string? FindMainPluginDisabledPath()
        {
            if (File.Exists(MainPluginDisabledPath)) return MainPluginDisabledPath;
            if (File.Exists(MainPluginShortDisabledPath)) return MainPluginShortDisabledPath;
            return null;
        }

        public static bool IsLitePluginInstalled =>
            File.Exists(LitePluginDllPath) || FindLitePluginDisabledPath() != null;

        public bool IsLightweightMode
        {
            get
            {
                EnsureInitialized();
                lock (_stateLock)
                {
                    return _isLightweightMode;
                }
            }
        }

        public async Task InitializeAsync()
        {
            if (_initialized) return;

            bool value = false;
            try
            {
                var stored = await _localSettings.ReadSettingAsync(SettingKey);
                value = stored != null && Convert.ToBoolean(stored);
            }
            catch (Exception ex)
            {
                DebugLog.Info("LightweightPluginService",
                    $"[LightweightMode] Failed to read mode setting: {ex.Message}");
            }

            lock (_stateLock)
            {
                _isLightweightMode = value;
                _initialized = true;
            }
        }

        private void EnsureInitialized()
        {
            if (_initialized) return;

            try
            {
                InitializeAsync().GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                DebugLog.Info("LightweightPluginService", $"[LightweightMode] Failed to initialize: {ex.Message}");
                lock (_stateLock)
                {
                    _initialized = true;
                }
            }
        }

        public async Task SetLightweightModeAsync(bool enabled)
        {
            lock (_stateLock)
            {
                _isLightweightMode = enabled;
                _initialized = true;
            }

            await _localSettings.SaveSettingAsync(SettingKey, enabled);
        }

        public static void DisableMainPluginIfPresent()
        {
            try
            {
                if (File.Exists(MainPluginDllPath))
                {
                    File.Move(MainPluginDllPath, MainPluginDisabledPath, true);
                }
            }
            catch (Exception ex)
            {
                DebugLog.Info("LightweightPluginService",
                    $"[LightweightMode] Failed to disable main plugin: {ex.Message}");
            }
        }

        public static bool TryEnableMainPlugin()
        {
            try
            {
                if (File.Exists(MainPluginDllPath)) return true;

                var disabledPath = FindMainPluginDisabledPath();
                if (disabledPath != null && PluginGameVersionGuard.IsPluginUsable(MainPluginDllPath))
                {
                    File.Move(disabledPath, MainPluginDllPath, true);
                    return true;
                }
            }
            catch (Exception ex)
            {
                DebugLog.Info("LightweightPluginService",
                    $"[LightweightMode] Failed to enable main plugin: {ex.Message}");
            }

            return false;
        }

        public static bool TryEnableLitePlugin()
        {
            try
            {
                if (File.Exists(LitePluginDllPath)) return true;

                var disabledPath = FindLitePluginDisabledPath();
                if (disabledPath != null && PluginGameVersionGuard.IsPluginUsable(LitePluginDllPath))
                {
                    File.Move(disabledPath, LitePluginDllPath, true);
                    return true;
                }
            }
            catch (Exception ex)
            {
                DebugLog.Info("LightweightPluginService",
                    $"[LightweightMode] Failed to enable lite plugin: {ex.Message}");
            }

            return false;
        }

        public static bool DisableLitePluginIfPresent()
        {
            try
            {
                if (File.Exists(LitePluginDllPath))
                {
                    File.Move(LitePluginDllPath, LitePluginDisabledPath);
                    return true;
                }
            }
            catch (Exception ex)
            {
                DebugLog.Info("LightweightPluginService",
                    $"[LightweightMode] Failed to disable lite plugin: {ex.Message}");
            }

            return false;
        }

        public string? GetInstallBlockReason(string? folderName, string? dllName)
        {
            if (IsMainPluginPackage(folderName, dllName))
            {
                return IsLightweightMode ? "LightweightMode_BlockMainInstall".GetLocalized() : null;
            }

            if (IsLitePluginPackage(folderName, dllName))
            {
                return IsLightweightMode ? null : "LightweightMode_BlockLiteInstall".GetLocalized();
            }

            return null;
        }

        public static bool IsMainPluginPackage(string? folderName, string? dllName)
        {
            if (!string.IsNullOrEmpty(folderName) &&
                folderName.Contains(MainPluginFolderName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return MatchesDllName(dllName, MainPluginDllName);
        }

        private static bool IsLitePluginPackage(string? folderName, string? dllName)
        {
            if (!string.IsNullOrEmpty(folderName) &&
                folderName.Contains(LitePluginFolderName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return MatchesDllName(dllName, LitePluginDllName);
        }

        private static bool MatchesDllName(string? fileName, string expectedDllName)
        {
            if (string.IsNullOrEmpty(fileName)) return false;

            return fileName.Equals(expectedDllName, StringComparison.OrdinalIgnoreCase) ||
                   fileName.Equals(expectedDllName + ".disabled", StringComparison.OrdinalIgnoreCase);
        }

        public bool EnforceModeAtLaunch(bool lightweight)
        {
            if (lightweight)
            {
                bool mainPluginWasEnabled = File.Exists(MainPluginDllPath);
                DisableMainPluginIfPresent();
                return mainPluginWasEnabled;
            }

            return DisableLitePluginIfPresent();
        }
    }
}
