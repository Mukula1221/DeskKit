using System.Diagnostics;
using System.Globalization;
using System.Security;
using System.Text;
using DeskKit.Core.Text;

namespace DeskKit.Core.Storage;

/// <summary>
/// 把紀錄寫進資料夾裡每天一個的 log 檔（<c>yyyy-MM-dd.log</c>），一筆紀錄一行，並刪掉太舊的檔案。
/// 寫不進去時改寫到 <see cref="Trace"/>，不會丟例外，因為 log 失敗不該讓程式跟著壞掉。
/// 程式自己加的 <see cref="TraceListener"/> 丟的例外不會被接住。
/// 可以從多個執行緒使用。一個資料夾只用一個 <see cref="FileLog"/>，兩個剛好同時寫的話，有一個會寫不進去。
/// </summary>
/// <remarks>
/// <para>
/// 內容可能是別人給的，例如伺服器的錯誤訊息，所以會先處理，別人才不能偽造或藏起別的紀錄：
/// 換行變成 ⏎，其他控制字元和改變文字方向的字元變成看得見的寫法，例如 <c>\u001B</c>。tab 不變。
/// </para>
/// <para>
/// 大小有上限，log 才不會把磁碟塞滿：一筆最多 16,000 個字，後面的不寫，結尾會寫出少了幾個字。
/// 一天的檔案到 20 MB 就寫最後一行說明，當天不再寫，明天的檔案再繼續。程式重新啟動之後也一樣。
/// </para>
/// </remarks>
public sealed class FileLog
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);
    private const int MaxEntryLength = 16_000;
    private const long MaxFileSize = 20 * 1024 * 1024;

    // 這個執行緒正在把問題寫到 Trace
    [ThreadStatic]
    private static bool _isTracing;

    private readonly string _folder;
    private readonly TimeProvider _time;
    private readonly int _keepDays;
    private readonly object _gate = new();
    private DateOnly? _lastCleanup;
    private readonly Action<string> _delete;

    /// <summary>建立 log，不會讀寫檔案。第一次寫入和每天第一次寫入時，會刪掉過期的 log 檔。</summary>
    /// <param name="folder">放 log 檔的資料夾，不存在就在第一次寫入時建立。</param>
    /// <param name="time">取得現在時間用，檔名和每筆紀錄的時間都用本地時間。</param>
    /// <param name="keepDays">保留幾天。今天往前數 <paramref name="keepDays"/> 天的檔案留下，更舊的刪掉。</param>
    /// <exception cref="ArgumentNullException"><paramref name="folder"/> 或 <paramref name="time"/> 是 null。</exception>
    /// <exception cref="ArgumentException"><paramref name="folder"/> 是空字串。</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="keepDays"/> 小於 1。</exception>
    public FileLog(string folder, TimeProvider time, int keepDays = 7)
        : this(folder, time, keepDays, File.Delete)
    {
    }

    // 測試要塞一個刪不掉檔案的刪除動作
    internal FileLog(string folder, TimeProvider time, int keepDays, Action<string> delete)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentOutOfRangeException.ThrowIfLessThan(keepDays, 1);

        _folder = folder;
        _time = time;
        _keepDays = keepDays;
        _delete = delete;
    }

    /// <summary>寫一筆紀錄。<paramref name="source"/> 和 <paramref name="message"/> 可以是外面來的文字，會怎麼處理看這個類別的說明。</summary>
    /// <param name="source">哪個功能寫的。</param>
    /// <param name="message">內容。不要放密碼。</param>
    /// <exception cref="ArgumentNullException">任何參數是 null。</exception>
    public void Write(string source, string message)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(message);
        Append(source, message);
    }

    /// <summary>
    /// 寫一筆例外紀錄，內容是例外的型別、訊息、呼叫堆疊和內層例外，全部在同一行。
    /// 別人寫的例外可能連 <see cref="Exception.ToString"/> 都會丟例外，這時候只記型別。
    /// </summary>
    /// <param name="source">哪個功能寫的。</param>
    /// <param name="error">要記錄的例外。</param>
    /// <exception cref="ArgumentNullException">任何參數是 null。</exception>
    public void Write(string source, Exception error)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(error);
        Append(source, ForeignException.TryRead(error, e => e.ToString()) ?? $"{error.GetType()}（讀不出這個例外的內容）");
    }

    private void Append(string source, string message)
    {
        var now = _time.GetLocalNow();
        var line = Line(now, source, message);
        var problems = new List<string>();

        try
        {
            lock (_gate)
            {
                Directory.CreateDirectory(_folder);
                CleanUpOnce(DateOnly.FromDateTime(now.DateTime), problems);
                WriteToFile(Path.Combine(_folder, now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".log"), line, now);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or SecurityException)
        {
            problems.Add($"DeskKit 的 log 寫不進 {_folder}（{ex.GetType().Name}）：{line}");
        }

        // 要在鎖外面：Trace 也有自己的鎖，另一個執行緒可能正拿著 Trace 的鎖等著寫 log，會互等到永遠
        WriteToTrace(problems);
    }

    private static void WriteToFile(string file, string line, DateTimeOffset now)
    {
        using var stream = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.Read, bufferSize: 0);
        if (stream.Length >= MaxFileSize) return;

        // 最後一行和超過上限的那一筆一起寫。這樣只看檔案大小就知道寫過了，程式重新啟動也不會再寫一次
        var bytes = Utf8.GetBytes(line + "\n");
        if (stream.Length + bytes.Length >= MaxFileSize)
        {
            var last = Line(now, nameof(FileLog), $"今天的 log 已經有 {MaxFileSize / 1024 / 1024} MB，不再寫了，明天再繼續。");
            bytes = [.. bytes, .. Utf8.GetBytes(last + "\n")];
        }

        stream.Write(bytes);
    }

    private static void WriteToTrace(List<string> problems)
    {
        // 程式可以把 Trace 的內容又寫進 FileLog。還是寫不進去的話會再回到這裡，沒有停下來就會 stack overflow
        if (_isTracing) return;

        _isTracing = true;
        try
        {
            foreach (var problem in problems) Trace.WriteLine(problem);
        }
        finally
        {
            _isTracing = false;
        }
    }

    // 一天只掃一次資料夾
    private void CleanUpOnce(DateOnly today, List<string> problems)
    {
        if (_lastCleanup == today) return;

        // 用 long 比較：keepDays 很大時 AddDays 會超出 DateOnly 的範圍
        var oldest = (long)today.DayNumber - _keepDays;

        // 清不掉只記下來，下次不再試；不能因此寫不了今天的紀錄
        _lastCleanup = today;
        try
        {
            foreach (var file in Directory.EnumerateFiles(_folder, "????-??-??.log"))
            {
                if (!DateOnly.TryParseExact(Path.GetFileNameWithoutExtension(file), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                    || date.DayNumber >= oldest)
                    continue;

                try
                {
                    _delete(file);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    problems.Add($"DeskKit 刪不掉過期的 log {file}（{ex.GetType().Name}）");
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            problems.Add($"DeskKit 無法清理 {_folder} 裡過期的 log（{ex.GetType().Name}）");
        }
    }

    private static string Line(DateTimeOffset now, string source, string message)
    {
        var entry = new StringBuilder("[");
        var cut = AppendVisible(entry, source);
        entry.Append("] ");
        cut += AppendVisible(entry, message);
        if (cut > 0) entry.Append(CultureInfo.InvariantCulture, $"…（太長，後面 {cut} 個字沒有寫）");
        return $"{now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture)} {entry}";
    }

    // 回傳放不下的字數。放不下就停，很長的內容才不會整段處理
    private static long AppendVisible(StringBuilder entry, string text)
    {
        for (var at = 0; at < text.Length;)
        {
            // 一個 emoji 通常是兩個 char，要一起放，不能只放一半
            Rune.DecodeFromUtf16(text.AsSpan(at), out var rune, out var length);
            if (rune.Value == '\r' && text.AsSpan(at).StartsWith("\r\n")) length = 2;

            var shown = text.AsSpan(at, length);
            if (rune.Value is '\r' or '\n' or 0x85 or 0x2028 or 0x2029) shown = "⏎";
            else if (rune.Value != '\t' && (Rune.IsControl(rune) || DisplayText.ChangesDirection(rune.Value))) shown = $"\\u{rune.Value:X4}";

            if (entry.Length + shown.Length > MaxEntryLength) return text.Length - at;
            entry.Append(shown);
            at += length;
        }

        return 0;
    }
}
