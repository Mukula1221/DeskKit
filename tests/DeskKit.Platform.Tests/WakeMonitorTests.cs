using System.Collections;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using Microsoft.Extensions.Time.Testing;
using Microsoft.Win32;

namespace DeskKit.Platform.Tests;

// 大部分的測試直接呼叫 WakeMonitor 收到系統事件時執行的方法，不受這台電腦真正的網路影響。
// 名稱開頭是 Real 的才接上真正的系統事件
[SupportedOSPlatform("windows")]
[SupportedOSPlatform("macos")]
public sealed class WakeMonitorTests : IDisposable
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(10);

    private readonly FakeTimeProvider _time = new();
    private readonly List<WakeMonitor> _monitors = [];
    private bool _hasNetwork = true;
    private int _count;

    // 這個程序第一次用 SystemEvents 的地方，故意是一個沒有 message loop 而且馬上結束的 STA 執行緒。
    // 它收訊息的視窗如果跟著這個執行緒，下面的 Real 測試就收不到
    static WakeMonitorTests()
    {
        if (!OperatingSystem.IsWindows()) return;

        var thread = new Thread(() => new WakeMonitor(TimeProvider.System).Dispose());
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
    }

    private static CancellationToken TestToken => TestContext.Current.CancellationToken;

    public void Dispose() => _monitors.ForEach(monitor => monitor.Dispose());

    [Fact]
    public void ManyEventsWithin5Seconds_AreOneEvent()
    {
        var monitor = Create();

        WakeUp(monitor);
        _time.Advance(TimeSpan.FromSeconds(1));
        ChangeNetwork(monitor);
        ChangeNetwork(monitor);
        _time.Advance(TimeSpan.FromSeconds(3.999));
        ChangeNetwork(monitor);
        Assert.Equal(0, _count);

        _time.Advance(TimeSpan.FromSeconds(0.001));
        Assert.Equal(1, _count);

        _time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(1, _count);
    }

    [Fact]
    public void AnEventAfterTheWindow_StartsANewOne()
    {
        var monitor = Create();
        ChangeNetwork(monitor);
        _time.Advance(Window);

        _time.Advance(TimeSpan.FromSeconds(1));
        WakeUp(monitor);
        _time.Advance(TimeSpan.FromSeconds(4.999));
        Assert.Equal(1, _count);

        _time.Advance(TimeSpan.FromSeconds(0.001));
        Assert.Equal(2, _count);
    }

    // 後來的事件如果把時間往後延，網路一直在變的時候就永遠不會通知
    [Fact]
    public void EventsThatKeepComing_DoNotPostponeIt()
    {
        var monitor = Create();

        for (var second = 0; second < 18; second++)
        {
            ChangeNetwork(monitor);
            _time.Advance(TimeSpan.FromSeconds(1));
        }

        Assert.Equal(3, _count);
    }

    [Fact]
    public void AnEventDuringTheHandler_IsNotLost()
    {
        var monitor = Create();
        monitor.CameBack += () =>
        {
            if (_count == 1) ChangeNetwork(monitor);
        };
        ChangeNetwork(monitor);
        _time.Advance(Window);
        Assert.Equal(1, _count);

        _time.Advance(Window);

        Assert.Equal(2, _count);
    }

    // 查網路狀態要花時間，這段時間裡的事件不在查到的結果裡
    [Fact]
    public void AnEventWhileTheNetworkIsChecked_IsNotLost()
    {
        WakeMonitor? monitor = null;
        var checks = 0;
        monitor = Create(() =>
        {
            if (++checks > 1) return true;
            ChangeNetwork(monitor!);
            return false;
        });
        ChangeNetwork(monitor);
        _time.Advance(Window);
        Assert.Equal(0, _count);

        _time.Advance(Window);

        Assert.Equal(1, _count);
    }

    [Fact]
    public void WithoutNetwork_NothingIsRaised_UntilTheNetworkIsBack()
    {
        var monitor = Create();
        _hasNetwork = false;

        WakeUp(monitor);
        _time.Advance(Window);
        _time.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal(0, _count);

        _hasNetwork = true;
        ChangeNetwork(monitor);
        _time.Advance(Window);
        Assert.Equal(1, _count);
    }

    // 只看 5 秒結束時的狀態：剛喚醒時還沒有網路是正常的
    [Fact]
    public void NetworkThatComesBackWithinTheWindow_IsEnough()
    {
        var monitor = Create();
        _hasNetwork = false;
        WakeUp(monitor);

        _time.Advance(TimeSpan.FromSeconds(4));
        _hasNetwork = true;
        _time.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(1, _count);
    }

    [Fact]
    public void NetworkStateThatCannotBeRead_CountsAsAvailable()
    {
        var monitor = Create(() => throw new NetworkInformationException(5));

        ChangeNetwork(monitor);
        _time.Advance(Window);

        Assert.Equal(1, _count);
    }

    [Theory]
    [InlineData(PowerModes.Suspend)]
    [InlineData(PowerModes.StatusChange)]
    public void GoingToSleep_AndBatteryChanges_AreNotEvents(PowerModes mode)
    {
        SkipUnlessWindows();
        var monitor = Create();

        monitor.OnPowerModeChanged(this, new PowerModeChangedEventArgs(mode));
        _time.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal(0, _count);
    }

    [Fact]
    public void Dispose_CancelsWhatWasWaiting_AndIgnoresLaterEvents()
    {
        var monitor = Create();
        ChangeNetwork(monitor);

        monitor.Dispose();
        monitor.Dispose();
        _time.Advance(Window);
        WakeUp(monitor);
        ChangeNetwork(monitor);
        _time.Advance(Window);

        Assert.Equal(0, _count);
    }

    // 查網路的途中 Dispose，這時計時已經結束，取消不了
    [Fact]
    public void Dispose_WhileTheNetworkIsChecked_RaisesNothing()
    {
        WakeMonitor? monitor = null;
        monitor = Create(() =>
        {
            monitor!.Dispose();
            return true;
        });

        ChangeNetwork(monitor);
        _time.Advance(Window);

        Assert.Equal(0, _count);
    }

    [Fact]
    public async Task Dispose_WaitsForTheRunningHandler_AndTheNextHandlerIsNotCalled()
    {
        var running = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var finish = new ManualResetEventSlim();
        var nextWasCalled = false;
        var monitor = Create();
        monitor.CameBack += () =>
        {
            running.SetResult();
            finish.Wait(Soon);
        };
        monitor.CameBack += () => nextWasCalled = true;
        ChangeNetwork(monitor);
        var raising = Task.Run(() => _time.Advance(Window), TestToken);

        try
        {
            await running.Task.WaitAsync(Soon, TestToken);
            var disposing = Task.Run(monitor.Dispose, TestToken);
            await Assert.ThrowsAsync<TimeoutException>(() => disposing.WaitAsync(TimeSpan.FromMilliseconds(300), TestToken));

            finish.Set();
            await disposing.WaitAsync(Soon, TestToken);
            await raising.WaitAsync(Soon, TestToken);
            Assert.False(nextWasCalled);
        }
        finally
        {
            finish.Set();
        }
    }

    [Fact]
    public async Task Dispose_InsideAHandler_DoesNotWaitForItself()
    {
        var nextWasCalled = false;
        var monitor = Create();
        monitor.CameBack += monitor.Dispose;
        monitor.CameBack += () => nextWasCalled = true;
        ChangeNetwork(monitor);

        await Task.Run(() => _time.Advance(Window), TestToken).WaitAsync(Soon, TestToken);

        Assert.Equal(1, _count);
        Assert.False(nextWasCalled);
    }

    [Fact]
    public async Task SlowHandler_IsNeverCalledTwiceAtTheSameTime()
    {
        using var slow = await SlowHandler.StartAsync(this);

        var second = slow.EndAnotherWindow();
        await Assert.ThrowsAsync<TimeoutException>(() => second.WaitAsync(TimeSpan.FromMilliseconds(300), TestToken));
        Assert.Equal(1, slow.Calls);

        await slow.FinishAsync(second);
        Assert.Equal(2, slow.Calls);
    }

    // 一次通知就夠讓程式重新連線。每 5 秒多排一個的話，handler 做完之後會連續重連好幾次
    [Fact]
    public async Task SlowHandler_LetsOnlyOneNotificationWait()
    {
        using var slow = await SlowHandler.StartAsync(this);

        var waiting = new[] { slow.EndAnotherWindow(), slow.EndAnotherWindow(), slow.EndAnotherWindow() };

        // 兩個馬上結束，沒有占著 thread pool 的執行緒
        await HasFinishedAsync(waiting, 2);
        await slow.FinishAsync(waiting);
        Assert.Equal(2, slow.Calls);

        // 排過的已經做完，後面再發生的事情還是會通知
        await slow.EndAnotherWindow().WaitAsync(Soon, TestToken);
        Assert.Equal(3, slow.Calls);
    }

    [Fact]
    public async Task SlowHandler_TheNetworkIsCheckedAfterTheWait()
    {
        using var slow = await SlowHandler.StartAsync(this);
        Assert.Equal(1, slow.NetworkChecks);

        var second = slow.EndAnotherWindow();
        await Assert.ThrowsAsync<TimeoutException>(() => second.WaitAsync(TimeSpan.FromMilliseconds(300), TestToken));
        Assert.Equal(1, slow.NetworkChecks);

        // 排隊的時候有網路，輪到的時候已經斷了
        _hasNetwork = false;
        await slow.FinishAsync(second);

        Assert.Equal(2, slow.NetworkChecks);
        Assert.Equal(1, slow.Calls);
    }

    [Fact]
    public async Task SlowHandler_NothingIsRaisedAfterDispose_ForTheOneThatWaited()
    {
        using var slow = await SlowHandler.StartAsync(this);
        var second = slow.EndAnotherWindow();
        await Assert.ThrowsAsync<TimeoutException>(() => second.WaitAsync(TimeSpan.FromMilliseconds(300), TestToken));

        var disposing = Task.Run(slow.Monitor.Dispose, TestToken);
        await Assert.ThrowsAsync<TimeoutException>(() => disposing.WaitAsync(TimeSpan.FromMilliseconds(300), TestToken));
        await slow.FinishAsync(second, disposing);

        Assert.Equal(1, slow.Calls);
        Assert.Equal(1, slow.NetworkChecks);
    }

    // 只有查網路之前發生的事情才算進這一次。排隊的時候又發生的，要有新的 5 秒
    [Fact]
    public async Task SlowHandler_AnEventWhileOneWaits_StartsANewWindow()
    {
        using var slow = await SlowHandler.StartAsync(this);
        var second = slow.EndAnotherWindow();
        await Assert.ThrowsAsync<TimeoutException>(() => second.WaitAsync(TimeSpan.FromMilliseconds(300), TestToken));

        ChangeNetwork(slow.Monitor);
        await slow.FinishAsync(second);
        Assert.Equal(2, slow.Calls);
        _time.Advance(Window);

        Assert.Equal(3, slow.Calls);
    }

    [Fact]
    public async Task HandlerThatThrows_IsNotHidden_AndStopsNeitherOtherHandlersNorLaterEvents()
    {
        var error = new MarkedException("broken handler");
        var others = 0;
        var monitor = Create();
        monitor.CameBack += () =>
        {
            if (_count == 1) throw error;
        };
        monitor.CameBack += () => others++;
        var unhandled = UnhandledExceptions.Expect(error);

        ChangeNetwork(monitor);
        _time.Advance(Window);
        await unhandled.WaitAsync(Soon, TestToken);
        Assert.Equal(1, others);

        ChangeNetwork(monitor);
        _time.Advance(Window);
        Assert.Equal(2, others);
    }

    // 計時器每 30 秒響一次。電腦忙的時候會晚一點，不能當成睡過
    [Theory]
    [InlineData(30, 0)]
    [InlineData(59, 0)]
    [InlineData(61, 1)]
    public void TimerThatRingsMuchLater_MeansTheComputerSlept(int seconds, int expected)
    {
        var monitor = Create();

        Sleep(monitor, TimeSpan.FromSeconds(seconds));
        _time.Advance(Window);

        Assert.Equal(expected, _count);
    }

    // 使用者把時間往回調
    [Fact]
    public void ClockThatGoesBack_IsNotAWakeUp()
    {
        var monitor = Create();

        _time.AdjustTime(_time.GetUtcNow() + TimeSpan.FromSeconds(30));
        monitor.CheckForSleep();
        Sleep(monitor, TimeSpan.FromSeconds(1));
        _time.Advance(Window);

        Assert.Equal(0, _count);
    }

    [Fact]
    public void WithoutHandlers_NothingHappens()
    {
        SkipUnlessSupported();
        using var monitor = new WakeMonitor(_time, () => true);

        ChangeNetwork(monitor);
        _time.Advance(Window);
    }

    [Fact]
    public void NullTime_Throws() => Assert.Throws<ArgumentNullException>("time", () => new WakeMonitor(null!));

    [Fact]
    public async Task RealTime_IsUsedForTheWindow_AndHandlersRunOnTheThreadPool()
    {
        SkipUnlessSupported();
        var onThreadPool = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var monitor = new WakeMonitor(TimeProvider.System, () => true);
        monitor.CameBack += () => onThreadPool.SetResult(Thread.CurrentThread.IsThreadPoolThread);

        ChangeNetwork(monitor);

        Assert.True(await onThreadPool.Task.WaitAsync(TimeSpan.FromSeconds(30), TestToken));
    }

    // 對自己這個程序裡 SystemEvents 的隱藏視窗，送出 Windows 喚醒後會送的訊息。不會真的睡眠，也不影響別的程式
    [SupportedOSPlatform("windows")]
    [Fact]
    public void RealWakeMessage_IsHeard_UntilDispose()
    {
        SkipUnlessWindows();
        var monitor = Create();
        monitor.Listen();

        SystemEventsWindow.SendWakeUp();
        _time.Advance(Window);
        Assert.Equal(1, _count);

        monitor.Dispose();
        SystemEventsWindow.SendWakeUp();
        _time.Advance(Window);
        Assert.Equal(1, _count);
    }

    // 在 UI 執行緒上建立的情況。SystemEvents 如果透過 UI 的 context 呼叫，UI 忙的時候所有人的系統事件都會卡住
    [SupportedOSPlatform("windows")]
    [Fact]
    public void RealEvents_DoNotUseTheContextOfTheCaller()
    {
        SkipUnlessWindows();
        var monitor = Create();
        var before = SynchronizationContext.Current;
        var ui = new BusyContext();
        try
        {
            SynchronizationContext.SetSynchronizationContext(ui);
            monitor.Listen();
            Assert.Same(ui, SynchronizationContext.Current);

            // SystemEvents 在沒有 context 的執行緒上，會自己設定一個
            SynchronizationContext.SetSynchronizationContext(null);
            new WakeMonitor(TimeProvider.System).Dispose();
            Assert.Null(SynchronizationContext.Current);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(before);
        }

        SystemEventsWindow.SendWakeUp();
        _time.Advance(Window);

        Assert.Equal(1, _count);
        Assert.Equal(0, ui.Calls);
    }

    // 沒辦法在測試裡真的改網路，所以從 .NET 的訂閱清單找出 WakeMonitor 訂閱的方法來呼叫
    [Fact]
    public void RealNetworkChange_IsHeard_UntilDispose()
    {
        var monitor = Create();
        Assert.Empty(NetworkSubscriptionsOf(monitor));
        monitor.Listen();

        Assert.Single(NetworkSubscriptionsOf(monitor))(null, EventArgs.Empty);
        _time.Advance(Window);
        Assert.Equal(1, _count);

        monitor.Dispose();
        Assert.Empty(NetworkSubscriptionsOf(monitor));
    }

    // 系統事件是 static 的，沒有取消訂閱的話，物件到程式結束前都不會被回收
    [Fact]
    public void RealMonitor_IsCollected_OnlyAfterDispose()
    {
        SkipUnlessSupported();
        var kept = CreateReal(dispose: false);
        var disposed = CreateReal(dispose: true);

        for (var i = 0; i < 10 && disposed.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(disposed.IsAlive);
        // 沒有 Dispose 的還在，代表上面是因為取消訂閱才被回收
        ((WakeMonitor)Assert.IsType<WakeMonitor>(kept.Target)).Dispose();
    }

    [Fact]
    public void OtherSystems_AreNotSupported()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS(), "這裡檢查的是 Windows 和 macOS 以外的系統");

        Assert.Throws<PlatformNotSupportedException>(() => new WakeMonitor(TimeProvider.System));
    }

    private static void SkipUnlessWindows() =>
        Assert.SkipUnless(OperatingSystem.IsWindows(), "SystemEvents 只有 Windows 有");

    private static void SkipUnlessSupported() =>
        Assert.SkipUnless(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS(), "WakeMonitor 只支援 Windows 和 macOS");

    private static async Task HasFinishedAsync(Task[] tasks, int count)
    {
        var left = tasks.ToList();
        for (var i = 0; i < count; i++) left.Remove(await Task.WhenAny(left).WaitAsync(Soon, TestToken));
        await Task.Delay(TimeSpan.FromMilliseconds(100), TimeProvider.System, TestToken);
        Assert.Equal(count, tasks.Count(task => task.IsCompleted));
    }

    private WakeMonitor Create(Func<bool>? isNetworkAvailable = null)
    {
        SkipUnlessSupported();
        var monitor = new WakeMonitor(_time, isNetworkAvailable ?? (() => _hasNetwork));
        monitor.CameBack += () => _count++;
        _monitors.Add(monitor);
        return monitor;
    }

    // 不能 inline，不然區域變數會讓物件活著
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CreateReal(bool dispose)
    {
        var monitor = new WakeMonitor(TimeProvider.System);
        if (dispose) monitor.Dispose();
        return new WeakReference(monitor);
    }

    private void WakeUp(WakeMonitor monitor)
    {
        if (OperatingSystem.IsWindows())
            monitor.OnPowerModeChanged(this, new PowerModeChangedEventArgs(PowerModes.Resume));
        else
            Sleep(monitor, TimeSpan.FromHours(1));
    }

    // 睡著時計時器不會響，醒來之後第一次響，才發現時間跳了
    private void Sleep(WakeMonitor monitor, TimeSpan howLong)
    {
        _time.AdjustTime(_time.GetUtcNow() + howLong);
        monitor.CheckForSleep();
    }

    private void ChangeNetwork(WakeMonitor monitor) => monitor.OnNetworkAddressChanged(this, EventArgs.Empty);

    private static List<NetworkAddressChangedEventHandler> NetworkSubscriptionsOf(WakeMonitor monitor)
    {
        const string name = "s_addressChangedSubscribers";
        var field = typeof(NetworkChange).GetField(name, BindingFlags.Static | BindingFlags.NonPublic);
        Assert.True(field is not null, $"這個版本的 .NET 沒有 NetworkChange.{name}，要換個方法檢查 WakeMonitor 有沒有訂閱");
        return ((IDictionary)field.GetValue(null)!).Keys.Cast<NetworkAddressChangedEventHandler>()
            .Where(handler => handler.Target == monitor)
            .ToList();
    }

    // 像是忙到不能處理任何事的 UI 執行緒
    private sealed class BusyContext : SynchronizationContext
    {
        private int _calls;

        public int Calls => _calls;

        public override void Send(SendOrPostCallback d, object? state) => Interlocked.Increment(ref _calls);

        public override void Post(SendOrPostCallback d, object? state) => Interlocked.Increment(ref _calls);
    }

    /// <summary>第一次呼叫會一直執行到 <see cref="FinishAsync"/>，之後的都馬上做完。</summary>
    private sealed class SlowHandler : IDisposable
    {
        private readonly ManualResetEventSlim _finish = new();
        private int _calls;
        private int _networkChecks;
        private Task _first = Task.CompletedTask;

        private SlowHandler(WakeMonitorTests test) => Monitor = test.Create(() =>
        {
            Interlocked.Increment(ref _networkChecks);
            return test._hasNetwork;
        });

        public WakeMonitor Monitor { get; }

        public int Calls => _calls;

        public int NetworkChecks => _networkChecks;

        public static async Task<SlowHandler> StartAsync(WakeMonitorTests test)
        {
            var running = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var slow = new SlowHandler(test);
            slow.Monitor.CameBack += () =>
            {
                if (Interlocked.Increment(ref slow._calls) > 1) return;
                running.SetResult();
                slow._finish.Wait(Soon);
            };
            test.ChangeNetwork(slow.Monitor);

            // 不用 _time.Advance：FakeTimeProvider 一次只呼叫一個 timer，後面的測試就不能再讓時間前進
            slow._first = Task.Run(slow.Monitor.EndWindow, TestToken);
            await running.Task.WaitAsync(Soon, TestToken);
            return slow;
        }

        /// <summary>又過了 5 秒，直接執行時間到了要做的事。</summary>
        public Task EndAnotherWindow() => Task.Run(Monitor.EndWindow, TestToken);

        public Task FinishAsync(params Task[] others)
        {
            _finish.Set();
            return Task.WhenAll([_first, .. others]).WaitAsync(Soon, TestToken);
        }

        public void Dispose() => _finish.Set();
    }
}
