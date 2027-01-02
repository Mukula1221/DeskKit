# 每一版改了什麼

五個套件用同一個版本號。1.0 之前，次版本號增加（例如 0.1 到 0.2）代表可能有不相容的改動，會寫在這裡。

## 0.15.0 - 2027-01-02

git 的 tag 是 `v0.15.0`。

### DeskKit.Forms

- `SettingField.IsHost`：標在填主機的文字欄位上，例如 `mail.example.com` 或 `mail.example.com:993`。使用的程式靠這個知道會連到哪一台，匯入設定前可以列給使用者確認。
- `FieldValues.Host`：讀出主機名稱和 port。名稱是實際連線的寫法，看起來像別的字母的主機會變成 `xn--` 開頭。
- `FormRules.Check` 會檢查標了 `IsHost` 的欄位，格式不對時說「主機的格式不對」。沒有標的文字欄位和以前一樣。

## 0.14.0 - 2027-01-02

git 的 tag 是 `v0.14.0`。

### DeskKit.UI

- `SideNav` 分成上、中、下三塊，用 `SideNavItem.Area` 決定，只有中間會捲動。中間可以有群組（`IsGroup`），名稱是一行小標題，底下不縮排。
- `SideNav.CanCollapse`：選單可以收成只剩圖示，也可以拖右邊改寬度。收合時點群組的圖示，打開小視窗選底下的列。
- `SideNav.Dropped`：使用者把列拖到別的地方，可以一次好幾列。拖動像瀏覽器的分頁：拖的列跟著滑鼠，別的列馬上滑開，放開後滑進空位。拖到展開的群組裡就是放進去。
- `SideNav.PickedItems`、`ClearPicked`：按 Ctrl（macOS 是 ⌘）或 Shift 選起來好幾列，不會換頁。能選的是 `CanDrag` 而且不是群組的。
- `SideNav.MenuRequested`：按右鍵、選單鍵或用手指長按。`Items` 是要對哪些列做事，在選起來的其中一列打開時是全部。
- `SideNav.Rename`、`Renamed`：直接在那一列改名稱。按 Enter，或點視窗裡別的任何地方都算改好。
- 群組的無障礙說明會講裡面有幾項、展開還是收合。
- 換了位置的列會滑過去，收合群組時底下的列也是。
- 設定表單（`FormView`）重新設計：一個欄位一列，名稱在左、控制項在右，勾選改成開關。多選的選項是兩欄開關。要載入或有上下層的是清單，一行一個開關。選項的名稱只有一行，放不下用「…」，提示顯示全名。
- `FormModel` 多一個可以不給的參數 `sectionOf`，把欄位分成好幾張有標題的卡片。`FormView.Footer`、`FooterTemplate` 在第一張卡片下面放按鈕。
- 新的樣式 `Border.settings`、`Border.setting`、`StackPanel.label`：自己的設定畫面也可以畫成一樣的卡片。
- `FormModel.TakeLoadedChoices`：換成新的表單時，載入過的清單留著。
- `FormView.GoToFirstProblem`：表單很長時，捲到第一個有問題的欄位。
- `MessageBar.Show(text)`：沒有按鈕的訊息，例如「已儲存」。
- `CheckBox` 的方框從 20 改成 16。
- 修正：`Entrance.IsOpen` 藏著的時候換了裡面的按鈕，再放出來時按鈕可能疊在一起或跑到外面。

不相容的改動：

- 表單的名稱後面不再寫「（必填）」，改成不是必填的才寫「（選填）」。卡片的 class 從 `fields` 改成 `settings`。
- 拿掉 `SideNavItem.StartsGroup`，改用 `Area`，塊和塊之間自動畫線。
- `Children` 只有 `IsGroup` 的會顯示，而且不再縮排。
- `SideNav` 不再自己改 `SelectedItem`。收合時選到的不變，由群組顯示。選到的那一列被拿掉時，程式要自己改選。

### DeskKit.Forms

- `FormRules.Check` 對沒填的欄位，說明從「必填」改成「還沒填」。

## 0.13.0 - 2027-01-01

git 的 tag 是 `v0.13.0`。

### DeskKit.Core

- `BrowserSignIn`：讓使用者在自己的瀏覽器登入別的服務，拿到通行碼和長期的登入資料。程式看不到使用者的密碼，也不用密鑰。
- `BrowserSignIn.RenewAsync`：用長期的登入資料換新的通行碼，不用使用者再登入一次。

