using DeskKit.Core.Storage;

namespace DeskKit.Core.Tests;

public sealed class AtomicFileTests : IDisposable
{
    private readonly TempFolder _dir = new();

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void Write_ReplacesTheWholeFile()
    {
        var path = _dir.File("data.bin");

        AtomicFile.Write(path, new byte[1000].Select(_ => (byte)'L').ToArray());
        AtomicFile.Write(path, "short"u8);

        Assert.Equal("short"u8.ToArray(), File.ReadAllBytes(path));
    }

    [Fact]
    public void Write_CreatesTheFolderWhenItIsMissing()
    {
        var path = Path.Combine(_dir.Path, "a", "b", "data.bin");

        AtomicFile.Write(path, "x"u8);

        Assert.Equal("x"u8.ToArray(), File.ReadAllBytes(path));
    }

    [Fact]
    public void HalfWrittenTempFile_DoesNotAffectTheRealFile()
    {
        var path = _dir.File("data.bin");
        AtomicFile.Write(path, "old"u8);
        var leftover = _dir.File(".data.bin.deadbeef.tmp");
        File.WriteAllText(leftover, "half wri");

        Assert.Equal("old"u8.ToArray(), File.ReadAllBytes(path));

        AtomicFile.Write(path, "new"u8);

        Assert.Equal("new"u8.ToArray(), File.ReadAllBytes(path));
        Assert.Equal("half wri", File.ReadAllText(leftover));
    }

    [Fact]
    public void TempFile_IsNeverReused()
    {
        var path = _dir.File("data.bin");

        var names = Enumerable.Range(0, 1000).Select(_ => AtomicFile.CreateTempPath(path)).ToList();

        Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(names, n =>
        {
            Assert.Equal(_dir.Path, Path.GetDirectoryName(n));
            Assert.NotEqual(path, n);
        });
    }

    [Fact]
    public void TempFile_ThatAlreadyExists_FailsAndIsNotOverwritten()
    {
        var path = _dir.File("data.bin");
        AtomicFile.Write(path, "real"u8);
        var planted = _dir.File("planted.tmp");
        File.WriteAllText(planted, "planted");

        Assert.Throws<IOException>(() => AtomicFile.Write(path, "new"u8, _ => planted));

        Assert.Equal("planted", File.ReadAllText(planted));
        Assert.Equal("real"u8.ToArray(), File.ReadAllBytes(path));
    }

    [Fact]
    public void Write_ThatFails_LeavesNoTempFile()
    {
        var path = _dir.File("data.bin");
        Directory.CreateDirectory(path);

        Assert.ThrowsAny<Exception>(() => AtomicFile.Write(path, "x"u8));

        Assert.Empty(Directory.GetFiles(_dir.Path));
    }

    private sealed class FailsOnClose(string path) : FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096)
    {
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) throw new IOException("disk full");
        }
    }

    [Fact]
    public void Write_ThatFailsWhileClosingTheTempFile_LeavesNoTempFile_AndKeepsTheOldFile()
    {
        var path = _dir.File("data.bin");
        AtomicFile.Write(path, "old"u8);

        var error = Assert.Throws<IOException>(() =>
            AtomicFile.Write(path, "new"u8, AtomicFile.CreateTempPath, temp => new FailsOnClose(temp)));

        Assert.Equal("disk full", error.Message);
        Assert.Equal([path], Directory.GetFiles(_dir.Path));
        Assert.Equal("old"u8.ToArray(), File.ReadAllBytes(path));
    }

    private static Action<string, string> RealMove => (from, to) => File.Move(from, to, overwrite: true);

    [Fact]
    public void Write_WhenReplacingFailsAtFirst_SucceedsOnALaterAttempt()
    {
        var path = _dir.File("data.bin");
        AtomicFile.Write(path, "old"u8);
        var attempts = 0;

        AtomicFile.Write(path, "new"u8, AtomicFile.CreateTempPath, null, (from, to) =>
        {
            if (++attempts < 3) throw new IOException("busy");
            RealMove(from, to);
        });

        Assert.Equal(3, attempts);
        Assert.Equal("new"u8.ToArray(), File.ReadAllBytes(path));
        Assert.Equal([path], Directory.GetFiles(_dir.Path));
    }

    [Fact]
    public void Write_WhenTheTargetIsHeldOpen_SucceedsOnceItIsReleased()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "只有 Windows 會因為檔案被別人開著（沒有 FileShare.Delete）而換不掉");
        var path = _dir.File("data.bin");
        AtomicFile.Write(path, "old"u8);
        using var holder = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var attempts = 0;

        AtomicFile.Write(path, "new"u8, AtomicFile.CreateTempPath, null, (from, to) =>
        {
            if (++attempts == AtomicFile.MoveAttempts - 1) holder.Dispose();
            RealMove(from, to);
        });

        Assert.Equal(AtomicFile.MoveAttempts - 1, attempts);
        Assert.Equal("new"u8.ToArray(), File.ReadAllBytes(path));
        Assert.Equal([path], Directory.GetFiles(_dir.Path));
    }

    [Fact]
    public void Write_WhenTheTargetStaysBlocked_GivesUpAfterTheLimit_AndCleansUp()
    {
        var path = _dir.File("data.bin");
        AtomicFile.Write(path, "old"u8);
        var attempts = 0;

        var error = Assert.Throws<IOException>(() =>
            AtomicFile.Write(path, "new"u8, AtomicFile.CreateTempPath, null, (_, _) =>
            {
                attempts++;
                throw new IOException("still busy");
            }));

        Assert.Equal("still busy", error.Message);
        Assert.Equal(AtomicFile.MoveAttempts, attempts);
        Assert.Equal("old"u8.ToArray(), File.ReadAllBytes(path));
        Assert.Equal([path], Directory.GetFiles(_dir.Path));
    }

    [Fact]
    public void Write_WhenTheTargetIsAFolder_DoesNotRetry()
    {
        var path = _dir.File("data.bin");
        Directory.CreateDirectory(path);
        var attempts = 0;

        Assert.ThrowsAny<Exception>(() =>
            AtomicFile.Write(path, "new"u8, AtomicFile.CreateTempPath, null, (from, to) =>
            {
                attempts++;
                RealMove(from, to);
            }));

        Assert.Equal(1, attempts);
        Assert.Empty(Directory.GetFiles(_dir.Path));
    }

    [Fact]
    public async Task ConcurrentWrites_LeaveOneCompleteVersion()
    {
        var path = _dir.File("data.bin");
        var versions = Enumerable.Range(0, 20)
            .Select(i => Enumerable.Repeat((byte)('a' + i), 50_000 + i * 1000).ToArray())
            .ToArray();
        using var gate = new ManualResetEventSlim();

        var tasks = versions.Select(v => Task.Factory.StartNew(() =>
        {
            gate.Wait();
            AtomicFile.Write(path, v);
        }, TaskCreationOptions.LongRunning)).ToArray();
        gate.Set();
        await Task.WhenAll(tasks);

        var result = File.ReadAllBytes(path);
        Assert.Contains(versions, v => v.SequenceEqual(result));
        Assert.Equal([path], Directory.GetFiles(_dir.Path));
    }
}
