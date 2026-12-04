using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace DeskKit.Core.Storage;

/// <summary>把內容寫進檔案，寫到一半當機或斷電時，舊檔案不會壞掉。</summary>
public static class AtomicFile
{
    internal const int MoveAttempts = 5;

    // 同一個程序裡同時換同一個檔案，Windows 會有一方因為檔案被占用而失敗，所以每個路徑排隊寫
    private static readonly ConcurrentDictionary<string, object> Gates = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 先寫到同一個資料夾裡的暫存檔，確定寫進磁碟後，再換掉原本的檔案。
    /// 檔案原本的內容整份被取代，不會有殘留。資料夾不存在就建立。
    /// 可以從多個執行緒呼叫，同一個路徑會依序寫入。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 別的程式正開著原本的檔案時，會再試幾次，最多等大約 0.2 秒才丟例外。等的時候會擋住呼叫的執行緒。
    /// </para>
    /// <para>
    /// 檔案是整個換掉的，所以在舊檔案上設定的權限會不見。要限制誰能讀寫，就設定在資料夾上。
    /// </para>
    /// <para>
    /// 寫到一半當機或斷電的話，資料夾裡可能留下一個暫存檔，名稱是點開頭、<c>.tmp</c> 結尾，例如 <c>.settings.json.3f9a….tmp</c>。不會自動清掉，可以刪除。
    /// </para>
    /// </remarks>
    /// <param name="path">要寫入的檔案路徑。</param>
    /// <param name="content">新的內容。</param>
    /// <exception cref="ArgumentException"><paramref name="path"/> 是空字串。</exception>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> 是 null。</exception>
    /// <exception cref="IOException">寫入或換檔失敗，例如路徑是一個資料夾。失敗時舊檔案不變，暫存檔會被刪掉。</exception>
    /// <exception cref="UnauthorizedAccessException">沒有權限寫入。</exception>
    public static void Write(string path, ReadOnlySpan<byte> content) => Write(path, content, CreateTempPath);

    // 測試要塞一個已經存在的暫存檔名進來確認不會被覆蓋，也要塞會在關閉時失敗的 stream
    internal static void Write(string path, ReadOnlySpan<byte> content, Func<string, string> tempPathFor, Func<string, FileStream>? openTemp = null, Action<string, string>? moveFile = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var fullPath = Path.GetFullPath(path);
        var folder = Path.GetDirectoryName(fullPath)!;

        lock (Gates.GetOrAdd(fullPath, _ => new object()))
        {
            Directory.CreateDirectory(folder);
            var temp = tempPathFor(fullPath);
            var created = false;

            try
            {
                // CreateNew：暫存檔名已經存在（包含別人先放好的連結）就失敗，不會寫進別的檔案
                // bufferSize 0：不留緩衝區，寫入失敗當場發生，不會拖到 Dispose 才第二次失敗
                var stream = openTemp?.Invoke(temp)
                    ?? new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 0);
                created = true;
                try
                {
                    stream.Write(content);
                    stream.Flush(flushToDisk: true);
                    stream.Dispose();
                }
                catch
                {
                    CloseQuietly(stream);
                    throw;
                }

                MoveWithRetry(temp, fullPath, moveFile ?? ((from, to) => File.Move(from, to, overwrite: true)));
            }
            catch
            {
                // 暫存檔不是我們建的（名稱撞到）就不能刪
                if (created) DeleteQuietly(temp);
                throw;
            }
        }
    }

    // Windows 上防毒或索引服務會短暫鎖住剛寫好的檔案，換檔偶爾會被拒絕，等一下再試通常就過了
    private static void MoveWithRetry(string from, string to, Action<string, string> moveFile)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                moveFile(from, to);
                return;
            }
            // 目標是資料夾這種重試也不會好的情況，不用等
            catch (Exception ex) when (attempt < MoveAttempts && ex is (IOException or UnauthorizedAccessException) && !Directory.Exists(to))
            {
                Thread.Sleep(20 * attempt);
            }
        }
    }

    // 以下兩個只在已經有例外要往上拋時使用，清理失敗不能蓋掉原本的例外
    private static void CloseQuietly(FileStream stream)
    {
        try
        {
            stream.Dispose();
        }
        catch (IOException)
        {
        }
    }

    private static void DeleteQuietly(string temp)
    {
        try
        {
            File.Delete(temp);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    // Windows 上換檔時如果有人正在讀，換檔會失敗，所以讀和寫要排同一個隊
    internal static byte[]? ReadAllBytes(string path)
    {
        var fullPath = Path.GetFullPath(path);
        lock (Gates.GetOrAdd(fullPath, _ => new object()))
        {
            try
            {
                return File.ReadAllBytes(fullPath);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return null;
            }
        }
    }

    internal static string CreateTempPath(string path)
    {
        var name = $".{Path.GetFileName(path)}.{Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant()}.tmp";
        return Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, name);
    }
}
