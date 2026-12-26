using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;

namespace DeskKit.Platform;

/// <summary>
/// 讓程式同時只執行一個。使用者再次啟動時，通知已經在執行的那一個（通常是把視窗叫出來），新的就結束。
/// </summary>
/// <remarks>
/// <para>
/// Windows 上「同時只有一個」是指同一個帳號的同一次登入。遠端桌面和坐在電腦前面是兩次登入，可以各執行一個。
/// macOS 上是同一個使用者只能執行一個。
/// </para>
/// <para>
/// Windows 上一般身分執行的程式，和同一個帳號「以系統管理員身分執行」的，會被當成同一個程式，兩邊都通知得到對方。
/// 用另一個帳號執行的看不到，看 <see cref="TryStart"/> 的 <see cref="UnauthorizedAccessException"/>。
/// </para>
/// <para>
/// <b>這不是安全機制。</b>同一個帳號的其他程式都能用同一個名稱，包含 Windows 限制了權限的（low integrity）。
/// 惡意程式可以先占住名稱，這時候 <see cref="TryStart"/> 回傳 null，程式會安靜地結束。
/// 也可以一直通知，讓 onStartedAgain 一直被呼叫。所以裡面只做把視窗叫到前面這種重複做也沒關係的事。
/// </para>
/// <para>
/// 有畫面的程式，要在建立 <c>AppBuilder</c> 之前呼叫 <see cref="TryStart"/>。
/// 第二個程式才能在準備畫面和登記系統通知之前就結束。
/// </para>
/// <para>
/// 把 <see cref="TryStart"/> 回傳的物件留到程式結束。程式結束時（包含當掉）作業系統會自動讓出名稱，不會卡住下一次啟動。
/// </para>
/// </remarks>
// 標出哪些系統能用，編譯時就會提醒要先判斷作業系統，不會到了別的系統才丟 PlatformNotSupportedException
[SupportedOSPlatform("windows")]
[SupportedOSPlatform("macos")]
public sealed class SingleInstance : IDisposable
{
    // 總共看 1 秒
    private const int Checks = 20;
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMilliseconds(50);

    private readonly Action _stop;

    private SingleInstance(Action stop) => _stop = stop;

    /// <summary>
    /// 看看是不是已經有一個在執行。沒有的話，這一個就是在執行的那一個。已經有的話通知那一個，並回傳 null，呼叫端應該結束程式。
    /// 可以從任何執行緒呼叫。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 已經有一個在執行時，這個方法要大約 1 秒才返回。對方馬上就會收到通知，多等的時間是確認它沒有正在關閉。
    /// 它在這段時間裡關掉的話，由這一個接手執行。不等的話，使用者關掉程式又馬上打開，會變成一個都沒有。
    /// </para>
    /// <para>
    /// <paramref name="onStartedAgain"/> 在 thread pool 的執行緒上呼叫，要動畫面的話自己切換到 UI 執行緒。
    /// 程式還在啟動時就可能被呼叫，甚至在這個方法返回之前，所以不能假設視窗已經建立好了。
    /// 短時間內啟動很多次，可能同時在幾個執行緒上呼叫，也可能合成一次。
    /// </para>
    /// <para>
    /// <paramref name="onStartedAgain"/> 丟出的例外不會被接住，和其他沒有人處理的例外一樣會讓程式結束。
    /// 程式用 <see cref="System.Runtime.ExceptionServices.ExceptionHandling"/> 決定不結束的話，之後的啟動照樣會通知。
    /// </para>
    /// </remarks>
    /// <param name="appName">程式的名稱，要和別的程式不一樣。可以是任何文字，區分大小寫。</param>
    /// <param name="onStartedAgain">使用者又啟動一次時要做的事。</param>
    /// <returns>這一個可以執行時是物件，程式結束時 <see cref="Dispose"/>。已經有一個在執行時是 null。</returns>
    /// <exception cref="ArgumentNullException">任何參數是 null。</exception>
    /// <exception cref="ArgumentException"><paramref name="appName"/> 是空字串。</exception>
    /// <exception cref="UnauthorizedAccessException">
    /// 只有 Windows 會丟：名稱在同一次登入裡被別的帳號占用，沒辦法通知對方。通常是有人用另一個帳號（例如另一個系統管理員的帳號）執行了同一個程式。
    /// </exception>
    /// <exception cref="PlatformNotSupportedException">作業系統不是 Windows 或 macOS。</exception>
    public static SingleInstance? TryStart(string appName, Action onStartedAgain) => TryStartWithin(Checks, appName, onStartedAgain);

