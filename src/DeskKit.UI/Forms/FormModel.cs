using CommunityToolkit.Mvvm.ComponentModel;
using DeskKit.Forms;

namespace DeskKit.UI.Forms;

/// <summary>
/// 一份設定表單的內容：使用者現在填了什麼、有沒有改、哪裡有問題。交給 <see cref="FormView"/> 的 <c>DataContext</c> 就會畫出來。
/// </summary>
/// <remarks>
/// <para>存檔的步驟：</para>
/// <list type="number">
/// <item>用 <see cref="FormRules.Check"/> 檢查 <see cref="Values"/>，有問題就交給 <see cref="ShowProblems"/>，不要存。</item>
/// <item>存 <see cref="Values"/>，把 <see cref="TypedSecrets"/> 存進密碼庫。</item>
/// <item>呼叫 <see cref="ForgetTypedSecrets"/>，密碼才不會留在畫面上。</item>
/// <item>
/// 用存好的值建立新的 <see cref="FormModel"/>，換掉 <see cref="FormView"/> 的 <c>DataContext</c>。
/// <see cref="HasChanges"/> 是和建立的時候比，不換的話會一直是 true。
/// </item>
/// </list>
/// <para>
/// 使用者放棄修改的時候，也要呼叫 <see cref="ForgetTypedSecrets"/>，再關掉表單或換成新的 <see cref="FormModel"/>。
/// 不呼叫的話，輸入過的密碼會跟著這個 <see cref="FormModel"/> 留在記憶體裡，表單再拿出來用也還看得到。
/// </para>
/// <para>
/// <see cref="Values"/>、<see cref="TypedSecrets"/> 和 <see cref="HasChanges"/> 改變時會觸發 <c>PropertyChanged</c>，
/// 所以儲存按鈕的 <c>IsEnabled</c> 可以直接綁 <see cref="HasChanges"/>。
/// </para>
/// <para>只能在畫面執行緒（UI thread）上使用。</para>
/// </remarks>
public sealed class FormModel : ObservableObject
{
    private readonly Func<string, IReadOnlyDictionary<string, string>, bool> _hasSavedSecret;
    private readonly List<FieldProblem> _unplacedProblems = [];
    private string? _otherProblems;
    private bool _hasChanges;

    /// <summary>建立表單。</summary>
    /// <param name="fields">要填的欄位，照這個順序排列。</param>
    /// <param name="values">
    /// 以前存的值。沒有存過的用 <see cref="SettingField.Default"/>。密碼欄位不會用到，多出來的 key 會略過。
    /// </param>
    /// <param name="hasSavedSecret">
    /// 某個密碼欄位（key）有沒有存過密碼。第二個參數是表單現在填的 <see cref="Values"/>。表單只需要知道有沒有，不會拿到密碼。
    /// 密碼通常只給某一台伺服器用，所以要看現在填的伺服器有沒有存過，不能只看 key。不然使用者換了伺服器，畫面還是寫「已儲存」。
    /// 建立時、<see cref="ForgetTypedSecrets"/>，以及使用者每次改了密碼以外的欄位都會呼叫，所以要很快返回。
    /// 丟的例外會直接丟給呼叫端。使用者改欄位的時候呼叫端是 Avalonia，會把例外當成正在改的那個輸入框的錯誤，
    /// 使用者看不懂，所以讀不到密碼庫時要自己接住例外，當作沒有存過。
    /// </param>
    /// <param name="loadChoices">
    /// 使用者按「載入清單」時，取得 <see cref="SettingField.LoadsChoices"/> 欄位（key）的選項。
    /// 在畫面執行緒上呼叫，所以不能在裡面等待，可以在任何執行緒完成。丟例外時，表單會把例外的訊息顯示在那個欄位下面。
    /// 表單從畫面上拿掉，或換成別的 <see cref="FormModel"/> 時，<see cref="CancellationToken"/> 會取消。
    /// </param>
    /// <param name="signIn">
    /// 使用者按「用瀏覽器登入」時，讓他登入 <see cref="SettingField.SignIn"/> 的那個服務，回傳要當成密碼存起來的登入資料，例如用 DeskKit.Core 的 <c>BrowserSignIn</c>。
    /// 呼叫、取消和丟例外的規則和 <paramref name="loadChoices"/> 一樣。使用者之後改了帳號、網址這類欄位，表單會丟掉登入資料，請他再登入一次。
    /// </param>
    /// <param name="sectionOf">
    /// 欄位要放在哪一張卡片，回傳卡片的標題。接在一起、標題一樣的放同一張。null 的話整份表單一張卡片，沒有標題。
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="signIn"/> 和 <paramref name="sectionOf"/> 以外的參數是 null。</exception>
    /// <exception cref="ArgumentException"><paramref name="fields"/> 裡有兩個欄位的 key 一樣，或有欄位要用瀏覽器登入但沒有給 <paramref name="signIn"/>。</exception>
    public FormModel(
        IReadOnlyList<SettingField> fields, IReadOnlyDictionary<string, string> values,
        Func<string, IReadOnlyDictionary<string, string>, bool> hasSavedSecret,
        Func<string, CancellationToken, Task<IReadOnlyList<FieldChoice>>> loadChoices, Func<string, CancellationToken, Task<string>>? signIn = null,
        Func<SettingField, string>? sectionOf = null)
    {
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(hasSavedSecret);
        ArgumentNullException.ThrowIfNull(loadChoices);
        if (fields.CountBy(f => f.Key).FirstOrDefault(c => c.Value > 1) is { Key: { } key })
            throw new ArgumentException($"有兩個欄位的 key 都是 {key}。", nameof(fields));
        if (signIn is null && fields.FirstOrDefault(NeedsBrowser) is { } browser)
            throw new ArgumentException($"欄位 {browser.Key} 要用瀏覽器登入，但是沒有給 {nameof(signIn)}。", nameof(signIn));

        _hasSavedSecret = hasSavedSecret;
        Fields = [.. fields.Select(Create)];
        Sections = Divide(Fields, sectionOf);
        AskForSavedSecrets();
        Refresh();
        foreach (var field in Fields)
            field.Edited += field is SecretFieldModel ? OnEdited : OnValueEdited;

        FieldModel Create(SettingField field)
        {
            var value = values.GetValueOrDefault(field.Key, field.Default);
            return field.Kind switch
            {
                FieldKind.Secret when NeedsBrowser(field) => new SignInFieldModel(field, signIn!, () => Who(field.SignIn!)),
                FieldKind.Secret => new SecretFieldModel(field),
                FieldKind.Toggle => new ToggleFieldModel(field, value),
                FieldKind.Choice => new ChoiceFieldModel(field, value, loadChoices),
                FieldKind.MultiChoice => new MultiChoiceFieldModel(field, value, loadChoices),
                _ => new TextFieldModel(field, value),
            };
        }
    }

