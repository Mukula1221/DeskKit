# DeskKit.UI

Avalonia 桌面程式的畫面：三種風格和配色、依欄位清單產生的設定表單、系統通知、常駐圖示，以及選擇檔案。[Avalonia](https://avaloniaui.net/) 是畫視窗的函式庫，Windows 和 macOS 用同一份程式碼。

## 安裝

先看 [DeskKit 的安裝說明](https://github.com/Mukula1221/DeskKit#安裝)，那裡會說現在要從哪裡裝。裝好之後再加上 `Avalonia.Desktop`，它負責在桌面上打開視窗，版本要和 Avalonia 一樣：

```bash
dotnet add package Avalonia.Desktop --version 12.2.2
```

裝 `DeskKit.UI` 會一起裝進 `DeskKit.Core`、`DeskKit.Forms`、Avalonia 12.2.2 和 `CommunityToolkit.Mvvm`。

## 完整的程式

[`samples/DeskKitSample`](https://github.com/Mukula1221/DeskKit/tree/HEAD/samples/DeskKitSample) 是可以直接執行的程式，有表單、存檔、換外觀、通知，以及正確的關閉順序。下面是各個功能分開的說明。

## 外觀

先把樣式加進 `App.axaml`，放在 `FluentTheme` 後面。漏掉的話顏色會變，但是下面表格裡的樣式都沒有作用，也沒有錯誤訊息。

```xml
<Application.Styles>
  <FluentTheme />
  <StyleInclude Source="avares://DeskKit.UI/Look/Styles.axaml" />
</Application.Styles>
```

再替每個視窗建立一個 `LookManager`，用 `Apply` 換外觀。有兩個視窗就建立兩個，用 `ShowDialog` 打開的視窗也算。下拉選單這種從視窗裡打開的小視窗不用，會跟著視窗變。

**`LookManager` 一定要在 `InitializeComponent()` 之後建立。** 載入 XAML 可能會換掉視窗的資源，先建立的話顏色會跟著不見，而且沒有錯誤訊息。下面的表單範例有示範。

可以選的外觀：

| 項目 | 可以選 |
|---|---|
| 風格 `LookStyle` | `Cards` 卡片、`Lines` 只有分隔線、`Compact` 一行一則 |
| 明暗 `ColorMode` | `System` 跟著系統、`Light` 淺色、`Dark` 深色 |
| 主題色 `AccentColor` | `Teal` 綠、`Blue` 藍、`Coral` 橘、`Purple` 紫、`System` 跟著 Windows |

樣式用 class 指定，例如 `<Button Classes="primary" />`：

| 樣式 | 用在哪裡 |
|---|---|
| `Button.primary` | 主要按鈕，一個畫面通常只有一個 |
| `Button`（不加 class） | 一般按鈕，卡片色的底加細框，例如對話框的「取消」、表單的「測試連線」 |
| `Button.flat` | 沒有底色的次要按鈕，可以再加 `accent`（字用主題色）或 `flush`（往左對齊文字） |
| `RadioButton.chip` | 幾個選一個的小標籤 |
| `ToggleButton.chip` | 和 `RadioButton.chip` 一樣的小標籤，按一下開、再按一下關 |
| `Button.item` | 清單裡的一列，樣子跟著風格變 |
| `Border.tile` | 一列左邊的圖示底色，圖示用 `Viewbox` 包起來 |
| `TextBlock.heading` | 畫面的大標題 |
| `TextBlock.subheading` | 一頁裡分區塊的標題 |
| `TextBlock.title` | 一列的標題，太長會用 … 結尾 |
| `TextBlock.preview` | 一列的內容，太長會用 … 結尾 |
| `TextBlock.caption` | 小字說明，例如時間 |
| `ItemsControl.points` | 一條一件事的清單，`ItemsSource` 給字串，例如新版改了什麼。前面的圓點會自己加，換行之後和第一行對齊 |
| `Path.status` | 狀態圖示，再加 `ok`（綠色實心圓）、`idle`（空心圓）、`attention`（驚嘆號）或 `notloaded`（叉叉） |

- 和 `primary` 按鈕並排的次要按鈕，用一般按鈕，不用扁平按鈕。
- 旁邊都是文字的扁平按鈕，加 `accent`。灰色的字看不出可以按。
- 一欄裡最左邊的扁平按鈕，加 `flush`，按鈕上的字會和上面的文字對齊。和別的按鈕並排時，只有第一顆加。
  - 按鈕在輸入框下面時不加，不加的話字剛好和框裡的字對齊。
  - 按鈕在每一列左邊有圖示的清單下面時也不加，不加的話字剛好和清單的圖示對齊。
- `flush` 的按鈕會往左伸出 12，按下去的底色和焦點外框也在伸出去的地方。放在 `ScrollViewer` 裡時，內容左邊要留 12 以上。`ContentControl`、`UserControl` 這類有樣板的控制項預設會切掉超出範圍的部分。按鈕伸出去的地方超出它們的話，要在它們身上設 `ClipToBounds="False"`。
- `Button.item` 裡的 `title` 和 `preview` 要放在同一個 `DockPanel`，`Compact` 風格才能排成一行。
- 粗體的字用 `ui:EvenTextBlock`，用法和樣式都和 `TextBlock` 一樣，例如 `<ui:EvenTextBlock Classes="heading" Text="設定" />`。`heading`、`subheading`、`title` 都是粗體。用 `TextBlock` 的話，Windows 會把正黑體粗體的每一筆湊成整數像素，螢幕縮放 100% 到 150% 時有的字會特別細，看起來像缺了像素。
- 自己畫的東西用 `{DynamicResource DeskKitPanelBrush}` 這類顏色，會跟著外觀變。名稱寫在 `LookManager` 的說明。
- Fluent 的 `Button`、`TextBox`、`ComboBox`、`CheckBox`、`RadioButton`、`ToggleSwitch`、`CalendarDatePicker`、`MenuFlyout` 和捲軸也會跟著配色，不用指定樣式。**其他 Fluent 控制項還是原本的顏色**，例如 `Slider`。
- `TextBox`、`ComboBox`、`CalendarDatePicker` 四周是淡框，底下一條深一點的線。用滑鼠點進 `TextBox` 時只有底線換成主題色，用鍵盤走進去才畫一整圈。
- 視窗外觀的兩個開關，預設都關：
  - `LookManager.Motion`：轉場動畫。程式用 `DeskKit.Platform` 的 `ClientAreaAnimation` 讀 Windows「動畫效果」的設定，跟著開關。
  - `LookManager.Mica`：視窗底色用 Windows 11 的 Mica 材質。自己畫底色的地方會蓋住 Mica，要透出來的地方不要畫底色。
- 東西變成看得到時要進場動畫，加 `look:Entrance.Kind="Up"`（換頁）或 `FromRight`、`FromLeft`、`Fade`。清單整份換掉這種不是切換可見的，在程式裡呼叫 `Entrance.Play`。沒開 `Motion` 時什麼都不做。
- 自己寫底色的漸變時用 `<look:BackgroundTransition Property="Background" Duration="0:0:0.083" />`，不要用 Avalonia 的 `BrushTransition`。`BrushTransition` 從 `Transparent` 變成別的顏色時，中間是半透明的亮灰，深色主題會先閃一下。
- `Opacity` 的漸變用 `<look:FadeTransition Property="Opacity" Duration="0:0:0.25" />`，不要用 Avalonia 的 `DoubleTransition`。`DoubleTransition` 剛要變就改回去時，會先跳到另一頭再變回來，滑鼠很快掃過一整排時每一個都會閃。
- 切換頁面的選單用 `RadioButton.chip.nav`：選到的那一列是灰底加左邊主題色直條。篩選這種「開著、關著」的選項用 `chip`，選到是主題色淡底。
- **不支援可以打字的 `ComboBox`（`IsEditable`）。** 用鍵盤移到上面的時候沒有焦點外框，看不出現在在哪裡。
- 文字固定用灰階平滑，不會照 Windows 的 ClearType 設定，因為彩色平滑會讓小字帶一點橘色或藍色。
- `CheckBox`、`RadioButton` 和 `ToggleSwitch` 的焦點外框會超出控制項 4 個單位。放在 `ScrollViewer` 裡時，內容四周要留 4 以上，外框才不會被切掉。自己畫焦點外框的 `RadioButton`，要設 `FocusAdorner="{x:Null}"`，不然會有兩圈。
- 一排 `Button.flat` 放在已經是淡灰底的地方時（例如滑鼠移過去的那一列），外面的 `Panel` 加 class `onhover`，按鈕滑過時會再深一點，看得出停在哪一個。
- 外面給的顏色用 `Palette.WithAccent(look.Colors, color)` 調到看得清楚，例如每個來源自己的顏色。回傳的 `Accent` 畫圖示和文字，`AccentBackground` 當淡底。

## 設定表單

欄位清單寫在 [DeskKit.Forms](https://github.com/Mukula1221/DeskKit/blob/HEAD/src/DeskKit.Forms/README.md)。`FormModel` 記住使用者填了什麼，`FormView` 畫出來。

`SettingsWindow.axaml`：

```xml
<Window xmlns="https://github.com/avaloniaui"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        xmlns:forms="using:DeskKit.UI.Forms"
        x:Class="MyApp.SettingsWindow"
        x:ClassModifier="internal"
        x:DataType="forms:FormModel"
        Title="設定" Width="520" Height="600">

  <DockPanel>
    <StackPanel DockPanel.Dock="Bottom" Orientation="Horizontal" Spacing="8" Margin="24,12">
      <Button Classes="primary" Content="儲存" IsEnabled="{Binding HasChanges}" Click="OnSaveClick" />
      <Button Content="放棄修改" IsEnabled="{Binding HasChanges}" Click="OnDiscardClick" />
    </StackPanel>
    <ScrollViewer>
      <forms:FormView Margin="24,20" />
    </ScrollViewer>
  </DockPanel>
</Window>
```

`SettingsWindow.axaml.cs`：

```csharp
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using DeskKit.Core.Look;
using DeskKit.Core.Secrets;
using DeskKit.Core.Storage;
using DeskKit.Forms;
using DeskKit.UI.Forms;
using DeskKit.UI.Look;

namespace MyApp;

internal sealed record Settings(IReadOnlyDictionary<string, string> Values, Appearance Look, FieldChoice? Room = null);

// 向伺服器要聊天室的清單
internal delegate Task<IReadOnlyList<FieldChoice>> LoadRooms(Uri server, string password, CancellationToken cancelled);

internal sealed partial class SettingsWindow : Window
{
    private static readonly SettingField[] Fields =
    [
        new("server", "伺服器網址", FieldKind.Url) { IsRequired = true },
        new("password", "密碼", FieldKind.Secret) { IsRequired = true },
        new("room", "聊天室", FieldKind.Choice) { LoadsChoices = true },
    ];

    private readonly JsonStore<Settings> _settings;
    private readonly ISecretStore _secrets;
    private readonly LoadRooms _loadRooms;
    private IReadOnlyDictionary<string, string> _shown = new Dictionary<string, string>();
    private IReadOnlyList<FieldChoice> _loadedRooms = [];

    public SettingsWindow(JsonStore<Settings> settings, ISecretStore secrets, LoadRooms loadRooms)
    {
        InitializeComponent();
        _settings = settings;
        _secrets = secrets;
        _loadRooms = loadRooms;

        // 一定要在 InitializeComponent 之後，不然顏色可能會不見，而且沒有錯誤訊息
        new LookManager(this).Apply(settings.Current.Look);
        ShowSavedSettings();
    }

    protected override void OnClosed(EventArgs e)
    {
        // 沒有儲存就關掉視窗，輸入過的密碼也要清掉，不然會留在記憶體裡
        ((FormModel)DataContext!).ForgetTypedSecrets();
        base.OnClosed(e);
    }

    // FormView 沒有自己的 DataContext，所以會用視窗的
    private void ShowSavedSettings()
    {
        _shown = _settings.Current.Values;

        // 設定裡只有聊天室的代號。把存過的名稱也給表單，還沒按「載入清單」的時候看到的才是名稱
        FieldChoice[] knownRooms = _settings.Current.Room is { } room ? [room] : [];
        var fields = Fields.Select(f => f.Key == "room" ? f with { Choices = knownRooms } : f).ToList();
        DataContext = new FormModel(fields, _shown, hasSavedSecret: HasSavedSecret, loadChoices: LoadChoicesAsync);
    }

    // 密碼的名稱包含伺服器，例如 password@chat.example.com:443。換了伺服器就是另一個名稱，
    // 所以匯入別人給的設定檔，或網址被改掉的時候，存過的密碼不會送到新的伺服器。
    // 連線的程式也要用這個方法，拿存好的設定去找密碼
    internal static string? SecretName(string field, IReadOnlyDictionary<string, string> values)
    {
        try
        {
            var server = new FieldValues(values, readSecret: _ => null).Url("server");
            return $"{field}@{server.IdnHost}:{server.Port}";
        }
        catch (FormatException)
        {
            return null; // 網址還沒填好，不知道是哪一台伺服器
        }
    }

    // values 是表單裡現在填的，不是存過的設定
    private string? ReadSecret(string field, IReadOnlyDictionary<string, string> values) =>
        SecretName(field, values) is { } name ? _secrets.Read(name) : null;

    // 表單只需要知道有沒有存過，不會拿到密碼
    private bool HasSavedSecret(string field, IReadOnlyDictionary<string, string> values)
    {
        try
        {
            return ReadSecret(field, values) is not null;
        }
        catch (Win32Exception)
        {
            return false; // 讀不到，當作沒有存過，請使用者重新輸入
        }
    }

    // 使用者按「載入清單」時呼叫。丟例外的話，訊息會顯示在欄位下面
    private async Task<IReadOnlyList<FieldChoice>> LoadChoicesAsync(string field, CancellationToken cancelled)
    {
        var form = (FormModel)DataContext!;
        var values = new FieldValues(form.Values, readSecret: key => form.TypedSecrets.GetValueOrDefault(key) ?? ReadSecret(key, form.Values));
        if (SecretName("password", form.Values) is null || values.Secret("password") is not { } password)
            throw new InvalidOperationException("要先填好伺服器網址和密碼。");

        return _loadedRooms = await _loadRooms(values.Url("server"), password, cancelled);
    }

    private void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        var form = (FormModel)DataContext!;

        // 這次有輸入密碼，或這一台伺服器以前存過，都算有填
        var problems = FormRules.Check(Fields, form.Values, field => form.TypedSecrets.ContainsKey(field) || HasSavedSecret(field, form.Values));
        if (problems.Count == 0 && Save(form) is { } reason)
            problems = [new FieldProblem("", $"沒有全部存好。{reason}")];

        form.ShowProblems(problems);
        if (problems.Count > 0)
            return;

        // 存好之後：先清掉輸入過的密碼，再用存好的值建立新的表單，HasChanges 才會變回 false
        form.ForgetTypedSecrets();
        ShowSavedSettings();
    }

    // 全部存好就回傳 null，不然回傳給使用者看的原因
    private string? Save(FormModel form)
    {
        try
        {
            // 先存密碼。密碼太長的話，再按幾次儲存都一樣，要在改到設定之前就停下來。
            // 設定寫不進去，通常是別的程式暫時開著檔案，再按一次儲存就好
            foreach (var (field, secret) in form.TypedSecrets)
                _secrets.Write(SecretName(field, form.Values)!, secret); // 網址檢查過了，所以一定有名稱

            var room = _loadedRooms.Append(_settings.Current.Room).FirstOrDefault(r => r?.Value == form.Values["room"]);
            _settings.Update(old => old with { Values = form.Values, Room = room });

            // 換了伺服器，舊伺服器的密碼就用不到了。要等設定存好才能刪，不然存不成功的時候，舊的設定會少了密碼
            var oldName = SecretName("password", _shown);
            if (oldName is not null && oldName != SecretName("password", form.Values))
                _secrets.Delete(oldName);
            return null;
        }
        catch (ArgumentException)
        {
            return "密碼太長，或有不能存的字元。"; // 不顯示例外的訊息，畫面上才不可能出現密碼
        }
        catch (Exception error) when (error is Win32Exception or IOException or UnauthorizedAccessException)
        {
            return error.Message;
        }
    }

    private void OnDiscardClick(object? sender, RoutedEventArgs e)
    {
        ((FormModel)DataContext!).ForgetTypedSecrets();
        ShowSavedSettings();
    }
}
```

建立這個視窗要給三樣東西：

- `JsonStore<Settings>` 存設定，看 [DeskKit.Core](https://github.com/Mukula1221/DeskKit/blob/HEAD/src/DeskKit.Core/README.md)。
- `ISecretStore` 存密碼，Windows 上用 [DeskKit.Platform](https://github.com/Mukula1221/DeskKit/blob/HEAD/src/DeskKit.Platform/README.md) 的 `WindowsSecretStore`，macOS 上用 `MacSecretStore`。
- 向伺服器要聊天室清單的方法，這要自己寫。收到的密碼一定是那一台伺服器的。

一個欄位一列，名稱和說明在左邊，輸入框、下拉選單或開關在右邊。窄於 420 時，輸入框和下拉選單換到名稱下面。多選的選項在名稱下面排成兩欄開關，窄於 420 時是一欄。要載入的（`LoadsChoices`）和有上下層的（`FieldChoice.Parent`）是清單，一行一個開關。要載入的在名稱右邊有「載入清單」，還沒載入時只列出選過的。清單太長時在裡面捲動。選項的名稱一行放不下就用「…」，滑鼠移上去看得到全名。

- **分成好幾張卡片**：給 `FormModel` 的 `sectionOf`，回傳欄位所在卡片的標題，例如 `f => f.Key is "server" or "password" ? "連線" : "通知"`。不給的話是一張沒有標題的卡片。
- **在卡片裡放按鈕**：`FormView.Footer` 放資料，`FooterTemplate` 決定怎麼畫，會出現在第一張卡片的最下面一列，例如「測試連線」。
- **換成新的表單**：存好之後重新建立 `FormModel` 的話，先呼叫 `next.TakeLoadedChoices(old)`，載入過的清單會留著。
- **必填**：畫面上只標「（選填）」，沒填的用 `FormRules.Check` 找出來，會在那一列寫「還沒填」。螢幕報讀程式念得到「（必填）」。
- **自己的設定畫面**也可以用同樣的卡片：外面 `Border.settings`，裡面一項一個 `Border.setting`，名稱和說明放在 `StackPanel.label`。

`FormModel` 的函式：

| 參數 | 做什麼 | 沒有這種欄位的時候給 |
|---|---|---|
| `hasSavedSecret` | 告訴表單某個密碼欄位，在現在填的內容下有沒有存過密碼 | `(_, _) => false` |
| `loadChoices` | 取得 `LoadsChoices` 欄位的選項 | `(_, _) => throw new NotSupportedException()`，不會被呼叫 |
| `signIn` | 讓使用者用瀏覽器登入 `SignIn` 欄位的服務，回傳要存起來的登入資料 | 不用給 |
| `sectionOf` | 欄位要放在哪一張卡片，回傳標題 | 不用給 |

### 密碼要跟著伺服器

**不要只用欄位名稱存密碼。** 使用者匯入別人給的設定檔，裡面的伺服器網址可能被改過。密碼只叫 `password` 的話，程式會把存過的密碼送到那一台伺服器。

範例的 `SecretName` 把伺服器的主機和 port 放進名稱，例如 `password@chat.example.com:443`。所以：

- 表單、檢查、存檔和載入清單，都是用表單裡現在填的伺服器去找密碼。換了伺服器就找不到，會顯示「還沒填」。
- 使用者改網址的時候，「已儲存，要換才需要輸入」會跟著消失，改回來又會出現。使用者每次改了密碼以外的欄位，表單都會重新呼叫 `hasSavedSecret`，所以這個函式要很快返回，也不要丟例外。
- 換了伺服器並存好之後，刪掉舊伺服器的密碼。匯入設定檔的程式也要記得刪，不然舊密碼會一直留在密碼庫。
- 連線的程式也要呼叫 `SecretName`，拿存好的設定去找密碼。讀不到就請使用者輸入，不要改用別的名稱找。
- 同一台伺服器可以用不同帳號登入的話，把帳號也放進名稱。

### 用瀏覽器登入的密碼

欄位有 `SignIn` 時，表單畫的是「用瀏覽器登入」的按鈕，按了呼叫 `signIn`。你在裡面用 DeskKit.Core 的 `BrowserSignIn` 登入，回傳 `RefreshToken`。

- 回傳的東西和使用者打的密碼一樣，放在 `TypedSecrets`，按儲存才存。
- 等的時候可以取消。表單從畫面上拿掉也會取消。
- 登入之後改了帳號、網址或程式編號，表單會丟掉登入資料，請使用者再登入一次。
- 沒有登入成功時丟例外，訊息直接顯示在欄位下面，所以要寫給使用者看。

### 載入的選項要記住名稱

設定裡只存選項的值，通常是一串代號。存好之後會建立新的表單，載入過的清單就不見了，使用者只看得到代號。

範例把選過的聊天室（`FieldChoice`，有值也有名稱）存在 `Settings.Room`，建立表單的時候放進那個欄位的 `Choices`。多選也是一樣，把選過的每一項都存起來。之後重新載入清單，會換成新載入的名稱，位置不變。

只存現在選的就好。放進 `Choices` 的選項，在伺服器上刪掉了也還是會出現在表單裡。

### 存檔和關閉

- **存好之後**，呼叫 `ForgetTypedSecrets()`，再建立新的 `FormModel`。`HasChanges` 是和建立的時候比，不換的話儲存按鈕會一直可以按。
- **放棄修改或關掉視窗時**，也要呼叫 `ForgetTypedSecrets()`。
- **存檔可能失敗**，要接住例外並告訴使用者，不然程式會結束。例如別的程式正開著設定檔，或密碼超過 Windows 的上限。
- **先存密碼，再存設定。** 密碼不能存的話，設定還沒有動到，使用者改好再存就好。設定寫不進去的話，新的密碼已經存了，設定還是舊的，所以畫面要留著使用者填的內容，讓他再按一次儲存。
- **存密碼失敗時，不要顯示 `ArgumentException` 的訊息。** 自己寫一句說明，畫面上才不可能出現密碼。
- 密碼不會放進 `Values`，只有這次輸入的在 `TypedSecrets`。使用者沒有輸入，代表沿用以前存的。
- 密碼欄位不能複製、不能復原，也不經過輸入法。
- 表單自己不會捲動，通常放進 `ScrollViewer`。表單很長的話，`ShowProblems` 之後呼叫 `FormView.GoToFirstProblem()`，捲到第一個有問題的欄位。
- `loadChoices` 在畫面執行緒上呼叫，要等的事情用 `await` 或 `Task.Run`。
- 載入的清單最多 10,000 個。超過的話表單會說明有幾個，選項維持原樣。

## 側邊選單

`SideNav` 是視窗左邊切換頁面的選單，顏色和 `RadioButton.chip` 一樣。每一列是一個 `SideNavItem`，有圖示、文字和右邊的數字標籤。分成上、中、下三塊，中間可以有群組。整個選單可以收成只剩圖示。

下面是筆記程式的選單：「全部筆記」固定在上面，中間是「資料夾」群組（底下有「工作」和「生活」）和「封存」，「設定」固定在下面。

```csharp
using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using DeskKit.UI;

namespace MyApp;

// 筆記程式左邊的選單。視窗裡這樣放：<ui:SideNav Items="{Binding Menu.Items}" SelectedItem="{Binding Menu.Selected}" />
internal sealed class NotesMenu : ObservableObject
{
    private SideNavItem? _selected;

    public NotesMenu()
    {
        // 圖示是線條，照 24x24 的座標畫
        All = new SideNavItem("all", "全部筆記")
        {
            Icon = Geometry.Parse("M6 3h9l4 4v14H6z M9 11h7 M9 15h7"), Area = SideNavArea.Top,
        };
        Folders = new SideNavItem("folders", "資料夾") { IsGroup = true, Children = { new("work", "工作"), new("life", "生活") } };
        Items =
        [
            All,
            Folders,
            new("archive", "封存") { Icon = Geometry.Parse("M3 4h18v4H3z M5 8v12h14V8 M10 12h4") },
            new("settings", "設定") { Icon = Geometry.Parse("M12 8.5a3.5 3.5 0 1 0 0 7a3.5 3.5 0 1 0 0-7z M12 2.5v3 M12 18.5v3 M2.5 12h3 M18.5 12h3"), Area = SideNavArea.Bottom },
        ];
        _selected = All;
    }

    public SideNavItem All { get; }

    public SideNavItem Folders { get; }

    // 要用 ObservableCollection，加減列才會馬上顯示
    public ObservableCollection<SideNavItem> Items { get; }

    // 使用者點了別的列，或用鍵盤移動，選單都會改這裡
    public SideNavItem? Selected
    {
        get => _selected;
        set => SetProperty(ref _selected, value);
    }

    // 數字是 0 的資料夾不顯示數字
    public void ShowCounts(IReadOnlyDictionary<string, int> notesInFolder)
    {
        foreach (var folder in Folders.Children)
            folder.Count = notesInFolder.GetValueOrDefault(folder.Key);
        All.Count = Folders.Count = notesInFolder.Values.Sum();
    }
}
```

XAML 裡要先加 `xmlns:ui="using:DeskKit.UI"`。`SelectedItem` 不用指定 `Mode` 就是雙向綁定。

**選到哪一列**

- 使用者點了或用鍵盤移動，`SelectedItem` 會跟著變。點群組的名稱是選取群組，按箭頭只收合或展開。
- 使用者點了一列、或在一列上按 Enter 或空白鍵，會觸發 `ItemInvoked`，點已經選到的那一列也會。用上下鍵移動不會。例如右邊開著一封信的內文時，再點一次「收件匣」要回到清單，就接這個事件。
- 選到的列在收合的群組裡時，`SelectedItem` 不變，由群組顯示成選到的樣子。
- 選單不會自己改選別的列。選到的那一列從選單拿掉時，由程式決定改選哪一列。

**區塊和群組**

- `Area` 決定放在上、中、下哪一塊，塊和塊之間自動畫一條線。列多到放不下時，只有中間會捲動。選單要放在有高度限制的地方，例如 `DockPanel` 的左邊。
- `IsGroup = true` 的是群組：名稱是一行小標題，`Children` 列在底下，不縮排。只畫一層。
- 群組的 `Count` 只在收合時顯示，要自己加總。
- 群組後面接著不在群組裡的列時，中間會有一條線。

**收成只剩圖示**

- 設 `CanCollapse="True"`，左上角會有收合的按鈕，右邊可以拖動改寬度。寬度由選單自己決定，外面不要設 `Width`，左右也不要留空白。
- `IsCollapsed` 和 `PaneWidth` 都是雙向綁定，直接存起來就能記住。`PaneWidth` 在使用者放開之後才變。
- 視窗變窄時，用 `WidthLimit` 讓選單暫時讓出位置，`PaneWidth` 不會變。
- 收合時群組只剩圖示，所以群組也要設 `Icon`。點了打開小視窗，列出底下的每一列。小視窗畫在同一個視窗裡。

**拖動、改名和選單**

- `CanDrag = true` 的列，使用者按住 0.3 秒之後可以拖。放開時觸發 `Dropped`，寫著放在哪一列的前面、後面或裡面。選單自己不會改資料，由程式改 `Items` 和 `Children`。
- 呼叫 `Rename(item)` 讓使用者直接在那一列打字，改好觸發 `Renamed`。
- 按右鍵、選單鍵或用手指長按時觸發 `MenuRequested`，由程式打開選單。拖動做得到的事，選單裡也要有，只用鍵盤的人才做得到。

**畫面**

- `Text`、`Count`、`Icon` 和 `Children` 改了，畫面馬上跟著變。要在畫面執行緒改。
- `Count` 是 0 或負數不顯示，超過 999 顯示 `999+`。數字放在灰底的圓角標籤裡，最重要的那一列可以設 `HighlightsCount = true` 換成主題色底。收合時數字疊在圖示的右上角，超過 99 顯示 `99+`。
- 圖示用這一列的文字顏色畫，等比例縮放到 16x16。線的粗細固定，所以圖示要是線條，不要填滿。
- 文字太長會用 … 截掉，滑鼠移上去看得到全名。收合時滑鼠移上去看得到名稱和數字。
- 選到別的列時，左邊的主題色直條從原本那一列滑過去。換了位置的列也是滑過去。沒開 `Motion` 時直接顯示在新的位置。

**鍵盤和螢幕報讀**

- 整個選單只是一個 Tab 停留點，按 Tab 進來會停在選到的那一列。有收合的按鈕和右邊的邊線時，那兩個各是一個，在邊線上用左右鍵改寬度。
- 上下鍵在看得到的列之間移動並選取，Home 和 End 到第一列和最後一列。
- 左鍵收合群組，在群組底下的列上按會回到群組。右鍵展開群組。收合時右鍵和 Enter 打開小視窗，Esc 和左鍵關掉。
- 螢幕報讀程式念的是文字加數字，例如「工作 3」。

## 內文

`RichTextView` 顯示一篇有段落、清單、引用、程式碼、表格和連結的內文。內容是 DeskKit.Core 的 `RichBlock` 清單，純文字用 `PlainTextBlocks.Parse` 轉：

```csharp
using DeskKit.Core.Text;
using DeskKit.UI;

namespace MyApp;

internal sealed class MessagePage
{
    // 右邊放 <ui:RichTextView x:Name="Body" />
    private readonly RichTextView _body = new();

    public MessagePage() => _body.LinkInvoked += (_, e) => AskThenOpen(e.Link.Target);

    public bool IsTruncated { get; private set; }

    public void Show(string text)
    {
        var cleaned = MultilineText.Clean(text, 200_000);
        _body.Blocks = PlainTextBlocks.Parse(cleaned.Text);

        // 是 true 的話，在內文下面寫「內文太長，只顯示前面一部分」
        IsTruncated = cleaned.IsTruncated;
    }

    // 開瀏覽器之前先問使用者，問的時候用 RichLinks.Display(link) 顯示網址
    private static void AskThenOpen(Uri link)
    {
    }
}
```

- 文字都可以用滑鼠拖曳選取、複製。
- 點連結（沒有拖曳選文字）會觸發 `LinkInvoked`。`RichTextView` 自己不開瀏覽器，開之前要不要問使用者由程式決定。
- 圖片用 `RichImage`，給已經解開的像素，不收圖檔和網址。別人給的圖檔要在不怕出事的地方解開，例如沙箱裡的程式。
- 圖片照比例縮到這一欄的寬度，最高 `RichTextView.MaxImageHeight`（480），不放大。滑鼠點，或用 Tab 停在圖片上按 Enter，會觸發 `ImageInvoked`。放大顯示時用 `RichImageBitmap.Create` 建立點陣圖。
- 影片用 `RichVideo`，只畫一塊有播放圖示的方塊，按了觸發 `VideoInvoked`。圖片和影片都可以給 `Key`，用來認是哪一個。
- 滑鼠移到連結上會變成手指，tooltip 顯示真正的網址。中文網域顯示成 `xn--` 開頭的寫法。
- 有連結的段落是一個 Tab 停留點。Tab 和 Shift+Tab 在段落裡一個一個連結走，走完才到下一段。Enter 或空白鍵開啟鍵盤停著的連結，外框只框住那個連結。
- 螢幕報讀程式在鍵盤停在連結上時念「連結文字，連結」。
- 表格太寬時左右捲動，一格最寬 320。
- 引用和清單最多畫 8 層，更深的併成同一層，文字不會消失。

## 底部訊息列

`MessageBar` 是視窗下方的一行訊息，右邊有一個按鈕，幾秒後自動關掉。常用在做完一個動作之後給使用者反悔的機會，例如「已封存　復原」。只要說做完了的話，用 `Show("已儲存")`，沒有按鈕。

下面是筆記程式封存一則筆記之後的訊息列，按「復原」就把筆記放回去。

```csharp
using DeskKit.UI;

namespace MyApp;

internal sealed class NotesPage
{
    // 視窗下方放 <ui:MessageBar x:Name="UndoBar" />
    private readonly MessageBar _undoBar = new();

    public void ArchiveNote(Note note)
    {
        Archive(note);
        _undoBar.Show("已封存", "復原", () => Restore(note));
    }

    private static void Archive(Note note)
    {
    }

    private static void Restore(Note note)
    {
    }
}

internal sealed record Note(string Title);
```

XAML 裡要先加 `xmlns:ui="using:DeskKit.UI"`。訊息列關著時不佔位置，所以直接放在視窗最下面就好。

- `Show` 打開訊息列。已經開著就換掉文字和按鈕，重新計時，舊的動作不會再被呼叫。
- 預設 5 秒後自動關掉，`ShowFor` 可以改，下一次 `Show` 才會用到新的值。
- 滑鼠在訊息列上，或鍵盤焦點在裡面（例如用 Tab 停在按鈕上）時不計時，離開後從頭算。
- 按按鈕會先關掉，再呼叫動作。動作丟的例外不會被接住，照 Avalonia 一般的方式往上丟。
- `Close` 馬上關掉，不會呼叫動作。
- `ActionTip` 是按鈕的 tooltip。程式有快速鍵可以代替按鈕時，寫上快速鍵，例如 `Ctrl+Z`。快速鍵要程式自己處理。
- 每次打開時，螢幕報讀程式會念出訊息。用鍵盤的人不用把焦點移到訊息列，也知道剛剛發生了什麼。

## 確認視窗

`ConfirmDialog` 是做了就救不回來的動作之前的「確定要…嗎？」視窗。`ConfirmViewModel` 放標題、說明和確定按鈕上的字。

下面是筆記程式永久刪除一則筆記之前的確認，使用者按「刪除」才刪。

```csharp
using Avalonia.Controls;
using DeskKit.Core.Look;
using DeskKit.UI;

namespace MyApp;

internal sealed class TrashPage(Window owner, Appearance look)
{
    public async Task DeleteForeverAsync(string title)
    {
        var question = new ConfirmViewModel($"要永久刪除「{title}」嗎？", "刪除後找不回來。", "刪除");
        if (await new ConfirmDialog(question, look).ShowDialog<bool>(owner)) Delete(title);
    }

    private static void Delete(string title)
    {
    }
}
```

- 按確定的按鈕回傳 true。按「取消」、按 Esc 或關掉視窗回傳 false。
- 確定的按鈕不是預設按鈕，按 Enter 不會確定。
- 說明下面要再列幾件事時設 `Points`，例如 `new ConfirmViewModel("要下載並更新嗎？", "下載好之後重新啟動就會更新。", "下載") { Points = notes }`。一條一個字串，前面的圓點會自己加。
- 視窗最高 560。說明和清單很長時只捲那一塊，標題和按鈕一直看得到。
- 外觀傳主視窗用的那一個，顏色和字型才會一樣。
- 視窗最下面的按鈕區用共用樣式 `Border.dialogfooter`。自己做的對話框也可以用：深一點的底，按鈕靠右、一樣寬。

## 系統通知

1. 程式啟動時打開系統通知。`AppUserModelId` 是 Windows 用來認程式的名稱，決定之後就不要改。

   ```csharp
   public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
       .UsePlatformDetect()
       .WithToasts(new AppNotificationOptions
       {
           AppName = "DeskKit 範例",
           AppUserModelId = "DeskKit.Sample",
           // 程式結束後，點舊的通知不會有反應，所以不要留下來
           ClearOnAppClose = true,
       });
   ```

   `WithToasts` 在 `DeskKit.UI`，`AppNotificationOptions` 在 `Avalonia.Labs.Notifications`。Windows 用這個套件跳通知。macOS 用 DeskKit 自己的做法，因為套件在 macOS 收不回已經跳出來的通知，也沒有按鈕。

2. 在 `App.axaml.cs` 的 `OnFrameworkInitializationCompleted` 建立一個，整支程式共用。太早建立的話會跳不出通知。

   ```csharp
   var toasts = new ToastService();

   // macOS 第一次要問使用者能不能跳通知，問過就不會再問。其他系統不用問
   _ = toasts.RequestPermissionAsync();
   ```

   `RequestPermissionAsync` 回傳使用者有沒有允許。沒有允許的話，每一則通知都跳不出來，要請使用者到系統設定打開。使用者可能之後才改，所以每次打開視窗時再問一次現在的狀態。

3. 訂閱 `Failed`。通知跳不出來的時候，程式才能用別的方式告訴使用者。

   ```csharp
   // 通知跳不出來的時候，使用者要在別的地方看得到
   toasts.Failed += error => ShowNotice($"系統通知跳不出來：{error.Message}");
   toasts.Clicked += _ => App.BringToFront(this);
   ```

4. 跳通知和收回通知。可以從任何執行緒呼叫。

   ```csharp
   if (disk is null)
       toasts.Withdraw(ToastId);
   else
       toasts.Show(new Toast(ToastId, "磁碟空間不多了", text));
   ```

- 同一個 `Id` 再呼叫一次 `Show`，會換掉原本那則的內容。
- 標題和內文可以直接放外面來的文字，`ToastService` 會先整理。標題最多 100 字，內文最多 300 字。
- 使用者在程式裡看過內容之後，要呼叫 `Withdraw`，不然通知會留在通知中心。點過的通知不用。
- 只記得最近跳的 100 則。再多的話，最舊的會自動收回。
- **標題和內文別人可能看得到。** Windows 預設會在鎖定畫面顯示通知，也會把內容存在自己的資料庫，沒有加密。內容不能給別人看的話，通知只寫「有新訊息」。

5. 要讓使用者不打開程式就能處理，在通知上加按鈕，並訂閱 `ButtonClicked`。

   ```csharp
   using DeskKit.Core.Toasts;

   toasts.ButtonClicked += (id, button) =>
   {
       if (id == ToastId && button == "later")
           RemindAgainIn(TimeSpan.FromHours(1));
   };
   toasts.Show(new Toast(ToastId, "磁碟空間不多了", text) { Buttons = [new("later", "1 小時後再提醒")] });
   ```

- 按鈕最多 5 個，由左到右照清單的順序。按鈕上的字整理成一行，最多 40 字。
- 按了按鈕不算點了通知，只觸發 `ButtonClicked`，不觸發 `Clicked`。觸發之前那則通知已經收掉了。
- 同一個 `Id` 再呼叫一次 `Show`，按鈕也會換掉。新的那則沒有按鈕的話，按鈕就拿掉。
- Windows 和 macOS 都有按鈕，macOS 要把滑鼠移到通知上才看得到。其他系統照樣跳通知，但是沒有按鈕，所以按鈕能做的事，程式裡也要做得到。

**程式重新啟動之後，上次留下的通知（Windows）：**

| 使用者什麼時候點 | 結果 |
|---|---|
| 程式正在執行 | 會觸發 `Clicked` |
| 程式正常結束了 | 沒有反應，也不會啟動程式 |
| 程式當掉了 | Windows 會啟動程式，再觸發 `Clicked` |

`Id` 超過 200 個字的通知例外，重新啟動之後去點不會觸發 `Clicked`。

程式當掉之後，Windows 用參數 `-Embedding` 啟動程式。自己處理啟動參數的話要認得，不能當成錯誤的參數。

**程式要裝在別人不能寫入的資料夾**，例如使用者自己的資料夾或 `Program Files`。上面說的啟動，是照登記的路徑，而通知套件登記時沒有加引號。資料夾名稱有空白，別人又能在上一層放檔案的話，Windows 可能會啟動別的程式。

上次留下的通知不能用 `Withdraw` 收回，而且會被這次跳的一則一則取代。所以重要的內容要在程式裡也看得到。不想留下舊的，就像上面一樣把 `ClearOnAppClose` 設成 true，程式正常結束時會全部清掉。

**解除安裝時**，用 `ToastRegistration.Remove` 刪掉通知套件留下的兩個登記：通知認得程式的名稱，和點通知時要啟動的程式路徑。不刪的話，使用者點舊通知時，Windows 會試著啟動一個已經不存在的程式。`onlyIf` 拿到登記的程式路徑，回傳 false 就兩個都留著：

```csharp
using DeskKit.UI;

if (!OperatingSystem.IsWindows())
    return;

// 結尾補上 \，不然 C:\Apps\MyApp 會把 C:\Apps\MyApp2 裡的程式也當成自己的
var folder = Path.TrimEndingDirectorySeparator(installFolder) + Path.DirectorySeparatorChar;

// 同一台電腦上另一份可攜版登記的通知，路徑不在安裝資料夾裡，會留著
ToastRegistration.Remove("DeskKit.Sample",
    program => program is not null && program.StartsWith(folder, StringComparison.OrdinalIgnoreCase));
```

- 沒有登記，或 `onlyIf` 回傳 false 時，回傳 false。
- 使用者在 Windows 設定裡對這支程式的通知開關不會被刪掉，那是 Windows 自己管的。
- 只有 Windows 能用。

## 關閉程式

背景工作可能正在跳通知或更新畫面，所以要先等工作停下來，再收掉其他東西。放在 `Exit` 裡，視窗都關掉之後才會執行：

```csharp
// 視窗都關掉之後才會到這裡。要等檢查真的停下來，程式才能繼續收掉通知和其他東西。
// 檢查不會等畫面執行緒，所以在這裡等不會卡死，最久等到 StopTimeout
desktop.Exit += (_, _) => supervisor.DisposeAsync().AsTask().Wait();
```

背景工作要更新畫面時，用 `Dispatcher.UIThread.Post`。用會等的 `Invoke`，這裡會互等到時限。

## 常駐圖示和選擇檔案

- `BadgeIcon.Draw` 畫 Windows 的常駐圖示，也就是工作列右邊的小圖示。右下角可以加 1 到 3 個字，縮到 16x16 還看得清楚。
- `MenuBarIcon.Draw` 畫 macOS 選單列的圖示，黑色線條，字寫在右邊。要用 `MacOSProperties.SetIsTemplateIcon(圖示, true)` 設成 template，macOS 才會照選單列的深淺換顏色。
- macOS 的選單跟著系統的深淺，不跟著程式的外觀，所以選單項目不要放自己畫的圖示。
- `MacApp.ShowInDock` 決定程式要不要出現在 Dock。常駐的程式只在視窗打開時出現，`Info.plist` 的 `LSUIElement` 也要設成 true。
- `MacApp.KeepTimersOnTime` 讓程式沒有視窗時，macOS 不會把計時器放慢。定時檢查的程式啟動時呼叫一次。
- `MacApp.ReducesMotion` 是使用者有沒有打開「減少動態效果」，是 true 的話把 `LookManager.Motion` 關掉。
- 常駐圖示的右鍵選單是 Avalonia 自己開的小視窗，`LookManager` 管不到。程式啟動時呼叫一次 `TrayMenuLook.Follow(() => 目前的外觀)`，選單每次打開都會套上當下的外觀。選單的樣子照 Windows 11：圓角、細框線，滑鼠移過去是淺灰底。視窗裡的 `MenuFlyout` 也是同樣的樣子。
- 選單項目的圖示（`NativeMenuItem.Icon`）是點陣圖，不會自己換顏色。用 `TrayMenuLook.ColorsFor(外觀)` 拿到選單的文字顏色和主題色來畫，外觀或 Windows 的主題色變了再畫一次。
  - `TrayMenuLook` 靠 Avalonia 12.2.1 的內部做法找出選單視窗。升級 Avalonia 後，要確認右鍵選單的顏色還有跟著外觀。
- `FilePicker` 請使用者選一個檔案，讀寫 UTF-8 文字，也可以用 `ReadBytesAsync` 讀出原樣的 byte，例如 zip 檔。讀檔預設最多 1 MB，因為檔案可能是別人給的，文字和 byte 都一樣。

## 要注意的事

**密碼**

- **不要把 Avalonia 的 log 開到 `Verbose`。** Avalonia 在這個等級會記下每個屬性的值，包含使用者輸入的密碼。所有 Avalonia 程式都一樣，DeskKit 擋不住。預設等級是 `Warning`，不會記。
- 螢幕報讀程式讀不到密碼的內容。但是設成「念出按下的鍵」的話，可能會念出使用者打的字。

**畫面**

- 不會跟著 Windows 的「文字大小」設定變，因為 Avalonia 12.2.1 不支援。螢幕的縮放比例有效。
- 只在 Windows 11 上執行過。macOS 只跑過自動測試，還沒有人實際用過。Windows 10 還沒有試過。macOS 上的程式要包成 `.app`，系統通知才能用，不然 `ToastService.IsAvailable` 是 false。

**編譯**

- Avalonia 的套件在編譯時會送匿名統計給 Avalonia。不想送的話，把這個 repo 最上層的 [`Directory.Build.targets`](https://github.com/Mukula1221/DeskKit/blob/HEAD/Directory.Build.targets) 複製到自己的專案。
