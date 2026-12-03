using System.Diagnostics;
using DeskKit.Core.Storage;
using Microsoft.Extensions.Time.Testing;

namespace DeskKit.Core.Tests;

public sealed class FileLogTests : IDisposable
{
    private readonly TempFolder _dir = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));

    public void Dispose() => _dir.Dispose();

    private string TodayFile => _dir.File($"{_time.GetLocalNow():yyyy-MM-dd}.log");

    private void CreateLogFor(int daysAgo)
    {
        var date = _time.GetLocalNow().AddDays(-daysAgo);
        File.WriteAllText(_dir.File($"{date:yyyy-MM-dd}.log"), "old\n");
    }

    [Fact]
    public void Log_WritesOneLinePerEntryIntoTheFileOfToday()
    {
        var log = new FileLog(_dir.Path, _time);

        log.Write("Mail", "hello");
        _time.Advance(TimeSpan.FromSeconds(1));
        log.Write("Mail", "again");

        var lines = File.ReadAllLines(TodayFile);
        Assert.Equal(2, lines.Length);
        Assert.Equal("2026-12-10 12:00:00.000 +00:00 [Mail] hello", lines[0]);
        Assert.Equal("2026-12-10 12:00:01.000 +00:00 [Mail] again", lines[1]);
    }

    [Fact]
    public void Log_CreatesTheFolderWhenItIsMissing()
    {
        var log = new FileLog(_dir.File("logs"), _time);

        log.Write("a", "b");

        Assert.True(File.Exists(Path.Combine(_dir.File("logs"), "2026-12-10.log")));
    }

    [Fact]
    public void Log_DeletesFilesOlderThanTheLimit()
    {
        CreateLogFor(7);
        CreateLogFor(8);
        CreateLogFor(30);
        File.WriteAllText(_dir.File("notes.txt"), "mine");
        File.WriteAllText(_dir.File("2026-13-45.log"), "not a date");

        new FileLog(_dir.Path, _time).Write("a", "b");

        var names = Directory.GetFiles(_dir.Path).Select(Path.GetFileName).Order().ToArray();
        Assert.Equal(["2026-12-03.log", "2026-12-10.log", "2026-13-45.log", "notes.txt"], names);
    }

    [Fact]
    public void Log_KeepDays_CanBeChanged()
    {
        CreateLogFor(1);
        CreateLogFor(2);

        new FileLog(_dir.Path, _time, keepDays: 1).Write("a", "b");

        Assert.True(File.Exists(_dir.File("2026-12-09.log")));
        Assert.False(File.Exists(_dir.File("2026-12-08.log")));
    }

    [Fact]
    public void Log_CleansUpAgainWhenTheDayChanges()
    {
        var log = new FileLog(_dir.Path, _time);
        log.Write("a", "b");
        CreateLogFor(-1 + 8);

        _time.Advance(TimeSpan.FromDays(1));
        log.Write("a", "c");

        Assert.False(File.Exists(_dir.File("2026-12-03.log")));
    }

    [Fact]
    public void Log_OldFileThatCannotBeDeleted_DoesNotStopNewEntries()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "只有 Windows 會因為檔案被別人開著而刪不掉，其他系統由下一個測試用假的刪除動作檢查");
        var old = _dir.File($"{_time.GetLocalNow().AddDays(-30):yyyy-MM-dd}.log");
        File.WriteAllText(old, "old\n");
        var log = new FileLog(_dir.Path, _time);

        // 沒有 FileShare.Delete，所以 Windows 刪不掉
        using (new FileStream(old, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            log.Write("a", "one");
            log.Write("a", "two");
        }

        Assert.Equal(2, File.ReadAllLines(TodayFile).Length);
    }

    [Fact]
    public void Log_OldFileThatCannotBeDeleted_DoesNotStopNewEntries_WhenTheDeleteFails()
    {
        File.WriteAllText(_dir.File($"{_time.GetLocalNow().AddDays(-30):yyyy-MM-dd}.log"), "old\n");
        var deletes = 0;
        var log = new FileLog(_dir.Path, _time, 7, _ =>
        {
            deletes++;
            throw new IOException("in use");
        });

        log.Write("a", "one");
        log.Write("a", "two");

        Assert.Equal(1, deletes);
        Assert.Equal(2, File.ReadAllLines(TodayFile).Length);
    }

    [Fact]
    public void Log_WithAHugeKeepDays_StillWrites()
    {
        var log = new FileLog(_dir.Path, TimeProvider.System, int.MaxValue);

        log.Write("a", "one");

        Assert.Single(Directory.GetFiles(_dir.Path));
    }

    [Fact]
    public void Log_KeepDaysBelowOne_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new FileLog(_dir.Path, _time, keepDays: 0));
    }

    [Fact]
    public void Log_WritesExceptionTypeMessageAndStack()
    {
        var log = new FileLog(_dir.Path, _time);
        Exception error;
        try
        {
            throw new InvalidOperationException("boom 123");
        }
        catch (InvalidOperationException ex)
        {
            error = ex;
        }

        log.Write("Sync", error);

        var line = Assert.Single(File.ReadAllLines(TodayFile));
        Assert.Contains("[Sync]", line);
        Assert.Contains("System.InvalidOperationException", line);
        Assert.Contains("boom 123", line);
        Assert.Contains(nameof(Log_WritesExceptionTypeMessageAndStack), line);
    }

    [Fact]
    public void Log_KeepsEachEntryOnItsOwnLines()
    {
        var log = new FileLog(_dir.Path, _time);

        log.Write("a\nb", "first\r\n2026-12-10 12:00:00.000 +00:00 [Fake] forged\rmore\u2028end");
        log.Write("Real", "second");

        var lines = File.ReadAllLines(TodayFile);
        Assert.Equal(2, lines.Length);
        Assert.Contains("⏎", lines[0]);
        Assert.Contains("[a⏎b]", lines[0]);
        Assert.StartsWith("2026-12-10 12:00:00.000 +00:00 [a⏎b] first⏎2026-12-10", lines[0]);
        Assert.EndsWith("[Real] second", lines[1]);
    }

    [Fact]
    public void Log_ExceptionMessageWithNewlines_StaysOnOneLine()
    {
        var log = new FileLog(_dir.Path, _time);

        log.Write("a", new InvalidOperationException("x\n2026-12-10 12:00:00.000 +00:00 [Fake] forged"));

        Assert.Single(File.ReadAllLines(TodayFile));
    }

    [Fact]
    public async Task Log_WritesFromManyThreads_KeepEveryEntry()
    {
        var log = new FileLog(_dir.Path, _time);

        await Task.WhenAll(Enumerable.Range(0, 50).Select(i => Task.Run(() => log.Write("t", $"entry {i}"))));

        var lines = File.ReadAllLines(TodayFile);
        Assert.Equal(50, lines.Length);
        Assert.Equal(50, lines.Distinct().Count());
    }

    [Fact]
    public void Log_ThatCannotWrite_DoesNotCrashTheProgram()
    {
        var blocker = _dir.File("logs");
        File.WriteAllText(blocker, "I am a file, not a folder");
        var log = new FileLog(blocker, _time);
        var listener = new CollectingListener();
        Trace.Listeners.Add(listener);
        try
        {
            log.Write("Src", "kept in trace");
            log.Write("Src", new InvalidOperationException("also kept"));
        }
        finally
        {
            Trace.Listeners.Remove(listener);
        }

        Assert.Contains(listener.Lines, l => l.Contains("kept in trace"));
        Assert.Contains(listener.Lines, l => l.Contains("also kept"));
        Assert.Equal("I am a file, not a folder", File.ReadAllText(blocker));
    }

    [Fact]
    public void Log_NullArguments_Throw()
    {
        var log = new FileLog(_dir.Path, _time);

        Assert.Throws<ArgumentNullException>(() => log.Write(null!, "m"));
        Assert.Throws<ArgumentNullException>(() => log.Write("s", (string)null!));
        Assert.Throws<ArgumentNullException>(() => log.Write("s", (Exception)null!));
    }

    private sealed class CollectingListener : TraceListener
    {
        private readonly List<string> _lines = [];

        public string[] Lines
        {
            get
            {
                lock (_lines) return [.. _lines];
            }
        }

        public override void Write(string? message) => WriteLine(message);

        public override void WriteLine(string? message)
        {
            lock (_lines) _lines.Add(message ?? "");
        }
    }
}
