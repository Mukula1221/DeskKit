# DeskKit.UI

Avalonia 桌面程式的畫面：三種風格和配色、依欄位清單產生的設定表單、系統通知、常駐圖示，以及選擇檔案。[Avalonia](https://avaloniaui.net/) 是畫視窗的函式庫，Windows 和 macOS 用同一份程式碼。

## 安裝

```bash
dotnet add package DeskKit.UI
dotnet add package Avalonia.Desktop --version 12.2.1
```

會一起裝進 `DeskKit.Core`、`DeskKit.Forms`、Avalonia 12.2.1 和 `CommunityToolkit.Mvvm`。`Avalonia.Desktop` 負責在桌面上打開視窗，要自己裝，版本要和 Avalonia 一樣。

要用還沒有發布的版本，看[用自己打包的套件](https://github.com/Mukula1221/deskkit#用自己打包的套件)。

## 完整的程式

[`samples/DeskKitSample`](https://github.com/Mukula1221/deskkit/tree/HEAD/samples/DeskKitSample) 是可以直接執行的程式，有表單、存檔、換外觀、通知，以及正確的關閉順序。下面是各個功能分開的說明。

## 外觀

先把樣式加進 `App.axaml`，放在 `FluentTheme` 後面。漏掉的話顏色會變，但是下面表格裡的樣式都沒有作用，也沒有錯誤訊息。

```xml
<Application.Styles>
  <FluentTheme />
  <StyleInclude Source="avares://DeskKit.UI/Look/Styles.axaml" />
</Application.Styles>
```

再替每個視窗建立一個 `LookManager`，用 `Apply` 換外觀。有兩個視窗就建立兩個。

**`LookManager` 一定要在 `InitializeComponent()` 之後建立。** 載入 XAML 可能會換掉視窗的資源，先建立的話顏色會跟著不見，而且沒有錯誤訊息。下面的表單範例有示範。

可以選的外觀：

| 項目 | 可以選 |
|---|---|
| 風格 `LookStyle` | `Cards` 卡片、`Lines` 只有分隔線、`Compact` 一行一則 |
| 明暗 `ColorMode` | `System` 跟著系統、`Light` 淺色、`Dark` 深色 |
| 主題色 `AccentColor` | `Teal` 綠、`Blue` 藍、`Coral` 橘 |

樣式用 class 指定，例如 `<Button Classes="primary" />`：

| 樣式 | 用在哪裡 |
|---|---|
| `Button.primary` | 主要按鈕，一個畫面通常只有一個 |
| `Button.flat` | 沒有底色的次要按鈕 |
| `RadioButton.chip` | 幾個選一個的小標籤 |
| `Button.item` | 清單裡的一列，樣子跟著風格變 |
| `Border.tile` | 一列左邊的圖示底色，圖示用 `Viewbox` 包起來 |
| `TextBlock.heading` | 畫面的大標題 |
| `TextBlock.title` | 一列的標題，太長會用 … 結尾 |
| `TextBlock.preview` | 一列的內容，太長會用 … 結尾 |
| `TextBlock.caption` | 小字說明，例如時間 |

- `Button.item` 裡的 `title` 和 `preview` 要放在同一個 `DockPanel`，`Compact` 風格才能排成一行。
- 自己畫的東西用 `{DynamicResource DeskKitPanelBrush}` 這類顏色，會跟著外觀變。名稱寫在 `LookManager` 的說明。
- Fluent 的 `TextBox`、`ComboBox`、`CheckBox`、`ToggleSwitch` 和捲軸也會跟著配色，不用指定樣式。**其他 Fluent 控制項還是原本的顏色**，例如沒有指定樣式的 `Button`、`RadioButton` 和 `Slider`。
- `CheckBox` 和 `ToggleSwitch` 的焦點外框會超出控制項 4 個單位。放在 `ScrollViewer` 裡時，內容四周要留 4 以上，外框才不會被切掉。

## 設定表單

欄位清單寫在 [DeskKit.Forms](https://github.com/Mukula1221/deskkit/blob/HEAD/src/DeskKit.Forms/README.md)。`FormModel` 記住使用者填了什麼，`FormView` 畫出來。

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
      <Button Classes="flat" Content="放棄修改" IsEnabled="{Binding HasChanges}" Click="OnDiscardClick" />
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

internal sealed record Settings(IReadOnlyDictionary<string, string> Values, Appearance Look);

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

    public SettingsWindow(JsonStore<Settings> settings, ISecretStore secrets)
    {
        InitializeComponent();
        _settings = settings;
        _secrets = secrets;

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
    private void ShowSavedSettings() =>
        DataContext = new FormModel(Fields, _settings.Current.Values, hasSavedSecret: HasSavedSecret, loadChoices: LoadChoicesAsync);

    // 表單只需要知道有沒有存過，不會拿到密碼
    private bool HasSavedSecret(string field)
    {
        try
        {
            return _secrets.Read(field) is not null;
        }
        catch (Win32Exception)
        {
            return false; // Windows 認證管理員讀不到，當作沒有存過，請使用者重新輸入
        }
    }

    // 使用者按「載入清單」時呼叫。丟例外的話，訊息會顯示在欄位下面
    private async Task<IReadOnlyList<FieldChoice>> LoadChoicesAsync(string field, CancellationToken cancelled)
    {
        await Task.Delay(TimeSpan.FromSeconds(1), TimeProvider.System, cancelled); // 換成向伺服器要清單
        return [new("general", "大家聊天"), new("help", "問問題")];
    }

    private void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        var form = (FormModel)DataContext!;

        // 這次有輸入密碼，或以前存過，都算有填
        var problems = FormRules.Check(Fields, form.Values, field => form.TypedSecrets.ContainsKey(field) || HasSavedSecret(field));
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
                _secrets.Write(field, secret);

            _settings.Update(old => old with { Values = form.Values });
            return null;
        }
        catch (ArgumentException)
        {
            return "內容太長，或有不能存的字元。"; // 不顯示例外的訊息，畫面上才不可能出現密碼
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

建立這個視窗要給兩樣東西。`JsonStore<Settings>` 存設定，看 [DeskKit.Core](https://github.com/Mukula1221/deskkit/blob/HEAD/src/DeskKit.Core/README.md)。`ISecretStore` 存密碼，Windows 上用 [DeskKit.Platform](https://github.com/Mukula1221/deskkit/blob/HEAD/src/DeskKit.Platform/README.md) 的 `WindowsSecretStore`。

`FormModel` 的兩個函式：

| 參數 | 做什麼 | 沒有這種欄位的時候給 |
|---|---|---|
| `hasSavedSecret` | 告訴表單某個密碼欄位有沒有存過 | `_ => false` |
| `loadChoices` | 取得 `LoadsChoices` 欄位的選項 | `(_, _) => throw new NotSupportedException()`，不會被呼叫 |

- **存好之後**，呼叫 `ForgetTypedSecrets()`，再建立新的 `FormModel`。`HasChanges` 是和建立的時候比，不換的話儲存按鈕會一直可以按。
- **放棄修改或關掉視窗時**，也要呼叫 `ForgetTypedSecrets()`。
- **存檔可能失敗**，要接住例外並告訴使用者，不然程式會結束。例如別的程式正開著設定檔，或密碼超過 Windows 的上限。
- **先存密碼，再存設定。** 密碼不能存的話，設定還沒有動到，使用者改好再存就好。設定寫不進去的話，新的密碼已經存了，設定還是舊的，所以畫面要留著使用者填的內容，讓他再按一次儲存。
- **存密碼失敗時，不要顯示 `ArgumentException` 的訊息。** 自己寫一句說明，畫面上才不可能出現密碼。
- 密碼不會放進 `Values`，只有這次輸入的在 `TypedSecrets`。使用者沒有輸入，代表沿用以前存的。
- 密碼欄位不能複製、不能復原，也不經過輸入法。
- 表單自己不會捲動，通常放進 `ScrollViewer`。
- `loadChoices` 在畫面執行緒上呼叫，要等的事情用 `await` 或 `Task.Run`。

## 系統通知

1. 程式啟動時打開系統通知。`AppUserModelId` 是 Windows 用來認程式的名稱，決定之後就不要改。

   ```csharp
   public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
       .UsePlatformDetect()
       .WithAppNotifications(new AppNotificationOptions
       {
           AppName = "DeskKit 範例",
           AppUserModelId = "DeskKit.Sample",
           // 程式結束後，點舊的通知不會有反應，所以不要留下來
           ClearOnAppClose = true,
       });
   ```

   `WithAppNotifications` 在 `Avalonia.Labs.Notifications` 這個 namespace。

2. 在 `App.axaml.cs` 的 `OnFrameworkInitializationCompleted` 建立一個，整支程式共用。太早建立的話會跳不出通知。

   ```csharp
   var toasts = new ToastService();
   ```

3. 訂閱 `Failed`。通知跳不出來的時候，程式才能用別的方式告訴使用者。

   ```csharp
   // 通知跳不出來的時候，使用者要在別的地方看得到
   toasts.Failed += error => ShowNotice($"系統通知跳不出來：{error.Message}");
   toasts.Clicked += _ => BringToFront();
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

**程式重新啟動之後，上次留下的通知（Windows）：**

| 使用者什麼時候點 | 結果 |
|---|---|
| 程式正在執行 | 會觸發 `Clicked` |
| 程式正常結束了 | 沒有反應，也不會啟動程式 |
| 程式當掉了 | Windows 會啟動程式，再觸發 `Clicked` |

`Id` 超過 200 個字的通知例外，重新啟動之後去點不會觸發 `Clicked`。

上次留下的通知不能用 `Withdraw` 收回，而且會被這次跳的一則一則取代。所以重要的內容要在程式裡也看得到。不想留下舊的，就像上面一樣把 `ClearOnAppClose` 設成 true，程式正常結束時會全部清掉。

## 關閉程式

背景工作可能正在跳通知或更新畫面，所以要先等工作停下來，再收掉其他東西。放在 `Exit` 裡，視窗都關掉之後才會執行：

```csharp
// 視窗都關掉之後才會到這裡。要等檢查真的停下來，程式才能繼續收掉通知和其他東西。
// 檢查不會等畫面執行緒，所以在這裡等不會卡死，最久等到 StopTimeout
desktop.Exit += (_, _) => supervisor.DisposeAsync().AsTask().Wait();
```

背景工作要更新畫面時，用 `Dispatcher.UIThread.Post`。用會等的 `Invoke`，這裡會互等到時限。

## 常駐圖示和選擇檔案

- `BadgeIcon.Draw` 畫常駐圖示，也就是工作列右邊的小圖示。右下角可以加 1 到 3 個字，縮到 16x16 還看得清楚。
- `FilePicker` 請使用者選一個檔案，讀寫 UTF-8 文字。讀檔預設最多 1 MB，因為檔案可能是別人給的。

## 要注意的事

**密碼**

- **不要把 Avalonia 的 log 開到 `Verbose`。** Avalonia 在這個等級會記下每個屬性的值，包含使用者輸入的密碼。所有 Avalonia 程式都一樣，DeskKit 擋不住。預設等級是 `Warning`，不會記。
- 螢幕報讀程式讀不到密碼的內容。但是設成「念出按下的鍵」的話，可能會念出使用者打的字。

**畫面**

- 不會跟著 Windows 的「文字大小」設定變，因為 Avalonia 12.2.1 不支援。螢幕的縮放比例有效。
- 只在 Windows 11 上執行過，Windows 10 和 macOS 還沒有試過。macOS 上的程式要包成 `.app`，系統通知才能用，不然 `ToastService.IsAvailable` 是 false。

**編譯**

- Avalonia 的套件在編譯時會送匿名統計給 Avalonia。不想送的話，把這個 repo 最上層的 [`Directory.Build.targets`](https://github.com/Mukula1221/deskkit/blob/HEAD/Directory.Build.targets) 複製到自己的專案。
