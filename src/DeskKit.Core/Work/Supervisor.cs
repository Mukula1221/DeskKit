using System.Diagnostics;
using System.Runtime.ExceptionServices;

namespace DeskKit.Core.Work;

/// <summary>工作用來回報自己的狀況。每次執行都會拿到新的一個，可以從多個執行緒呼叫。</summary>
public interface IWorkSignal
{
    /// <summary>
    /// 工作開始正常運作時呼叫，例如連線成功之後。重複呼叫沒有作用。
    /// 這一次執行已經結束或被停掉之後才呼叫，也沒有作用。
    /// </summary>
    void ReportRunning();
}

/// <summary>
/// 讓一件長時間執行的工作一直活著：失敗了等一下再試，越等越久。再試也沒用就停下來。要求停止時，一定在時限內停下來。
/// </summary>
/// <remarks>
/// <para>
/// 所有成員都可以從多個執行緒呼叫。在工作裡面或 <see cref="StateChanged"/> 的 handler 裡面也可以，
/// 但是在那裡等 <see cref="StopAsync"/> 或 <see cref="DisposeAsync"/> 會等到時限，看 <see cref="StopAsync"/> 的說明。
/// </para>
/// <para>
/// 同一時間只會有一次執行算數。唯一的例外是工作不理會停止的要求：<see cref="SupervisorOptions.StopTimeout"/> 到了就放棄那一次執行，
/// 之後呼叫 <see cref="Start"/> 會開始新的執行，這時舊的可能還在背景跑。程式沒辦法強制結束它，只能不理會它回報的任何事。
/// 所以工作一定要理會收到的 <see cref="CancellationToken"/>。
/// </para>
/// </remarks>
public sealed class Supervisor : IAsyncDisposable
{
    // Task.Delay 能接受的上限
    private static readonly TimeSpan LongestWait = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    private readonly Func<IWorkSignal, CancellationToken, Task> _work;
    private readonly SupervisorOptions _options;
    private readonly TimeSpan[] _retryDelays;
    private readonly TimeProvider _time;

    // 鎖裡面不能執行外面的程式，也不能建立 timer：時間到的 timer 可能當場執行別人的 callback
    private readonly object _gate = new();
    private readonly Queue<Change> _changes = new();
    private WorkState _state = new(WorkCondition.Stopped);
    private Session? _session;
    private Task _lastStop = Task.CompletedTask;
    private long _lastChange;
    private bool _raising;
    private bool _disposed;

    // 編號到這裡為止的變更不再通知
    private long _silencedThrough;

    /// <summary>準備好照顧一件工作，但還不會開始，要呼叫 <see cref="Start"/>。</summary>
    /// <param name="work">
    /// 要一直執行的工作，每次都在 thread pool 上開始。正常情況下要執行到 <see cref="CancellationToken"/> 取消為止，
    /// 自己提早結束算當掉。每次執行有自己的 token，<see cref="StopAsync"/> 會取消它。
    /// 那一次執行結束後也會取消，讓它留下的其他 task 跟著停。
    /// </param>
    /// <param name="options">設定。</param>
    /// <param name="time">所有的等待和計時都用這個時間。</param>
    /// <exception cref="ArgumentNullException">任何參數是 null。</exception>
    /// <exception cref="ArgumentException">
    /// <see cref="SupervisorOptions.RetryDelays"/> 是 null 或空的，或 <see cref="SupervisorOptions.Classify"/> 是 null。
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// 時間是負的或太長，或 <see cref="SupervisorOptions.MaxCrashes"/> 小於 1。
    /// </exception>
    public Supervisor(Func<IWorkSignal, CancellationToken, Task> work, SupervisorOptions options, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(time);

        // 複製一份，呼叫端之後改清單也不會影響
        _retryDelays = options.RetryDelays is null ? [] : [.. options.RetryDelays];
        if (_retryDelays.Length == 0)
            throw new ArgumentException("RetryDelays 至少要有一個時間。", nameof(options));
        if (options.Classify is null)
            throw new ArgumentException("Classify 不能是 null。", nameof(options));
        foreach (var delay in _retryDelays) ThrowIfNotWaitable(delay, nameof(SupervisorOptions.RetryDelays));
        ThrowIfNotWaitable(options.StopTimeout, nameof(SupervisorOptions.StopTimeout));
        if (options.HealthyAfter < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(options), options.HealthyAfter, "HealthyAfter 不能是負的。");
        if (options.MaxCrashes < 1)
            throw new ArgumentOutOfRangeException(nameof(options), options.MaxCrashes, "MaxCrashes 至少是 1。");

        _work = work;
        _options = options;
        _time = time;
    }

