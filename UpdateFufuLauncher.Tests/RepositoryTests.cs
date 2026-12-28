using Updater;
using Xunit;

namespace UpdateFufuLauncher.Tests;

public sealed class RepositoryTests
{
    [Fact]
    public void UpdateProjectPointsAtTheLauncherFork()
    {
        const string repo = "Answer-SeTsuNa/FocalorsLauncher";
        Assert.Equal(repo, ApiEndpoints.GithubRepository);
        Assert.StartsWith("https://raw.githubusercontent.com/" + repo + "/", ApiEndpoints.TestFileUrl);
        Assert.EndsWith("/LICENSE", ApiEndpoints.TestFileUrl);
        var full = ApiEndpoints.GetInstallerFileName("1.2.7");
        Assert.Equal("芙卡洛斯启动器-离线本地版V1.2.7-完整-安装包.exe", full);
        Assert.Equal("https://github.com/" + repo + "/releases/latest/download/" + Uri.EscapeDataString(full),
            ApiEndpoints.GetLatestReleaseDownloadUrl(full));
        Assert.Equal("https://github.com/" + repo + "/releases", ApiEndpoints.DownloadPageUrl);
        Assert.Equal("https://github.com/" + repo + "/releases/latest/download/item",
            ApiEndpoints.GetLatestReleaseDownloadUrl("item"));
        Assert.Contains("/repos/" + repo + "/releases/tags/", ApiEndpoints.GetReleaseByTagUrl("v1"));
        Assert.Contains("/repos/" + repo + "/tags?", ApiEndpoints.GithubTagsUrl);
        Assert.Contains(repo + "/main/", ApiEndpoints.UpdateJsonUrl);
        Assert.Contains(repo + "/main/", ApiEndpoints.UpdateJsonFallbackUrl);
    }
}
