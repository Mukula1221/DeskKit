using System.Text.Json;

namespace DeskKit.Forms;

/// <summary>某個欄位的問題。</summary>
/// <param name="FieldKey">有問題的欄位 key。</param>
/// <param name="Message">給使用者看的說明。</param>
public sealed record FieldProblem(string FieldKey, string Message);

/// <summary>檢查使用者填的設定對不對。</summary>
public static class FormRules
{
    /// <summary>
    /// 檢查所有看得到的欄位。隱藏的欄位不檢查。可以從多個執行緒呼叫。
    /// 檢查項目：
    /// <list type="bullet">
    /// <item>必填的要有填。多選一個都沒選（空的陣列、JSON 的 null 或空字串）算沒有填。要用瀏覽器登入的欄位說「還沒登入」。</item>
    /// <item>網址要是 https，而且不能包含帳號或密碼，例如 <c>https://ming:1234@example.com</c>。密碼要用 <see cref="FieldKind.Secret"/> 欄位。</item>
    /// <item>標了 <see cref="SettingField.IsHost"/> 的文字要是主機名稱或 IPv4 位址，後面可以加 port。</item>
    /// <item>單選的值要在選項裡，<see cref="SettingField.LoadsChoices"/> 為 true 時不檢查。</item>
    /// <item>多選的值要是 JSON 字串陣列，不管是不是必填，不然 <see cref="FieldValues.List"/> 會讀不出來。</item>
    /// </list>
    /// </summary>
    /// <param name="fields">欄位清單。</param>
    /// <param name="values">目前填的值，不含密碼。</param>
    /// <param name="hasSecret">某個密碼欄位是不是已經有值，包含以前存的和這次輸入的。</param>
    /// <returns>依欄位清單順序排列的問題，全部正確時是空清單。</returns>
    /// <exception cref="ArgumentNullException">任何參數是 null。</exception>
    public static IReadOnlyList<FieldProblem> Check(
        IReadOnlyList<SettingField> fields, IReadOnlyDictionary<string, string> values, Func<string, bool> hasSecret)
    {
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(hasSecret);

        var problems = new List<FieldProblem>();
        foreach (var field in fields)
        {
            if (!field.IsVisible(values)) continue;

            var value = values.TryGetValue(field.Key, out var v) ? v : "";
            var selected = field.Kind == FieldKind.MultiChoice ? TryReadList(value) : [];
            if (selected is null)
            {
                problems.Add(new(field.Key, "存的內容讀不出來，請重新選擇"));
                continue;
            }

            var isEmpty = field.Kind switch
            {
                FieldKind.Secret => !hasSecret(field.Key),
                FieldKind.MultiChoice => selected.Count == 0,
                _ => string.IsNullOrWhiteSpace(value),
            };

            if (isEmpty)
            {
                if (field.IsRequired) problems.Add(new(field.Key, field is { Kind: FieldKind.Secret, SignIn: not null } ? "還沒登入" : "還沒填"));
                continue;
            }

            switch (field.Kind)
            {
                case FieldKind.Url when HttpsAddress.FindProblem(value, out _) is { } problem:
                    problems.Add(new(field.Key, problem));
                    break;
                case FieldKind.Text when field.IsHost && HostAddress.FindProblem(value, out _, out _) is { } problem:
                    problems.Add(new(field.Key, problem));
                    break;
                case FieldKind.Choice when !field.LoadsChoices && !field.Choices.Any(c => c.Value == value):
                    problems.Add(new(field.Key, "選項不存在"));
                    break;
            }
        }
        return problems;
    }

    private static IReadOnlyList<string>? TryReadList(string value)
    {
        try
        {
            return FieldValues.ReadList(value);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