    /// <summary>目前的狀態。</summary>
    public WorkState State
    {
        get
        {
            lock (_gate) return _state;
        }
    }

    /// <summary>
    /// 狀態改變後觸發。在 thread pool 上依照發生的順序一個一個呼叫，不會同時呼叫，所以收到時 <see cref="State"/> 可能已經又變了。
    /// 要更新畫面的話，自己切換到 UI 執行緒，而且不要同步等它做完：UI 執行緒可能正在等 <see cref="StopAsync"/>，會互等到時限才放開。
    /// </summary>
    /// <remarks>
    /// <para>
    /// handler 丟的例外會交給 <see cref="SupervisorOptions.HandlerFailed"/>，不影響其他 handler，也不影響工作。
    /// handler 卡住會讓後面的通知一起等，但不會擋住工作和重試。
    /// </para>
    /// <para>
    /// 不要在 handler 裡同步等 <see cref="StopAsync"/> 或 <see cref="DisposeAsync"/>（例如 <c>Wait()</c>）。
    /// 停止要等 handler 處理完，handler 又在等停止，要到 <see cref="SupervisorOptions.StopTimeout"/> 才會放開。
    /// 在 handler 裡呼叫但不等，就沒有問題。
    /// </para>
    /// </remarks>
    public event Action<WorkState>? StateChanged;