    // 測試在很忙的電腦上跑時，對方可能超過 1 秒才關得掉，所以看幾次可以換
    internal static SingleInstance? TryStartWithin(int checks, string appName, Action onStartedAgain)
    {
        ArgumentException.ThrowIfNullOrEmpty(appName);
        ArgumentNullException.ThrowIfNull(onStartedAgain);
        if (OperatingSystem.IsWindows()) return TryStartOnWindows(appName, onStartedAgain, checks);
        if (OperatingSystem.IsMacOS()) return TryStartWithLockFile(LockFileInstance.DefaultFolder, appName, onStartedAgain, checks);
        throw new PlatformNotSupportedException("SingleInstance 只支援 Windows 和 macOS。");
    }

    // 測試不能在使用者的資料夾留下檔案，所以資料夾可以換
    [UnsupportedOSPlatform("windows")]
    internal static SingleInstance? TryStartWithLockFile(string folder, string appName, Action onStartedAgain, int checks = Checks) =>
        LockFileInstance.TryStart(folder, appName, onStartedAgain, checks, CheckInterval) is { } running ? new SingleInstance(running.Dispose) : null;

    [SupportedOSPlatform("windows")]
    private static SingleInstance? TryStartOnWindows(string appName, Action onStartedAgain, int checks)
    {
        for (var check = 0; ; check++)
        {
            var startedAgain = Open(appName, out var isFirst);
            if (isFirst)
            {
                var registration = ThreadPool.RegisterWaitForSingleObject(
                    startedAgain, (_, _) => onStartedAgain(), null, Timeout.Infinite, executeOnlyOnce: false);
                return new SingleInstance(() =>
                {
                    registration.Unregister(null);
                    startedAgain.Dispose();
                });
            }

            // 看完馬上放掉：一直開著的話，對方關掉之後名稱還在，別人會以為還有人在執行
            using (startedAgain)
            {
                if (check == 0) startedAgain.Set();
            }

            if (check == checks) return null;
            Thread.Sleep(CheckInterval);
        }
    }

    /// <summary>
    /// 讓出名稱，返回之後再啟動的程式就可以執行。可以重複呼叫，也可以從任何執行緒呼叫，包含 TryStart 的 onStartedAgain 裡面。
    /// </summary>
    /// <remarks>
    /// 不會等正在執行的 onStartedAgain，它會自己執行完。剛好在這時候收到的通知，也可能在返回之後才開始執行。
    /// </remarks>
    public void Dispose() => _stop();

    // Windows 的名稱不能有反斜線，長度有上限，而且所有種類的物件共用。
    // 換成 hash 就沒有這些限制，也不會撞到程式用自己的名稱建立的其他東西。
    // 用原本的 UTF-16 內容算，轉成 UTF-8 的話不正確的文字會變成一樣
    internal static string NameFor(string appName) =>
        $"DeskKit.SingleInstance.{Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(appName.AsSpan())))}";

    [SupportedOSPlatform("windows")]
    private static EventWaitHandle Open(string appName, out bool isFirst)
    {
        // 預設的 NamedWaitHandleOptions 是只在這次登入、只給這個使用者，而且不管是不是以系統管理員身分執行都打得開
        try
        {
            return new EventWaitHandle(false, EventResetMode.AutoReset, NameFor(appName), new NamedWaitHandleOptions(), out isFirst);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or WaitHandleCannotBeOpenedException)
        {
            throw new UnauthorizedAccessException(
                $"沒辦法確認「{appName}」是不是已經在執行，因為名稱被別的帳號占用。通常是有人用另一個帳號（例如系統管理員）執行了同一個程式，把它關掉再試一次。", ex);
        }
    }
}
