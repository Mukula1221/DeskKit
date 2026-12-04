namespace DeskKit.Core.Work;

/// <summary><see cref="Supervisor"/> 照顧的工作目前的狀況。</summary>
public enum WorkCondition
{
    /// <summary>
    /// 還沒呼叫 <see cref="Supervisor.Start"/>，或已經呼叫 <see cref="Supervisor.StopAsync"/>。
    /// 一要求停止就會變成這個狀態，這時工作可能還在收尾，要等 <see cref="Supervisor.StopAsync"/> 完成才算真的停下來。
    /// </summary>
    Stopped,

    /// <summary>已經開始，但工作還沒呼叫 <see cref="IWorkSignal.ReportRunning"/>。包含等上一次停掉的工作收尾的時間。</summary>
    Starting,

    /// <summary>工作呼叫過 <see cref="IWorkSignal.ReportRunning"/>，正常運作中。</summary>
    Running,

    /// <summary>工作失敗了，正在等下一次重試。</summary>
    Waiting,

    /// <summary>工作失敗，而且重試也沒用。要再呼叫 <see cref="Supervisor.Start"/> 才會繼續。</summary>
    GaveUp,

    /// <summary>
    /// 工作當掉太多次（<see cref="SupervisorOptions.MaxCrashes"/>）。成功一次不會重新算，
    /// 要正常執行滿 <see cref="SupervisorOptions.HealthyAfter"/> 才會。要再呼叫 <see cref="Supervisor.Start"/> 才會繼續。
    /// </summary>
    Crashed,
}

/// <summary><see cref="Supervisor"/> 某一刻的狀態。不可變，可以從多個執行緒讀。</summary>
/// <remarks><c>ToString()</c> 會呼叫例外自己的 <c>ToString()</c>。別人寫的例外可能在裡面又丟例外。</remarks>
/// <param name="Condition">目前的狀況。</param>
/// <param name="Error">
/// 造成 <see cref="WorkCondition.Waiting"/>、<see cref="WorkCondition.GaveUp"/> 或 <see cref="WorkCondition.Crashed"/> 的例外，
/// 其他狀況是 null。
/// </param>
public sealed record WorkState(WorkCondition Condition, Exception? Error = null);
