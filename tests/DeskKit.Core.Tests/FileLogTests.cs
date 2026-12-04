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
    public void Log_ExceptionThatCannotBeRead_IsLoggedByItsType()
    {
        var log = new FileLog(_dir.Path, _time);

        log.Write("Plugin", new UnreadableException(() => throw new InvalidOperationException("讀的時候又壞了")));
        log.Write("Plugin", new UnreadableException(() => null!));
        log.Write("Plugin", new AggregateException(new UnreadableException(() => throw new InvalidOperationException())));

        var lines = File.ReadAllLines(TodayFile);
        Assert.Equal(3, lines.Length);
        Assert.All(lines, line => Assert.Contains("讀不出", line));
        Assert.Contains($"[Plugin] {typeof(UnreadableException)}", lines[0]);
        Assert.Contains($"[Plugin] {typeof(UnreadableException)}", lines[1]);
        Assert.Contains("[Plugin] System.AggregateException", lines[2]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Log_ThatCannotWrite_AndIsAlsoATraceListener_DoesNotCallItselfForever(bool twoLogs)
    {
        // 兩個 log 互相轉寫也一樣，所以不能只看是不是同一個物件
        var blocker = _dir.File("logs");
        File.WriteAllText(blocker, "I am a file, not a folder");
        FileLog[] logs = twoLogs ? [new(blocker, _time), new(blocker, _time)] : [new(blocker, _time)];
        var forwarding = logs.Select(log => new ForwardingListener(log)).ToList();
        var collecting = new CollectingListener();
        forwarding.ForEach(listener => Trace.Listeners.Add(listener));
        Trace.Listeners.Add(collecting);
        try
        {
            logs[0].Write("Src", "first");
            logs[0].Write("Src", "second");
        }
        finally
        {
            Trace.Listeners.Remove(collecting);
            forwarding.ForEach(listener => Trace.Listeners.Remove(listener));
        }

        // 每一筆只轉寫一次，而且第二筆也有，代表第一筆結束後有恢復
        Assert.Single(collecting.Lines, l => l.Contains("first"));
        Assert.Single(collecting.Lines, l => l.Contains("second"));
        Assert.All(forwarding, listener => Assert.Equal(2, listener.Calls));
    }

    [Fact]
    public void Log_WritesToTrace_WithoutHoldingItsLock()
    {
        // Trace 呼叫 listener 時鎖著自己的鎖。FileLog 也鎖著的話，別的執行緒用相反的順序拿這兩個鎖，就會互等到永遠
        File.WriteAllText(_dir.File("2026-01-01.log"), "old\n");
        var log = new FileLog(_dir.Path, _time, 7, _ => throw new IOException("in use"));
        var wroteFromAnotherThread = false;
        var listener = new ActionListener(_ =>
            wroteFromAnotherThread = Task.Run(() => log.Write("Other", "thread")).Wait(TimeSpan.FromSeconds(10)));
        Trace.Listeners.Add(listener);
        try
        {
            log.Write("a", "one");
        }
        finally
        {
            Trace.Listeners.Remove(listener);
        }

        Assert.True(wroteFromAnotherThread);
        Assert.Equal(2, File.ReadAllLines(TodayFile).Length);
    }

    [Fact]
    public void Log_ShowsControlAndDirectionCharacters()
    {
        // 用 type 或 cat 印出 log 的時候，這些字元可以清掉或蓋掉前面的紀錄
        var log = new FileLog(_dir.Path, _time);
        int[] lineBreaks = [0x0A, 0x0D, 0x85];
        var controls = Enumerable.Range(0, 0x20).Concat(Enumerable.Range(0x7F, 0x21)).Except([0x09, .. lineBreaks]);
        int[] directions = [0x061C, 0x200E, 0x200F, 0x202A, 0x202B, 0x202C, 0x202D, 0x202E, 0x2066, 0x2067, 0x2068, 0x2069];
        var hidden = controls.Concat(directions).ToList();

        foreach (var c in hidden)
            log.Write($"s{(char)c}", $"a{(char)c}b");

        var text = File.ReadAllText(TodayFile);
        Assert.DoesNotContain(text, c => c != '\n' && (char.IsControl(c) || directions.Contains(c)));
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(hidden.Select(c => $"[s\\u{c:X4}] a\\u{c:X4}b"), lines.Select(l => l[l.IndexOf('[')..]));
    }

    [Fact]
    public void Log_KeepsTabsAndNormalText()
    {
        const string text = "欄位\t值 C:\\folder\\u001B 👩\u200D👩\u200D👧 e\u0301 \u00AD\u200D";
        new FileLog(_dir.Path, _time).Write("a", text);

        Assert.EndsWith($"[a] {text}", Assert.Single(File.ReadAllLines(TodayFile)));
    }

    [Fact]
    public void Log_LongEntry_IsCut_AndSaysHowMuch()
    {
        var log = new FileLog(_dir.Path, _time);

        log.Write("a", new string('x', 15_996));
        log.Write("a", new string('x', 15_997));
        log.Write("a", new string('x', 20_000));
        log.Write(new string('s', 20_000), "message");

        var entries = File.ReadAllLines(TodayFile).Select(l => l[l.IndexOf('[')..]).ToList();
        Assert.Equal($"[a] {new string('x', 15_996)}", entries[0]);
        Assert.Equal(16_000, entries[0].Length);
        Assert.Equal($"[a] {new string('x', 15_996)}…（太長，後面 1 個字沒有寫）", entries[1]);
        Assert.Equal($"[a] {new string('x', 15_996)}…（太長，後面 4004 個字沒有寫）", entries[2]);
        Assert.StartsWith("[sss", entries[3]);
        Assert.EndsWith("個字沒有寫）", entries[3]);
        Assert.InRange(entries[3].Length, 16_000, 16_100);
    }

    [Fact]
    public void Log_LongEntry_IsNotCutInTheMiddleOfACharacter()
    {
        var log = new FileLog(_dir.Path, _time);

        foreach (var start in new[] { "", "x" })
        {
            log.Write("a", start + string.Concat(Enumerable.Repeat("😀", 10_000)));
            log.Write("a", start + new string('\u001B', 10_000));
        }

        var text = File.ReadAllText(TodayFile);
        Assert.DoesNotContain('\uFFFD', text);
        var entries = text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l[l.IndexOf('[')..].Split('…')[0]).ToList();
        Assert.All(entries, e => Assert.InRange(e.Length, 15_990, 16_000));
        Assert.EndsWith("😀", entries[0]);
        Assert.EndsWith("😀", entries[2]);
        Assert.EndsWith(@"\u001B", entries[1]);
        Assert.EndsWith(@"\u001B", entries[3]);
    }

    [Theory]
    [InlineData('x')]
    [InlineData('\n')]
    [InlineData('\u001B')]
    public void Log_HugeMessage_IsNotProcessedInFull(char character)
    {
        var message = new string(character, 20_000_000);
        var log = new FileLog(_dir.Path, _time);
        log.Write("a", "warm up");

        var before = GC.GetAllocatedBytesForCurrentThread();
        log.Write("a", message);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // 整段處理的話，至少要再配一份 40 MB
        Assert.InRange(allocated, 0, 2_000_000);
        Assert.InRange(new FileInfo(TodayFile).Length, 16_000, 100_000);
    }

    [Fact]
    public void Log_FullDay_StopsWithOneLastLine_UntilTomorrow()
    {
        const long max = 20 * 1024 * 1024;
        FillToday(max - 100);
        var log = new FileLog(_dir.Path, _time);

        log.Write("a", "還放得下");
        var almostFull = new FileInfo(TodayFile).Length;
        Assert.InRange(almostFull, max - 100, max);
        log.Write("a", "超過上限的這一筆");
        var full = new FileInfo(TodayFile).Length;
        log.Write("a", "不會寫的");

        // 程式重新啟動之後也一樣
        new FileLog(_dir.Path, _time).Write("a", "重新啟動也不會寫的");
        Assert.Equal(full, new FileInfo(TodayFile).Length);
        Assert.InRange(full, max, max + 1000);

        var end = EndOfToday();
        Assert.Contains("還放得下", end[^3]);
        Assert.Contains("超過上限的這一筆", end[^2]);
        Assert.Contains("20 MB", end[^1]);

        _time.Advance(TimeSpan.FromDays(1));
        log.Write("a", "明天又可以寫");
        Assert.EndsWith("[a] 明天又可以寫", Assert.Single(File.ReadAllLines(TodayFile)));
    }

    [Fact]
    public void Log_FileThatIsAlreadyFull_IsLeftAlone()
    {
        FillToday(20 * 1024 * 1024);

        new FileLog(_dir.Path, _time).Write("a", "b");

        Assert.Equal(20 * 1024 * 1024, new FileInfo(TodayFile).Length);
    }

    private void FillToday(long size)
    {
        using var file = new FileStream(TodayFile, FileMode.Create);
        file.SetLength(size - 1);
        file.Seek(0, SeekOrigin.End);
        file.WriteByte((byte)'\n');
    }

    private string[] EndOfToday()
    {
        using var file = new FileStream(TodayFile, FileMode.Open);
        file.Seek(-1000, SeekOrigin.End);
        return new StreamReader(file).ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    [Fact]
    public void Log_NullArguments_Throw()
    {
        var log = new FileLog(_dir.Path, _time);

        Assert.Throws<ArgumentNullException>(() => log.Write(null!, "m"));
        Assert.Throws<ArgumentNullException>(() => log.Write("s", (string)null!));
        Assert.Throws<ArgumentNullException>(() => log.Write("s", (Exception)null!));
    }

    // Trace 是整個程式共用的，同時執行的其他測試也會寫。所以只看建立 listener 的執行緒寫的
    private abstract class OwnThreadListener : TraceListener
    {
        private readonly int _thread = Environment.CurrentManagedThreadId;

        public override void Write(string? message) => WriteLine(message);

        public override void WriteLine(string? message)
        {
            if (Environment.CurrentManagedThreadId == _thread)
                Receive(message);
        }

        protected abstract void Receive(string? message);
    }

    private sealed class ForwardingListener(FileLog log) : OwnThreadListener
    {
        public int Calls { get; private set; }

        protected override void Receive(string? message)
        {
            Calls++;
            // 沒有擋住的話會 stack overflow，整個測試程式直接結束，看不到是哪個測試
            Assert.InRange(Calls, 1, 100);
            log.Write("Trace", message ?? "");
        }
    }

    private sealed class ActionListener(Action<string?> action) : OwnThreadListener
    {
        protected override void Receive(string? message) => action(message);
    }

    private sealed class UnreadableException(Func<string> text) : Exception
    {
        public override string ToString() => text();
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