### DeskKit.Forms

- `SettingField.SignIn`：密碼要在瀏覽器登入才拿得到。
- `SettingField.Steps`：填那一欄之前要先做的事，一項一步。
- `FieldChoice.Website`：選了那個選項時，那個服務的網頁。

### DeskKit.UI

- 有 `SignIn` 的欄位畫成「用瀏覽器登入」的按鈕，`FormModel` 多一個可以不給的參數 `signIn`。登入之後改了帳號這類欄位，會請使用者再登入一次。
- `FormModel.RefreshSavedSecrets`：表單打開之後，存著的密碼不能用了時呼叫，「已儲存」和「已登入」才會跟著消失。
- `Steps` 顯示在欄位下面，前面有編號。

## 0.12.0 - 2026-12-31

git 的 tag 是 `v0.12.0`。

### DeskKit.Core

- `RichImage`：內文裡的圖片，內容是已經解開的像素。不收圖檔和網址，所以 `RichTextView` 還是不會連網，也不會解開別人給的圖檔。
- `RichVideo`：內文裡影片的位置，只有名稱。
- 兩個都有 `Key`，程式用來認是哪一個。

### DeskKit.UI

- `RichTextView` 會畫 `RichImage`：照比例縮到這一欄的寬度，最高 480，不放大。Tab 停得到，按了觸發新的 `ImageInvoked`。
- `RichTextView` 會畫 `RichVideo`：有播放圖示的方塊，按了觸發 `VideoInvoked`。怎麼播由程式決定。

## 0.11.0 - 2026-12-30

git 的 tag 是 `v0.11.0`。

### DeskKit.UI

- `Entrance.IsOpen`：浮在內容上面的一條，出現和消失都有動畫，和 `MessageBar` 一樣。變成 false 時往下移並淡出，跑完才藏起來。一開始要自己寫 `IsVisible="False"`。
- 共用樣式 `Border.floating`：浮在內容上面的一條要用的底色、框線、圓角和陰影，內距自己定。
- 修正：`MessageBar` 收起來的最後會閃一下。淡出跑完、還沒藏起來之前，有一格畫成原本的樣子。

## 0.10.0 - 2026-12-30

git 的 tag 是 `v0.10.0`。

### DeskKit.UI

- `ConfirmViewModel.Points`：確認視窗的說明下面可以再列一條一件事的清單，例如新版改了什麼。預設是空的，不顯示。
- 共用樣式 `ItemsControl.points`：同樣的清單放在自己的畫面上，`ItemsSource` 給字串。
- `FadeTransition`：`Opacity` 的漸變，變到一半又改回去時從現在的樣子接著變。Avalonia 的 `DoubleTransition` 會先跳到另一頭再變回來，滑鼠很快掃過一整排時每一個都會閃。

### 修正

- `FormView` 沒有欄位時不畫卡片，原本卡片風格會多一個空的框。`OtherProblems` 照樣顯示。

## 0.9.1 - 2026-12-29

git 的 tag 是 `v0.9.1`。

### 修正

- `ConfirmDialog` 的說明很長時可以捲，視窗最高 560，標題和按鈕一直看得到。原本視窗跟著說明一直變高，按鈕會跑到螢幕外面。

## 0.9.0 - 2026-12-29

git 的 tag 是 `v0.9.0`。

### 樣子會變的地方

程式不用改，畫面會不一樣：

- `TextBox`、`ComboBox`、`CalendarDatePicker` 改成淡框加一條底線。用滑鼠點進 `TextBox` 時只有底線換成主題色，用鍵盤走進去照舊畫一整圈。
- `RadioButton`（沒有加 `chip` 的）、`CalendarDatePicker` 和打開的月曆、`MenuFlyout` 的下一層跟著配色，原本是 Fluent 自己的顏色。`RadioButton` 的焦點外框和 `CheckBox` 一樣，畫在外面。自己畫焦點外框的 `RadioButton`，要設 `FocusAdorner="{x:Null}"`，不然會有兩圈。
- `SideNav` 右邊的數字放進圓角標籤。要放得下一樣長的字，選單要加寬 12 左右。圖示和箭頭的線從 1.7 改成 1.35。
- `MenuFlyout` 裡不能按的項目，圖示跟著字一起變淡。

### 修正

