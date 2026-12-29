using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;

namespace FufuLauncher.Helpers;

// Zip writes directly into a bounded buffer. Neither plaintext ZIPs nor incomplete
// snapshots are published. Restore.ps1 also understands the original single blob.
internal sealed class ProfileBackup : Stream
{
    private readonly FileStream output;
    private readonly byte[] buffer = new byte[8 * 1024 * 1024];
    private readonly byte[] id = Guid.NewGuid().ToByteArray();
    private int used;
    private long index;

    private ProfileBackup(FileStream file) => output = file;

    internal static void Create(string data, string backups)
    {
        Directory.CreateDirectory(backups);
        var path = Path.Combine(backups, $"data-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}.dpapi");
        CreateArchive(path, archive => ZipFile.CreateFromDirectory(data, archive, CompressionLevel.Fastest, false));
    }

    internal static void CreateArchive(string path, Action<Stream> write)
    {
        var pending = path + ".partial";
        try
        {
            using (var file = new FileStream(pending, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            using (var stream = new ProfileBackup(file))
            {
                write(stream);
                stream.SaveBlock(last: true);
                file.Flush(true);
            }
            File.Move(pending, path);
        }
        finally { File.Delete(pending); }
    }

    internal static void ReadArchive(string path, Stream destination)
    {
        const int blockSize = 8 * 1024 * 1024;
        const int maxProtected = blockSize + 65536;
        using var file = File.OpenRead(path);
        Span<byte> magic = stackalloc byte[8];
        file.ReadExactly(magic);
        if (!magic.SequenceEqual("FLBK0002"u8))
        {
            if (file.Length > maxProtected) throw new InvalidDataException();
            file.Position = 0;
            CopyBlock((int)file.Length, null);
            return;
        }

        var entropy = new byte[25];
        file.ReadExactly(entropy.AsSpan(0, 16));
        Span<byte> length = stackalloc byte[4];
        for (long i = 0; ; i++)
        {
            file.ReadExactly(length);
            int size = BinaryPrimitives.ReadInt32LittleEndian(length);
            if (size is 0 or > maxProtected or < -maxProtected) throw new InvalidDataException();
            BinaryPrimitives.WriteInt64LittleEndian(entropy.AsSpan(16), i);
            entropy[24] = (byte)(size < 0 ? 1 : 0);
            CopyBlock(Math.Abs(size), entropy);
            if (size < 0)
            {
                if (file.Position != file.Length) throw new InvalidDataException();
                return;
            }
        }

        void CopyBlock(int count, byte[]? binding)
        {
            byte[] data = new byte[count];
            file.ReadExactly(data);
            byte[] plain = ProtectedData.Unprotect(data, binding, DataProtectionScope.CurrentUser);
            try
            {
                if (plain.Length > blockSize || (binding is { } b && b[24] == 0 && plain.Length != blockSize))
                    throw new InvalidDataException();
                destination.Write(plain);
            }
            finally { CryptographicOperations.ZeroMemory(plain); }
        }
    }

    public override void Write(byte[] data, int offset, int count) => Write(data.AsSpan(offset, count));

    public override void Write(ReadOnlySpan<byte> data)
    {
        while (!data.IsEmpty)
        {
            if (used == buffer.Length) SaveBlock(last: false);
            int n = Math.Min(buffer.Length - used, data.Length);
            data[..n].CopyTo(buffer.AsSpan(used));
            data = data[n..];
            used += n;
        }
    }

    private void SaveBlock(bool last)
    {
        // V2: magic, snapshot ID, then signed Int32 lengths and DPAPI blobs.
        // A negative length marks the final block. Bind identity, order and end
        // to each protected block so truncation or splicing fails restoration.
        byte[]? entropy = null;
        if (!last || index != 0)
        {
            if (index == 0)
            {
                output.Write("FLBK0002"u8);
                output.Write(id);
            }
            entropy = new byte[25];
            id.CopyTo(entropy, 0);
            BinaryPrimitives.WriteInt64LittleEndian(entropy.AsSpan(16), index);
            entropy[24] = (byte)(last ? 1 : 0);
        }

        var plain = used == buffer.Length ? buffer : buffer[..used];
        try
        {
            var blob = ProtectedData.Protect(plain, entropy, DataProtectionScope.CurrentUser);
            if (entropy != null)
            {
                Span<byte> length = stackalloc byte[4];
                BinaryPrimitives.WriteInt32LittleEndian(length, last ? -blob.Length : blob.Length);
                output.Write(length);
            }
            long position = output.Position;
            output.Write(blob);
            output.Position = position;
            output.ReadExactly(blob);
            var check = ProtectedData.Unprotect(blob, entropy, DataProtectionScope.CurrentUser);
            try
            {
                if (!plain.AsSpan().SequenceEqual(check)) throw new InvalidDataException("无法验证本地备份。");
            }
            finally { CryptographicOperations.ZeroMemory(check); }
            index++;
            used = 0;
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) CryptographicOperations.ZeroMemory(buffer);
        base.Dispose(disposing);
    }

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override void Flush() => output.Flush();
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override int Read(byte[] data, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}
