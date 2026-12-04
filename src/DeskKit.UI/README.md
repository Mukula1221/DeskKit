DeskKit.UI 放 Avalonia 桌面程式的畫面：三種風格的外觀、依欄位清單產生的設定表單、系統通知、常駐圖示，以及選擇檔案。

## 外觀

把樣式加進程式，放在 `FluentTheme` 後面：

```xml
<Application.Styles>
  <FluentTheme />
  <StyleInclude Source="avares://DeskKit.UI/Look/Styles.axaml" />
</Application.Styles>
```

再替每個視窗建立一個 `LookManager`，用 `Apply` 換外觀。一個 `LookManager` 只管一個視窗的顏色和風格，有兩個視窗就建立兩個。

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
- Fluent 的 `TextBox`、`ComboBox`、`CheckBox`、`ToggleSwitch` 和捲軸也會跟著配色，不用指定樣式。其他 Fluent 控制項還是原本的顏色。
- `CheckBox` 和 `ToggleSwitch` 的焦點外框會超出控制項 4 個單位。放在 `ScrollViewer` 裡時，內容四周要留 4 以上，外框才不會被切掉。

## 設定表單

欄位清單寫在 `DeskKit.Forms`，`FormModel` 記住使用者填了什麼，`FormView` 畫出來。按儲存的時候：

```csharp
var problems = FormRules.Check(fields, form.Values, key => form.TypedSecrets.ContainsKey(key) || secrets.Read(key) is not null);
form.ShowProblems(problems);
if (problems.Count > 0)
    return;

settings.Save(form.Values);
foreach (var (key, secret) in form.TypedSecrets)
    secrets.Write(key, secret);

form.ForgetTypedSecrets();
formView.DataContext = CreateForm(); // 用剛存好的值建立新的 FormModel，HasChanges 才會回到 false
```

- 密碼不會放進 `Values`，只有這次輸入的在 `TypedSecrets`。密碼欄位不能複製、不能復原，也不經過輸入法。
- 表單自己不會捲動，通常和儲存按鈕一起放進 `ScrollViewer`，四周不用另外留空間。

## 系統通知、常駐圖示、選擇檔案

- `ToastService` 跳系統通知，可以從任何執行緒呼叫。程式啟動時要先呼叫 `WithAppNotifications`，寫法在 `ToastService` 的說明。訂閱 `Failed`，通知跳不出來的時候才有機會用別的方式告訴使用者。
- `BadgeIcon.Draw` 畫常駐圖示，右下角可以加 1 到 3 個字，縮到 16x16 還看得清楚。
- `FilePicker` 請使用者選一個檔案，讀寫 UTF-8 文字。讀檔預設最多 1 MB。
