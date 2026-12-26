using DeskKit.Core.Storage;
using DeskKit.Core.Updates;
using DeskKit.Updates;
using Velopack;
using Velopack.Locators;

namespace DeskKit.Updates.Tests.ReadmeExamples;

/// <summary>
/// src/DeskKit.Updates/README.md 的範例。兩邊要一樣，由 Architecture.Tests 的 ReadmeTests 檢查。
/// 只編譯，不執行，因為 VelopackApp.Run() 遇到 Velopack 的啟動參數會直接結束程式。
/// </summary>
internal static class UpdateItself
{
    private static readonly ReadOnlyMemory<byte>[] TrustedKeys = [];

    public static async Task Example(string[] args)
    {
        #region README
        // Velopack 規定放在 Main 的第一行。安裝、換版本、解除安裝時它帶特殊參數叫起程式，做完就結束。
        // 什麼時候換版本由下面自己決定，所以關掉自動換
        VelopackApp.Build().SetAutoApplyOnStartup(false).Run();

        // 從 bin 執行的開發版 Velopack 認不得，不更新
        if (!VelopackLocator.IsCurrentSet)
            return;

        // 資料資料夾不能放在安裝資料夾裡面，解除安裝時會被一起刪掉
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyApp-data");
        Directory.CreateDirectory(data);
        var log = new FileLog(Path.Combine(data, "logs"), TimeProvider.System);
        var current = new Version(1, 2, 0);
        var host = new VelopackHost(VelopackLocator.Current, "MyApp");

        // 上次下載好的新版，在開畫面之前換上去。同一版自動換失敗 3 次，MayApply 就回傳 false
        var applyLog = HostApplyLog.Open(data);
        applyLog.RecordStart(current);
        if (host.Pending is { } pending && pending > current && applyLog.MayApply(pending, byUser: false))
        {
            try
            {
                // 舊版讀不懂新格式的檔案先備份，使用者裝回舊版時還拿得回來
                DataBackup.Create(data, pending, ["settings.json"], ["contents"], log);
                applyLog.MarkApplying(pending);
                host.Apply(pending, args);
                return;
            }
            // 換不上去就照常用舊版啟動。原因記下來，下次 Status.ApplyFailure 讀得到
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HostInstallException)
            {
                log.Write("更新", ex);
                var problem = ex is HostInstallException ? HostApplyLog.NotApplied : HostApplyLog.BackupProblem(ex);
                applyLog.RecordFailure(pending, problem, counts: true);
            }
        }

        using var downloader = new Downloader(TimeProvider.System, "MyApp/1.2.0");
        using var updates = new HostUpdates(
            data, new Uri("https://github.com/owner/myapp/releases"), OperatingSystem.IsMacOS() ? HostSystem.MacOS : HostSystem.Windows, TrustedKeys, current,
            downloader, host, autoDownload: () => true, log, TimeProvider.System);
        host.Connect(updates);

        // Changed 可能在背景執行緒觸發，有畫面的程式要切回畫面的執行緒
        updates.Changed += () =>
        {
            var status = updates.Status;
            if (status.Ready is { } ready)
                Console.WriteLine($"{ready} 準備好了，下次啟動換上去");
            else if (status.CheckProblem is { } problem)
                Console.WriteLine($"檢查更新失敗：{problem}");
        };
        updates.Start();

        Console.WriteLine("按 Enter 結束");
        Console.ReadLine();
        await updates.StopAsync();
        #endregion
    }
}
