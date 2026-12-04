namespace DeskKit.Forms;

/// <summary>設定欄位的種類，決定畫面上用什麼控制項，以及要怎麼檢查。</summary>
public enum FieldKind
{
    /// <summary>一般文字。</summary>
    Text,
    /// <summary>網址，只接受 https，而且不能包含帳號或密碼。</summary>
    Url,
    /// <summary>密碼或 token，值不放在欄位值裡，由密碼庫保管。</summary>
    Secret,
    /// <summary>單選，從 <see cref="SettingField.Choices"/> 選一個。</summary>
    Choice,
    /// <summary>勾選，存成 "true" 或 "false"。</summary>
    Toggle,
    /// <summary>多選，存成 JSON 字串陣列。</summary>
    MultiChoice,
}

/// <summary>單選或多選欄位的一個選項。</summary>
/// <param name="Value">存進設定的值。</param>
/// <param name="Label">畫面上顯示的文字。</param>
public sealed record FieldChoice(string Value, string Label);

/// <summary>欄位顯示的條件：另一個欄位的值等於指定的值時才顯示。</summary>
/// <param name="Key">條件欄位的 key。</param>
/// <param name="Value">條件欄位要等於的值。</param>
public sealed record FieldCondition(string Key, string Value);

/// <summary>描述一個設定欄位。物件不可變，可以從多個執行緒讀取。</summary>
/// <param name="Key">欄位的識別名稱，在同一份欄位清單裡不能重複。</param>
/// <param name="Label">畫面上顯示的欄位名稱。</param>
/// <param name="Kind">欄位種類。</param>
public sealed record SettingField(string Key, string Label, FieldKind Kind)
{
    /// <summary>欄位下方的說明文字。</summary>
    public string? Help { get; init; }

    /// <summary>欄位沒有值時使用的預設值。</summary>
    public string Default { get; init; } = "";

    /// <summary>是否必填。</summary>
    public bool IsRequired { get; init; }

    /// <summary>是否屬於個人身分。分享設定時可以拿掉這類欄位。</summary>
    public bool IsIdentity { get; init; }

    /// <summary>單選或多選的選項，預設是空的。</summary>
    public IReadOnlyList<FieldChoice> Choices { get; init; } = [];

    /// <summary>選項是否要在執行時才取得。為 true 時 <see cref="FormRules.Check"/> 不檢查選項。</summary>
    public bool LoadsChoices { get; init; }

    /// <summary>欄位顯示的條件，null 代表一律顯示。</summary>
    public FieldCondition? VisibleWhen { get; init; }

    /// <summary>依目前填的值判斷這個欄位要不要顯示。</summary>
    /// <param name="values">目前所有欄位的值，key 是欄位的 <see cref="Key"/>。</param>
    /// <returns>沒有 <see cref="VisibleWhen"/> 時回傳 true。條件欄位沒有值時，當成空字串比對。</returns>
    /// <exception cref="ArgumentNullException"><paramref name="values"/> 是 null。</exception>
    public bool IsVisible(IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (VisibleWhen is null) return true;
        return (values.TryGetValue(VisibleWhen.Key, out var current) ? current : "") == VisibleWhen.Value;
    }
}
