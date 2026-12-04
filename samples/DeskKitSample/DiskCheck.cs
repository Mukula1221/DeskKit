using DeskKit.Core.Storage;
using DeskKit.Core.Toasts;
using DeskKit.Core.Work;

namespace DeskKitSample;

/// <summary>每 10 秒看一次磁碟剩多少空間，低於門檻就跳通知。由 <see cref="Supervisor"/> 在背景執行。</summary>
internal sealed class DiskCheck(JsonStore<SampleSettings> settings, IToastService toasts)
{
    private const string ToastId = "low-space";

    private string? _warnedDisk;

    /// <summary>檢查完一次，參數是給使用者看的結果。在背景執行緒觸發。</summary>
    public event Action<string>? Checked;

    public static SupervisorOptions Options { get; } = new()
    {
        Classify = error => error switch
        {
            // 隨身碟拔掉了，插回去就好
            IOException or UnauthorizedAccessException => FailureKind.Retry,
            // 設定檔裡的磁碟名稱不對，要等使用者改
            ArgumentException => FailureKind.GiveUp,
            _ => FailureKind.Crash,
        },
        RetryDelays = [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30)],
        StopTimeout = TimeSpan.FromSeconds(3),
    };

    public async Task RunAsync(IWorkSignal signal, CancellationToken stopping)
    {
        while (true)
        {
            // 每次都重新讀，使用者存了新的設定，下一次檢查就會用到
            var (disk, warnBelow, _) = settings.Current;
            var drive = new DriveInfo(disk);
            var free = 100.0 * drive.AvailableFreeSpace / drive.TotalSize;
            signal.ReportRunning();

            var result = $"{disk} 還剩 {free:0.0}%，低於 {warnBelow}% 會跳通知。";
            Checked?.Invoke(result);
            Warn(free < warnBelow ? disk : null, result);

            await Task.Delay(TimeSpan.FromSeconds(10), TimeProvider.System, stopping);
        }
    }

    // 只在空間剛變少的時候跳一次，不然每 10 秒就跳一次
    private void Warn(string? disk, string text)
    {
        if (disk == _warnedDisk)
            return;

        if (disk is null)
            toasts.Withdraw(ToastId);
        else
            toasts.Show(new Toast(ToastId, "磁碟空間不多了", text));
        _warnedDisk = disk;
    }
}
