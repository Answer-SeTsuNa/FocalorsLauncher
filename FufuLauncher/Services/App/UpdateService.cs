/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using System.Text.Json;
using FufuLauncher.Contracts.Services;
using FufuLauncher.Helpers;

namespace FufuLauncher.Services;

public sealed class UpdateService(IDevBuildDetectionService devBuildDetectionService) : IUpdateService
{
    // The MCP check_update contract keeps its version fields. The only source is the
    // bundled manifest, so there are no announcement links or automatic updates.
    public async Task<UpdateProbeResult> ProbeUpdateAsync(CancellationToken cancellationToken = default)
    {
        var result = new UpdateProbeResult
        {
            CurrentVersion = AppVersionHelper.NumericVersion,
            IsPreviewBuild = AppVersionHelper.IsPreviewBuild
        };

        try
        {
            var json = await File.ReadAllTextAsync(LocalFiles.Resolve("Update.json"), cancellationToken);
            var manifest = JsonSerializer.Deserialize<UpdateInfo>(json);
            if (manifest == null || string.IsNullOrWhiteSpace(manifest.Version))
            {
                result.Message = "UpdateService_LocalManifestMissing".GetLocalized();
                return result;
            }

            result.ServerVersion = manifest.Version;
            result.PreviewVersion = manifest.PreReleaseVersion ?? string.Empty;
            result.IsDevBuild = await devBuildDetectionService.DetectAsync(result.ServerVersion);
            result.HasUpdate = AppVersionHelper.IsNewerVersion(result.ServerVersion, result.CurrentVersion);
            result.HasPreviewUpdate = AppVersionHelper.IsNewerVersion(result.PreviewVersion, result.CurrentVersion);
            result.Message = (result.HasUpdate ? "UpdateService_LocalManifestNewer" : "UpdateService_LocalManifestChecked")
                .GetLocalized();
            result.Succeeded = true;
        }
        catch (OperationCanceledException)
        {
            result.Message = "UpdateService_CancelledOrTimeout".GetLocalized();
        }
        catch (Exception ex)
        {
            DebugLog.Info("UpdateService", $"Local manifest unavailable: {ex.GetType().Name}");
            result.Message = "UpdateService_LocalManifestMissing".GetLocalized();
        }

        return result;
    }

    private sealed record UpdateInfo(string? Version, string? PreReleaseVersion);
}
