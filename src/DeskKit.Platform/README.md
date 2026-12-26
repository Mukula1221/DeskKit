# DeskKit.Platform

桌面程式要用的作業系統功能：把密碼存在 Windows 認證管理員或 macOS 鑰匙圈、開機自動啟動、同時只執行一個、電腦醒來或網路恢復時通知，以及把程式關進沙箱。

每個類別能在哪個系統用：

| 功能 | Windows | macOS |
|---|---|---|
| 存密碼 | `WindowsSecretStore` | `MacSecretStore` |
| 開機自動啟動 | `WindowsStartup` | `MacStartup` |
| 同時只執行一個 | `SingleInstance` | `SingleInstance` |
| 電腦醒來或網路恢復 | `WakeMonitor` | `WakeMonitor` |
| 把程式關進沙箱 | `AppContainerSandbox` | `SeatbeltSandbox` |

在不支援的系統上呼叫會丟 `PlatformNotSupportedException`，不會假裝成功。每個類別都標了支援哪些系統，沒有先判斷作業系統的話，編譯時會有警告。

只在 Windows 11 上執行過。macOS 只跑過自動測試，還沒有人實際用過。Windows 10 還沒有試過。

## 安裝

看 [DeskKit 的安裝說明](https://github.com/Mukula1221/DeskKit#安裝)，那裡會說現在要從哪裡裝。會一起裝進 `DeskKit.Core` 和 `Microsoft.Win32.SystemEvents`。

## 範例

貼進新的 console 專案的 `Program.cs` 就能執行。執行時再開一個，第一個會印出「使用者又啟動了一次」，第二個大約 1 秒後結束。

```csharp
using DeskKit.Core.Secrets;
using DeskKit.Platform;

if (!OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS())
{
    Console.WriteLine("只支援 Windows 和 macOS");
    return;
}

// 使用者又啟動一次時，通知已經在執行的這一個
using var instance = SingleInstance.TryStart("MyApp", () => Console.WriteLine("使用者又啟動了一次"));
if (instance is null)
    return;

using var wake = new WakeMonitor(TimeProvider.System);
wake.CameBack += () => Console.WriteLine("電腦醒來了，或網路恢復了，馬上重新連線");

// 名稱要包含伺服器。只叫 password 的話，設定裡的伺服器被換掉時，存過的密碼會送到新的那一台
const string passwordName = "password@chat.example.com:443";

// 密碼隨時可能不見，例如使用者自己到認證管理員或鑰匙圈刪掉，所以每次都要準備好重新問
var secrets = OpenSecrets();
if (secrets.Read(passwordName) is null)
{
    Console.Write("請輸入密碼：");
    secrets.Write(passwordName, Console.ReadLine() ?? "");
}

// 每次都重新讀，因為使用者可以自己改。要開啟的話呼叫 startup.Set(true)
var startup = OpenStartup();
Console.WriteLine($"開機自動啟動：{startup.IsEnabled}");

Console.WriteLine("按 Enter 結束");
Console.ReadLine();

// 兩個系統只有這兩個類別不一樣
static ISecretStore OpenSecrets() =>
    OperatingSystem.IsWindows() ? new WindowsSecretStore("MyApp")
    : OperatingSystem.IsMacOS() ? new MacSecretStore("MyApp")
    : throw new PlatformNotSupportedException();

static IStartupRegistration OpenStartup() =>
    OperatingSystem.IsWindows() ? new WindowsStartup("MyApp", Environment.ProcessPath!, "--minimized")
    : OperatingSystem.IsMacOS() ? new MacStartup("com.example.myapp", Environment.ProcessPath!, ["--minimized"])
    : throw new PlatformNotSupportedException();
```

範例存的密碼，試完可以自己刪掉：

- Windows：控制台的「認證管理員」，「Windows 認證」裡的「一般認證」，名稱是 `MyApp/password@chat.example.com:443`。
- macOS：「鑰匙圈存取」裡名稱是 `MyApp` 的那一筆，帳號是 `password@chat.example.com:443`。

## 密碼和金鑰可能不見

程式一定要處理「以前存過，現在讀不到」。有兩種情況會發生：

- 使用者可以在認證管理員或鑰匙圈刪掉任何一筆。
- 好幾個程序剛好在同一瞬間寫入或刪除時，Windows 可能回報成功，卻漏掉其中一筆。

程式要這樣做：

- `Read` 回傳 null 的時候，請使用者重新輸入密碼，不要當成錯誤讓程式結束。
- 用 `SecretKey.GetOrCreate` 保管加密金鑰的話，金鑰不見時會產生新的一把，以前加密的檔案就打不開了。做法看 [DeskKit.Core 的加密檔案範例](https://github.com/Mukula1221/DeskKit/blob/HEAD/src/DeskKit.Core/README.md#加密的檔案)。
- 不能請使用者再輸入一次的東西，存進去之後要讀回來比對。`SecretKey.GetOrCreate` 已經會這樣做。
- 用 `SingleInstance` 讓自己的程式只有一個在執行，比較不會同時寫入。只能降低機會，因為別的程式也會用認證管理員。

## 各個類別要注意的事

**`WindowsSecretStore`（存密碼）**

- 同一個 Windows 帳號執行的其他程式也讀得到，擋不住惡意程式。
- 名稱不分大小寫，`Password` 和 `password` 是同一筆。
- 一筆最多 2560 bytes（UTF-8），超過的話 `Write` 丟 `ArgumentException`，原本存的不變。
- Windows 沒辦法讀寫的時候，丟 `Win32Exception`。
- 不要用認證管理員的畫面改密碼，格式不一樣，讀回來會是錯的。

**`MacSecretStore`（存密碼）**

- 同一個使用者執行的其他程式也讀得到，擋不住惡意程式，和 Windows 一樣。
- 用 macOS 內建的 `security` 指令存，程式更新或換了簽章照樣讀得到。直接呼叫鑰匙圈的 API 存的話，沒有 Apple 發的憑證，每次更新之後讀每一筆密碼，macOS 都會跳視窗要使用者輸入登入的密碼。
- 名稱分大小寫，和 Windows 不一樣。名稱不能換行。
- 一筆最多 2560 bytes（UTF-8），超過的話 `Write` 丟 `ArgumentException`，原本存的不變。
- 鑰匙圈不能用，或鎖住時使用者沒有解鎖，丟 `IOException`，`HResult` 是 macOS 的錯誤碼。
- 不要用「鑰匙圈存取」的畫面改密碼。存的是 Base64，改了讀回來會是錯的。

**`WindowsStartup`（開機自動啟動）**

- 只影響目前的 Windows 帳號，不需要系統管理員權限。
- 使用者可以在工作管理員停用，`IsEnabled` 會看得出來。
- 要給完整路徑。`IsEnabled` 只看有沒有設定，不看路徑對不對。程式換過位置的話，要呼叫 `Set(true)` 寫入新的路徑。
- **`Set(true)` 也會解除使用者在工作管理員的停用。** 所以更新路徑之前先看 `IsEnabled`，是 true 才呼叫，不要每次啟動都呼叫。
- 路徑加上參數超過 260 個字元時，`Set(true)` 丟 `InvalidOperationException`。

**`MacStartup`（開機自動啟動）**

- 在 `~/Library/LaunchAgents` 放一個設定檔，下次登入時由 macOS 啟動程式。只影響目前的使用者，不需要系統管理員權限。
- 第一次 `Set(true)` 之後，macOS 會跳一則通知，說這個程式會在背景執行。
- 使用者可以在「系統設定」的「登入項目」關掉。那裡關掉之後設定檔還在，所以 `IsEnabled` 還是 true。
- 要給 `.app` 裡面 `Contents/MacOS` 那個執行檔的完整路徑。程式換過位置的話，要呼叫 `Set(true)` 寫入新的路徑。
- 參數一項一個放進清單，不用加引號。

**`SingleInstance`（同時只執行一個）**

- Windows 上「同時」是指同一次登入。遠端桌面和坐在電腦前面是兩次登入，可以各執行一個。macOS 上是同一個使用者只能執行一個。
- macOS 上在 `~/Library/Application Support/DeskKit` 放一個鎖住的檔案，程式結束或當掉都會自動放開。
- 收到通知的 callback 在背景執行緒，可能早於視窗建立。[範例程式](https://github.com/Mukula1221/DeskKit/blob/HEAD/samples/DeskKitSample/App.axaml.cs)的 `ShowWindow` 有處理。
- **有畫面的程式，要在建立 `AppBuilder` 之前呼叫 `TryStart`。** 第二個程式才能在碰到畫面和系統通知之前就結束。
- Windows 上，在同一次登入裡有人用另一個帳號執行了同一支程式，`TryStart` 會丟 `UnauthorizedAccessException`。要接住並告訴使用者，不然程式會沒有任何說明就結束。[範例程式](https://github.com/Mukula1221/DeskKit/blob/HEAD/samples/DeskKitSample/Program.cs)有示範。
- **不是安全機制。** 同一個帳號的惡意程式可以先占住名稱，你的程式就會安靜地結束。也可以一直通知你的程式。

**`WakeMonitor`（電腦醒來或網路恢復）**

- 事情發生 5 秒後才通知，因為電腦剛醒來時網路通常還沒好。
- handler 做超過 5 秒的話，後面的通知最多只有一次在等，不會累積。
- 有些情況 Windows 不會通知電腦醒來了，所以程式自己的定時重試不能拿掉。
- macOS 上每 30 秒看一次時間，隔太久才輪到就是睡過了。所以醒來之後最慢 30 秒才發現，睡不到 1 分鐘的不算。
- 用完一定要 `Dispose`，不然會一直留在記憶體裡。
- **`CameBack` 的 handler 要更新畫面，用 `Dispatcher.UIThread.Post`，不要用會等的 `Invoke`。** `Dispose` 會等正在執行的 handler。畫面執行緒在等 `Dispose`，handler 又在等畫面執行緒，就會互相等到永遠，沒有時限。
- `CameBack` 的 handler 丟例外，預設會讓程式結束。

**`AppContainerSandbox`（把程式關進沙箱）**

- 只有 Windows。一般使用者就能建立，不用系統管理員權限。
- 程式本身所在的資料夾要先 `AllowRead`，不然程式開不起來。程式要讀的其他資料夾也一樣。
- 沙箱裡的程式只寫得進 `Folder`。`TEMP` 和 `TMP` 由 Windows 指到 `Folder` 底下的 `Temp`，用 `environment` 也蓋不掉。
- 沙箱裡的程式拿不到你的程式的環境變數，因為裡面可能有密碼或 token。只有 Windows 和 .NET 執行需要的，以及 `HTTP_PROXY`、`HTTPS_PROXY`、`ALL_PROXY`、`NO_PROXY` 會帶過去。要多給的話寫在 `environment`。
- 沙箱裡的程式有自己的桌面，看不到使用者的畫面、視窗、剪貼簿和按鍵。它開的視窗使用者也看不到，所以只適合沒有畫面的程式。
- 連本機的 TCP 會被擋，跟沙箱裡的程式溝通用 `CreatePipe`。
- `Start` 開的程式放在 job 裡：不能再開別的程式，記憶體有上限，`SandboxedProcess.Kill` 或主程式結束時跟著結束。
- AppContainer 建立之後會一直留在這個使用者底下，不用了要呼叫 `Delete`。

**`SeatbeltSandbox`（把程式關進沙箱）**

- 只有 macOS。一般使用者就能用，不用系統管理員權限。用的是系統內建的 `sandbox-exec`，這台 Mac 沒有的話，`Start` 丟 `Win32Exception`，不會改成不關沙箱。
- 程式本身所在的資料夾要先 `AllowRead`，不然程式開不起來。程式要讀的其他資料夾也一樣。用電腦上的 .NET 執行的程式，.NET 的資料夾也要開放。
- 沙箱裡的程式只寫得進 `Folder`。`HOME` 和 `TMPDIR` 指到那裡，用 `environment` 也蓋不掉。
- 沙箱裡的程式拿不到你的程式的環境變數，只有語言、proxy 和找得到 .NET 需要的會帶過去。
- 沙箱裡的程式讀不到使用者的檔案和鑰匙圈，碰不到畫面、剪貼簿和別的程式，也不能開別的程式。
- 連得到網路，包含公司內部的主機。這台電腦自己的 port 和別的程式的 socket 連不到，跟沙箱裡的程式溝通用 `CreatePipe`。
- 只能用 IPv4。.NET 的程式會自動改用 IPv4。
- `heapLimit` 只限制得了 .NET 程式的物件。
- 你的程式當掉時，沙箱裡的程式不會跟著結束，要自己發現通道斷了就結束。
- `Folder` 不用了要自己刪掉。
