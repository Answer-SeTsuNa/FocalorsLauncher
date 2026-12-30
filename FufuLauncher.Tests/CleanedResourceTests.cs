using FufuLauncher.Services.GameServer;
using Xunit;

namespace FufuLauncher.Tests;

public sealed class CleanedResourceTests : IDisposable
{
    private const string Movie = "YuanShen_Data/StreamingAssets/VideoAssets/StandaloneWindows64/old.usm";
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("Focalors-Assets-");
    private readonly List<string> _files = [];

    [Theory]
    [InlineData(Movie, false)]
    [InlineData(@"YuanShen_Data\StreamingAssets\AudioAssets\Chinese\past.pck", false)]
    [InlineData("YuanShen_Data/StreamingAssets/AudioAssets/English(US)/past.pck", false)]
    [InlineData("GenshinImpact_Data/StreamingAssets/AudioAssets/Japanese/past.pck", true)]
    [InlineData("GenshinImpact_Data/StreamingAssets/AudioAssets/Korean/past.PCK", true)]
    [InlineData("GenshinImpact_Data/StreamingAssets/VideoAssets/StandaloneWindows64/past.USM", true)]
    public void PreservesOnlyTheSelectedInstallationWhileLocked(string name, bool overseas)
    {
        Assert.False(Preserve(name, overseas));
        string path = Create(name, readOnly: true);
        Assert.True(Preserve(name, overseas));
        Assert.False(Preserve(name, !overseas));
        File.SetAttributes(path, FileAttributes.Normal);
        Assert.False(Preserve(name, overseas));
    }

    [Theory]
    [InlineData("YuanShen_Data/StreamingAssets/AudioAssets/SFX/common.pck")]
    [InlineData("YuanShen_Data/StreamingAssets/AudioAssets/Chinese/extra/file.pck")]
    [InlineData("YuanShen_Data/StreamingAssets/AudioAssets/Chinese/index.json")]
    [InlineData("YuanShen_Data/StreamingAssets/VideoAssets/StandaloneWindows64/index.bin")]
    [InlineData("YuanShen_Data/StreamingAssets/VideoAssets/StandaloneWindows64/sub/movie.usm")]
    [InlineData("other/YuanShen_Data/StreamingAssets/VideoAssets/StandaloneWindows64/movie.usm")]
    [InlineData("YuanShen_Data/Persistent/AudioAssets/Japanese/file.pck")]
    public void UnrelatedEmptyReadOnlyFilesStillRequireRepair(string name)
    {
        Create(name, readOnly: true);
        Assert.False(Preserve(name));
    }

    [Fact]
    public void PersistentMarkerOnlyAppliesIfThePackagedCopyIsMissing()
    {
        Create(Movie.Replace("StreamingAssets", "Persistent"), readOnly: true);
        Assert.True(Preserve(Movie));
        string path = Create(Movie, readOnly: false);
        Assert.False(Preserve(Movie));
        File.WriteAllText(path, "broken");
        File.SetAttributes(path, FileAttributes.ReadOnly);
        Assert.False(Preserve(Movie));
    }

    [Fact]
    public void ADirectoryOrTraversalIsNotAResourceMarker()
    {
        Directory.CreateDirectory(Path.Combine(_root.FullName, Movie));
        Create(Movie.Replace("StreamingAssets", "Persistent"), readOnly: true);
        Assert.False(Preserve(Movie));
        Create("YuanShen_Data/StreamingAssets/AudioAssets/misc.pck", readOnly: true);
        Assert.False(Preserve("YuanShen_Data/StreamingAssets/AudioAssets/Chinese/../misc.pck"));
    }

    private bool Preserve(string name, bool overseas = false) =>
        CutsceneProtectionService.ShouldPreserveCleanedAsset(_root.FullName, overseas, name);

    private string Create(string name, bool readOnly)
    {
        string path = Path.Combine(_root.FullName, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, []);
        _files.Add(path);
        if (readOnly)
            File.SetAttributes(path, FileAttributes.ReadOnly);
        return path;
    }

    public void Dispose()
    {
        foreach (string file in _files)
            File.SetAttributes(file, FileAttributes.Normal);
        _root.Delete(recursive: true);
    }
}
