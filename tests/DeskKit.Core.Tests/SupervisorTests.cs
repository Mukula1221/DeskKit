using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading.Channels;
using DeskKit.Core.Work;
using Microsoft.Extensions.Time.Testing;

namespace DeskKit.Core.Tests;

public sealed class SupervisorTests : IAsyncDisposable
{
    // 只有測試失敗時才會等這麼久
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan StopTimeout = new SupervisorOptions().StopTimeout;
    private static readonly TimeSpan FirstDelay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(1);

    private static readonly SupervisorOptions RetryEverything = new() { Classify = _ => FailureKind.Retry };
    private static readonly SupervisorOptions GiveUpOnEverything = new() { Classify = _ => FailureKind.GiveUp };

    private readonly CountingTimeProvider _time = new();
    private readonly List<FakeWork> _works = [];
    private readonly List<Supervisor> _supervisors = [];

    // 放開用 BlockOn 卡住的執行緒
    private readonly TaskCompletionSource _release = NewSignal();
    private volatile bool _blockedTooLong;

    private static CancellationToken TestToken => TestContext.Current.CancellationToken;

    // 測試失敗時工作可能還卡著，先放掉工作，停止才不用等假時間
    public async ValueTask DisposeAsync()
    {
        _release.TrySetResult();
        foreach (var work in _works) work.ReleaseAll();
        foreach (var supervisor in _supervisors) await Soon(supervisor.DisposeAsync().AsTask());
        await _time.WhenLiveAsync(0);
        Assert.False(_blockedTooLong, "有執行緒一直卡到逾時才放開");
    }

    [Fact]
    public async Task ReportRunning_ChangesTheState()
    {
        var (supervisor, work, states) = Create();
        Assert.Equal(new WorkState(WorkCondition.Stopped), supervisor.State);

        supervisor.Start();
        Assert.Equal(new WorkState(WorkCondition.Starting), supervisor.State);

        var attempt = await work.NextAsync();
        attempt.Signal.ReportRunning();
        attempt.Signal.ReportRunning();
        Assert.Equal(new WorkState(WorkCondition.Running), supervisor.State);

        await Soon(supervisor.StopAsync());
        Assert.Equal(new WorkState(WorkCondition.Stopped), supervisor.State);
        states.ExpectExactly(WorkCondition.Starting, WorkCondition.Running, WorkCondition.Stopped);
    }

    [Fact]
    public async Task Retry_WaitsLongerEachTime()
    {
        var (supervisor, work, states) = Create(RetryEverything);
        supervisor.Start();
        await states.NextAsync(WorkCondition.Starting);

        foreach (var seconds in new[] { 5, 15, 30, 60, 120, 300, 300 })
        {
            await FailAndWaitAsync(work, states, seconds);
        }

        (await work.NextAsync()).Fail(new IOException("offline"));
        await states.NextAsync(WorkCondition.Waiting);
        Assert.Equal(8, work.Runs);
    }

    [Fact]
    public async Task AfterRunning_DelaysStartOver()
    {
        var (supervisor, work, states) = Create(RetryEverything);
        supervisor.Start();
        await states.NextAsync(WorkCondition.Starting);
        await FailAndWaitAsync(work, states, seconds: 5);
        await FailAndWaitAsync(work, states, seconds: 15);

        var attempt = await work.NextAsync();
        attempt.Signal.ReportRunning();
        await states.NextAsync(WorkCondition.Running);
        attempt.Fail(new IOException("offline"));
        await states.NextAsync(WorkCondition.Waiting);
        await PassAsync(supervisor, states, seconds: 5);

        await FailAndWaitAsync(work, states, seconds: 15);
    }

    [Fact]
    public async Task Waiting_CarriesTheError_AndTheNextAttemptDoesNot()
    {
        var (supervisor, work, states) = Create(RetryEverything);
        var error = new IOException("offline");
        supervisor.Start();
        await states.NextAsync(WorkCondition.Starting);

        (await work.NextAsync()).Fail(error);
        Assert.Same(error, (await states.NextAsync(WorkCondition.Waiting)).Error);
        Assert.Same(error, supervisor.State.Error);

        _time.Advance(FirstDelay);
        Assert.Null((await states.NextAsync(WorkCondition.Starting)).Error);
    }

    [Fact]
    public async Task RetryNow_DoesNotWait()
    {
        var (supervisor, work, states) = Create(RetryEverything);
        supervisor.Start();
        await states.NextAsync(WorkCondition.Starting);
        (await work.NextAsync()).Fail(new IOException("offline"));
        await states.NextAsync(WorkCondition.Waiting);

        supervisor.RetryNow();
        supervisor.RetryNow();

        await states.NextAsync(WorkCondition.Starting);
        (await work.NextAsync()).Fail(new IOException("offline"));
        await states.NextAsync(WorkCondition.Waiting);

        // 等待的長度沒有重來，第一次等待的計時也不會再觸發
        await PassAsync(supervisor, states, seconds: 15);
        await work.NextAsync();
        Assert.Equal(3, work.Runs);
    }

    [Fact]
    public async Task RetryNow_KeepsTheCrashCounter()
    {
        var (supervisor, work, states) = Create();
        supervisor.Start();
        await states.NextAsync(WorkCondition.Starting);

        for (var i = 0; i < 4; i++)
        {
            (await work.NextAsync()).Fail(new InvalidOperationException("bug"));
            await states.NextAsync(WorkCondition.Waiting);
            supervisor.RetryNow();
            await states.NextAsync(WorkCondition.Starting);
        }

        (await work.NextAsync()).Fail(new InvalidOperationException("bug"));
        await states.NextAsync(WorkCondition.Crashed);
    }

    [Fact]
    public async Task RetryNow_WhileAnAttemptRuns_IsNotRemembered()
    {
        var (supervisor, work, states) = Create(RetryEverything);
        supervisor.RetryNow();
        Assert.Equal(WorkCondition.Stopped, supervisor.State.Condition);

        supervisor.Start();
        await states.NextAsync(WorkCondition.Starting);
        var attempt = await work.NextAsync();
        supervisor.RetryNow();
        attempt.Signal.ReportRunning();
        await states.NextAsync(WorkCondition.Running);
        supervisor.RetryNow();
        attempt.Fail(new IOException("offline"));
        await states.NextAsync(WorkCondition.Waiting);

        await PassAsync(supervisor, states, seconds: 5);
        await work.NextAsync();
        Assert.Equal(2, work.Runs);
    }

    [Fact]
    public async Task GiveUp_IsNeverRetried()
    {
        var (supervisor, work, states) = Create(GiveUpOnEverything);
        var error = new UnauthorizedAccessException("wrong password");
        supervisor.Start();
        await states.NextAsync(WorkCondition.Starting);
        (await work.NextAsync()).Fail(error);
        Assert.Same(error, (await states.NextAsync(WorkCondition.GaveUp)).Error);

        _time.Advance(TimeSpan.FromHours(24));

        Assert.Equal(new WorkState(WorkCondition.GaveUp, error), supervisor.State);
        // 停止完成後不會再有任何背景動作，這時數次數才準
        await Soon(supervisor.StopAsync());
        Assert.Equal(1, work.Runs);
        Assert.Equal(new WorkState(WorkCondition.Stopped), await states.NextAsync(WorkCondition.Stopped));
        states.ExpectNothingMore();
    }

    [Fact]
    public async Task RetryNow_DoesNotRestartAfterGiveUp()
    {
        var (supervisor, work, states) = Create(GiveUpOnEverything);
        supervisor.Start();
        await states.NextAsync(WorkCondition.Starting);
        (await work.NextAsync()).Fail(new UnauthorizedAccessException("wrong password"));
        await states.NextAsync(WorkCondition.GaveUp);

        supervisor.RetryNow();

        Assert.Equal(WorkCondition.GaveUp, supervisor.State.Condition);
        await Soon(supervisor.StopAsync());
        Assert.Equal(1, work.Runs);
        await states.NextAsync(WorkCondition.Stopped);
    }

