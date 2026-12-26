using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.ExceptionServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace DeskKit.Platform;

/// <summary>電腦從睡眠醒來，或網路恢復時通知程式，讓程式馬上重新連線，不用等到下一次重試。實作要能從任何執行緒呼叫。</summary>
/// <remarks>
/// <see cref="IDisposable.Dispose"/> 返回之後，不能再開始呼叫 <see cref="CameBack"/> 的 handler。可以重複呼叫，也可以在 handler 裡面呼叫。
/// 返回之前可能會等正在執行的 handler，所以 handler 不能同步等待呼叫 Dispose 的執行緒。
/// </remarks>
public interface IWakeMonitor : IDisposable
{
    /// <summary>
    /// 電腦剛醒來或網路剛恢復，而且現在有網路。只代表值得再試一次，不保證連得到。
    /// 在背景執行緒觸發，要動畫面的話自己切換到 UI 執行緒。handler 丟出例外時怎麼辦由實作決定，通常會讓程式結束，所以要在 handler 裡自己處理。
    /// </summary>
    event Action? CameBack;
}

/// <summary>
/// Windows 和 macOS 的 <see cref="IWakeMonitor"/>。建立之後就開始聽，用完一定要 <see cref="Dispose"/>。可以從任何執行緒呼叫。
/// </summary>
/// <remarks>
/// <para>
/// 電腦醒來或網路改變時，會等 5 秒才觸發 <see cref="CameBack"/>，這 5 秒內的事情合成一次。剛醒來時網路通常還沒好，馬上重新連線會白試一次。
/// 5 秒過後再發生的事情，會開始新的 5 秒。
/// </para>
/// <para>
/// 5 秒到的時候沒有網路就不觸發，等網路下一次改變再重新算。所以拔掉網路線不會觸發，插回去才會。
/// 有沒有網路是問 <see cref="NetworkInterface.GetIsNetworkAvailable"/>，它只看有沒有啟用的網路卡。
/// 裝了虛擬網路卡（例如虛擬機器用的）的電腦，拔掉網路線也可能還是算有網路，這時會多觸發一次。
/// </para>
/// <para>
/// Windows 上醒來的通知來自 <see cref="SystemEvents"/>。它第一次使用時會自己開一個背景執行緒，在上面建立隱藏的視窗來收 Windows 的訊息，
/// 所以在哪個執行緒建立這個物件都可以，也不需要自己的 message loop。有兩種情況收不到：
/// 程式是 Windows service，或 Windows 沒有送出醒來的訊息，例如電腦自己醒來做事、沒有人操作。
/// 有些筆電用的 Modern Standby 也可能不送。這些情況只能靠網路改變的通知，所以程式自己的定時重試不能拿掉。
/// </para>
/// <para>
/// macOS 上每 30 秒看一次時間，隔超過 1 分鐘才輪到就算睡過。所以醒來之後最慢 30 秒才開始算那 5 秒，睡很短的不會觸發。
/// </para>
/// </remarks>
// 標出哪些系統能用，編譯時就會提醒要先判斷作業系統，不會到了別的系統才丟 PlatformNotSupportedException
[SupportedOSPlatform("windows")]
[SupportedOSPlatform("macos")]
public sealed class WakeMonitor : IWakeMonitor
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(5);

    // macOS 沒有現成的喚醒通知可以接，改成固定響一次，隔太久才響就是睡過了。電腦睡著時計時器不會響
    private static readonly TimeSpan SleepCheck = TimeSpan.FromSeconds(30);

    private readonly TimeProvider _time;
    private readonly Func<bool> _isNetworkAvailable;
    private readonly ITimer _windowTimer;
    private ITimer? _sleepTimer;
    private DateTimeOffset _lastSleepCheck;

    // 呼叫 handler 的時候一直鎖著
    private readonly object _raising = new();
    private bool _windowIsOpen;
    private bool _isWaiting;
    private volatile bool _disposed;

    /// <summary>開始聽電腦醒來和網路改變。</summary>
    /// <param name="time">5 秒用這個時間計算。</param>
    /// <exception cref="ArgumentNullException"><paramref name="time"/> 是 null。</exception>
    /// <exception cref="NetworkInformationException">作業系統沒辦法通知網路改變。</exception>
    /// <exception cref="PlatformNotSupportedException">作業系統不是 Windows 或 macOS。</exception>
    public WakeMonitor(TimeProvider time)
        : this(time, NetworkInterface.GetIsNetworkAvailable)
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS())
            throw new PlatformNotSupportedException("WakeMonitor 只支援 Windows 和 macOS。");

        Listen();
    }

    // 不會訂閱系統事件，測試才不會受到這台電腦真正的網路影響
    internal WakeMonitor(TimeProvider time, Func<bool> isNetworkAvailable)
    {
        ArgumentNullException.ThrowIfNull(time);

        _time = time;
        _lastSleepCheck = time.GetUtcNow();
        _isNetworkAvailable = isNetworkAvailable;
        _windowTimer = time.CreateTimer(_ => EndWindow(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <summary>
    /// 電腦醒來或網路改變的 5 秒後觸發，而且那時候有網路。在 thread pool 的執行緒上呼叫，要動畫面的話自己切換到 UI 執行緒。
    /// </summary>
    /// <remarks>
    /// <para>
    /// handler 一個一個呼叫，不會同時呼叫。前一次的 handler 還沒做完，下一次會等它，所以 handler 要很快做完。
    /// 做得再慢也最多只有一次在等，等到了才看有沒有網路，所以不會連續通知好幾次。
    /// </para>
    /// <para>
    /// handler 丟的例外不會影響其他 handler 和之後的通知，也不會被藏起來：會在 thread pool 重新丟出，
    /// 變成沒有人處理的例外，預設會讓程式結束。不想讓程式結束，就在 handler 裡自己處理，
    /// 或用 <see cref="ExceptionHandling.SetUnhandledExceptionHandler"/> 決定。
    /// </para>
    /// </remarks>
    public event Action? CameBack;

    /// <summary>
    /// 停止聽，返回之後不會再開始呼叫任何 handler。可以重複呼叫。
    /// </summary>
    /// <remarks>
    /// <para>一定要呼叫：系統事件是 static 的，沒有呼叫的話，這個物件和它的 handler 到程式結束前都不會被回收。</para>
    /// <para>
    /// 正在執行的 handler 會等它做完才返回，其他還沒輪到的就不呼叫了。在 handler 裡面呼叫則不會等自己。
    /// handler 不能同步等待呼叫這個方法的執行緒，例如在 UI 執行緒呼叫這個方法，handler 又用 <c>Invoke</c> 等 UI 執行緒，
    /// 會互相等到永遠。handler 裡改用 <c>Post</c> 這種不等的方式就沒有問題。
    /// </para>
    /// </remarks>
    public void Dispose()
    {
        _disposed = true;
        StopListening();
        _windowTimer.Dispose();

        // 等正在執行的 handler。同一個執行緒可以重複進入 lock，所以在 handler 裡呼叫不會等自己
        lock (_raising)
        {
        }
    }

    internal void Listen()
    {
        try
        {
            if (OperatingSystem.IsWindows())
                WithoutCallersContext(() => SystemEvents.PowerModeChanged += OnPowerModeChanged);
            else
                _sleepTimer = _time.CreateTimer(_ => CheckForSleep(), null, SleepCheck, SleepCheck);
            NetworkChange.NetworkAddressChanged += OnNetworkAddressChanged;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private void StopListening()
    {
        if (OperatingSystem.IsWindows()) WithoutCallersContext(() => SystemEvents.PowerModeChanged -= OnPowerModeChanged);
        _sleepTimer?.Dispose();
        NetworkChange.NetworkAddressChanged -= OnNetworkAddressChanged;
    }

    internal void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) StartWindow();
    }

    internal void CheckForSleep()
    {
        var now = _time.GetUtcNow();
        var sinceLast = now - _lastSleepCheck;
        _lastSleepCheck = now;

        // 電腦很忙時會晚一點響，多等一輪才算
        if (sinceLast > 2 * SleepCheck) StartWindow();
    }

    internal void OnNetworkAddressChanged(object? sender, EventArgs e) => StartWindow();

    private void StartWindow()
    {
        // Dispose 之後 Change 沒有作用，不用另外檢查
        if (!Interlocked.Exchange(ref _windowIsOpen, true)) _windowTimer.Change(Window, Timeout.InfiniteTimeSpan);
    }

    internal void EndWindow()
    {
        // 要在查網路之前：查的途中發生的事情不在結果裡，要開始新的 5 秒
        Interlocked.Exchange(ref _windowIsOpen, false);

        // 已經有一個在等就夠了，它輪到的時候才查網路，這一次的事情也算在裡面
        if (Interlocked.Exchange(ref _isWaiting, true)) return;

        lock (_raising)
        {
            // 要在查網路之前放開，之後才發生的事情才能再排一個
            Interlocked.Exchange(ref _isWaiting, false);

            // 可能等了很久，網路要現在查，等之前查的不準
            if (_disposed || !HasNetwork()) return;

            // 分開呼叫，一個 handler 壞掉時其他的還是收得到
            foreach (var handler in Delegate.EnumerateInvocationList(CameBack))
            {
                if (_disposed) return;

                try
                {
                    handler();
                }
                catch (Exception ex)
                {
                    RethrowOnThreadPool(ex);
                }
            }
        }
    }

    private bool HasNetwork()
    {
        try
        {
            return _isNetworkAvailable();
        }
        catch (NetworkInformationException ex)
        {
            // 當作有網路：多試一次沒有壞處，漏掉的話要等到下一次網路改變
            Trace.WriteLine($"DeskKit 的 WakeMonitor 查不到網路狀態，當作有網路：{ex}");
            return true;
        }
    }

    // SystemEvents 會記住訂閱時的 SynchronizationContext，之後的通知都用 Send 在那裡執行。
    // 如果是 UI 的，UI 忙的時候整個程式的系統事件都會卡住。
    // 沒有 context 的執行緒，SystemEvents 會自己設定一個，所以最後要還原
    internal static void WithoutCallersContext(Action action)
    {
        var context = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            action();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(context);
        }
    }

    private static void RethrowOnThreadPool(Exception error) =>
        ThreadPool.UnsafeQueueUserWorkItem(static e => e.Throw(), ExceptionDispatchInfo.Capture(error), preferLocal: false);
}
