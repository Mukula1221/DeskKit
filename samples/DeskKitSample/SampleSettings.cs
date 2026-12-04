using System.Globalization;
using DeskKit.Core.Look;
using DeskKit.Forms;

namespace DeskKitSample;

/// <summary>存進設定檔的內容，以及設定畫面要填哪些欄位。</summary>
internal sealed record SampleSettings(string Disk, int WarnBelow, Appearance Look)
{
    public static SampleSettings Default { get; } = new(Path.GetPathRoot(Environment.SystemDirectory) ?? "/", 10, Appearance.Default);

    public static IReadOnlyList<SettingField> Fields { get; } =
    [
        new("disk", "要檢查的磁碟", FieldKind.Choice) { IsRequired = true, LoadsChoices = true },
        new("warnBelow", "剩多少 % 以下要通知", FieldKind.Text) { IsRequired = true, Help = "1 到 100" },
        new("style", "風格", FieldKind.Choice)
        {
            IsRequired = true,
            Choices = [new(nameof(LookStyle.Cards), "卡片"), new(nameof(LookStyle.Lines), "分隔線"), new(nameof(LookStyle.Compact), "緊密")],
        },
        new("mode", "明暗", FieldKind.Choice)
        {
            IsRequired = true,
            Choices = [new(nameof(ColorMode.System), "跟著系統"), new(nameof(ColorMode.Light), "淺色"), new(nameof(ColorMode.Dark), "深色")],
        },
        new("accent", "主題色", FieldKind.Choice)
        {
            IsRequired = true,
            Choices = [new(nameof(AccentColor.Teal), "綠"), new(nameof(AccentColor.Blue), "藍"), new(nameof(AccentColor.Coral), "橘")],
        },
    ];

    /// <summary>檢查使用者填的內容。<see cref="FormRules"/> 不知道哪個欄位要填數字，所以自己加上。</summary>
    public static IReadOnlyList<FieldProblem> Check(IReadOnlyDictionary<string, string> values)
    {
        var problems = FormRules.Check(Fields, values, hasSecret: _ => false);
        return problems.Any(p => p.FieldKey == "warnBelow") || ReadPercent(values["warnBelow"]) is >= 1 and <= 100
            ? problems
            : [.. problems, new FieldProblem("warnBelow", "只能填 1 到 100 的整數")];
    }

    /// <summary>把檢查過的內容變成設定。</summary>
    public static SampleSettings FromForm(IReadOnlyDictionary<string, string> form)
    {
        var values = new FieldValues(form, readSecret: _ => null);
        var look = new Appearance(
            Enum.Parse<LookStyle>(values.Text("style")), Enum.Parse<ColorMode>(values.Text("mode")), Enum.Parse<AccentColor>(values.Text("accent")));
        return new SampleSettings(values.Text("disk"), ReadPercent(values.Text("warnBelow"))!.Value, look);
    }

    public Dictionary<string, string> ToForm() => new()
    {
        ["disk"] = Disk,
        ["warnBelow"] = WarnBelow.ToString(CultureInfo.InvariantCulture),
        ["style"] = Look.Style.ToString(),
        ["mode"] = Look.Mode.ToString(),
        ["accent"] = Look.Accent.ToString(),
    };

    private static int? ReadPercent(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var percent) ? percent : null;
}