    [Fact]
    public async Task Start_AfterGiveUp_TriesAgain()
    {
        var kind = FailureKind.Retry;
        var (supervisor, work, states) = Create(new SupervisorOptions { Classify = _ => kind });
        supervisor.Start();
        await states.NextAsync(WorkCondition.Starting);
        await FailAndWaitAsync(work, states, seconds: 5);
        kind = FailureKind.GiveUp;
        (await work.NextAsync()).Fail(new UnauthorizedAccessException("wrong password"));
        await states.NextAsync(WorkCondition.GaveUp);

        kind = FailureKind.Retry;
        supervisor.Start();

        Assert.Null((await states.NextAsync(WorkCondition.Starting)).Error);
        await FailAndWaitAsync(work, states, seconds: 5);
        Assert.Equal(1, work.MostAtOnce);
    }

    [Fact]
    public async Task FiveCrashesInARow_StopTheWork()
    {
        var (supervisor, work, states) = Create();
        supervisor.Start();
        await states.NextAsync(WorkCondition.Starting);
        foreach (var seconds in new[] { 5, 15, 30, 60 })
            await FailAndWaitAsync(work, states, seconds);

        var last = new InvalidOperationException("bug");
        (await work.NextAsync()).Fail(last);

        Assert.Same(last, (await states.NextAsync(WorkCondition.Crashed)).Error);
        _time.Advance(TimeSpan.FromHours(24));
        supervisor.RetryNow();
        Assert.Equal(new WorkState(WorkCondition.Crashed, last), supervisor.State);
        await Soon(supervisor.StopAsync());
        Assert.Equal(5, work.Runs);
        Assert.Equal(new WorkState(WorkCondition.Stopped), supervisor.State);
    }

    [Fact]
    public async Task Start_AfterCrashed_CountsFromZero()
    {
        var (supervisor, work, states) = Create(new SupervisorOptions { MaxCrashes = 2 });

        for (var round = 0; round < 2; round++)
        {
            supervisor.Start();
            await states.NextAsync(WorkCondition.Starting);
            await FailAndWaitAsync(work, states, seconds: 5);
            (await work.NextAsync()).Fail(new InvalidOperationException("bug"));
            await states.NextAsync(WorkCondition.Crashed);
        }

        Assert.Equal(4, work.Runs);
    }

    [Fact]
    public async Task CrashesFarApart_DoNotAddUp()
    {
        var (supervisor, work, states) = Create();
        supervisor.Start();

        for (var i = 0; i < 10; i++)
        {
            await states.NextAsync(WorkCondition.Starting);
            await RunThenFailAsync(work, states, TimeSpan.FromMinutes(10));
            await states.NextAsync(WorkCondition.Waiting);
            _time.Advance(FirstDelay);
        }

        await states.NextAsync(WorkCondition.Starting);
        await work.NextAsync();
        Assert.Equal(11, work.Runs);
    }

    [Fact]
    public async Task CrashesAfterRunningTooBriefly_StillAddUp()
    {
        var (supervisor, work, states) = Create();
        supervisor.Start();

        for (var i = 0; i < 4; i++)
        {
            await states.NextAsync(WorkCondition.Starting);
            await RunThenFailAsync(work, states, TimeSpan.FromMinutes(10) - Tick);
            await states.NextAsync(WorkCondition.Waiting);
            _time.Advance(FirstDelay);
        }

        await states.NextAsync(WorkCondition.Starting);
        await RunThenFailAsync(work, states, TimeSpan.FromMinutes(10) - Tick);
        await states.NextAsync(WorkCondition.Crashed);
    }

    [Fact]
    public async Task TimeBeforeReportRunning_DoesNotCountAsHealthy()
    {
        var (supervisor, work, states) = Create(new SupervisorOptions { MaxCrashes = 2 });
        supervisor.Start();
        await states.NextAsync(WorkCondition.Starting);
        await FailAndWaitAsync(work, states, seconds: 5);

        var attempt = await work.NextAsync();
        _time.Advance(TimeSpan.FromHours(1));
        attempt.Fail(new InvalidOperationException("bug"));

        await states.NextAsync(WorkCondition.Crashed);
    }

    [Fact]
    public async Task RetryFailures_DoNotChangeTheCrashCounter()
    {
        var options = new SupervisorOptions { MaxCrashes = 3, Classify = ex => ex is IOException ? FailureKind.Retry : FailureKind.Crash };
        var (supervisor, work, states) = Create(options);
        supervisor.Start();
        await states.NextAsync(WorkCondition.Starting);

        // 兩種失敗共用同一個等待的位置
        await FailAndWaitAsync(work, states, seconds: 5, new InvalidOperationException("bug"));
        await FailAndWaitAsync(work, states, seconds: 15, new IOException("offline"));
        await FailAndWaitAsync(work, states, seconds: 30, new InvalidOperationException("bug"));
        await FailAndWaitAsync(work, states, seconds: 60, new IOException("offline"));

        (await work.NextAsync()).Fail(new InvalidOperationException("bug"));
        await states.NextAsync(WorkCondition.Crashed);
    }

    [Fact]
    public async Task HealthyAttemptThatEndsInARetry_ClearsTheCrashCounter()
    {
        var options = new SupervisorOptions { MaxCrashes = 2, Classify = ex => ex is IOException ? FailureKind.Retry : FailureKind.Crash };
        var (supervisor, work, states) = Create(options);
        supervisor.Start();
        await states.NextAsync(WorkCondition.Starting);
        await FailAndWaitAsync(work, states, seconds: 5, new InvalidOperationException("bug"));

        await RunThenFailAsync(work, states, TimeSpan.FromMinutes(10), new IOException("offline"));
        await states.NextAsync(WorkCondition.Waiting);
        await PassAsync(supervisor, states, seconds: 5);

        (await work.NextAsync()).Fail(new InvalidOperationException("bug"));
        await states.NextAsync(WorkCondition.Waiting);
    }

    [Fact]
    public async Task WorkThatReturnsEarly_CountsAsACrash()
    {
        // Classify 不會收到這種失敗，所以不能把它改成 GiveUp
        var (supervisor, work, states) = Create(GiveUpOnEverything with { MaxCrashes = 2 });
        supervisor.Start();
        await states.NextAsync(WorkCondition.Starting);

        (await work.NextAsync()).Return();
        var error = (await states.NextAsync(WorkCondition.Waiting)).Error;
        Assert.Contains("自己結束", Assert.IsType<InvalidOperationException>(error).Message);

        _time.Advance(FirstDelay);
        await states.NextAsync(WorkCondition.Starting);
        (await work.NextAsync()).Return();
        await states.NextAsync(WorkCondition.Crashed);
    }

    [Fact]
    public async Task CancellationTheSupervisorDidNotCause_IsAnOrdinaryFailure()
    {
        var classified = new ConcurrentQueue<Exception>();
        var (supervisor, work, states) = Create(new SupervisorOptions
        {
            Classify = ex =>
            {
                classified.Enqueue(ex);
                return FailureKind.GiveUp;
            },
        });
        var error = new OperationCanceledException("request timed out");
        supervisor.Start();
        await states.NextAsync(WorkCondition.Starting);

        (await work.NextAsync()).Fail(error);

        Assert.Same(error, (await states.NextAsync(WorkCondition.GaveUp)).Error);
        Assert.Same(error, Assert.Single(classified));
    }

    [Fact]
    public async Task ClassifyThatThrows_CountsAsACrash()
    {
        var (supervisor, work, states) = Create(new SupervisorOptions
        {
            MaxCrashes = 2,
            Classify = _ => throw new NotSupportedException("broken classifier"),
        });
        var error = new IOException("offline");
        supervisor.Start();
        await states.NextAsync(WorkCondition.Starting);
        await FailAndWaitAsync(work, states, seconds: 5);

        (await work.NextAsync()).Fail(error);

        Assert.Same(error, (await states.NextAsync(WorkCondition.Crashed)).Error);
    }

    [Fact]
    public async Task ClassifyThatThrows_AnUnreadableException_DoesNotEndTheRetries()
    {
        // 例外的 ToString 可能是插件的程式碼。讀的時候又丟例外的話，重試會停掉，State 卻一直是 Running
        var (supervisor, work, states) = Create(new SupervisorOptions
        {
            MaxCrashes = 2,
            Classify = _ => throw new UnreadableException(),
        });
        supervisor.Start();
        await states.NextAsync(WorkCondition.Starting);
        await FailAndWaitAsync(work, states, seconds: 5);

        (await work.NextAsync()).Fail(new IOException("offline"));

        await states.NextAsync(WorkCondition.Crashed);
    }

