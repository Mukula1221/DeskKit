using System.Diagnostics;

namespace DeskKit.Platform.Tests;

/// <summary>
/// 讓用到真正的認證管理員的測試輪流執行，包含另一個程序裡的。
/// 好幾個程序同時寫入和刪除時，Windows 會回報成功卻漏掉，這是 WindowsSecretStore 的說明寫過的限制，不是測試要找的問題。
/// 實際試過：一份測試執行 20 次都成功，同時執行 4 份的 40 次裡有 25 次失敗，還留下刪不掉的密碼。
/// </summary>
public sealed class CredentialManagerTurn : IDisposable
{
    private static readonly TimeSpan Longest = TimeSpan.FromMinutes(5);

    // 用檔案排隊，不用有名稱的 mutex 或 semaphore。程序當掉時 Windows 會放開檔案，而且可以在別的執行緒放開
    private readonly FileStream _turn = Wait(Path.Combine(Path.GetTempPath(), "DeskKitTests.CredentialManager.lock"));

    public void Dispose() => _turn.Dispose();

    private static FileStream Wait(string file)
    {
        var watch = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                return new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, bufferSize: 0, FileOptions.DeleteOnClose);
            }
            // 上一個人剛放開、檔案還沒刪完的時候，是 UnauthorizedAccessException
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && watch.Elapsed < Longest)
            {
                Thread.Sleep(50);
            }
        }
    }
}
