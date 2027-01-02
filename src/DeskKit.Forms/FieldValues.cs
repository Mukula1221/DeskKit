using System.Text.Json;

namespace DeskKit.Forms;

/// <summary>
/// 把欄位值依型別讀出來。勾選存成 "true"／"false"，多選存成 JSON 字串陣列。
/// 物件建立後不會改變內容，只要傳入的 <c>values</c> 和 <c>readSecret</c> 本身能同時讀取，就可以從多個執行緒呼叫。
/// </summary>
/// <param name="values">所有欄位的值，不含密碼。</param>
/// <param name="readSecret">依欄位 key 讀出密碼，沒有就回傳 null。</param>
public sealed class FieldValues(IReadOnlyDictionary<string, string> values, Func<string, string?> readSecret)
{
    /// <summary>讀出文字，沒有這個欄位時回傳空字串。</summary>
    public string Text(string key) => values.TryGetValue(key, out var v) ? v : "";

    /// <summary>勾選欄位只有值剛好是 "true" 才回傳 true，其他（包含沒有這個欄位）都是 false。</summary>
    public bool Toggle(string key) => Text(key) == "true";

    /// <summary>讀出多選的值。沒有這個欄位或值是空的，回傳空清單。</summary>
    /// <exception cref="JsonException">值不是 JSON 字串陣列。</exception>
    public IReadOnlyList<string> List(string key) => ReadList(Text(key));

    /// <summary>讀出網址。</summary>
    /// <exception cref="FormatException">沒有這個欄位、不是合法網址、不是 https，或網址裡有帳號或密碼。例外訊息不含欄位的值。</exception>
    public Uri Url(string key) =>
        HttpsAddress.FindProblem(Text(key), out var address) is { } problem ? throw new FormatException($"欄位 {key} 的內容不能用：{problem}。") : address!;

    /// <summary>讀出標了 <see cref="SettingField.IsHost"/> 的主機。</summary>
    /// <returns>主機名稱和 port，沒有寫 port 是 null。名稱是實際連線的寫法，一定是小寫的 ASCII，看起來像別的字母的主機會變成 <c>xn--</c> 開頭。</returns>
    /// <exception cref="FormatException">沒有這個欄位，或不是主機名稱、IPv4 位址，後面可以加 port。例外訊息不含欄位的值。</exception>
    public (string Name, int? Port) Host(string key) =>
        HostAddress.FindProblem(Text(key), out var name, out var port) is { } problem ? throw new FormatException($"欄位 {key} 的內容不能用：{problem}。") : (name, port);

    /// <summary>用 <c>readSecret</c> 讀出密碼，沒有就回傳 null。</summary>
    public string? Secret(string key) => readSecret(key);

    /// <summary>讀出多選存的文字。</summary>
    /// <exception cref="JsonException"><paramref name="raw"/> 不是 JSON 字串陣列。</exception>
    internal static IReadOnlyList<string> ReadList(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return [];
        try
        {
            var items = JsonSerializer.Deserialize<string[]>(raw) ?? [];
            return items.Contains(null) ? throw new JsonException("多選的值裡有 null。") : items;
        }
        catch (ArgumentException e)
        {
            // 只有一半的 surrogate 不能轉成 UTF-8，這時候丟的不是 JsonException
            throw new JsonException("多選的值有壞掉的字元。", e);
        }
    }

    /// <summary>只回傳欄位數量。刻意不列出欄位值，避免密碼或其他設定跑進 log。</summary>
    public override string ToString() => $"FieldValues（{values.Count} 個欄位）";
}