    [Fact]
    public async Task Stop_ReturnsWithinTheTimeout_EvenIfTheWorkIgnoresIt()
    {
        var (supervisor, work, _) = Create(ignoresCancellation: true);
        supervisor.Start();
        var attempt = await work.NextAsync();

        var stop = supervisor.StopAsync();
        Assert.True(attempt.Token.IsCancellationRequested);
        _time.Advance(StopTimeout - Tick);
        Assert.False(stop.IsCompleted);

        _time.Advance(Tick);
        await Soon(stop);
        Assert.Equal(WorkCondition.Stopped, supervisor.State.Condition);
    }

    [Fact]
    public async Task Stop_WaitsForTheWorkToFinish()
    {
        var (supervisor, work, states) = Create(ignoresCancellation: true);
        supervisor.Start();
        var attempt = await work.NextAsync();

        var stop = supervisor.StopAsync();
        var again = supervisor.StopAsync();
        await states.NextAsync(WorkCondition.Starting);
        await states.NextAsync(WorkCondition.Stopped);
        Assert.False(stop.IsCompleted);
        Assert.False(again.IsCompleted);

        attempt.Return();
        await Soon(stop);
        await Soon(again);
        states.ExpectNothingMore();
    }

    [Fact]
    public async Task Stop_IsNotHeldUpByACancellationCallback()
    {
        var (supervisor, work, _) = Create(ignoresCancellation: true);
        supervisor.Start();
        var attempt = await work.NextAsync();
        attempt.Token.Register(() => BlockOn(_release.Task));

        var stop = supervisor.StopAsync();
        Assert.False(stop.IsCompleted);
        _time.Advance(StopTimeout);
        await Soon(stop);
    }

    [Fact]
    public async Task Stop_WhileWaiting_CancelsTheRetry()
    {
        var (supervisor, work, states) = Create(RetryEverything);
        supervisor.Start();
        await states.NextAsync(WorkCondition.Starting);
        (await work.NextAsync()).Fail(new IOException("offline"));
        await states.NextAsync(WorkCondition.Waiting);

        await Soon(supervisor.StopAsync());
        _time.Advance(TimeSpan.FromHours(24));
        supervisor.RetryNow();

        Assert.Equal(new WorkState(WorkCondition.Stopped), supervisor.State);
        await states.NextAsync(WorkCondition.Stopped);
        states.ExpectNothingMore();
        Assert.Equal(1, work.Runs);
    }

