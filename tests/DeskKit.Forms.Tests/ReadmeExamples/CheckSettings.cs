using DeskKit.Forms;

namespace DeskKit.Forms.Tests.ReadmeExamples;

/// <summary>src/DeskKit.Forms/README.md 的範例。兩邊要一樣，由 Architecture.Tests 的 ReadmeTests 檢查。</summary>
public class CheckSettings
{
    // 取代 System.Console，測試才看得到範例印出什麼
    private readonly List<string> _printed = [];
    private CheckSettings Console => this;

    private void WriteLine(object text) => _printed.Add($"{text}");

    [Fact]
    public void Example()
    {
        #region README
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
        #endregion

        Assert.Equal(["server：只接受 https 開頭的網址", "volume：還沒填", "example.com", "True"], _printed);
    }
}