- `RichTextView` 的一段裡只有一部分是粗體時，中文字照自己那一段的粗細。原本會沿用前一段的：中間的粗體不會變粗，開頭的粗體會讓後面整句都變粗。粗體字的每一筆也一樣粗，和 `EvenTextBlock` 一樣。
- `Entrance`：同一個控制項的動畫還沒跑完又播一次時，先停掉前一段。原本新的跑完之後，舊的會從頭再跑一遍，看起來多閃一下。`SideNav` 的直條和 `MessageBar` 也一樣。

### DeskKit.UI

- `Palette.WithAccent`：把主題色換成外面給的顏色，例如每個來源自己的顏色，並調到看得清楚。
- `SideNavItem.HighlightsCount`：數字用主題色底，不用灰底。
- 共用樣式 `Panel.onhover`：加在一排 `Button.flat` 外面，底色已經是淡灰時，按鈕滑過會再深一點。

### DeskKit.Core

- `PlainTextBlocks.LinkLengthAt`：從某個字開始的網址有幾個字，規則和 `Parse` 一樣。給自己拆文字的程式用，例如解析 Markdown。

## 0.8.0 - 2026-12-29

git 的 tag 是 `v0.8.0`。

### 修正

- 深色主題，滑鼠移到 `SideNav` 的一列、`Button.flat`、`chip`，以及簡潔和緊湊風格的 `Button.item` 上，或離開時，不會先閃一下亮灰色。自己的樣式用 `BrushTransition` 漸變底色的話，要換成 `BackgroundTransition` 才不會閃。
- `ConfirmDialog` 的標題每一筆粗細均勻。自己畫面上的粗體字要換成 `EvenTextBlock`。

### DeskKit.UI

- `EvenTextBlock`：粗體字用的 `TextBlock`，用法和樣式都一樣，例如 `<ui:EvenTextBlock Classes="heading" />`。用 `TextBlock` 的話，正黑體的粗體在螢幕縮放 100% 到 150% 時，有的字會特別細，看起來像缺了像素。
- `BackgroundTransition`：底色的漸變，中間的顏色都在前後兩個顏色之間。
- `SideNav` 換到別的列時，左邊的主題色直條從原本那一列滑過去。沒開 `LookManager.Motion` 時照舊直接顯示。

## 0.7.0 - 2026-12-27

git 的 tag 是 `v0.7.0`。macOS 上跳得出通知，也能把程式關進沙箱、自己更新。macOS 只跑過自動測試，還沒有人實際用過。

### 不相容的改動

- 每個系統有自己的主程式索引。`HostUpdates` 的建構式、`HostIndex.Read`、`HostReleases.IndexAddress` 和 `HostReleases.SignatureAddress` 要多給 `HostSystem`，`HostReleases.IndexFileName` 和 `SignatureFileName` 從常數改成方法。Windows 的檔名和格式沒有變，已經裝好的程式照樣收得到更新。
- 打開系統通知改用 `WithToasts`，參數和 `WithAppNotifications` 一樣。Windows 不改也能用，macOS 不改的話通知收不回來。
- `MacSecretStore` 換了存法，讀不到 0.6.0 存的密碼，要請使用者重新輸入。一筆最多 2560 bytes，和 Windows 一樣。名稱不能換行。

### DeskKit.UI

- `ToastService` 在 macOS 收得回已經跳出來的通知，也有按鈕和聲音。
- `ToastService.RequestPermissionAsync`：在 macOS 問使用者能不能跳通知，並回報現在有沒有允許。
- `MenuBarIcon`：畫 macOS 選單列的圖示，字寫在右邊。
- `MacApp`：只在視窗打開時出現在 Dock、不讓 macOS 把背景的計時器放慢、讀「減少動態效果」的設定。

### DeskKit.Platform

- `SeatbeltSandbox`：在 macOS 把程式關進沙箱。
- `MacStartup`：登入時啟動的程式結束之後，它開的程式照樣執行。原本會被 macOS 一起關掉，程式沒辦法重新啟動自己。更新之後要再呼叫一次 `Set(true)` 才會換成新的設定。
- `MacSecretStore` 改用 macOS 內建的 `security` 指令存密碼。原本程式更新之後，每讀一筆密碼 macOS 都會跳視窗，要使用者輸入登入的密碼。

### DeskKit.Updates

- macOS 的程式看 `host-index-macos.json`。索引裡寫著是哪個系統，不一樣就不收。

