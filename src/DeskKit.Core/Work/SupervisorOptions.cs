namespace DeskKit.Core.Work;

/// <summary>工作失敗的種類，決定 <see cref="Supervisor"/> 接下來怎麼做。</summary>
public enum FailureKind
{
    /// <summary>暫時的問題，例如斷線。等一下再試，不限次數。</summary>
    Retry,

    /// <summary>再試也沒用，例如密碼錯誤。停下來等人處理。</summary>
    GiveUp,

    /// <summary>
    /// 沒有預期的錯誤。等一下再試，次數到 <see cref="SupervisorOptions.MaxCrashes"/> 就停下來。
    /// 次數要正常執行滿 <see cref="SupervisorOptions.HealthyAfter"/> 才歸零。
    /// </summary>
    Crash,
}

/// <summary>
/// <see cref="Supervisor"/> 的設定。不合法的值由 <see cref="Supervisor"/> 的建構子檢查。
/// 時間最長是 4294967294 毫秒（約 49.7 天），<see cref="HealthyAfter"/> 沒有上限。
/// </summary>
public sealed record SupervisorOptions
{
    /// <summary>
    /// 判斷工作丟出的例外是哪一種失敗。預設全部是 <see cref="FailureKind.Crash"/>。
    /// 不保證在哪個執行緒上呼叫，不要在裡面更新畫面。自己丟例外時，那次失敗算 <see cref="FailureKind.Crash"/>。
    /// </summary>
    public Func<Exception, FailureKind> Classify { get; init; } = _ => FailureKind.Crash;

    /// <summary>
    /// 每次失敗後等多久再試，用完後重複最後一個。工作呼叫過 <see cref="IWorkSignal.ReportRunning"/> 就從第一個重新開始。
    /// <see cref="FailureKind.Retry"/> 和 <see cref="FailureKind.Crash"/> 共用。至少要有一個，不能是負的。
    /// 預設是 5、15、30、60、120、300 秒。
    /// </summary>
    public IReadOnlyList<TimeSpan> RetryDelays { get; init; } =
    [
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(15),
        TimeSpan.FromSeconds(30),
        TimeSpan.FromSeconds(60),
        TimeSpan.FromSeconds(120),
        TimeSpan.FromSeconds(300),
    ];

    /// <summary>
    /// 當掉幾次就停下來，變成 <see cref="WorkCondition.Crashed"/>。至少是 1，預設是 5。
    /// 中間成功過也會繼續算，在 <see cref="WorkCondition.Running"/> 待滿 <see cref="HealthyAfter"/> 才歸零。
    /// </summary>
    public int MaxCrashes { get; init; } = 5;

    /// <summary>
    /// 在 <see cref="WorkCondition.Running"/> 至少待多久，先前當掉的次數就歸零。不能是負的，預設是 10 分鐘。
    /// </summary>
    public TimeSpan HealthyAfter { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// <see cref="Supervisor.StopAsync"/> 最多等多久。時間到了工作還沒結束，就放棄那一次的工作。
    /// 不能是負的，預設是 10 秒。0 代表不等，這時連 <see cref="WorkCondition.Stopped"/> 都不會通知。
    /// </summary>
    public TimeSpan StopTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// <see cref="Supervisor.StateChanged"/> 的 handler 丟例外時呼叫，在背景執行緒上執行。
    /// 預設是 null，這時例外會在 thread pool 上重新丟出，變成未處理的例外，通常會讓程式結束。
    /// 不管有沒有設定，<see cref="Supervisor"/> 都會繼續照顧工作。
    /// </summary>
    public Action<Exception>? HandlerFailed { get; init; }
}
