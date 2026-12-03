using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace DeskKit.Core.Storage;

/// <summary>把內容寫進檔案，寫到一半當機或斷電時，舊檔案不會壞掉。</summary>
public static class AtomicFile
{
    // 同一個程序裡同時換同一個檔案，Windows 會有一方因為檔案被占用而失敗，所以每個路徑排隊寫
    private static readonly ConcurrentDictionary<string, object> Gates = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 先寫到同一個資料夾裡的暫存檔，確定寫進磁碟後，再換掉原本的檔案。
    /// 檔案原本的內容整份被取代，不會有殘留。資料夾不存在就建立。
    /// 可以從多個執行緒呼叫，同一個路徑會依序寫入。
    /// </summary>
    /// <param name="path">要寫入的檔案路徑。</param>
    /// <param name="content">新的內容。</param>
    /// <exception cref="ArgumentException"><paramref name="path"/> 是空字串。</exception>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> 是 null。</exception>
    /// <exception cref="IOException">寫入或換檔失敗，例如路徑是一個資料夾。失敗時舊檔案不變，暫存檔會被刪掉。</exception>
    /// <exception cref="UnauthorizedAccessException">沒有權限寫入。</exception>
    public static void Write(string path, ReadOnlySpan<byte> content) => Write(path, content, CreateTempPath);

    // 測試要塞一個已經存在的暫存檔名進來，確認不會被覆蓋
    internal static void Write(string path, ReadOnlySpan<byte> content, Func<string, string> tempPathFor)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var fullPath = Path.GetFullPath(path);
        var folder = Path.GetDirectoryName(fullPath)!;

        lock (Gates.GetOrAdd(fullPath, _ => new object()))
        {
            Directory.CreateDirectory(folder);
            var temp = tempPathFor(fullPath);

            // CreateNew：暫存檔名已經存在（包含別人先放好的連結）就失敗，不會寫進別的檔案
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                try
                {
                    stream.Write(content);
                    stream.Flush(flushToDisk: true);
                }
                catch
                {
                    stream.Dispose();
                    File.Delete(temp);
                    throw;
                }
            }

            try
            {
                File.Move(temp, fullPath, overwrite: true);
            }
            catch
            {
                File.Delete(temp);
                throw;
            }
        }
    }

    internal static string CreateTempPath(string path)
    {
        var name = $".{Path.GetFileName(path)}.{Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant()}.tmp";
        return Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, name);
    }
}
