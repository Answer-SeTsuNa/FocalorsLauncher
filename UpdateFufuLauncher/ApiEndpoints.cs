/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using FufuLauncher.Constants;

namespace Updater;

public static class ApiEndpoints
{
    // The standalone updater is not invoked or shipped by the local launcher.
    private const string RawProject = ProjectRepositories.Raw + "/main";
    public const string UpdateJsonUrl = RawProject + "/FufuLauncher/Update.json";
    public const string UpdateJsonFallbackUrl = RawProject + "/FufuLauncher/LocalFiles/Update.json";

    public const string GithubApiBase = ProjectRepositories.Api;
    public const string GithubWebBase = ProjectRepositories.Web;
    public const string GithubRepository = ProjectRepositories.Launcher;
    public const string GithubTagsUrl = GithubApiBase + "/repos/" + GithubRepository + "/tags?per_page=100";

    public const string NodeBaseUrl = "offline://nodes";
    public const string NodeStatusUrl = NodeBaseUrl + "/api/status";
    public const string NodeSwitchUrl = "offline://nodes/DownloadNode.json";
    public const string R2BaseUrl = "offline://cdn";

    public const string TestFileUrl = ProjectRepositories.ProbeUrl;
    public const string TestFileSha256 = ProjectRepositories.ProbeSha256;
    public const string DownloadPageUrl = ProjectRepositories.Home + "/releases";

    // Keep the release asset name aligned with BuildInstaller.ps1 -WithPlugins.
    public static string GetInstallerFileName(string version) => $"芙卡洛斯启动器-离线本地版V{version}-完整-安装包.exe";

    public static string GetLatestReleaseDownloadUrl(string fileName) =>
        $"{GithubWebBase}/{GithubRepository}/releases/latest/download/{Uri.EscapeDataString(fileName)}";

    public static string GetReleaseByTagUrl(string tagName) =>
        $"{GithubApiBase}/repos/{GithubRepository}/releases/tags/{Uri.EscapeDataString(tagName)}";

    public static string GetR2InstallerUrl(string version) =>
        $"{R2BaseUrl}/{GetInstallerFileName(version)}";

    public static string GetNodeDownloadUrl(string downloadPath) =>
        downloadPath.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? downloadPath
            : $"{NodeBaseUrl}/{(downloadPath.StartsWith('/') ? downloadPath.Substring(1) : downloadPath)}";

    public static string GetMirrorUrl(string domain, string targetUrl) => $"https://{domain}/{targetUrl}";
}