    /// <summary>
    /// 現在填的值，包含隱藏的欄位，所以條件切過去再切回來，什麼都不會少。不含密碼欄位。
    /// 勾選一律是 "true" 或 "false"。每次讀都是當下的一份，之後再改也不會變。
    /// </summary>
    public IReadOnlyDictionary<string, string> Values => Fields.OfType<ValueFieldModel>().ToDictionary(f => f.Key, f => f.Value);

    /// <summary>
    /// 這次輸入的密碼，只有看得到的欄位。沒有輸入的不在裡面，代表沿用以前存的。每次讀都是當下的一份。
    /// </summary>
    public IReadOnlyDictionary<string, string> TypedSecrets =>
        Fields.OfType<SecretFieldModel>().Where(f => f.HasChanges).ToDictionary(f => f.Key, f => f.Typed!);

    /// <summary>
    /// 和建立的時候比，有沒有改變。改回原本的值就是 false。有輸入密碼（<see cref="TypedSecrets"/> 不是空的）就是 true。
    /// </summary>
    public bool HasChanges
    {
        get => _hasChanges;
        private set => SetProperty(ref _hasChanges, value);
    }

    internal IReadOnlyList<FieldModel> Fields { get; }

    /// <summary>每一張卡片，至少有一張。沒有欄位時那一張是空的。</summary>
    internal IReadOnlyList<FormSection> Sections { get; }

    /// <summary>沒有地方放的問題，顯示在表單最上面。</summary>
    internal string? OtherProblems
    {
        get => _otherProblems;
        private set => SetProperty(ref _otherProblems, value);
    }

    /// <summary>
    /// 清掉所有輸入過的密碼，包含隱藏的欄位，使用者按「復原」也叫不回來。存好密碼之後要呼叫，使用者放棄修改的時候也要。
    /// 接著重新問一次有沒有存過密碼，更新「已儲存」的提示文字。
    /// </summary>
    /// <remarks>如果 <c>hasSavedSecret</c> 丟例外，例外會直接丟出來，但是密碼已經清掉了。</remarks>
    public void ForgetTypedSecrets()
    {
        foreach (var field in Fields.OfType<SecretFieldModel>())
            field.Forget();
        OnEdited();
        AskForSavedSecrets();
    }

    /// <summary>
    /// 重新問一次有沒有存過密碼，更新「已儲存」和「已登入」。表單打開之後，存著的密碼不能用了或被刪掉時呼叫。
    /// </summary>
    /// <remarks>如果 <c>hasSavedSecret</c> 丟例外，例外會直接丟出來。</remarks>
    public void RefreshSavedSecrets() => AskForSavedSecrets();

