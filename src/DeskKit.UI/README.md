DeskKit.UI 放 Avalonia 桌面程式的外觀：三種風格、淺色和深色、三種主題色，換外觀不用重開視窗。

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
