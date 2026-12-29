/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using System.IO;
using System.Text;
using FufuLauncher.Contracts.Services;
using FufuLauncher.Helpers;

namespace FufuLauncher.Services;

public sealed class PluginConfigGuardService
{
    private static readonly SemaphoreSlim FetchGate = new(1, 1);

    private readonly IDevBuildDetectionService _devBuildDetection;

    public PluginConfigGuardService(IDevBuildDetectionService devBuildDetection)
    {
        _devBuildDetection = devBuildDetection;
        PluginConfigGuard.AttachExemptBuildProvider(() =>
            AppVersionHelper.IsPreviewBuild || _devBuildDetection.IsDevBuild);
    }

    public async Task<bool> RefreshBaselineAsync(CancellationToken cancellationToken = default)
    {
        if (PluginConfigGuard.IsExemptBuild)
        {
            DebugLog.Info("PluginConfigGuardService",
                "[PluginConfigGuard] Skipped baseline refresh: dev or preview build");
            return false;
        }

        await FetchGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var bytes = await File.ReadAllBytesAsync(LocalFiles.Resolve("config.ini"), cancellationToken)
                .ConfigureAwait(false);
            var baseline = CreateBaseline(Decode(bytes));
            if (baseline == null)
            {
                DebugLog.Info("PluginConfigGuardService", "[PluginConfigGuard] Invalid local config.ini");
                return false;
            }

            var existing = PluginConfigBaseline.Read(AppPaths.MainPluginConfigBaselineFile);
            if (existing != null && existing.Content == baseline.Content && existing.SourceUrl == baseline.SourceUrl &&
                existing.Description == baseline.Description && existing.BuildDateText == baseline.BuildDateText &&
                existing.BuildMonth == baseline.BuildMonth && existing.BuildDay == baseline.BuildDay)
                return true;
            PluginConfigBaseline.Write(AppPaths.MainPluginConfigBaselineFile, baseline);
            DebugLog.Info("PluginConfigGuardService",
                $"[PluginConfigGuard] Local baseline saved ({baseline.BuildDateText}, {baseline.Content.Length} chars)");
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            DebugLog.Info("PluginConfigGuardService", $"[PluginConfigGuard] Local baseline unavailable: {ex.GetType().Name}");
            return false;
        }
        finally
        {
            FetchGate.Release();
        }
    }

    private static PluginConfigBaseline? CreateBaseline(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        text = text.TrimStart('\uFEFF');
        var document = PluginConfigDocument.Parse(PluginConfigBaseline.SplitLines(text));

        var generalFile = document.GetValue("General", "File");
        if (!string.Equals(Path.GetFileName(generalFile?.Trim()), LightweightPluginService.MainPluginDllName,
                StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var description = document.GetValue("General", "Description") ?? string.Empty;
        if (!PluginConfigBaseline.TryParseBuildDate(description, out var month, out var day, out var dateText))
        {
            return null;
        }

        return new PluginConfigBaseline
        {
            SourceUrl = "LocalFiles/config.ini",
            FetchedAtUtc = DateTimeOffset.UtcNow,
            Description = description,
            BuildMonth = month,
            BuildDay = day,
            BuildDateText = dateText,
            Content = text
        };
    }

    private static string Decode(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        }

        return Encoding.UTF8.GetString(bytes);
    }
}