# 一起改 DeskKit

改大的東西之前，先開 issue 講你要解決什麼問題。可能已經有人在做，或是不適合放進 DeskKit。

安全漏洞不要開 issue，照 [SECURITY.md](SECURITY.md) 私下回報。

## 什麼東西可以放進來

問自己兩個問題，兩個都是「會」才放：

1. **另一個完全不同的桌面程式，會不會想用？** 例如「斷線後重試」會，「某個聊天軟體的登入」不會。
2. **現在就有真的程式會用到嗎？** 不加「以後可能會用到」的選項。

程式、文件和測試都不要提到使用 DeskKit 的產品，或產品串接的系統。

## 依賴規則

| 套件 | 可以用的專案 | 可以用的套件 |
|---|---|---|
| `DeskKit.Forms` | 無 | 無 |
| `DeskKit.Core` | 無 | 無 |
| `DeskKit.Platform` | `DeskKit.Core` | `Microsoft.Win32.SystemEvents` |
| `DeskKit.UI` | `DeskKit.Core`、`DeskKit.Forms` | Avalonia、`CommunityToolkit.Mvvm` |

- 超出這張表，`Architecture.Tests` 會失敗。真的需要新的套件，先開 issue 討論。
- 套件版本寫在 `Directory.Packages.props`，只能用固定的版本，不能寫 `1.*`。
- 只從 nuget.org 下載。任何一個套件有已知漏洞，編譯就會失敗。關掉這些設定的話，`Architecture.Tests` 的 `BuildSettingsTests` 會失敗。
- CI 每天在 Windows 自己跑一次，沒有人改程式也會發現新公布的漏洞。Dependabot 星期一到五每天檢查有沒有新版，會開 PR。
- `samples/DeskKitSample` 的套件版本寫在自己的 `csproj`，Dependabot 不會改。升級 Avalonia 的時候要自己改成一樣的版本，不然 CI 的「編譯範例」會失敗。
- 升級 Avalonia 之後 `BuildStatisticsTests` 失敗的話，是 Avalonia 在編譯時送統計的步驟改名了，或多了一個。照失敗訊息裡的名稱，在 `Directory.Build.targets` 和 `samples/DeskKitSample/Directory.Build.targets` 都加上同名的空 target。

## 編譯和測試

需要 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)。`global.json` 指定用 10.0，只裝 .NET 11 的不行，大家和 CI 用的版本才會一樣。

```bash
dotnet build DeskKit.slnx
dotnet test --solution DeskKit.slnx
```

只跑一部分：

```bash
dotnet test --project tests/DeskKit.Core.Tests
dotnet test --project tests/DeskKit.Core.Tests --filter-class "*SupervisorTests"
```

每個測試專案檢查的事：

- `Architecture.Tests`：依賴規則、安全相關的編譯設定、文件的範例，以及打包好的套件。
- `DeskKit.Forms.Tests`：欄位和檢查規則。
- `DeskKit.Core.Tests`：存檔、log、背景工作和插件。
- `DeskKit.Platform.Tests`：作業系統的功能。Windows 上會用到真正的認證管理員和 registry，macOS 上會用到真正的鑰匙圈。
- `DeskKit.UI.Tests`：畫面。不會真的打開視窗。

`tests/TestPlugins` 是測試用的假插件，不是測試。

**有些測試會略過，這是正常的：**

- 檢查其他作業系統的測試。
- 檢查檔案連結的測試，在 Windows 上需要打開「開發人員模式」，或用系統管理員執行。CI 上不會略過，沒有權限就算失敗。
- 檢查資料夾權限的測試，從 Git Bash 執行可能會略過，因為那樣啟動的程式可以不受權限限制。改用 PowerShell 執行。
- `PackedPackages_AreReadyToPublish`，打包之後才要執行，看下面的發布步驟。

測試要動到 registry、認證管理員或有名稱的系統物件時，用隨機的名稱，而且失敗時也要清乾淨。

`DeskKit.UI.Tests` 會把畫面存成圖，放在 `artifacts/looks`。改了畫面要打開來看，有些問題測試看不出來。

## 寫程式的規則

- 公開的類別和方法都要有 XML 註解：做什麼、什麼時候丟例外、能不能從多個執行緒呼叫。寫給沒看過原始碼的人。
- 其他註解只寫「為什麼」，不要重複程式碼在做什麼。
- 時間一律透過 `TimeProvider`，測試才能自己控制時間。
- 密碼不能出現在 `ToString()`、例外訊息和 log。
- 呼叫 Windows 的函式要加 `[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]`。呼叫 macOS 的函式要寫 `/System/Library/` 開頭的完整路徑。
- 只有某個系統能用的類別要加 `[SupportedOSPlatform]`，兩個系統都能用的就加兩個。
- C# 的警告會讓編譯失敗。XAML 的警告不會，但是也要改掉。不要關掉警告，改掉原因。

## 發現 bug 的時候，先寫測試

順序很重要。先改程式再補測試的話，不知道測試到底有沒有用。

1. **找出最短的重現步驟。** 拿掉一個條件，bug 還在，就代表不需要那個條件。
2. **寫一個測試做同樣的事。** 放在負責那項功能的測試專案。名稱寫「什麼情況」加上「應該怎樣」。
3. **執行，確認會失敗，而且失敗的原因就是這個 bug。** 如果是因為別的原因失敗，測試還沒寫對。
4. **改程式，讓測試通過。**
5. **把剛才的修改還原，確認測試又會失敗，再改回來。**
6. 跑全部的測試。