## 0.6.0 - 2026-12-27

git 的 tag 是 `v0.6.0`。`DeskKit.Platform` 開始支援 macOS。macOS 只跑過自動測試，還沒有人實際用過。

### DeskKit.Platform

- `MacSecretStore`：把密碼存進 macOS 的鑰匙圈。
- `MacStartup`：在 macOS 登入時自動啟動。
- `SingleInstance` 和 `WakeMonitor` 在 macOS 也能用，原本會丟 `PlatformNotSupportedException`。

## 0.5.1 - 2026-12-27

git 的 tag 是 `v0.5.1`。

### 修正

- 更新下載完或失敗時，`HostUpdates.Changed` 最後一次通知讀到的 `Status.Job` 是 `Waiting`。畫面剛好在那時候重讀，會一直停在「等待下載」。現在最後一次通知讀到的就是最後的狀態。

## 0.5.0 - 2026-12-26

git 的 tag 是 `v0.5.0`。這一版都是安全性的修正，建議更新。

### 不相容的改動

- `AppContainerSandbox.Start` 開的程式改放在自己的桌面。原本和使用者在同一個桌面，沙箱裡的程式截得到整個畫面、讀得到剪貼簿、看得到別的視窗的標題，也能監聽鍵盤。會開視窗的程式不能再這樣開，使用者看不到它的視窗。
- `RichLinks.TryCreate` 不接受主機名稱轉不成 `xn--` 寫法的網址。原本 `https://-a.аpple.example`（а 是西里爾字母）會當成連結，`RichLinks.Display` 也照原樣顯示，看不出是假的。

### 修正

- 連結寫成 `//` 加上改變文字方向的字元時，`RichLinks.TryCreate` 會丟 `IndexOutOfRangeException`，整篇內文顯示不出來。現在回傳 false。
- 主機名稱轉不了的網址（例如 `https://ü-.example`），`RichLinks.Display` 會丟 `UriFormatException`，滑鼠移到 `RichTextView` 的連結上就出錯。現在這種網址不是連結，直接呼叫 `Display` 也不會丟例外。
- 網址後面接一長串右括號時，`PlainTextBlocks.Parse` 會卡住：20 萬個字要 6 秒以上，再長一倍時間變成四倍。
- `DisplayText` 和 `MultilineText` 多拿掉幾種看不見的字元，例如 U+2065、U+FFF0 到 U+FFF8。一個字最多留 2 個 ZWJ 或 ZWNJ，原本沒有上限，可以排出看不見的一長串。
- `WindowsSecretStore.DeleteStartingWith` 把 Windows 列出來的密碼從記憶體清掉再放開。

### DeskKit.Core

- `DisplayText.CleanFragment`：整理一句話中間的一小段，空白原樣留著。給解開 Markdown 或 HTML 之後用。

## 0.4.0 - 2026-12-21

git 的 tag 是 `v0.4.0`。

### 不相容的改動

- Avalonia 從 12.2.1 更新到 12.2.2。用 `DeskKit.UI` 的程式，自己裝的 `Avalonia.Desktop` 也要改成 12.2.2，不然還原套件時會因為版本倒退（NU1605）失敗。DeskKit 的程式碼沒有改。

## 0.3.0 - 2026-12-15

git 的 tag 是 `v0.3.0`。

### 不相容的改動

- `HostUpdates.CheckAsync(byUser: true)` 找到新版時不再自己開始下載，`autoDownload` 回傳 true 也一樣。畫面要先問使用者，答應了再呼叫 `Download()`。已經有下載工作時，照樣改成下載最新的版本。背景的檢查不變。

## 0.2.3 - 2026-12-15

git 的 tag 是 `v0.2.3`。

### 更新

- `DeskKit.Platform` 用的 `Microsoft.Win32.SystemEvents` 從 11.0.0 更新到 11.0.1。程式碼沒有改。

## 0.2.2 - 2026-12-14

git 的 tag 是 `v0.2.2`。

### 修正

- `AppContainerSandbox.Start` 開的程式不再拿到目前這支程式的全部環境變數。原本整份帶過去，使用者放在環境變數的密碼或 token，沙箱裡的程式也讀得到。現在只帶 Windows 和 .NET 執行需要的，以及 proxy 設定。沙箱裡的程式需要別的環境變數時，寫在 `environment`。
- macOS 上有插件資料夾的名稱含「:」或「\」時，`PluginLoader.LoadAll` 會丟 `ArgumentException`，其他插件也跟著載入不了。現在只有那個插件不會載入，原因在 `Error`。
- `ToastRegistration.Remove` 在 Windows 以外的系統丟 `PlatformNotSupportedException`，原本是 `NullReferenceException`。

