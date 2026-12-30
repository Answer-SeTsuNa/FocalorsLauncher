/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

namespace FufuLauncher.Services.GameServer;

// A switch moves both installed assets and the reusable cache. Keep displaced files on
// their own volume until the SDK and config have committed, then discard only those files.
internal sealed class GameResourceTransaction
{
    private readonly Stack<Action> _undo = new();
    private readonly List<string> _temporary = [];
    private readonly List<string> _mergedDirectories = [];
    private readonly string _game;
    private readonly string _cache;
    private readonly CancellationToken _token;

    private GameResourceTransaction(string game, string cache, CancellationToken token)
    {
        _game = Path.GetFullPath(game);
        _cache = Path.GetFullPath(cache);
        _token = token;
    }

    internal static async Task RunAsync(string game, string cache, CancellationToken token,
        Func<GameResourceTransaction, Task> apply)
    {
        var batch = new GameResourceTransaction(game, cache, token);
        try
        {
            token.ThrowIfCancellationRequested();
            await apply(batch).ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            // A cancelled operation still needs to roll back. Never clean up a failed rollback.
            List<Exception> failures = [failure];
            while (batch._undo.TryPop(out var undo))
            {
                try { undo(); }
                catch (Exception ex) { failures.Add(ex); }
            }

            if (failures.Count > 1)
                throw new AggregateException("Could not restore all game files.", failures);

            batch.Cleanup(committed: false);
            throw;
        }

        batch.Cleanup(committed: true);
    }

    internal void MoveFile(string source, string destination)
    {
        _token.ThrowIfCancellationRequested();
        source = Validate(source);
        destination = Validate(destination);
        if (source.Equals(destination, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Game and cache paths overlap.");
        if (!File.Exists(source))
            throw new FileNotFoundException("Game resource is missing.", source);

        EnsureDirectory(Path.GetDirectoryName(destination)!);
        if (File.Exists(destination))
            Rename(source: destination, TemporaryFor(destination));

        if (string.Equals(Path.GetPathRoot(source), Path.GetPathRoot(destination), StringComparison.OrdinalIgnoreCase))
        {
            Rename(source, destination);
            return;
        }

        // A cross-volume move is a copy and a deletion. Preserve the original until commit.
        string copy = TemporaryFor(destination);
        File.Copy(source, copy);
        _token.ThrowIfCancellationRequested();
        Rename(source, TemporaryFor(source));
        Rename(copy, destination);
    }

    internal void MergeDataDirectory(string source, string destination)
    {
        _token.ThrowIfCancellationRequested();
        source = Validate(source);
        destination = Validate(destination);
        if (source.Equals(destination, StringComparison.OrdinalIgnoreCase) ||
            destination.StartsWith(source + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
            source.StartsWith(destination + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Game data paths overlap.");
        if (!Directory.Exists(source))
            return;
        if (!Directory.Exists(destination))
        {
            Directory.Move(source, destination);
            _undo.Push(() => Directory.Move(destination, source));
            return;
        }

        foreach (string path in Directory.EnumerateFileSystemEntries(source).ToArray())
        {
            _token.ThrowIfCancellationRequested();
            string target = Path.Combine(destination, Path.GetFileName(path));
            if (Directory.Exists(path))
            {
                MergeDataDirectory(path, target);
                continue;
            }

            // Neither version of an unlisted user file may be discarded during a directory merge.
            if (File.Exists(target))
                MoveFile(target, target + $".{Guid.NewGuid():N}.backup");
            MoveFile(path, target);
        }
        _mergedDirectories.Add(source);
    }

    private void Rename(string source, string destination)
    {
        File.Move(source, destination);
        _undo.Push(() => File.Move(destination, source));
    }

    private void EnsureDirectory(string directory)
    {
        if (Directory.Exists(directory)) return;
        string? parent = Path.GetDirectoryName(directory);
        if (parent is null) throw new DirectoryNotFoundException();
        EnsureDirectory(parent);
        Directory.CreateDirectory(directory);
        _undo.Push(() => Directory.Delete(directory, recursive: false));
    }

    private string RootFor(string path) =>
        path.StartsWith(Path.TrimEndingDirectorySeparator(_game) + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase) ? _game : _cache;

    private string Validate(string path)
    {
        string fullPath = Path.GetFullPath(path);
        string root = RootFor(fullPath);
        return GameServerFileTransaction.ResolvePath(root, Path.GetRelativePath(root, fullPath));
    }

    private string TemporaryFor(string path)
    {
        string temp = Path.Combine(RootFor(path), $".fufu-rollback-{Guid.NewGuid():N}.tmp");
        _temporary.Add(temp);
        return temp;
    }

    private void Cleanup(bool committed)
    {
        foreach (string file in _temporary)
        {
            try
            {
                if (!File.Exists(file)) continue;
                var attributes = File.GetAttributes(file);
                if ((attributes & FileAttributes.ReparsePoint) != 0) continue;
                if ((attributes & FileAttributes.ReadOnly) != 0)
                    File.SetAttributes(file, attributes & ~FileAttributes.ReadOnly);
                File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        if (!committed) return;
        foreach (string directory in _mergedDirectories)
        {
            try { Directory.Delete(directory, recursive: false); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
