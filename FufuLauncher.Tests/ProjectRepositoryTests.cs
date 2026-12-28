using FufuLauncher.Constants;
using Xunit;

namespace FufuLauncher.Tests;

public class ProjectRepositoryTests
{
    [Fact]
    public void MirrorCheckUsesAPinnedFileInOurPublicRepo()
    {
        Assert.Matches(@"^https://raw\.githubusercontent\.com/Answer-SeTsuNa/FocalorsLauncher/[0-9a-f]{40}/LICENSE$",
            ProjectRepositories.ProbeUrl);
        Assert.Matches("^[A-F0-9]{64}$", ProjectRepositories.ProbeSha256);
    }

    [Fact]
    public void AllPublicLauncherLinksUseThePublicMainRepo()
    {
        const string home = "https://github.com/Answer-SeTsuNa/FocalorsLauncher";
        Assert.Equal(home, ApiEndpoints.GithubRepoUrl);
        Assert.Equal(home + "/issues", ApiEndpoints.GithubIssuesUrl);
        Assert.Equal(home + "/pulls", ApiEndpoints.GithubPullsUrl);
        Assert.Equal(home + "/graphs/contributors", ApiEndpoints.GithubContributorsUrl);
        Assert.Equal(home + "/issues/new?template=bug_report.yml", ApiEndpoints.GithubBugReportUrl);
        Assert.Equal(home + "/issues/new?template=feature_request.yml", ApiEndpoints.GithubFeatureRequestUrl);
        Assert.Equal("Answer-SeTsuNa/FocalorsLauncher-Plugins", ProjectRepositories.Distribution);
        Assert.Equal("Answer-SeTsuNa/FocalorsLauncher.UnlockerIsland", ProjectRepositories.MainPlugin);
        Assert.Equal("Answer-SeTsuNa/YuanShen-UnlockerLite", ProjectRepositories.LitePlugin);
        Assert.Contains(ProjectRepositories.LitePlugin, ApiEndpoints.UnlockerLiteReleaseZipUrl);
    }
}