真的例子：使用者用滾輪捲動設定畫面，滑鼠剛好經過下拉選單，選項就被改掉了。測試叫 `MouseWheel_ScrollsTheForm_AndDoesNotChangeTheChoice`，把滑鼠放在選單上轉動滾輪，再檢查兩件事：選項沒有變，畫面有捲動。修正之前，測試的失敗訊息是選項從 1 變成 2。

不是每次都會發生的 bug，不要靠「多等一下」測試。用假的 `TimeProvider`，或讓測試自己決定兩件事的先後。

## 文件裡的程式碼

README 裡標成 `csharp` 和 `xml` 的程式碼，都要是編譯過的，`Architecture.Tests` 的 `ReadmeTests` 會檢查。

1. 先改真正的程式碼，再抄進 README。縮排和空白行可以不一樣，其他要一模一樣。
2. 從測試專案的 `ReadmeExamples` 抄，要抄完整的範例：所有的 `using`，加上每一段 `#region README`。沒有這種區段就抄整個檔案。
3. 從 `samples/DeskKitSample` 抄，可以只抄連續的幾行，但是要抄到一句結束。
4. 程式碼前後各放一行三個反引號，開頭那行接著寫 `csharp`、`xml`、`bash` 或 `text`。Markdown 還有其他寫法，測試會擋下來。

`bash` 和 `text` 的內容不會檢查，所以不要把 C# 標成這兩種。

文件用繁體中文。先講結論，句子短一點。技術名詞保留英文，不常見的第一次出現時解釋一下。

## commit 和 PR

- 從 `main` 開新的分支。一個 PR 只做一件事。
- commit 訊息的開頭寫種類，後面寫使用的人會看到什麼改變：

  ```text
  feat: DeskKit.Core 加入背景工作的重試與停止
  fix: 必填的多選一個都沒選時，檢查會找到
  ```

- 種類有 `feat` 新功能、`fix` 修 bug、`docs` 文件、`test` 測試、`chore` 其他。
- 使用的人會受影響的改動，同時寫進 [CHANGELOG.md](CHANGELOG.md)。
- 不要 commit 密碼、真實的帳號、公司內部的網址，也不要產生 NuGet 的 lock file。

## 版本

- 五個套件用同一個版本號，寫在 `src/Directory.Build.props`。
- 1.0 之前，次版本號增加（0.1 到 0.2）代表可能有不相容的改動。只修 bug 就增加最後一個數字。
- 拿掉或改變公開的方法、改變存檔的格式，都算不相容。
- **`DeskKit.Forms` 比其他三個嚴格：只能增加，不能改變或拿掉。** 主程式和插件可能是不同人在不同時候編譯的，兩邊用 `SettingField` 這些型別交換欄位清單，執行時只會有主程式那一份。改了或拿掉一個成員，以前編譯的插件就不能用，而且到執行的時候才知道。
  - 可以加新的類別、新的 `init` 屬性和新的方法。新的屬性要有預設值，舊插件不會設定它。
  - 不能替 `record` 的位置參數加一個或改順序，建構式會變成另一個。
  - `FieldKind` 只能加在最後面，因為編譯過的插件裡存的是數字。

## 發布前的檢查

1. 改版本號，包含 `samples/DeskKitSample/DeskKitSample.csproj` 裡 DeskKit 的版本。
2. 刪掉 `artifacts/packages`，才不會混到舊的套件。
3. 打包五個套件，指令在 [README.md](README.md#用自己打包的套件)。
4. 掃描打包好的套件：

   ```bash
   dotnet test --project tests/Architecture.Tests --explicit on --filter-method "*PackedPackages*"
   ```

   會檢查這些事：
   - 每個檔案裡有沒有你的帳號名稱、家目錄和 repo 的路徑，包含短檔名（例如 `PROGRA~1`）和 Git Bash 的寫法。
   - 每個檔案裡有沒有任何人的家目錄，也就是 `C:\Users\`、`/Users/` 或 `/home/` 底下的路徑。
   - 授權、README、用途、repo 網址和依賴對不對。

   會誤報的情況：帳號剛好是常見的英文字，或文件裡有 `https://example.com/users/1` 這種網址。看訊息列出的檔案再判斷。

   **檢查不到的：套件裡壓縮過的內容**，例如圖片或另一個壓縮檔。要放這種檔案進套件，先自己打開看過。

5. 編譯並執行範例，確認套件真的能用：

   ```bash
   dotnet run --project samples/DeskKitSample
   ```

CI 每次都會做第 3 步到第 5 步，只是不會執行範例的視窗。

## 第一次發布

nuget.org 上的名稱是先到先得。先公開 repo 的話，別人可以搶先用 `DeskKit.Core` 這個名稱放惡意的套件，照著文件做的人就會裝到。所以順序不能反過來：

1. 做完上面的檢查。
2. 把五個套件都發布到 nuget.org。發布之後，從 nuget.org 的網頁確認擁有者是自己。
3. 改這些地方，改完再跑一次 `Architecture.Tests`：
   - `README.md` 最上面的提醒，拿掉「nuget.org 上現在沒有 DeskKit 的套件」。
   - `README.md` 的「安裝」，加上從 nuget.org 安裝的指令，並拿掉「現在只有一種方法」。
   - `README.md` 的「用自己打包的套件」留著，改 DeskKit 的人會用到。拿掉「可能裝到別人放的」和「不要改成從 nuget.org 安裝」這兩句。
   - `CHANGELOG.md` 拿掉「還沒有發布到 nuget.org」那一句。
4. 最後才公開 repo 和告訴別人。

五個套件自己的 README 不用改，裡面只有連到上面那個「安裝」的連結。那些檔案在套件裡，發布之後就不能改了，所以不要在裡面寫現在有沒有發布。
