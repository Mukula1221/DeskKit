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
    /// 檢查項目：必填、https 網址、單選的值要在選項裡（<see cref="SettingField.LoadsChoices"/> 為 true 時不檢查）。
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
            var isEmpty = field.Kind == FieldKind.Secret ? !hasSecret(field.Key) : string.IsNullOrWhiteSpace(value);

            if (isEmpty)
            {
                if (field.IsRequired) problems.Add(new(field.Key, "必填"));
                continue;
            }

            switch (field.Kind)
            {
                case FieldKind.Url when !IsHttps(value):
                    problems.Add(new(field.Key, "只接受 https 開頭的網址"));
                    break;
                case FieldKind.Choice when !field.LoadsChoices && !field.Choices.Any(c => c.Value == value):
                    problems.Add(new(field.Key, "選項不存在"));
                    break;
            }
        }
        return problems;
    }

    private static bool IsHttps(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;
}