    [Fact]
    public async Task Stop_BeforeStartAndAgainAndAtTheSameTime_IsSafe()
    {
        var (supervisor, work, states) = Create();
        await Soon(supervisor.StopAsync());
        states.ExpectNothingMore();

        supervisor.Start();
        await work.NextAsync();
        await Soon(Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(supervisor.StopAsync))));
        await Soon(supervisor.StopAsync());

        Assert.Equal(WorkCondition.Stopped, supervisor.State.Condition);
        states.ExpectExactly(WorkCondition.Starting, WorkCondition.Stopped);
    }

    [Fact]
    public async Task Stop_AwaitedInsideTheWork_WaitsForItselfUntilTheTimeout()
    {
        Supervisor supervisor = null!;
        var stopping = NewSignal<Task>();
        var returned = NewSignal();
        supervisor = Track(new Supervisor(
            async (_, _) =>
            {
                var stop = supervisor.StopAsync();
                stopping.SetResult(stop);
                await stop;
                returned.SetResult();
            },
            new SupervisorOptions(),
            _time));
        var states = new StateLog(supervisor);
        supervisor.Start();

        var stop = await Soon(stopping.Task);
        await states.NextAsync(WorkCondition.Starting);
        await states.NextAsync(WorkCondition.Stopped);
        _time.Advance(StopTimeout - Tick);
        Assert.False(stop.IsCompleted);

        _time.Advance(Tick);
        await Soon(stop);
        await Soon(returned.Task);
        Assert.Equal(WorkCondition.Stopped, supervisor.State.Condition);
    }

    [Fact]
    public async Task Stop_CalledInsideTheWorkWithoutAwaiting_LetsTheWorkEnd()
    {
        Supervisor supervisor = null!;
        var stopping = NewSignal<Task>();
        supervisor = Track(new Supervisor(
            async (_, token) =>
            {
                stopping.SetResult(supervisor.StopAsync());
                await Task.Delay(Timeout.Infinite, token);
            },
            new SupervisorOptions(),
            _time));
        supervisor.Start();

        // 沒有人轉動時間，所以不是等到逾時才完成
        await Soon(await Soon(stopping.Task));
        Assert.Equal(WorkCondition.Stopped, supervisor.State.Condition);
    }

    [Fact]
    public async Task Dispose_FromATaskTheWorkStarted_StillWaitsForTheWork()
    {
        Supervisor supervisor = null!;
        var stopping = NewSignal<Task>();
        var finish = NewSignal();
        supervisor = Track(new Supervisor(
            async (_, _) =>
            {
                // 工作開的視窗、Progress<T> 之類的 callback 也帶著工作的 ExecutionContext，但不是工作的一部分
                _ = Task.Run(() => stopping.SetResult(supervisor.DisposeAsync().AsTask()));
                await finish.Task;
            },
            new SupervisorOptions(),
            _time));
        var states = new StateLog(supervisor);
        supervisor.Start();

        var stop = await Soon(stopping.Task);
        await states.NextAsync(WorkCondition.Starting);
        await states.NextAsync(WorkCondition.Stopped);
        Assert.False(stop.IsCompleted);

        finish.SetResult();
        await Soon(stop);
    }

    [Fact]
    public async Task Stop_FromTheWorkAndFromAHandlerAtTheSameTime_TakesOneTimeout()
    {
        Supervisor supervisor = null!;
        var fromWork = NewSignal<Task>();
        var fromHandler = NewSignal<Task>();
        supervisor = Track(new Supervisor(
            async (signal, _) =>
            {
                signal.ReportRunning();
                await fromHandler.Task;
                var stop = supervisor.StopAsync();
                fromWork.SetResult(stop);
                await stop;
            },
            new SupervisorOptions(),
            _time));
        supervisor.StateChanged += state =>
        {
            if (state.Condition != WorkCondition.Running) return;
            var stop = supervisor.StopAsync();
            fromHandler.SetResult(stop);
            BlockOn(stop);
        };
        supervisor.Start();

        var stops = new[] { await Soon(fromHandler.Task), await Soon(fromWork.Task) };
        _time.Advance(StopTimeout - Tick);
        Assert.All(stops, stop => Assert.False(stop.IsCompleted));

        _time.Advance(Tick);
        await Soon(Task.WhenAll(stops));
    }

    [Fact]
    public async Task StopAndStart_FromInsideTheWork_StartsAfterTheWorkHasEnded()
    {
        Supervisor supervisor = null!;
        var runs = 0;
        var active = 0;
        var most = 0;
        var secondRun = NewSignal();
        supervisor = Track(new Supervisor(
            async (signal, token) =>
            {
                most = Math.Max(most, Interlocked.Increment(ref active));
                try
                {
                    if (Interlocked.Increment(ref runs) == 1)
                    {
                        _ = supervisor.StopAsync();
                        supervisor.Start();
                        _ = supervisor.StopAsync();
                        supervisor.Start();
                        return;
                    }

                    secondRun.SetResult();
                    await Task.Delay(Timeout.Infinite, token);
                }
                finally
                {
                    Interlocked.Decrement(ref active);
                }
            },
            new SupervisorOptions(),
            _time));

        supervisor.Start();
        await Soon(secondRun.Task);
        await Soon(supervisor.StopAsync());

        Assert.Equal(2, runs);
        Assert.Equal(1, most);
    }

    [Fact]
    public async Task Stop_WhenTheWorkBlocksAfterAwaitingIt_StillResumesTheCaller()
    {
        Supervisor supervisor = null!;
        var waiting = NewSignal();
        var blocked = NewSignal();
        supervisor = Track(new Supervisor(
            async (_, _) =>
            {
                var blocker = BlockAfterAsync(supervisor.StopAsync(), blocked);
                waiting.SetResult();
                await blocker;
            },
            new SupervisorOptions(),
            _time));
        var (other, otherWork, _) = Create();
        other.Start();
        await otherWork.NextAsync();
        supervisor.Start();
        await Soon(waiting.Task);

        // 程式結束時同時停掉好幾個，是在工作後面才開始等的
        var exit = Task.WhenAll(supervisor.DisposeAsync().AsTask(), other.DisposeAsync().AsTask());
        _ = Task.Run(() => _time.Advance(StopTimeout), TestToken);

        await Soon(blocked.Task);
        await Soon(exit);
    }

    [Fact]
    public async Task Stop_WhenOneCallerBlocksAfterwards_StillResumesTheOthers()
    {
        var (supervisor, work, _) = Create(ignoresCancellation: true);
        supervisor.Start();
        var attempt = await work.NextAsync();
        var blocked = NewSignal();

        _ = BlockAfterAsync(Task.WhenAll(supervisor.StopAsync(), Task.CompletedTask), blocked);
        var other = AwaitAsync(supervisor.StopAsync());
        attempt.Return();

        await Soon(blocked.Task);
        await Soon(other);

        static async Task AwaitAsync(Task task) => await task;
    }

    [Fact]
    public async Task Start_WhenTheOldWorkBlocksAfterItsOwnStop_StillStartsTheNewWork()
    {
        Supervisor supervisor = null!;
        var runs = 0;
        var waiting = NewSignal();
        var blocked = NewSignal();
        var secondRun = NewSignal();
        supervisor = Track(new Supervisor(
            async (_, token) =>
            {
                if (Interlocked.Increment(ref runs) == 1)
                {
                    var blocker = BlockAfterAsync(Task.WhenAll(supervisor.StopAsync(), Task.CompletedTask), blocked);
                    waiting.SetResult();
                    await blocker;
                    return;
                }

                secondRun.SetResult();
                await Task.Delay(Timeout.Infinite, token);
            },
            new SupervisorOptions(),
            _time));
        supervisor.Start();
        await Soon(waiting.Task);

        supervisor.Start();
        _ = Task.Run(() => _time.Advance(StopTimeout), TestToken);

        await Soon(blocked.Task);
        await Soon(secondRun.Task);
    }

    [Fact]
    public async Task Stop_WhenTheTimerCannotBeDisposed_EndsForEveryone_AndTheNextStartWorks()
    {
        var error = new MarkedException("broken timer");
        var (supervisor, work, states) = Create(ignoresCancellation: true);
        supervisor.Start();
        var attempt = await work.NextAsync();
        var stops = new[] { supervisor.StopAsync(), supervisor.StopAsync() };
        await states.NextAsync(WorkCondition.Starting);
        await states.NextAsync(WorkCondition.Stopped);

        _time.NextDisposeError = error;
        attempt.Return();

        foreach (var stop in stops)
        {
            var thrown = await Assert.ThrowsAsync<AggregateException>(() => Soon(stop));
            Assert.Same(error, Assert.Single(thrown.Flatten().InnerExceptions));
        }

        supervisor.Start();
        await work.NextAsync();
        await states.NextAsync(WorkCondition.Starting);
    }

    [Fact]
    public async Task Stop_BlockedOnInAHandler_EndsAfterTheTimeout()
    {
        var stopping = NewSignal<Task>();
        var (supervisor, work, before) = Create();
        supervisor.StateChanged += state =>
        {
            if (state.Condition != WorkCondition.Running) return;
            var stop = supervisor.StopAsync();
            stopping.TrySetResult(stop);
            BlockOn(stop);
        };
        var after = new StateLog(supervisor);
        supervisor.Start();
        (await work.NextAsync()).Signal.ReportRunning();

        var stop = await Soon(stopping.Task);
        _time.Advance(StopTimeout - Tick);
        Assert.False(stop.IsCompleted);
        _time.Advance(Tick);
        await Soon(stop);

        // 停止完成後不再通知任何人，連 Stopped 也是
        supervisor.Start();
        await before.NextAsync(WorkCondition.Starting);
        await before.NextAsync(WorkCondition.Running);
        await before.NextAsync(WorkCondition.Starting);
        await after.NextAsync(WorkCondition.Starting);
        await after.NextAsync(WorkCondition.Starting);
    }

    [Fact]
    public async Task Stop_FromAHandlerThatTheWorkTriggered_StillWaitsForTheWork()
    {
        var stopping = NewSignal<Task>();
        var finish = NewSignal();
        var supervisor = Track(new Supervisor(
            async (signal, _) =>
            {
                signal.ReportRunning();
                await finish.Task;
            },
            new SupervisorOptions(),
            _time));
        supervisor.StateChanged += state =>
        {
            if (state.Condition == WorkCondition.Running) stopping.SetResult(supervisor.StopAsync());
        };
        var states = new StateLog(supervisor);
        supervisor.Start();

        var stop = await Soon(stopping.Task);
        await states.NextAsync(WorkCondition.Starting);
        await states.NextAsync(WorkCondition.Running);
        await states.NextAsync(WorkCondition.Stopped);
        Assert.False(stop.IsCompleted);

        finish.SetResult();
        await Soon(stop);
    }

    [Theory]
    [InlineData(FailureKind.Retry)]
    [InlineData(FailureKind.GiveUp)]
    public async Task Stop_WhileClassifyIsStillDeciding_IgnoresTheAnswer(FailureKind answer)
    {
        var classifying = NewSignal();
        var (supervisor, work, states) = Create(new SupervisorOptions
        {
            Classify = _ =>
            {
                classifying.SetResult();
                BlockOn(_release.Task);
                return answer;
            },
        });
        supervisor.Start();
        (await work.NextAsync()).Fail(new IOException("offline"));
        await Soon(classifying.Task);

        var stop = supervisor.StopAsync();
        await states.NextAsync(WorkCondition.Starting);
        await states.NextAsync(WorkCondition.Stopped);
        Assert.False(stop.IsCompleted);
        _release.SetResult();
        await Soon(stop);

        Assert.Equal(new WorkState(WorkCondition.Stopped), supervisor.State);
        states.ExpectNothingMore();
    }

    [Fact]
    public async Task WorkThatBlocksBeforeItsFirstAwait_DoesNotBlockStart()
    {
        var releaseFirst = NewSignal();
        var releases = new Queue<Task>([releaseFirst.Task, _release.Task]);
        var started = new SemaphoreSlim(0);
        var supervisor = Track(new Supervisor(
            (_, _) =>
            {
                started.Release();
                BlockOn(releases.Dequeue());
                throw new IOException("offline");
            },
            RetryEverything,
            _time));
        var states = new StateLog(supervisor);

        supervisor.Start();
        Assert.Equal(WorkCondition.Starting, supervisor.State.Condition);
        Assert.True(await started.WaitAsync(Patience, TestToken));
        releaseFirst.SetResult();
        await states.NextAsync(WorkCondition.Starting);
        await states.NextAsync(WorkCondition.Waiting);

        // 重試也一樣，不能卡住轉動時間的那個執行緒
        _time.Advance(FirstDelay);
        await states.NextAsync(WorkCondition.Starting);
        Assert.True(await started.WaitAsync(Patience, TestToken));
    }

    [Fact]
    public async Task LateResultAfterStop_DoesNotChangeTheState()
    {
        var classified = 0;
        var (supervisor, work, states) = Create(
            new SupervisorOptions
            {
                Classify = _ =>
                {
                    Interlocked.Increment(ref classified);
                    return FailureKind.GiveUp;
                },
            },
            ignoresCancellation: true);
        supervisor.Start();
        var abandoned = await work.NextAsync();
        await states.NextAsync(WorkCondition.Starting);
        var stop = supervisor.StopAsync();
        await states.NextAsync(WorkCondition.Stopped);
        _time.Advance(StopTimeout);
        await Soon(stop);

        abandoned.Signal.ReportRunning();
        Assert.Equal(WorkCondition.Stopped, supervisor.State.Condition);
        await Soon(abandoned.FailAsync(new IOException("too late")));

        Assert.Equal(0, classified);
        Assert.Equal(WorkCondition.Stopped, supervisor.State.Condition);

        // 通知是依序的，再跑一輪就看得出中間有沒有多出別的
        supervisor.Start();
        var next = await work.NextAsync();
        var stopNext = supervisor.StopAsync();
        next.Return();
        await Soon(stopNext);
        states.ExpectExactly(WorkCondition.Starting, WorkCondition.Stopped);
    }

    [Fact]
    public async Task Start_WhileAnAbandonedAttemptStillRuns_IgnoresTheOldOne()
    {
        var (supervisor, work, states) = Create(RetryEverything, ignoresCancellation: true);
        supervisor.Start();
        var abandoned = await work.NextAsync();
        await states.NextAsync(WorkCondition.Starting);
        var stop = supervisor.StopAsync();
        await states.NextAsync(WorkCondition.Stopped);
        _time.Advance(StopTimeout);
        await Soon(stop);

        supervisor.Start();
        var current = await work.NextAsync();
        await states.NextAsync(WorkCondition.Starting);
        abandoned.Signal.ReportRunning();
        Assert.Equal(WorkCondition.Starting, supervisor.State.Condition);
        await Soon(abandoned.FailAsync(new IOException("too late")));

        current.Signal.ReportRunning();
        await states.NextAsync(WorkCondition.Running);
        Assert.False(current.Token.IsCancellationRequested);
        current.Fail(new IOException("offline"));
        await states.NextAsync(WorkCondition.Waiting);
        states.ExpectNothingMore();
    }

    [Fact]
    public async Task ReportRunning_FromAnAttemptThatAlreadyFailed_IsIgnored()
    {
        var (supervisor, work, states) = Create(RetryEverything);
        supervisor.Start();
        await states.NextAsync(WorkCondition.Starting);
        var failed = await work.NextAsync();
        failed.Fail(new IOException("offline"));
        await states.NextAsync(WorkCondition.Waiting);

        failed.Signal.ReportRunning();
        Assert.Equal(WorkCondition.Waiting, supervisor.State.Condition);

        await PassAsync(supervisor, states, seconds: 5);
        await work.NextAsync();
        failed.Signal.ReportRunning();
        Assert.Equal(WorkCondition.Starting, supervisor.State.Condition);
        states.ExpectNothingMore();
    }

    [Fact]
    public async Task Start_WhileStopping_WaitsForTheOldAttempt()
    {
        var (supervisor, work, states) = Create(ignoresCancellation: true);
        supervisor.Start();
        var first = await work.NextAsync();
        var stop = supervisor.StopAsync();

        supervisor.Start();
        Assert.Equal(WorkCondition.Starting, supervisor.State.Condition);
        await states.NextAsync(WorkCondition.Starting);
        await states.NextAsync(WorkCondition.Stopped);
        await states.NextAsync(WorkCondition.Starting);
        Assert.False(stop.IsCompleted);
        Assert.Equal(1, work.Runs);
        first.Return();
        await Soon(stop);

        var second = await work.NextAsync();
        Assert.False(second.Token.IsCancellationRequested);
        Assert.Equal(2, work.Runs);
        Assert.Equal(1, work.MostAtOnce);
        states.ExpectNothingMore();
    }

    [Fact]
    public async Task Stop_OfAStartThatIsStillQueued_WaitsForTheOldAttemptAndNeverStarts()
    {
        var (supervisor, work, states) = Create(ignoresCancellation: true);
        supervisor.Start();
        var first = await work.NextAsync();
        var stops = new List<Task> { supervisor.StopAsync() };
        await states.NextAsync(WorkCondition.Starting);
        await states.NextAsync(WorkCondition.Stopped);

        // 排好幾次：前面幾次如果沒有等工作，到最後檢查時早就完成了
        for (var i = 0; i < 5; i++)
        {
            supervisor.Start();
            stops.Add(supervisor.StopAsync());
            await states.NextAsync(WorkCondition.Starting);
            await states.NextAsync(WorkCondition.Stopped);
        }

        Assert.All(stops, stop => Assert.False(stop.IsCompleted));
        first.Return();
        await Soon(Task.WhenAll(stops));

        Assert.Equal(WorkCondition.Stopped, supervisor.State.Condition);
        Assert.Equal(1, work.Runs);
    }

    [Fact]
    public async Task Stop_BeforeTheWorkIsCalled_NeverCallsIt()
    {
        var arrivals = 0;
        var arrived = NewSignal();
        // ExecutionContext 換到 thread pool 執行緒上的那一刻會呼叫這裡，那時背景動作的程式一行都還沒執行。
        // 第一次是 Start 開的背景迴圈，第二次是要呼叫工作的那一個，停在第二次
        var context = new AsyncLocal<string?>(change =>
        {
            if (!change.ThreadContextChanged || change.CurrentValue is null) return;
            if (Interlocked.Increment(ref arrivals) != 2) return;
            arrived.SetResult();
            BlockOn(_release.Task);
        });
        var (supervisor, work, _) = Create();
        await Task.Run(() =>
        {
            context.Value = "from Start";
            supervisor.Start();
        }, TestToken);
        await Soon(arrived.Task);

        var stop = supervisor.StopAsync();
        _release.SetResult();
        await Soon(stop);

        Assert.Equal(0, work.Runs);
    }

    [Fact]
    public async Task Timers_AreGoneAfterRetryNow()
    {
        var (supervisor, work, states) = Create(RetryEverything);
        supervisor.Start();
        (await work.NextAsync()).Fail(new IOException("offline"));
        await states.NextAsync(WorkCondition.Starting);
        await states.NextAsync(WorkCondition.Waiting);
        Assert.Equal(1, _time.LiveTimers);

        supervisor.RetryNow();

        await work.NextAsync();
        await _time.WhenLiveAsync(0);
    }

    [Fact]
    public async Task Timers_AreGoneAfterAStopDuringWaiting()
    {
        var (supervisor, work, states) = Create(RetryEverything);
        supervisor.Start();
        (await work.NextAsync()).Fail(new IOException("offline"));
        await states.NextAsync(WorkCondition.Starting);
        await states.NextAsync(WorkCondition.Waiting);
        Assert.Equal(1, _time.LiveTimers);

        await Soon(supervisor.StopAsync());

        await _time.WhenLiveAsync(0);
    }

    [Fact]
    public async Task Timers_AreGoneAfterAStopThatEndedBeforeItsTimeout()
    {
        var (supervisor, work, _) = Create(ignoresCancellation: true);
        supervisor.Start();
        var attempt = await work.NextAsync();
        var stop = supervisor.StopAsync();
        Assert.Equal(1, _time.LiveTimers);

        attempt.Return();
        await Soon(stop);
        await _time.WhenLiveAsync(0);

        // 已經停了還一直呼叫，也不能留下 timer
        for (var i = 0; i < 10; i++) await Soon(supervisor.StopAsync());
        await _time.WhenLiveAsync(0);
    }

    [Fact]
    public async Task Timers_DoNotPileUpOverManyRetries()
    {
        var (supervisor, work, states) = Create(RetryEverything with { RetryDelays = [FirstDelay] });
        supervisor.Start();
        await states.NextAsync(WorkCondition.Starting);

        for (var i = 0; i < 100; i++)
        {
            (await work.NextAsync()).Fail(new IOException("offline"));
            await states.NextAsync(WorkCondition.Waiting);
            if (i % 2 == 0) supervisor.RetryNow();
            else _time.Advance(FirstDelay);
            await states.NextAsync(WorkCondition.Starting);
        }

        await work.NextAsync();
        await _time.WhenLiveAsync(0);
    }

    [Fact]
    public async Task FailedAttempt_HasItsTokenCancelled()
    {
        var (supervisor, work, states) = Create(RetryEverything);
        supervisor.Start();
        await states.NextAsync(WorkCondition.Starting);
        var attempt = await work.NextAsync();
        Assert.False(attempt.Token.IsCancellationRequested);

        attempt.Fail(new IOException("offline"));
        await states.NextAsync(WorkCondition.Waiting);

        Assert.True(attempt.Token.IsCancellationRequested);
    }

    [Fact]
    public async Task StartAndStopFromManyThreads_NeverRunTwoAtOnce()
    {
        var active = 0;
        var most = 0;
        var runs = 0;
        var handlersAtOnce = 0;
        var handlersOverlapped = false;
        var seen = new List<WorkCondition>();
        var supervisor = Track(new Supervisor(
            async (signal, token) =>
            {
                InterlockedMax(ref most, Interlocked.Increment(ref active));
                var run = Interlocked.Increment(ref runs);
                try
                {
                    signal.ReportRunning();
                    if (run % 3 == 0) throw new IOException("offline");
                    await Task.Delay(Timeout.Infinite, token);
                }
                finally
                {
                    await Task.Yield();
                    Interlocked.Decrement(ref active);
                }
            },
            RetryEverything,
            _time));
        supervisor.StateChanged += state =>
        {
            if (Interlocked.Increment(ref handlersAtOnce) != 1) handlersOverlapped = true;
            seen.Add(state.Condition);
            Interlocked.Decrement(ref handlersAtOnce);
        };

        await Soon(Task.WhenAll(Enumerable.Range(0, 8).Select(seed => Task.Run(async () =>
        {
            var random = new Random(seed);
            // 次數夠多才停，不然機器忙的時候可能一次都還沒執行到
            while (Volatile.Read(ref runs) < 300)
            {
                switch (random.Next(5))
                {
                    case 0:
                        await supervisor.StopAsync();
                        break;
                    case 1:
                        _ = supervisor.StopAsync();
                        break;
                    case 2:
                        supervisor.RetryNow();
                        break;
                    default:
                        supervisor.Start();
                        break;
                }

                await Task.Yield();
            }
        }))));
        await Soon(supervisor.StopAsync());

        Assert.Equal(1, most);
        Assert.Equal(0, active);
        Assert.False(handlersOverlapped);
        Assert.Equal(WorkCondition.Stopped, supervisor.State.Condition);
        AssertPossibleOrder(seen);
    }

    [Fact]
    public async Task Handlers_DoNotInheritTheContextOfTheCaller()
    {
        var context = new AsyncLocal<string?> { Value = "from the caller" };
        var seen = NewSignal<string?>();
        var (supervisor, _, _) = Create();
        supervisor.StateChanged += _ => seen.TrySetResult(context.Value);

        supervisor.Start();

        Assert.Null(await Soon(seen.Task));
    }

    [Fact]
    public async Task StateChanged_IsRaisedOutsideLocks()
    {
        var entered = NewSignal();
        var (supervisor, work, states) = Create(RetryEverything);
        supervisor.StateChanged += state =>
        {
            if (state.Condition != WorkCondition.Starting) return;
            entered.SetResult();
            BlockOn(_release.Task);
        };
        supervisor.Start();
        await Soon(entered.Task);

        // handler 還卡著，其他執行緒照樣能用，工作也照樣往下走
        var attempt = await work.NextAsync();
        await Soon(Task.Run(() =>
        {
            supervisor.Start();
            supervisor.RetryNow();
            attempt.Signal.ReportRunning();
        }, TestToken));
        Assert.Equal(WorkCondition.Running, supervisor.State.Condition);

        _release.SetResult();
        await states.NextAsync(WorkCondition.Starting);
        await states.NextAsync(WorkCondition.Running);
    }

    [Theory]
    [InlineData(WorkCondition.Starting)]
    [InlineData(WorkCondition.Running)]
    public async Task Stop_WithAStuckHandlerAndStuckWork_TakesOneTimeout_AndNotifiesNoOneAfterwards(WorkCondition stuckIn)
    {
        var entered = NewSignal();
        var (supervisor, work, before) = Create(ignoresCancellation: true);
        supervisor.StateChanged += state =>
        {
            if (state.Condition != stuckIn) return;
            entered.TrySetResult();
            BlockOn(_release.Task);
        };
        // 排在卡住的 handler 後面，卡住的那一個狀態還沒輪到這一個
        var after = new StateLog(supervisor);
        supervisor.Start();
        (await work.NextAsync()).Signal.ReportRunning();
        await Soon(entered.Task);

        var stop = supervisor.StopAsync();
        _time.Advance(StopTimeout - Tick);
        Assert.False(stop.IsCompleted);
        _time.Advance(Tick);
        await Soon(stop);
        _release.SetResult();

        // 通知是依序的，所以下一輪的 Starting 前面如果多出別的，就是停止完成後還在通知
        supervisor.Start();
        await before.NextAsync(WorkCondition.Starting);
        if (stuckIn == WorkCondition.Running)
        {
            await before.NextAsync(WorkCondition.Running);
            await after.NextAsync(WorkCondition.Starting);
        }

        await before.NextAsync(WorkCondition.Starting);
        await after.NextAsync(WorkCondition.Starting);
        before.ExpectNothingMore();
        after.ExpectNothingMore();
    }

    [Fact]
    public async Task TwoStopsThatCompleteInReverse_StillNotifyNoOneAfterwards()
    {
        var entered = NewSignal();
        var (supervisor, work, states) = Create(ignoresCancellation: true);
        supervisor.StateChanged += _ =>
        {
            entered.TrySetResult();
            BlockOn(_release.Task);
        };
        supervisor.Start();
        await Soon(entered.Task);
        await work.NextAsync();

        // 先開始計時的那一次，被另一個執行緒的 StopAsync 和 Start 搶先，所以它的時限比較早到
        var first = Task.CompletedTask;
        _time.AfterNextTimer = () =>
        {
            _time.Advance(Tick);
            first = supervisor.StopAsync();
            supervisor.Start();
        };
        var second = supervisor.StopAsync();

        _time.Advance(StopTimeout - Tick);
        await Soon(second);
        Assert.False(first.IsCompleted);
        _time.Advance(Tick);
        await Soon(first);
        _release.SetResult();

        // 舊的通知是 Starting、Stopped，所以要看到新的 Running 才知道前面那個 Starting 是新的
        supervisor.Start();
        (await work.NextAsync()).Signal.ReportRunning();
        await states.NextAsync(WorkCondition.Starting);
        await states.NextAsync(WorkCondition.Starting);
        await states.NextAsync(WorkCondition.Running);
    }

    [Fact]
    public async Task HandlerThatThrows_GoesToHandlerFailed_AndNothingElseIsAffected()
    {
        var failures = Channel.CreateUnbounded<Exception>();
        var error = new InvalidOperationException("broken handler");
        var work = new FakeWork(ignoresCancellation: false);
        _works.Add(work);
        var supervisor = Track(new Supervisor(
            work.RunAsync,
            RetryEverything with { HandlerFailed = ex => failures.Writer.TryWrite(ex) },
            _time));
        supervisor.StateChanged += _ => throw error;
        // 排在壞掉的 handler 後面，一樣要收到通知
        var states = new StateLog(supervisor);

        supervisor.Start();
        await states.NextAsync(WorkCondition.Starting);
        await FailAndWaitAsync(work, states, seconds: 5);

        for (var i = 0; i < 3; i++)
            Assert.Same(error, await Soon(failures.Reader.ReadAsync(TestToken).AsTask()));
    }

    [Fact]
    public async Task HandlerThatThrows_WithoutHandlerFailed_IsRethrownOnTheThreadPool()
    {
        var error = new MarkedException("broken handler");
        var (supervisor, work, states) = Create(RetryEverything);
        supervisor.StateChanged += state =>
        {
            if (state.Condition == WorkCondition.Starting) throw error;
        };

        var unhandled = UnhandledExceptions.Expect(error);
        supervisor.Start();

        await Soon(unhandled);
        await states.NextAsync(WorkCondition.Starting);
        (await work.NextAsync()).Signal.ReportRunning();
        await states.NextAsync(WorkCondition.Running);
    }

    [Fact]
    public async Task HandlerFailedThatThrows_LosesNeitherException()
    {
        var error = new InvalidOperationException("broken handler");
        var second = new MarkedException("broken HandlerFailed");
        var (supervisor, work, states) = Create(new SupervisorOptions { HandlerFailed = _ => throw second });
        supervisor.StateChanged += state =>
        {
            if (state.Condition == WorkCondition.Starting) throw error;
        };

        var unhandled = UnhandledExceptions.Expect(second);
        supervisor.Start();

        var both = Assert.IsType<AggregateException>(await Soon(unhandled));
        Assert.Equal([error, second], both.InnerExceptions);
        await states.NextAsync(WorkCondition.Starting);
        (await work.NextAsync()).Signal.ReportRunning();
        await states.NextAsync(WorkCondition.Running);
    }

    [Fact]
    public async Task ExceptionsOfAnAbandonedAttempt_AreObserved()
    {
        var unobserved = new ConcurrentQueue<Exception>();
        void Collect(object? sender, UnobservedTaskExceptionEventArgs e)
        {
            foreach (var inner in e.Exception.Flatten().InnerExceptions.OfType<MarkedException>()) unobserved.Enqueue(inner);
        }

        TaskScheduler.UnobservedTaskException += Collect;
        try
        {
            // 例外比 callback 的通知晚一點才進到 task 裡，所以做很多次，前面幾次一定早就發生了
            for (var i = 0; i < 20; i++) await AbandonAnAttemptThatFailsLaterAsync();
            for (var i = 0; i < 3; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= Collect;
        }

        Assert.Empty(unobserved);
    }

    // 獨立一個方法，GC 才收得掉裡面的 task
    [MethodImpl(MethodImplOptions.NoInlining)]
    private async Task AbandonAnAttemptThatFailsLaterAsync()
    {
        var work = new FakeWork(ignoresCancellation: true);
        var supervisor = new Supervisor(work.RunAsync, new SupervisorOptions(), _time);
        supervisor.Start();
        var attempt = await work.NextAsync();
        var callbackRan = NewSignal();
        attempt.Token.Register(() =>
        {
            callbackRan.SetResult();
            throw new MarkedException("cancellation callback");
        });
        var stop = supervisor.StopAsync();
        _time.Advance(StopTimeout);
        await Soon(stop);
        await Soon(callbackRan.Task);

        await Soon(attempt.FailAsync(new MarkedException("too late")));
    }

    [Fact]
    public async Task Dispose_StopsTheWork_AndStartThrowsAfterwards()
    {
        var (supervisor, work, states) = Create();
        supervisor.Start();
        var attempt = await work.NextAsync();

        await Soon(supervisor.DisposeAsync().AsTask());
        await Soon(supervisor.DisposeAsync().AsTask());

        Assert.True(attempt.Token.IsCancellationRequested);
        Assert.Equal(WorkCondition.Stopped, supervisor.State.Condition);
        Assert.Throws<ObjectDisposedException>(supervisor.Start);
        supervisor.RetryNow();
        await Soon(supervisor.StopAsync());
        states.ExpectExactly(WorkCondition.Starting, WorkCondition.Stopped);
        Assert.Equal(1, work.Runs);
    }

    [Fact]
    public async Task Start_WhileAlreadyStarted_DoesNothing()
    {
        var (supervisor, work, states) = Create(RetryEverything);
        supervisor.Start();
        supervisor.Start();
        await states.NextAsync(WorkCondition.Starting);
        var attempt = await work.NextAsync();
        attempt.Signal.ReportRunning();
        supervisor.Start();
        await states.NextAsync(WorkCondition.Running);
        attempt.Fail(new IOException("offline"));
        await states.NextAsync(WorkCondition.Waiting);

        supervisor.Start();

        Assert.Equal(WorkCondition.Waiting, supervisor.State.Condition);
        await Soon(supervisor.StopAsync());
        Assert.Equal(1, work.Runs);
    }

    [Fact]
    public async Task ZeroDelaysAndZeroStopTimeout_Work()
    {
        var (supervisor, work, states) = Create(
            RetryEverything with { RetryDelays = [TimeSpan.Zero], StopTimeout = TimeSpan.Zero },
            ignoresCancellation: true);
        supervisor.Start();
        await states.NextAsync(WorkCondition.Starting);

        for (var i = 0; i < 3; i++)
        {
            (await work.NextAsync()).Fail(new IOException("offline"));
            await states.NextAsync(WorkCondition.Waiting);
            await states.NextAsync(WorkCondition.Starting);
        }

        await work.NextAsync();
        await Soon(supervisor.StopAsync());
        Assert.Equal(WorkCondition.Stopped, supervisor.State.Condition);

        // 時限是 0，停止當場就完成了，所以連 Stopped 都來不及通知
        supervisor.Start();
        await states.NextAsync(WorkCondition.Starting);
    }

    [Fact]
    public async Task ChangingTheDelayListLater_HasNoEffect()
    {
        var delays = new List<TimeSpan> { FirstDelay };
        var (supervisor, work, states) = Create(RetryEverything with { RetryDelays = delays });
        delays.Clear();

        supervisor.Start();
        await states.NextAsync(WorkCondition.Starting);
        await FailAndWaitAsync(work, states, seconds: 5);
    }

    [Fact]
    public void InvalidOptions_Throw()
    {
        var tooLong = TimeSpan.FromMilliseconds(uint.MaxValue);
        var valid = new SupervisorOptions();

        foreach (var invalid in new[]
        {
            valid with { RetryDelays = [] },
            valid with { RetryDelays = null! },
            valid with { RetryDelays = [FirstDelay, -Tick] },
            valid with { RetryDelays = [tooLong] },
            valid with { Classify = null! },
            valid with { MaxCrashes = 0 },
            valid with { HealthyAfter = -Tick },
            valid with { StopTimeout = -Tick },
            valid with { StopTimeout = tooLong },
        })
        {
            Assert.ThrowsAny<ArgumentException>(() => new Supervisor(NeverRuns, invalid, _time));
        }

        _ = new Supervisor(NeverRuns, valid with { MaxCrashes = 1, HealthyAfter = TimeSpan.MaxValue }, _time);
    }

    [Fact]
    public void NullArguments_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => new Supervisor(null!, new SupervisorOptions(), _time));
        Assert.Throws<ArgumentNullException>(() => new Supervisor(NeverRuns, null!, _time));
        Assert.Throws<ArgumentNullException>(() => new Supervisor(NeverRuns, new SupervisorOptions(), null!));
    }

    [Fact]
    public void Options_HaveTheDocumentedDefaults()
    {
        var options = new SupervisorOptions();

        Assert.Equal(FailureKind.Crash, options.Classify(new IOException("offline")));
        Assert.Equal([5, 15, 30, 60, 120, 300], options.RetryDelays.Select(d => d.TotalSeconds));
        Assert.Equal(5, options.MaxCrashes);
        Assert.Equal(TimeSpan.FromMinutes(10), options.HealthyAfter);
        Assert.Equal(TimeSpan.FromSeconds(10), options.StopTimeout);
        Assert.Null(options.HandlerFailed);
    }

    private static Task NeverRuns(IWorkSignal signal, CancellationToken token) => throw new InvalidOperationException("不該執行");

    private (Supervisor Supervisor, FakeWork Work, StateLog States) Create(SupervisorOptions? options = null, bool ignoresCancellation = false)
    {
        var work = new FakeWork(ignoresCancellation);
        _works.Add(work);
        var supervisor = Track(new Supervisor(work.RunAsync, options ?? new SupervisorOptions(), _time));
        return (supervisor, work, new StateLog(supervisor));
    }

    private Supervisor Track(Supervisor supervisor)
    {
        _supervisors.Add(supervisor);
        return supervisor;
    }

    private async Task FailAndWaitAsync(FakeWork work, StateLog states, int seconds, Exception? error = null)
    {
        (await work.NextAsync()).Fail(error ?? new IOException("offline"));
        await states.NextAsync(WorkCondition.Waiting);
        await PassAsync(states.Supervisor, states, seconds);
    }

    // 等待時間剛好是 seconds 秒：差一點點還在等，時間到才開始
    private async Task PassAsync(Supervisor supervisor, StateLog states, int seconds)
    {
        await _time.WhenLiveAsync(1);
        _time.Advance(TimeSpan.FromSeconds(seconds) - Tick);
        // 時間到的 timer 會在 Advance 裡面當場釋放，所以還在就是還沒到
        Assert.Equal(1, _time.LiveTimers);
        Assert.Equal(WorkCondition.Waiting, supervisor.State.Condition);
        _time.Advance(Tick);
        await states.NextAsync(WorkCondition.Starting);
    }

    private async Task RunThenFailAsync(FakeWork work, StateLog states, TimeSpan runFor, Exception? error = null)
    {
        var attempt = await work.NextAsync();
        attempt.Signal.ReportRunning();
        await states.NextAsync(WorkCondition.Running);
        _time.Advance(runFor);
        attempt.Fail(error ?? new InvalidOperationException("bug"));
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static TaskCompletionSource<T> NewSignal<T>() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static Task Soon(Task task) => task.WaitAsync(Patience, TestToken);

    private static Task<T> Soon<T>(Task<T> task) => task.WaitAsync(Patience, TestToken);

    // 卡住目前的執行緒。等到逾時代表被卡住的是不該卡住的執行緒，DisposeAsync 會讓測試失敗
    private void BlockOn(Task task)
    {
        if (!task.Wait(Patience, TestToken)) _blockedTooLong = true;
    }

    private async Task BlockAfterAsync(Task task, TaskCompletionSource blocked)
    {
        await task;
        blocked.SetResult();
        BlockOn(_release.Task);
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int seen;
        while (value > (seen = Volatile.Read(ref target)) && Interlocked.CompareExchange(ref target, value, seen) != seen)
        {
        }
    }

    private static void AssertPossibleOrder(List<WorkCondition> states)
    {
        var previous = WorkCondition.Stopped;
        foreach (var state in states)
        {
            var possible = (previous, state) switch
            {
                (_, WorkCondition.Stopped) => previous != WorkCondition.Stopped,
                (WorkCondition.Stopped or WorkCondition.Waiting, WorkCondition.Starting) => true,
                (WorkCondition.Starting, WorkCondition.Running) => true,
                (WorkCondition.Starting or WorkCondition.Running, WorkCondition.Waiting) => true,
                _ => false,
            };
            Assert.True(possible, $"{previous} 後面不應該是 {state}");
            previous = state;
        }

        Assert.Equal(WorkCondition.Stopped, previous);
    }

    private sealed class MarkedException(string message) : Exception(message);

    private sealed class UnreadableException : Exception
    {
        public override string ToString() => throw new NotSupportedException("broken exception");
    }

    // 每次執行都交給測試決定什麼時候結束、怎麼結束
    private sealed class FakeWork(bool ignoresCancellation)
    {
        private readonly Channel<FakeAttempt> _started = Channel.CreateUnbounded<FakeAttempt>();
        private readonly ConcurrentQueue<FakeAttempt> _all = new();
        private volatile bool _released;
        private int _runs;
        private int _active;
        private int _mostAtOnce;

        public int Runs => Volatile.Read(ref _runs);

        public int MostAtOnce => Volatile.Read(ref _mostAtOnce);

        public Task RunAsync(IWorkSignal signal, CancellationToken token)
        {
            Interlocked.Increment(ref _runs);
            InterlockedMax(ref _mostAtOnce, Interlocked.Increment(ref _active));
            var attempt = new FakeAttempt(signal, token, () => Interlocked.Decrement(ref _active));
            _all.Enqueue(attempt);
            if (!ignoresCancellation) token.Register(attempt.Cancel);
            if (_released) attempt.Return();
            _started.Writer.TryWrite(attempt);
            return attempt.Task;
        }

        public Task<FakeAttempt> NextAsync() => Soon(_started.Reader.ReadAsync(TestToken).AsTask());

        public void ReleaseAll()
        {
            _released = true;
            foreach (var attempt in _all) attempt.Return();
        }
    }

    private sealed class FakeAttempt(IWorkSignal signal, CancellationToken token, Action ended)
    {
        // 沒有 RunContinuationsAsynchronously：FailAsync 完成時，Supervisor 就已經處理完這個結果
        private readonly TaskCompletionSource _result = new();
        private int _ended;

        public IWorkSignal Signal => signal;

        public CancellationToken Token => token;

        public Task Task => _result.Task;

        public void Fail(Exception error) => _ = FailAsync(error);

        public Task FailAsync(Exception error) => EndAsync(() => _result.SetException(error));

        public void Return() => _ = EndAsync(_result.SetResult);

        public void Cancel() => _ = EndAsync(() => _result.SetCanceled(token));

        // 在 thread pool 上結束，Classify 之類的程式才不會跑在測試的執行緒上
        private Task EndAsync(Action finish)
        {
            if (Interlocked.Exchange(ref _ended, 1) != 0) return Task.CompletedTask;
            ended();
            return Task.Run(finish);
        }
    }

    // 數得出有幾個 timer 還沒釋放
    private sealed class CountingTimeProvider : FakeTimeProvider
    {
        private readonly object _gate = new();
        private readonly List<(int Count, TaskCompletionSource Reached)> _waiting = [];
        private int _live;

        // 在下一個 timer 建立之後執行一次，用來排出特定的先後順序
        public Action? AfterNextTimer { get; set; }

        // 下一個釋放的 timer 丟這個例外
        public Exception? NextDisposeError { get; set; }

        public int LiveTimers
        {
            get
            {
                lock (_gate) return _live;
            }
        }

        // timer 在別的執行緒上釋放，所以要等，不能直接檢查數量
        public Task WhenLiveAsync(int count)
        {
            lock (_gate)
            {
                if (_live == count) return Task.CompletedTask;

                var reached = NewSignal();
                _waiting.Add((count, reached));
                return Soon(reached.Task);
            }
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Add(1);
            var timer = new CountedTimer(base.CreateTimer(callback, state, dueTime, period), () =>
            {
                Add(-1);
                if (NextDisposeError is not { } error) return;
                NextDisposeError = null;
                throw error;
            });
            var then = AfterNextTimer;
            AfterNextTimer = null;
            then?.Invoke();
            return timer;
        }

        private void Add(int change)
        {
            lock (_gate)
            {
                _live += change;
                _waiting.RemoveAll(w => w.Count == _live && w.Reached.TrySetResult());
            }
        }
    }

    private sealed class CountedTimer(ITimer timer, Action disposed) : ITimer
    {
        private int _disposed;

        public bool Change(TimeSpan dueTime, TimeSpan period) => timer.Change(dueTime, period);

        public void Dispose()
        {
            timer.Dispose();
            if (Interlocked.Exchange(ref _disposed, 1) == 0) disposed();
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }

    // 依序記下 StateChanged。收到通知時狀態和計時都已經就緒，所以測試不用輪詢
    private sealed class StateLog
    {
        private readonly Channel<WorkState> _states = Channel.CreateUnbounded<WorkState>();

        public StateLog(Supervisor supervisor)
        {
            Supervisor = supervisor;
            supervisor.StateChanged += state => _states.Writer.TryWrite(state);
        }

        public Supervisor Supervisor { get; }

        public async Task<WorkState> NextAsync(WorkCondition expected)
        {
            var state = await Soon(_states.Reader.ReadAsync(TestToken).AsTask());
            Assert.Equal(expected, state.Condition);
            return state;
        }

        public void ExpectExactly(params WorkCondition[] expected)
        {
            var seen = new List<WorkCondition>();
            while (_states.Reader.TryRead(out var state)) seen.Add(state.Condition);
            Assert.Equal(expected, seen);
        }

        public void ExpectNothingMore() => ExpectExactly();
    }

    // 每個程序只能設定一次處理方式，所以放在 static。只攔下測試自己丟的例外，其他的照樣讓程序結束
    private static class UnhandledExceptions
    {
        private static readonly ConcurrentDictionary<Exception, TaskCompletionSource<Exception>> Expected = new();

        static UnhandledExceptions() => ExceptionHandling.SetUnhandledExceptionHandler(ex =>
        {
            var marked = (ex as AggregateException)?.InnerExceptions.LastOrDefault() ?? ex;
            return Expected.TryGetValue(marked, out var seen) && seen.TrySetResult(ex);
        });

        public static Task<Exception> Expect(MarkedException error)
        {
            var seen = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
            Expected[error] = seen;
            return seen.Task;
        }
    }
}
