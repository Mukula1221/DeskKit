# DeskKit.Updates

讓桌面程式自己更新：從 GitHub Releases 抓你簽過章的主程式索引，有新版就在背景下載、準備好，下次啟動時換上去。安裝和換版本交給 [Velopack](https://velopack.io/)。

**目前只在 Windows 11 上執行過。** macOS 只跑過自動測試，還沒有人實際用過。程式要用 Velopack 打包（`vpk pack`），從安裝檔安裝或從 Portable 的 zip 解開。從 `bin` 執行的開發版不會更新。macOS 版要在 Mac 上打包。

## 安裝

看 [DeskKit 的安裝說明](https://github.com/Mukula1221/DeskKit#安裝)，那裡會說現在要從哪裡裝。會一起裝進 `DeskKit.Core` 和 `Velopack`。

`Velopack` 套件的版本要和打包用的 `vpk` 工具一樣，現在是 1.2.161。

## 範例

貼進 console 專案的 `Program.cs`，用 `vpk pack --packId MyApp` 打包、安裝之後執行。`TrustedKeys` 是寫在程式裡的公鑰。

```csharp
using DeskKit.Core.Storage;
using DeskKit.Core.Updates;
using DeskKit.Updates;
using Velopack;
using Velopack.Locators;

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
```

## 每次發布要放上 Release 的檔案

Release 的 tag 是 `v` 加版本，例如 `v1.3.0`。放這些檔案：

- `vpk pack` 產生的完整版 `MyApp-1.3.0-full.nupkg`，有差異版的話也放 `MyApp-1.3.0-delta.nupkg`。
- `host-index.json`：主程式索引，寫這一版的版本和每個套件的大小、SHA-256。
- `host-index.json.sig`：用私鑰簽 `host-index.json` 的簽章，ECDSA P-256 加 SHA-256，IEEE P1363 格式，再轉成 Base64。
- 也有 macOS 版的話，再放 macOS 的套件、`host-index-macos.json` 和 `host-index-macos.json.sig`。同一個 Release 放兩個系統的檔案。

`host-index.json` 長這樣：

```text
{
  "format": 1,
  "source": "https://github.com/owner/myapp/releases",
  "serial": 7,
  "tag": "v1.3.0",
  "version": "1.3.0",
  "notes": ["設定頁可以選深色"],
  "packages": [
    { "kind": "full", "file": "MyApp-1.3.0-full.nupkg", "size": 52428800, "sha256": "…64 個小寫十六進位字…" },
    { "kind": "delta", "from": "1.2.0", "file": "MyApp-1.3.0-delta.nupkg", "size": 1048576, "sha256": "…" }
  ]
}
```

- macOS 的索引一定要多寫 `"system": "macos"`。沒有寫的話是 Windows 的，macOS 的程式不收，就算簽章是對的。
- `serial` 每次發布加一，兩個系統各算各的。程式記得看過最大的 `serial`，抓到比較小的就不用，別人沒辦法拿舊的索引騙程式裝回有漏洞的舊版。
- `source` 要和程式裡給 `HostUpdates` 的網址一樣，同一把鑰匙簽的別的程式的索引不會被拿來用。
- `notes` 最多 20 行，每行最長 200 字。有新版時 `Status.Notes` 讀得到，可以顯示給使用者看。
- 可以多寫 `setup` 和 `portable`，格式是 `{ "file", "size", "sha256" }`，給第一次安裝的人對雜湊用。程式不會下載這兩個檔案。`setup` 在 Windows 是 `.exe`，在 macOS 是 `.pkg`。

## 各個類別要注意的事

- `HostUpdates` 啟動 2 分鐘後才第一次檢查，之後距離上次檢查超過一天才再抓。使用者按「檢查更新」時呼叫 `CheckAsync(byUser: true)`，電腦醒來或網路恢復時呼叫 `CameBack()`。
- `autoDownload` 回傳 false 時，抓到新版只會更新 `Status.Latest`，要等使用者按下載再呼叫 `Download()`。
- `CheckAsync(byUser: true)` 找到新版也不會自己開始下載，`autoDownload` 回傳 true 也一樣。先問使用者要不要下載，答應了再呼叫 `Download()`。已經有下載工作時，照樣改成下載最新的版本。
- `Status.Problem` 和 `Status.CheckProblem` 已經是給使用者看的原因，例如「連不到 GitHub，請確認網路」。原因由 `HostUpdateErrors.Reason` 產生，畫面自己在前面接「更新沒有完成：」或「檢查更新失敗：」。`Status.NewerFormat` 是 true 時，整句顯示 `HostUpdateErrors.NewerFormat`，請使用者自己去下載新版。
- 下載的套件放在資料資料夾的 `host-downloads`，大小和 SHA-256 都對了才交給 Velopack。Velopack 準備好新版之後，這些檔案就刪掉。
- `VelopackHost.Apply` 叫 Velopack 等這個程式結束、換上新版、用 `restartArgs` 重新啟動，呼叫完要馬上結束程式。使用者按「重新啟動並更新」時，先關好畫面和背景工作再呼叫，`byUser` 傳 true，失敗時 `counts` 傳 false，不算進自動換的 3 次。
- `DataBackup.Create` 只留一份備份，在資料資料夾的 `backups\before-{版本}`。複製到一半失敗的話，其他版本的舊備份還在。
- `VelopackLog` 把 Velopack 自己的 log 寫進資料資料夾的 `logs`。要在 `VelopackApp.Build().SetLogger(...)` 時給它，程式的 `FileLog` 建好之後呼叫 `Share` 改用同一個。
- 測試時用假的 `IHostInstaller` 和假的 `HttpMessageHandler`，不用真的安裝，也不用連網路。