    /// <summary>
    /// 開始工作，馬上就會返回。已經開始、還沒停下來時不做任何事。
    /// <see cref="WorkCondition.GaveUp"/> 和 <see cref="WorkCondition.Crashed"/> 之後可以再呼叫，失敗次數重新算。
    /// 上一次的 <see cref="StopAsync"/> 還沒完成時也可以呼叫，會等它完成才開始新的工作。
    /// </summary>
    /// <exception cref="ObjectDisposedException">已經呼叫過 <see cref="DisposeAsync"/>。</exception>
    public void Start()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_session is not null) return;

            var session = new Session();
            var lastStop = _lastStop;
            _session = session;
            SetState(new WorkState(WorkCondition.Starting));
            session.Loop = Task.Run(() => KeepAliveAsync(session, lastStop));
        }
    }

    /// <summary>
    /// 正在等下一次重試時，不等了，馬上試。等待的長度和當掉的次數照樣累計。
    /// 其他狀態下不做任何事，也不會留到之後才生效。
    /// </summary>
    public void RetryNow()
    {
        lock (_gate)
        {
            if (_state.Condition == WorkCondition.Waiting) _session!.EndWait();
        }
    }

    /// <summary>
    /// 停止工作。完成的時候，工作已經結束，或等滿 <see cref="SupervisorOptions.StopTimeout"/> 而被放棄，
    /// 而且不會再開始呼叫任何 <see cref="StateChanged"/> 的 handler。不管從哪裡呼叫都一樣。
    /// 工作和 handler 丟的例外不會從這裡丟出來。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 可以重複呼叫、同時呼叫，也可以在 <see cref="Start"/> 之前呼叫。停止中再呼叫，會和前一次一起完成，時限不會重新算。
    /// 在 <see cref="WorkCondition.GaveUp"/> 或 <see cref="WorkCondition.Crashed"/> 呼叫，會變成 <see cref="WorkCondition.Stopped"/>，
    /// <see cref="WorkState.Error"/> 也會清成 null。
    /// </para>
    /// <para>
    /// 等工作和等通知送完，共用同一個時限。時間到了 handler 還沒處理完，還沒送出的通知就不再送，
    /// 包含 <see cref="WorkCondition.Stopped"/>。已經開始執行的 handler 沒辦法收回，會自己執行完。
    /// </para>
    /// <para>
    /// 完成之後又呼叫 <see cref="Start"/>，或停止中就呼叫了 <see cref="Start"/>，新的工作會照常改變狀態和通知。
    /// </para>
    /// <para>
    /// 不要在工作裡面 await 這個方法：工作會等自己，等滿 <see cref="SupervisorOptions.StopTimeout"/> 之後被放棄。
    /// 要從工作裡面停下來，有兩種做法。一種是丟一個 <see cref="SupervisorOptions.Classify"/> 會判斷成
    /// <see cref="FailureKind.GiveUp"/> 的例外。另一種是呼叫這個方法但不等，收到 token 取消就結束。
    /// 在 <see cref="StateChanged"/> 的 handler 裡也不要同步等，一樣會拖到時限。
    /// </para>
    /// </remarks>
    /// <returns>停止完成時完成的 task。</returns>
    public Task StopAsync()
    {
        // 在改狀態之前開始計時，別人看到 Stopped 時時限一定已經在算了
        var endTimeout = new CancellationTokenSource();
        var timeout = Task.Delay(_options.StopTimeout, _time, endTimeout.Token);
        Task lastStop;

        lock (_gate)
        {
            if (_state.Condition != WorkCondition.Stopped)
            {
                var workEnded = _session?.Loop ?? Task.CompletedTask;
                _session?.Cancel();
                _session = null;
                var stopped = SetState(new WorkState(WorkCondition.Stopped));
                // 等停止的人各自在 thread pool 上繼續，其中一個卡住才不會拖住其他人
                _lastStop = FinishStopAsync(workEnded, stopped, timeout, endTimeout).ContinueWith(
                    static finished => finished.GetAwaiter().GetResult(),
                    CancellationToken.None,
                    TaskContinuationOptions.RunContinuationsAsynchronously,
                    TaskScheduler.Default);
                return _lastStop;
            }

            lastStop = _lastStop;
        }

        endTimeout.Cancel();
        return lastStop;
    }

    /// <summary>
    /// 和 <see cref="StopAsync"/> 一樣，之後不能再呼叫 <see cref="Start"/>。可以重複呼叫。
    /// 在工作裡面 await，或在 <see cref="StateChanged"/> 的 handler 裡同步等，也一樣會拖到
    /// <see cref="SupervisorOptions.StopTimeout"/>。
    /// </summary>
    /// <returns>停止完成時完成的 task。</returns>
    public ValueTask DisposeAsync()
    {
        lock (_gate) _disposed = true;
        return new ValueTask(StopAsync());
    }

    private async Task FinishStopAsync(Task workEnded, Change stopped, Task timeout, CancellationTokenSource endTimeout)
    {
        await Task.WhenAny(Task.WhenAll(workEnded, stopped.Raised.Task), timeout).ConfigureAwait(false);

        // 計時在搶到鎖之前就開始，所以後面的停止可能比前面的先完成，這個編號不能倒退
        lock (_gate) _silencedThrough = Math.Max(_silencedThrough, stopped.Number);
        endTimeout.Cancel();
    }

    // 從 Start 到停止、放棄為止的整個過程。失敗次數是區域變數，所以每次 Start 都從零開始
    private async Task KeepAliveAsync(Session session, Task lastStop)
    {
        // 上一次停止失敗的話，例外已經交給呼叫 StopAsync 的人，不能讓新的工作因此開始不了
        await lastStop.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        var nextDelay = 0;
        var crashes = 0;

        while (true)
        {
            // 重試時這裡可能是 timer 的執行緒，工作不能在上面跑
            var failure = await Task.Run(() => RunAsync(session)).ConfigureAwait(false);
            if (failure is null) return;

            if (failure.RanFor is { } ranFor)
            {
                nextDelay = 0;
                if (ranFor >= _options.HealthyAfter) crashes = 0;
            }

            if (failure.Kind == FailureKind.GiveUp)
            {
                EndSession(session, new WorkState(WorkCondition.GaveUp, failure.Error));
                return;
            }

            if (failure.Kind != FailureKind.Retry && ++crashes >= _options.MaxCrashes)
            {
                EndSession(session, new WorkState(WorkCondition.Crashed, failure.Error));
                return;
            }

            // 在改狀態之前開始計時，別人看到 Waiting 時時間一定已經在算了
            var endWait = new CancellationTokenSource();
            var wait = Task.Delay(_retryDelays[nextDelay], _time, endWait.Token);
            if (nextDelay < _retryDelays.Length - 1) nextDelay++;

            if (!BeginWait(session, endWait, failure.Error))
            {
                endWait.Cancel();
                return;
            }

            await wait.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    // 回傳 null 代表已經被停掉，還沒呼叫工作就不呼叫，呼叫過的結果不算數
    private async Task<Failure?> RunAsync(Session session)
    {
        if (BeginAttempt(session) is not { } attempt) return null;

        Exception? error = null;
        try
        {
            await _work(attempt, attempt.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            error = ex;
        }

        var endedAt = _time.GetTimestamp();
        var counts = EndAttempt(session);
        attempt.Cancel();
        if (!counts) return null;

        // EndAttempt 之後 ReportRunning 就沒有作用，RunningSince 不會再變
        TimeSpan? ranFor = attempt.RunningSince is { } since ? _time.GetElapsedTime(since, endedAt) : null;
        return error is null
            ? new Failure(FailureKind.Crash, new InvalidOperationException("沒有人要求停止，工作卻自己結束了。"), ranFor)
            : new Failure(Classify(error), error, ranFor);
    }

    private FailureKind Classify(Exception error)
    {
        try
        {
            return _options.Classify(error);
        }
        catch (Exception ex)
        {
            // 這個例外可能來自插件，直接印出來又丟例外的話，重試會停掉，State 卻一直是 Running
            var text = ForeignException.TryRead(ex, e => e.ToString()) ?? ex.GetType().ToString();
            Trace.WriteLine($"DeskKit 的 Supervisor 呼叫 Classify 失敗，這次失敗當成 Crash：{text}");
            return FailureKind.Crash;
        }
    }

    private Attempt? BeginAttempt(Session session)
    {
        lock (_gate)
        {
            if (_session != session) return null;

            var attempt = new Attempt(this);
            session.Attempt = attempt;
            // 第一次執行時，Start 已經改成 Starting 了
            if (_state.Condition != WorkCondition.Starting) SetState(new WorkState(WorkCondition.Starting));
            return attempt;
        }
    }

    private void ReportRunning(Attempt attempt)
    {
        var now = _time.GetTimestamp();
        lock (_gate)
        {
            if (_session?.Attempt != attempt || attempt.RunningSince is not null) return;

            attempt.RunningSince = now;
            SetState(new WorkState(WorkCondition.Running));
        }
    }

    private bool EndAttempt(Session session)
    {
        lock (_gate)
        {
            session.Attempt = null;
            return _session == session;
        }
    }

    private bool BeginWait(Session session, CancellationTokenSource endWait, Exception error)
    {
        lock (_gate)
        {
            if (_session != session) return false;

            session.Wait = endWait;
            SetState(new WorkState(WorkCondition.Waiting, error));
            return true;
        }
    }

    private void EndSession(Session session, WorkState state)
    {
        lock (_gate)
        {
            if (_session != session) return;

            _session = null;
            SetState(state);
        }
    }

    // 只能在鎖裡面呼叫
    private Change SetState(WorkState state)
    {
        _state = state;
        var change = new Change(++_lastChange, state);
        _changes.Enqueue(change);
        if (!_raising)
        {
            _raising = true;
            // 不用 Task.Run：handler 不該帶著剛好引發這次通知的那一方的 AsyncLocal
            ThreadPool.UnsafeQueueUserWorkItem(static supervisor => supervisor.RaiseChanges(), this, preferLocal: false);
        }

        return change;
    }

    private void RaiseChanges()
    {
        while (true)
        {
            Change? change;
            lock (_gate)
            {
                if (!_changes.TryDequeue(out change))
                {
                    _raising = false;
                    return;
                }
            }

            // 分開呼叫，一個 handler 壞掉時其他的還是收得到
            foreach (var handler in Delegate.EnumerateInvocationList(StateChanged))
            {
                // 前一個 handler 執行的時候，停止可能已經完成了
                lock (_gate)
                {
                    if (change.Number <= _silencedThrough) break;
                }

                try
                {
                    handler(change.State);
                }
                catch (Exception ex)
                {
                    OnHandlerFailed(ex);
                }
            }

            change.Raised.TrySetResult();
        }
    }

    private void OnHandlerFailed(Exception error)
    {
        if (_options.HandlerFailed is null)
        {
            RethrowOnThreadPool(error);
            return;
        }

        try
        {
            _options.HandlerFailed(error);
        }
        catch (Exception ex)
        {
            RethrowOnThreadPool(new AggregateException(error, ex));
        }
    }

    private static void RethrowOnThreadPool(Exception error) =>
        ThreadPool.UnsafeQueueUserWorkItem(static e => e.Throw(), ExceptionDispatchInfo.Capture(error), preferLocal: false);

    private static void ThrowIfNotWaitable(TimeSpan value, string name)
    {
        if (value < TimeSpan.Zero || value > LongestWait)
            throw new ArgumentOutOfRangeException("options", value, $"{name} 的時間不能是負的，也不能超過 {LongestWait.TotalMilliseconds} 毫秒。");
    }

    private sealed record Failure(FailureKind Kind, Exception Error, TimeSpan? RanFor);

    // Raised 在所有 handler 都處理完之後完成
    private sealed class Change(long number, WorkState state)
    {
        public long Number => number;

        public WorkState State => state;

        public TaskCompletionSource Raised { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    // 從一次 Start 開始，到停止、GaveUp 或 Crashed 為止，中間可能執行很多次工作
    private sealed class Session
    {
        public Task Loop { get; set; } = Task.CompletedTask;

        public Attempt? Attempt { get; set; }

        public CancellationTokenSource? Wait { get; set; }

        public void EndWait() => _ = Wait?.CancelAsync();

        public void Cancel()
        {
            Attempt?.Cancel();
            EndWait();
        }
    }

    // 執行一次工作。CancellationTokenSource 不 Dispose：被放棄的工作可能還在用 token，而且裡面沒有 timer，GC 就收得掉
    private sealed class Attempt(Supervisor owner) : IWorkSignal
    {
        private readonly CancellationTokenSource _cancellation = new();

        public CancellationToken Token => _cancellation.Token;

        public long? RunningSince { get; set; }

        public void ReportRunning() => owner.ReportRunning(this);

        // CancelAsync 不會在這個執行緒上執行工作登記的 callback，所以 callback 卡住也不會擋住停止。
        // callback 丟的例外和這一次執行的結果一樣不算數，讀一下 Exception 才不會變成 unobserved task exception
        public void Cancel() =>
            _cancellation.CancelAsync().ContinueWith(
                static cancelling => _ = cancelling.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
    }
}
