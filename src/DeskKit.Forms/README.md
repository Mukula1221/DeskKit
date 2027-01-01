# DeskKit.Forms

用一份欄位清單描述「需要填哪些設定」，並檢查填得對不對。沒有依賴其他套件，也沒有畫面。

要有畫面的話，把同一份清單交給 [DeskKit.UI](https://github.com/Mukula1221/DeskKit/blob/HEAD/src/DeskKit.UI/README.md) 的 `FormView`，就會產生表單。

## 安裝

看 [DeskKit 的安裝說明](https://github.com/Mukula1221/DeskKit#安裝)，那裡會說現在要從哪裡裝。

## 範例

貼進新的 console 專案的 `Program.cs` 就能執行：

```csharp
using DeskKit.Forms;

SettingField[] fields =
[
    new("server", "伺服器網址", FieldKind.Url) { IsRequired = true },
    new("password", "密碼", FieldKind.Secret) { IsRequired = true },
    new("sound", "播放音效", FieldKind.Toggle),
    new("volume", "音量", FieldKind.Choice)
    {
        IsRequired = true,
        Choices = [new("low", "小聲"), new("high", "大聲")],
        VisibleWhen = new("sound", "true"), // 勾了「播放音效」才顯示
    },
];

// 使用者填的值。密碼不放在這裡，只要告訴 FormRules 有沒有存過
var values = new Dictionary<string, string> { ["server"] = "http://example.com", ["sound"] = "true" };

foreach (var problem in FormRules.Check(fields, values, hasSecret: key => true))
    Console.WriteLine($"{problem.FieldKey}：{problem.Message}");
// server：只接受 https 開頭的網址
// volume：還沒填

values["server"] = "https://example.com";
values["volume"] = "low";

// 沒有問題之後，再依型別讀出來
var settings = new FieldValues(values, readSecret: key => null);
Console.WriteLine(settings.Url("server").Host); // example.com
Console.WriteLine(settings.Toggle("sound")); // True
```

## 欄位的種類

| `FieldKind` | 畫面 | 存的值 |
|---|---|---|
| `Text` | 輸入框 | 使用者打的文字 |
| `Url` | 輸入框 | 網址，只接受 https，不能包含帳號或密碼 |
| `Secret` | 密碼輸入框 | 不放在值裡，要另外存進密碼庫 |
| `Choice` | 下拉選單 | 選項的 `Value` |
| `Toggle` | 開關 | `"true"` 或 `"false"` |
| `MultiChoice` | 兩欄開關，要載入或有上下層的是一行一個開關 | JSON 字串陣列，例如 `["a","b"]` |

## 要注意的事

- **不是用打的密碼**，例如要在瀏覽器登入某個服務才拿得到，用 `Secret` 加上 `SignIn`。表單會畫成「用瀏覽器登入」的按鈕，存的時候和一般的密碼一樣。
- 填之前要先做別的事，例如先到某個網站打開什麼，寫在 `Steps`，一項一步。簡短的說明用 `Help` 就好。
- **隱藏的欄位不檢查。** `VisibleWhen` 的條件不成立時，欄位看不到，必填也不會報問題。
- **沒有「數字」這一種。** 要限制範圍就自己檢查，再把 `FieldProblem` 加進 `FormRules.Check` 的結果。[範例程式](https://github.com/Mukula1221/DeskKit/blob/HEAD/samples/DeskKitSample/SampleSettings.cs)的門檻就是這樣做。
- **有些選項不檢查。** 單選的 `LoadsChoices` 是 true 時，以及所有的多選，`FormRules` 不檢查選的值在不在選項裡。
- **先檢查再讀。** `FieldValues.Url` 和 `List` 遇到不對的內容會丟例外。
- `FieldValues` 的 `ToString()` 只有欄位數量，不含值，所以不小心寫進 log 也不會洩漏設定。
