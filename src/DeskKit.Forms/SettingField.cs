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
public sealed record FieldChoice(string Value, string Label)
{
    /// <summary>選了這個選項時，那個服務的網頁，例如信箱的網頁版。沒有的話是 null。表單不顯示，給使用的程式拿來放「打開網頁」這種按鈕。</summary>
    public Uri? Website { get; init; }

    /// <summary>上層選項的 <see cref="Value"/>。null 或找不到上層時當成最上層。只有多選欄位會縮排。</summary>
    public string? Parent { get; init; }
}

/// <summary>欄位顯示的條件：另一個欄位的值等於指定的值時才顯示。</summary>
/// <param name="Key">條件欄位的 key。</param>
/// <param name="Value">條件欄位要等於的值。</param>
public sealed record FieldCondition(string Key, string Value);

/// <summary>
/// 密碼不是使用者打的，是在瀏覽器登入某個服務之後拿到的。要哪些資料、怎麼登入，看 DeskKit.Core 的 <c>BrowserSignIn</c>。
/// </summary>
/// <param name="AuthorizeAddress">登入網頁的網址，要是 https。</param>
/// <param name="TokenAddress">換通行碼的網址，要是 https。</param>
/// <param name="Scopes">要哪些權限。</param>
/// <param name="ClientIdKey">哪一個欄位填的是程式編號。你自己註冊好的話，把編號放在那個欄位的 <see cref="SettingField.Default"/>。</param>
public sealed record FieldSignIn(Uri AuthorizeAddress, Uri TokenAddress, IReadOnlyList<string> Scopes, string ClientIdKey)
{
    /// <summary>哪一個欄位填的是帳號，登入的網頁會先幫使用者填好。null 是不填。</summary>
    public string? AccountKey { get; init; }
}

/// <summary>描述一個設定欄位。物件不可變，可以從多個執行緒讀取。</summary>
/// <param name="Key">欄位的識別名稱，在同一份欄位清單裡不能重複。</param>
/// <param name="Label">畫面上顯示的欄位名稱。</param>
/// <param name="Kind">欄位種類。</param>
public sealed record SettingField(string Key, string Label, FieldKind Kind)
{
    /// <summary>欄位下方的說明文字。</summary>
    public string? Help { get; init; }

    /// <summary>填這一欄之前要先做的事，照順序，一項一步，例如要先到哪個網站打開什麼。顯示在欄位下面，前面加上 1.、2.。預設是空的。</summary>
    public IReadOnlyList<string> Steps { get; init; } = [];

    /// <summary>
    /// 這個密碼要在瀏覽器登入才拿得到，不是用打的。表單會畫成「用瀏覽器登入」的按鈕。只有 <see cref="FieldKind.Secret"/> 有用，null 就是一般的密碼。
    /// </summary>
    public FieldSignIn? SignIn { get; init; }

    /// <summary>欄位沒有值時使用的預設值。</summary>
    public string Default { get; init; } = "";

    /// <summary>是否必填。</summary>
    public bool IsRequired { get; init; }

    /// <summary>是否屬於個人身分。分享設定時可以拿掉這類欄位。</summary>
    public bool IsIdentity { get; init; }

    /// <summary>
    /// 這個文字欄位填的是伺服器的主機，例如 <c>mail.example.com</c> 或 <c>mail.example.com:993</c>，用 <see cref="FieldValues.Host"/> 讀。
    /// 只有 <see cref="FieldKind.Text"/> 有用。使用的程式靠這個知道會連到哪一台，例如匯入設定前列給使用者確認。
    /// </summary>
    public bool IsHost { get; init; }

    /// <summary>單選或多選的選項，預設是空的。<see cref="LoadsChoices"/> 為 true 時，放載入之前就知道名稱的選項，看那裡的說明。</summary>
    public IReadOnlyList<FieldChoice> Choices { get; init; } = [];

    /// <summary>選項是否要在執行時才取得。為 true 時 <see cref="FormRules.Check"/> 不檢查選項。</summary>
    /// <remarks>
    /// <para>
    /// 設定裡只存選項的 <see cref="FieldChoice.Value"/>，沒有存名稱。下次打開表單，還沒載入清單之前，只看得到值，例如一串頻道代號。
    /// 想看到名稱的話，存檔時把選過的選項（<see cref="FieldChoice"/>，有值也有名稱）一起存起來，下次放進 <see cref="Choices"/>：
    /// </para>
    /// <code>
    /// var field = new SettingField("room", "聊天室", FieldKind.Choice) { LoadsChoices = true, Choices = savedChoices };
    /// </code>
    /// <para>
    /// 載入之後，值一樣的選項會換成新載入的名稱，位置照 <see cref="Choices"/> 的。只放現在選的就好，放進去的選項在伺服器上刪掉了也還是會出現。
    /// </para>
    /// </remarks>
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
