# DeskKit

DeskKit 是五個給 .NET 10 桌面程式用的函式庫，處理常駐程式都會遇到的事：設定存到一半斷電、密碼放哪裡、斷線之後多久重試、關閉時怎麼停、深淺色怎麼切換。

> **nuget.org 上現在沒有 DeskKit 的套件。** 那裡如果有 `DeskKit.Core` 這類名稱的套件，不是我們放的，不要安裝。
>
> 現在要用的話，照[用自己打包的套件](#用自己打包的套件)做。
>
> 目前是 0.13.0，介面還可能改變。只在 Windows 11 上執行過。macOS 只跑過自動測試，還沒有人實際用過。Windows 10 還沒有試過。

## 要用哪一個

先看你的程式需要什麼，五個可以分開安裝。

| 你要做的事 | 安裝 |
|---|---|
| 存設定檔，寫到一半當機也不會壞 | [`DeskKit.Core`](src/DeskKit.Core/README.md) |
| 讓背景工作失敗後自動重試 | [`DeskKit.Core`](src/DeskKit.Core/README.md) |
| 加密檔案 | [`DeskKit.Core`](src/DeskKit.Core/README.md) |
| 整理外面來的整篇內文，找出網址 | [`DeskKit.Core`](src/DeskKit.Core/README.md) |
| 寫 log | [`DeskKit.Core`](src/DeskKit.Core/README.md) |
| 載入插件 | [`DeskKit.Core`](src/DeskKit.Core/README.md) |
| 兩支程式之間傳訊息 | [`DeskKit.Core`](src/DeskKit.Core/README.md) |
| 用一份清單描述設定欄位 | [`DeskKit.Forms`](src/DeskKit.Forms/README.md) |
| 檢查使用者填的設定對不對 | [`DeskKit.Forms`](src/DeskKit.Forms/README.md) |
| 把密碼存在 Windows 認證管理員或 macOS 鑰匙圈 | [`DeskKit.Platform`](src/DeskKit.Platform/README.md) |
| 登入電腦時自動啟動 | [`DeskKit.Platform`](src/DeskKit.Platform/README.md) |
| 讓程式同時只執行一個 | [`DeskKit.Platform`](src/DeskKit.Platform/README.md) |
| 電腦醒來或網路恢復時收到通知 | [`DeskKit.Platform`](src/DeskKit.Platform/README.md) |
| 把一支程式關進沙箱 | [`DeskKit.Platform`](src/DeskKit.Platform/README.md) |
| 在 Avalonia 程式裡換外觀 | [`DeskKit.UI`](src/DeskKit.UI/README.md) |
| 從欄位清單產生設定表單 | [`DeskKit.UI`](src/DeskKit.UI/README.md) |
| 跳系統通知 | [`DeskKit.UI`](src/DeskKit.UI/README.md) |
| 解除安裝時清掉系統通知的登記 | [`DeskKit.UI`](src/DeskKit.UI/README.md) |
| 畫有數字的常駐圖示 | [`DeskKit.UI`](src/DeskKit.UI/README.md) |
| 在 macOS 只在視窗打開時出現在 Dock | [`DeskKit.UI`](src/DeskKit.UI/README.md) |
| 請使用者選檔案 | [`DeskKit.UI`](src/DeskKit.UI/README.md) |
| 顯示一篇有連結、可以選取文字的內文 | [`DeskKit.UI`](src/DeskKit.UI/README.md) |
| 讓使用者用瀏覽器登入別的服務 | [`DeskKit.Core`](src/DeskKit.Core/README.md) |
| 讓程式自己下載新版，下次啟動時換上去 | [`DeskKit.Updates`](src/DeskKit.Updates/README.md) |

[Avalonia](https://avaloniaui.net/) 是畫視窗的函式庫，Windows 和 macOS 用同一份程式碼。沒有畫面的程式只裝 `DeskKit.Core` 就好，不會帶進 Avalonia。

安裝一個套件，會一起裝進來的東西：

| 套件 | 依賴 |
|---|---|
| `DeskKit.Forms` | 無 |
| `DeskKit.Core` | 無 |
| `DeskKit.Platform` | `DeskKit.Core`、`Microsoft.Win32.SystemEvents` |
| `DeskKit.UI` | `DeskKit.Core`、`DeskKit.Forms`、Avalonia（含 Fluent 主題和系統通知）、`CommunityToolkit.Mvvm` |
| `DeskKit.Updates` | `DeskKit.Core`、`Velopack` |

## 安裝

需要 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)。現在只有一種方法：自己打包，再從自己的電腦安裝。五個套件用同一個版本號，一起裝的時候要裝同一版。

### 用自己打包的套件

1. 下載原始碼，打包五個套件：

   ```bash
   git clone https://github.com/Mukula1221/DeskKit.git deskkit
   cd deskkit
   dotnet pack src/DeskKit.Forms -c Release -o artifacts/packages
   dotnet pack src/DeskKit.Core -c Release -o artifacts/packages
   dotnet pack src/DeskKit.Platform -c Release -o artifacts/packages
   dotnet pack src/DeskKit.UI -c Release -o artifacts/packages
   dotnet pack src/DeskKit.Updates -c Release -o artifacts/packages
   ```

2. **一定要先做這一步。** 把 [`samples/DeskKitSample/nuget.config`](samples/DeskKitSample/nuget.config) 複製到自己的專案旁邊。檔案裡有兩個 `../../artifacts` 開頭的路徑，把 `../..` 改成 `deskkit` 資料夾的位置。

   這個設定檔讓 `DeskKit.*` 只從那個資料夾安裝，其他套件只從 nuget.org 安裝。沒有這個檔案的話，NuGet 會去 nuget.org 找 `DeskKit.Core`，可能裝到別人放的。

   .NET SDK 要用 10.0.405 或 10.0.116 以上。之前的版本有漏洞（[CVE-2026-136567](https://github.com/NuGet/NuGet.Client/security/advisories/GHSA-7p37-p796-qhh2)），在某些語言的電腦上，這個設定檔擋不住。用 `dotnet --version` 看版本。

3. 從那個資料夾安裝：

   ```bash
   dotnet add package DeskKit.Core --version 0.13.0
   ```

   找不到套件的話，代表第 2 步的路徑不對。不要改成從 nuget.org 安裝。

改了 DeskKit 之後，再打包一次，自己的專案重新編譯就會用到新的。NuGet 平常看到一樣的版本號會繼續用舊的，所以打包時會順便刪掉 `artifacts/sample-packages` 裡解開的 DeskKit。

### 用範本開新專案

下面的[範例](#先看範例)也是 `dotnet new` 的範本。用範本開的專案已經放好 `nuget.config`，不用照上面第 2 步自己複製。

把 `deskkit` 放在新專案的旁邊，照上面第 1 步打包。要用固定的版本的話，打包前先 `git checkout v0.13.0`。然後在 `deskkit` 的上一層執行：

```bash
dotnet new install deskkit/samples/DeskKitSample
dotnet new deskkit-app -n MyTool
```

- 範例裡的 `DeskKitSample` 全部換成 `MyTool`，包含命名空間、設定檔的資料夾和系統通知的登記名稱。
- `nuget.config` 預設從 `../deskkit/artifacts/packages` 安裝 DeskKit。套件放在別的地方的話，加上 `--deskkit-packages 資料夾`，從新專案的資料夾算起。
- 套件解開之後放在新專案的 `obj/packages`，不放電腦共用的快取。重新打包同一個版本號的 DeskKit 之後，刪掉 `obj/packages` 裡 `deskkit.` 開頭的資料夾，再編譯就會用到新的。
- 範本不要了的話，執行 `dotnet new uninstall`，照它列出的指令移除。

## 先看範例

[`samples/DeskKitSample`](samples/DeskKitSample) 是一支完整的小程式：每 10 秒看一次磁碟剩多少空間，低於門檻就跳系統通知。可以在視窗裡改門檻和外觀。

範例只安裝打包好的套件，沒有參考原始碼，和你自己的專案一樣。先照上面第 1 步打包，再執行：

```bash
dotnet run --project samples/DeskKitSample
```

第一次編譯會重新下載 Avalonia，要等幾分鐘。

每個檔案示範的事：

- `Program.cs`：讓程式同時只執行一個、沒辦法確認的時候怎麼告訴使用者，並打開系統通知。
- `App.axaml.cs`：啟動時建立東西的順序、讀不到設定檔時怎麼辦、再啟動一次時把視窗叫到前面，以及關閉時先等背景工作停下來。
- `DiskCheck.cs`：背景工作怎麼寫，哪些錯誤要重試。
- `SampleSettings.cs`：設定有哪些欄位、怎麼檢查，以及存檔的型別。
- `MainWindow.axaml.cs`：表單、存檔、換外觀，以及通知跳不出來時怎麼告訴使用者。

執行範例會在你的電腦留下這些東西，不要了可以刪掉：

- 設定檔，Windows 上在 `%LOCALAPPDATA%\DeskKitSample`。
- Windows 要有登記才能跳通知，登記在 registry 的 `HKCU\Software\Classes\AppUserModelId\DeskKit.Sample`。
- Windows 自己也會記下這支程式的通知設定，在 `HKCU\Software\Microsoft\Windows\CurrentVersion\Notifications\Settings\DeskKit.Sample`。

## 編譯和測試

```bash
dotnet build DeskKit.slnx
dotnet test --solution DeskKit.slnx
```

要裝 .NET 10 的 SDK，只有 .NET 11 的不行。`global.json` 指定用 10.0，大家和 CI 用的版本才會一樣。

要改 DeskKit 的話，先看 [CONTRIBUTING.md](CONTRIBUTING.md)。

## 支援的系統

Windows 都是指 64 位元。

| 套件 | Windows 11 | Windows 10 22H2 以上 | macOS 14 以上 |
|---|---|---|---|
| `DeskKit.Forms`、`DeskKit.Core`、`DeskKit.UI` | 執行過 | 目標是支援，還沒有試過 | 只跑過自動測試 |
| `DeskKit.Platform` | 執行過 | 目標是支援，還沒有試過 | 只跑過自動測試 |

## 目前的限制

- 只在 Windows 11 上執行過。macOS 只跑過自動測試，還沒有人實際用過。Windows 10 還沒有試過。
- 插件不能帶原生 DLL，也就是不是 .NET 寫的 DLL。
- 畫面不會跟著 Windows 的「文字大小」設定變，因為 Avalonia 12.2.1 不支援。螢幕的縮放比例有效。
- 各個套件自己的限制，寫在各自的 README。

## 其他文件

- [SECURITY.md](SECURITY.md)：怎麼回報漏洞、DeskKit 擋得住什麼、擋不住什麼。
- [CONTRIBUTING.md](CONTRIBUTING.md)：什麼東西可以放進 DeskKit、測試怎麼跑。
- [CHANGELOG.md](CHANGELOG.md)：每一版改了什麼。
- [docs/design.md](docs/design.md)：為什麼這樣設計。

授權是 [MIT](LICENSE)。