    /// <summary>
    /// 存好之後換成新的表單時，把舊的表單載入過的清單拿過來用，使用者才不用再按一次「載入清單」，畫面也不會變短。
    /// </summary>
    /// <param name="previous">換掉的那一份，欄位的 key 一樣的才會拿。</param>
    /// <exception cref="ArgumentNullException"><paramref name="previous"/> 是 null。</exception>
    public void TakeLoadedChoices(FormModel previous)
    {
        ArgumentNullException.ThrowIfNull(previous);
        foreach (var field in Fields.OfType<ChoicesFieldModel>())
        {
            if (previous.Fields.OfType<ChoicesFieldModel>().FirstOrDefault(f => f.Key == field.Key) is { } old)
                field.TakeLoaded(old);
        }
    }

    /// <summary>
    /// 把問題顯示在欄位下面，取代上一次的。使用者改了那個欄位，問題就會消失。
    /// 找不到欄位，或欄位現在是隱藏的，會顯示在表單最上面。隱藏的欄位後來出現的話，問題會移到欄位下面。
    /// 問題的說明可以直接放外面來的文字。
    /// </summary>
    /// <param name="problems">要顯示的問題，空的就是全部清掉。</param>
    /// <exception cref="ArgumentNullException"><paramref name="problems"/> 是 null。</exception>
    public void ShowProblems(IReadOnlyList<FieldProblem> problems)
    {
        ArgumentNullException.ThrowIfNull(problems);

        foreach (var field in Fields)
            field.Problem = null;
        _unplacedProblems.Clear();
        _unplacedProblems.AddRange(problems);
        PlaceProblems();
    }

    /// <summary>表單不在畫面上了，正在載入的清單和正在等的登入都不用了。</summary>
    internal void CancelLoading()
    {
        foreach (var field in Fields.OfType<ChoicesFieldModel>())
            field.CancelLoading();
        foreach (var field in Fields.OfType<SignInFieldModel>())
            field.CancelSignIn();
    }

    private static List<FormSection> Divide(IReadOnlyList<FieldModel> fields, Func<SettingField, string>? sectionOf)
    {
        if (sectionOf is null || fields.Count == 0)
            return [new FormSection(null, fields)];

        var sections = new List<FormSection>();
        for (var i = 0; i < fields.Count;)
        {
            var title = sectionOf(fields[i].Definition);
            var here = fields.Skip(i).TakeWhile(f => sectionOf(f.Definition) == title).ToList();
            sections.Add(new FormSection(title, here));
            i += here.Count;
        }

        return sections;
    }

    private static bool NeedsBrowser(SettingField field) => field is { Kind: FieldKind.Secret, SignIn: not null };

    // 決定登入的是誰的那幾欄。前後的空白不算，存檔時也不算
    private string Who(FieldSignIn signIn) => string.Join('\n', Fields.OfType<ValueFieldModel>()
        .Where(f => f.Definition.IsIdentity || f.Definition.Kind == FieldKind.Url || f.Key == signIn.ClientIdKey || f.Key == signIn.AccountKey)
        .Select(f => $"{f.Key}={f.Value.Trim()}"));

    private void PlaceProblems()
    {
        foreach (var field in Fields.Where(f => f.IsVisible))
        {
            if (Join(_unplacedProblems.Where(p => p.FieldKey == field.Key)) is { } problem)
                field.Problem = problem;
            _unplacedProblems.RemoveAll(p => p.FieldKey == field.Key);
        }

        OtherProblems = Join(_unplacedProblems);

        static string? Join(IEnumerable<FieldProblem> problems)
        {
            var lines = problems.Select(p => FieldModel.Readable(p.Message, whenEmpty: "沒有說明原因。")).ToList();
            return lines.Count == 0 ? null : string.Join('\n', lines);
        }
    }

    private void AskForSavedSecrets()
    {
        var values = Values;
        foreach (var field in Fields.OfType<SecretFieldModel>())
            field.IsSaved = _hasSavedSecret(field.Key, values);
    }

    // 最後才問：問的時候丟例外的話，其他的都已經更新好了
    private void OnValueEdited()
    {
        foreach (var field in Fields.OfType<SignInFieldModel>())
            field.ForgetIfSomeoneElse();
        OnEdited();
        AskForSavedSecrets();
    }

    private void OnEdited()
    {
        Refresh();
        OnPropertyChanged(nameof(Values));
        OnPropertyChanged(nameof(TypedSecrets));
    }

    private void Refresh()
    {
        var values = Values;
        foreach (var field in Fields)
            field.IsVisible = field.Definition.IsVisible(values);
        foreach (var section in Sections)
            section.Refresh();
        PlaceProblems();
        HasChanges = Fields.Any(f => f.HasChanges);
    }
}
