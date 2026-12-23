/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using System.IO.Compression;
using System.Text;
using FufuLauncher.Constants;
using FufuLauncher.Contracts.Services;
using FufuLauncher.Helpers;

namespace FufuLauncher.Services
{
    public interface IPluginUpdateService
    {
        Task ExecuteAutoUpdateAsync(StringBuilder logBuilder);

        Task<bool> InstallOrUpdateMainPluginAsync(StringBuilder? logBuilder = null,
            CancellationToken cancellationToken = default);
    }

    public class PluginUpdateService : IPluginUpdateService
    {
        public const string AutoUpdatePluginKey = "IsAutoUpdatePluginEnabled";
        public Task ExecuteAutoUpdateAsync(StringBuilder logBuilder) => Task.CompletedTask;
        public Task<bool> InstallOrUpdateMainPluginAsync(StringBuilder? logBuilder = null,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            logBuilder?.AppendLine("本地版不下载或更新游戏插件。");
            return Task.FromResult(false);
        }
    }
}
