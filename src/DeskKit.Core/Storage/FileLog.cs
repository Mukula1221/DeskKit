using System.Diagnostics;
using System.Globalization;
using System.Security;
using System.Text;

namespace DeskKit.Core.Storage;

/// <summary>
/// 把紀錄寫進資料夾裡每天一個的 log 檔（<c>yyyy-MM-dd.log</c>），一筆紀錄一行，並刪掉太舊的檔案。
/// 寫不進去時改寫到 <see cref="Trace"/>，不會丟例外，因為 log 失敗不該讓程式跟著壞掉。
/// 可以從多個執行緒使用。
/// </summary>
public sealed class FileLog
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly char[] LineBreaks = ['\r', '\n', '\u0085', '\u2028', '\u2029'];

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

    /// <summary>寫一筆紀錄。<paramref name="source"/> 和 <paramref name="message"/> 裡的換行會轉成 ⏎，所以不能靠換行偽造另一筆紀錄。</summary>
    /// <param name="source">哪個功能寫的。</param>
    /// <param name="message">內容。不要放密碼。</param>
    /// <exception cref="ArgumentNullException">任何參數是 null。</exception>
    public void Write(string source, string message)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(message);
        Append(source, message);
    }

    /// <summary>寫一筆例外紀錄，內容是例外的型別、訊息、呼叫堆疊和內層例外，全部在同一行。</summary>
    /// <param name="source">哪個功能寫的。</param>
    /// <param name="error">要記錄的例外。</param>
    /// <exception cref="ArgumentNullException">任何參數是 null。</exception>
    public void Write(string source, Exception error)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(error);
        Append(source, error.ToString());
    }

    private void Append(string source, string message)
    {
        var now = _time.GetLocalNow();
        var line = $"{now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture)} [{OneLine(source)}] {OneLine(message)}";

        try
        {
            lock (_gate)
            {
                Directory.CreateDirectory(_folder);
                CleanUpOnce(DateOnly.FromDateTime(now.DateTime));
                var file = Path.Combine(_folder, now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".log");
                File.AppendAllText(file, line + "\n", Utf8);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or SecurityException)
        {
            Trace.WriteLine($"DeskKit 的 log 寫不進 {_folder}（{ex.GetType().Name}）：{line}");
        }
    }

    // 一天只掃一次資料夾
    private void CleanUpOnce(DateOnly today)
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
                    Trace.WriteLine($"DeskKit 刪不掉過期的 log {file}（{ex.GetType().Name}）");
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine($"DeskKit 無法清理 {_folder} 裡過期的 log（{ex.GetType().Name}）");
        }
    }

    private static string OneLine(string text) =>
        text.IndexOfAny(LineBreaks) < 0 ? text : string.Join("⏎", text.Replace("\r\n", "\n").Split(LineBreaks));
}