## 0.2.1 - 2026-12-11

git 的 tag 是 `v0.2.1`。

### 修正

- `SideNav` 的圖示對齊了。原本每個圖示各自撐滿 16x16 而且靠左，窄的圖示（例如插頭）會偏左、比例也跑掉。現在整個 24x24 的格子一起縮成 20x20，對準 16x16 那一格的中間，四邊各留 2 的圖示剛好畫滿 16x16。文字位置和列高不變。
## 0.2.0 - 2026-12-10

git 的 tag 是 `v0.2.0`。

### 不相容的改動

- `IToastService` 加了 `ButtonClicked`。自己實作 `IToastService` 的程式要加上這個事件。不能顯示按鈕的話，照樣跳通知，不用觸發。

### DeskKit.Core

- `ToastButton`、`Toast.Buttons`：通知上的按鈕。比較兩則 `Toast` 時，按鈕也照順序比。

### DeskKit.UI

- `ToastService` 在 Windows 的通知上顯示按鈕，最多 5 個。使用者按了按鈕，先收掉那則通知，再觸發 `ButtonClicked`。其他系統照樣跳通知，但是沒有按鈕。

## 0.1.0 - 2026-12-09

第一版。git 的 tag 是 `v0.1.0`。還沒有發布到 nuget.org，要自己打包，步驟在 [README.md](README.md#用自己打包的套件)。

### DeskKit.Forms

- `SettingField`：描述一個設定欄位。有文字、網址、密碼、單選、勾選、多選六種，可以依別的欄位決定要不要顯示。
- `FormRules`：檢查使用者填的內容。
- `FieldValues`：把填好的內容依型別讀出來。
- `FieldChoice.Parent`：選項的上層，多選欄位會照層次縮排。

### DeskKit.Core

- `AtomicFile`：寫檔寫到一半當機或斷電，舊的檔案不會壞。
- `JsonStore<T>`：設定檔。檔案壞掉時改名留著，用預設值繼續。
- `EncryptedFile`、`SecretKey`：加密的檔案和金鑰。每個檔案綁著自己的用途，不能對調。
- `EncryptedJsonFile<T>`、`NewerFileVersionException`：加密的 JSON 檔，記著格式版本。舊版本交給呼叫的程式轉換，檔案比程式新時丟例外，壞掉時改名留著。
- `FileLog`：每天一個檔案的 log，自動刪掉太舊的，大小有上限。
- `ISecretStore`、`MemorySecretStore`：保管密碼的介面，以及測試用的實作。`DeleteStartingWith` 刪掉名稱以某段文字開頭的全部密碼。
- `Supervisor`：讓背景工作一直活著，失敗時重試，要求停止時在時限內停下來。
- `PluginLoader<T>`：從資料夾載入插件，每個插件可以用自己的函式庫版本。資料夾名稱和主檔名稱不同時，用 `Load` 指定主檔名稱。載入失敗的原因是 `PluginLoadException`，中文原因和 .NET 的訊息分開放。
- `MessageChannel`：在一條資料流上收送一則則訊息，有大小上限，同時送不會交錯。
- `DisplayText`：整理外面來的文字再顯示。可以指定最多幾行，例如通知內文的主旨和內文開頭各一行。
- `MultilineText`：整理外面來的整篇內文，保留換行。截斷時告訴你，不加 `…`。
- `RichBlock`、`RichSpan` 和它們的子型別：一篇內文的段落、清單、引用、程式碼、表格和連結。
- `PlainTextBlocks`：把純文字切成段落，網址變成連結。
- `Downloader`、`DownloadException`：只走 https 的下載，有大小和時間上限，可以續傳，比對 SHA-256。
- `SignatureCheck`：確認資料是信任的公鑰簽的，ECDSA P-256 加 SHA-256。
- `SignedIndex`、`IndexProblem`：讀簽過名的 JSON 索引時共用的檢查，例如更新清單。
- `ReleaseAddress`：GitHub Releases 底下的網址。
- `DownloadErrors`：把下載失敗換成給使用者看的原因。
- `WriteErrors`：把寫檔失敗換成給使用者看的原因。
- `FileNames`：判斷 `CON`、`nul.txt` 這種 Windows 的裝置名稱。
- `RichLinks`：檢查網址能不能當連結，以及要給使用者看的網址（中文網域顯示成 `xn--` 開頭）。
- `EncryptedFolder`：一個資料夾裡很多個加密小檔，用名稱存取。
- `IToastService`、`Appearance`：系統通知的介面，以及使用者選的外觀。

### DeskKit.Platform（只有 Windows）

- `WindowsSecretStore`：把密碼存在 Windows 認證管理員。
- `WindowsStartup`：登入時自動啟動。
- `SingleInstance`：同時只執行一個。
- `WakeMonitor`：電腦醒來或網路恢復時通知。
- `AppContainerSandbox`、`SandboxedProcess`：把程式關進 AppContainer 和 job，開放指定資料夾的讀取權限，用只有它連得進來的 named pipe 溝通。

### DeskKit.UI

- `LookManager`：三種風格、深淺色和四種主題色（綠、藍、橘、紫），也可以跟著 Windows 的主題色。
- 共用樣式 `Path.status`：四種狀態圖示，形狀都不一樣，「正常」用綠色。
- 共用樣式 `Button.flat` 加 `accent`、`flush`：字用主題色，以及往左對齊上面的文字。
- 共用樣式 `ToggleButton.chip`：和 `RadioButton.chip` 一樣的外觀，按一下切換。
- `FormModel`、`FormView`：從欄位清單產生設定表單。
- 多選欄位可以巢狀：勾了上層，底下全部跟著勾、不能單獨取消，值只存自己勾的。
- `ToastService`：系統通知。標題一行，內文最多 2 行。
- `ToastRegistration`：解除安裝時刪掉系統通知的登記，可以用登記的程式路徑判斷是不是自己的。
- `BadgeIcon`：畫可以加小字的常駐圖示。
- `TrayMenuLook`：常駐圖示的右鍵選單跟著外觀變。`ColorsFor` 給出選單用的顏色，畫選單項目的圖示。
- 選單照 Windows 11 的樣子：圓角、細框線，滑鼠移過去是淺灰底。
- `FilePicker`：請使用者選檔案，讀寫文字，也可以讀二進位檔（`ReadBytesAsync`）。
- `SideNav`、`SideNavItem`：側邊選單。每一列有圖示、文字、數字，可以有一層子項目並收合，可以只用鍵盤操作。
- `MessageBar`：視窗下方的一行訊息加一個按鈕，幾秒後自動關掉。滑鼠或鍵盤焦點在上面時不關。
- `MessageBar.ActionTip`：按鈕的 tooltip，例如寫上可以代替按鈕的快速鍵。
- `MessageBar` 打開時，螢幕報讀程式會念出訊息。
- `ConfirmDialog`、`ConfirmViewModel`：做了就救不回來的動作之前的「確定要…嗎？」視窗。按 Enter 不會確定。
- 共用樣式 `Border.dialogfooter`：對話框最下面的按鈕區。
- `SideNav.ItemInvoked`：使用者點了一列或按 Enter、空白鍵，點已經選到的那一列也算。
- `RichTextView`：顯示一篇內文，文字可以選取複製，連結可以用鍵盤一個一個走。

### DeskKit.Updates（只有 Windows）

- `HostUpdates`：從 GitHub Releases 抓簽過章的主程式索引，有新版就在背景下載，交給 Velopack 準備好，下次啟動時換上去。
- `VelopackHost`：用 Velopack 準備和換上新版。套件名稱由程式傳入。
- `HostApplyLog`：記換版本的結果。同一版自動換失敗 3 次就不再自動換。
- `DataBackup`：換版本前備份程式指定的資料檔和資料夾。
- `HostUpdateErrors`：把檢查、下載、準備時的錯誤換成給使用者看的原因。
- `VelopackLog`：把 Velopack 的 log 寫進程式的 log 資料夾。

### 範本

- `dotnet new deskkit-app`：從範例開新專案。`--deskkit-packages` 指定 DeskKit 套件的資料夾。

### 已知的限制

- 只在 Windows 11 上執行過，Windows 10 和 macOS 還沒有試過。
- 插件不能帶原生 DLL。
- 畫面不會跟著 Windows 的「文字大小」設定變。
