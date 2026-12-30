using FufuLauncher.Services.GameServer;
using Xunit;

namespace FufuLauncher.Tests;

public sealed class GameResourceTransactionTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("Focalors-AssetSwitch-");
    private string Game => Path.Combine(_root.FullName, "模拟游戏");
    private string Cache => Path.Combine(_root.FullName, "暂存");

    private static string Create(string folder, string file, string content)
    {
        string path = Path.Combine(folder, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private string[] Snapshot() => Directory.GetFiles(_root.FullName, "*", SearchOption.AllDirectories)
        .Select(file => Path.GetRelativePath(_root.FullName, file) + "=" + File.ReadAllText(file))
        .OrderBy(value => value, StringComparer.Ordinal).ToArray();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RestoresGameAndExistingCacheOnLateFailure(bool cancel)
    {
        var first = Create(Game, "a/1", "original");
        var next = Create(Cache, "new/1", "new");
        var existing = Create(Cache, "old/1", "saved");
        var before = Snapshot();
        using var cts = new CancellationTokenSource();
        Exception? error = await Record.ExceptionAsync(() =>
            GameResourceTransaction.RunAsync(Game, Cache, cts.Token, batch =>
            {
                batch.MoveFile(first, existing);
                batch.MoveFile(next, first);
                if (cancel) cts.Cancel();
                batch.MoveFile(Path.Combine(Cache, "missing"), Path.Combine(Game, "2"));
                return Task.CompletedTask;
            }));
        if (cancel) Assert.IsType<OperationCanceledException>(error);
        else Assert.IsType<FileNotFoundException>(error);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public async Task LockedSecondFileRollsBackFirstReplacement()
    {
        if (!OperatingSystem.IsWindows()) return;
        string first = Create(Game, "first", "old1");
        string second = Create(Game, "second", "old2");
        string next = Create(Cache, "first", "new1");
        string next2 = Create(Cache, "second", "new2");
        string[] before = Snapshot();
        using var held = new FileStream(second, FileMode.Open, FileAccess.Read, FileShare.Read);
        await Assert.ThrowsAnyAsync<IOException>(() =>
            GameResourceTransaction.RunAsync(Game, Cache, default, batch =>
            {
                batch.MoveFile(next, first);
                batch.MoveFile(next2, second);
                return Task.CompletedTask;
            }));
        Assert.Equal(before, Snapshot());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MergingIntoExistingFolderPreservesBothUnlistedFiles(bool fail)
    {
        string from = Path.Combine(Game, "from");
        string to = Path.Combine(Game, "to");
        Create(from, "a/match.txt", "source");
        Create(to, "a/match.txt", "target");
        Create(from, "b/sub/only.txt", "other");
        string[] before = Snapshot();
        var error = await Record.ExceptionAsync(() => GameResourceTransaction.RunAsync(Game, Cache, default, batch =>
        {
            batch.MergeDataDirectory(from, to);
            if (fail) throw new IOException();
            return Task.CompletedTask;
        }));
        if (fail)
        {
            Assert.IsType<IOException>(error);
            Assert.Equal(before, Snapshot());
            return;
        }

        Assert.Null(error);
        Assert.False(Directory.Exists(from));
        Assert.Equal("source", File.ReadAllText(Path.Combine(to, "a/match.txt")));
        Assert.Equal("target", File.ReadAllText(Assert.Single(
            Directory.GetFiles(to, "*.backup", SearchOption.AllDirectories))));
        Assert.Equal("other", File.ReadAllText(Path.Combine(to, "b/sub/only.txt")));
    }

    [Fact]
    public async Task RejectsOutOfScopeAndOverlappingDestinations()
    {
        var file = Create(Game, "old/item", "original");
        var before = Snapshot();
        await GameResourceTransaction.RunAsync(Game, Cache, default, batch =>
        {
            Assert.Throws<InvalidDataException>(() => batch.MoveFile(file, Path.Combine(_root.FullName, "outside")));
            Assert.Throws<InvalidDataException>(() => batch.MoveFile(file, file));
            Assert.Throws<InvalidDataException>(() =>
                batch.MergeDataDirectory(Path.Combine(Game, "old"), Path.Combine(Game, "old/sub")));
            return Task.CompletedTask;
        });
        Assert.Equal(before, Snapshot());
    }

    public void Dispose()
    {
        if (_root.Parent?.FullName.Equals(Path.TrimEndingDirectorySeparator(Path.GetTempPath()),
                StringComparison.OrdinalIgnoreCase) == true &&
            _root.Name.StartsWith("Focalors-AssetSwitch-", StringComparison.Ordinal) &&
            !_root.Attributes.HasFlag(FileAttributes.ReparsePoint))
            _root.Delete(recursive: true);
    }
}
