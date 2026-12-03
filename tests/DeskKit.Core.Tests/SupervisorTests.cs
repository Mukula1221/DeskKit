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

    private readonly FakeTimeProvider _time = new();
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
            (await work.NextAsync()).Fail(new IOException("offline"));
            await states.NextAsync(WorkCondition.Waiting);

            _time.Advance(TimeSpan.FromSeconds(seconds) - Tick);
            Assert.Equal(WorkCondition.Waiting, supervisor.State.Condition);

            _time.Advance(Tick);
            await states.NextAsync(WorkCondition.Starting);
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
        await states.NextAsync(WorkCondition.Stopped);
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
    public async Task Stop_FromInsideTheWork_DoesNotWaitForItself()
    {
        Supervisor supervisor = null!;
        var stoppedInside = NewSignal();
        var finish = NewSignal();
        supervisor = Track(new Supervisor(
            async (signal, _) =>
            {
                signal.ReportRunning();
                await supervisor.StopAsync();
                stoppedInside.SetResult();
                await finish.Task;
            },
            new SupervisorOptions(),
            _time));
        var states = new StateLog(supervisor);

        supervisor.Start();

        // 沒有人轉動時間，所以不是等到逾時才回來
        await Soon(stoppedInside.Task);
        Assert.Equal(WorkCondition.Stopped, supervisor.State.Condition);
        states.ExpectExactly(WorkCondition.Starting, WorkCondition.Running, WorkCondition.Stopped);

        // 從外面呼叫的還是會等工作真的結束
        var outside = supervisor.StopAsync();
        Assert.False(outside.IsCompleted);
        finish.SetResult();
        await Soon(outside);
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
            async (_, token) =>
            {
                most = Math.Max(most, Interlocked.Increment(ref active));
                try
                {
                    if (Interlocked.Increment(ref runs) == 1)
                    {
                        await supervisor.StopAsync();
                        supervisor.Start();
                        // 第二次的 Start 還在排隊，這時停掉也不能等自己
                        await supervisor.StopAsync();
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
    public async Task Stop_FromAStateChangedHandler_DoesNotDeadlock()
    {
        var (supervisor, work, states) = Create();
        supervisor.StateChanged += state =>
        {
            if (state.Condition == WorkCondition.Running) BlockOn(supervisor.StopAsync());
        };
        supervisor.Start();
        await states.NextAsync(WorkCondition.Starting);
        var attempt = await work.NextAsync();

        attempt.Signal.ReportRunning();

        // 沒有人轉動時間，所以不是等到逾時才回來
        await states.NextAsync(WorkCondition.Running);
        await states.NextAsync(WorkCondition.Stopped);
        Assert.True(attempt.Token.IsCancellationRequested);
        states.ExpectNothingMore();
    }

    [Fact]
    public async Task Stop_FromAHandlerThatTheWorkTriggered_StillWaitsForTheWork()
    {
        var stopping = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);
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
        supervisor.Start();

        // 通知是工作引發的，但 handler 不是工作的一部分
        var stop = await Soon(stopping.Task);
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
        Assert.False(stop.IsCompleted);
        _release.SetResult();
        await Soon(stop);

        Assert.Equal(new WorkState(WorkCondition.Stopped), supervisor.State);
        states.ExpectExactly(WorkCondition.Starting, WorkCondition.Stopped);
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
        Assert.False(stop.IsCompleted);
        first.Return();
        await Soon(stop);

        var second = await work.NextAsync();
        Assert.False(second.Token.IsCancellationRequested);
        Assert.Equal(2, work.Runs);
        Assert.Equal(1, work.MostAtOnce);
        await states.NextAsync(WorkCondition.Starting);
        await states.NextAsync(WorkCondition.Stopped);
        await states.NextAsync(WorkCondition.Starting);
        states.ExpectNothingMore();
    }

    [Fact]
    public async Task Stop_OfAStartThatIsStillQueued_WaitsForTheOldAttemptAndNeverStarts()
    {
        var (supervisor, work, _) = Create(ignoresCancellation: true);
        supervisor.Start();
        var first = await work.NextAsync();
        var stop = supervisor.StopAsync();
        supervisor.Start();

        var stopAgain = supervisor.StopAsync();
        Assert.False(stopAgain.IsCompleted);
        first.Return();
        await Soon(stop);
        await Soon(stopAgain);

        Assert.Equal(WorkCondition.Stopped, supervisor.State.Condition);
        Assert.Equal(1, work.Runs);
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

    [Fact]
    public async Task Stop_WithAStuckHandler_ReturnsWithinTheTimeout_AndSkipsTheOldStates()
    {
        var entered = NewSignal();
        var (supervisor, work, states) = Create();
        supervisor.StateChanged += _ =>
        {
            entered.TrySetResult();
            BlockOn(_release.Task);
        };
        supervisor.Start();
        await Soon(entered.Task);
        (await work.NextAsync()).Signal.ReportRunning();

        var stop = supervisor.StopAsync();
        _time.Advance(StopTimeout - Tick);
        Assert.False(stop.IsCompleted);
        _time.Advance(Tick);
        await Soon(stop);
        _release.SetResult();

        // Running 還沒通知就停掉了，停止完成後不能再冒出來
        await states.NextAsync(WorkCondition.Starting);
        await states.NextAsync(WorkCondition.Stopped);
        states.ExpectNothingMore();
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
            await AbandonAnAttemptThatFailsLaterAsync();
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
        await states.NextAsync(WorkCondition.Stopped);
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
        _time.Advance(TimeSpan.FromSeconds(seconds) - Tick);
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

    private static Task Soon(Task task) => task.WaitAsync(Patience, TestToken);

    private static Task<T> Soon<T>(Task<T> task) => task.WaitAsync(Patience, TestToken);

    // 卡住目前的執行緒。等到逾時代表被卡住的是不該卡住的執行緒，DisposeAsync 會讓測試失敗
    private void BlockOn(Task task)
    {
        if (!task.Wait(Patience, TestToken)) _blockedTooLong = true;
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
