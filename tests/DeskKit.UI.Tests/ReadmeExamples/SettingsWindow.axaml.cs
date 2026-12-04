using Avalonia.Controls;
using Avalonia.Interactivity;
using DeskKit.Core.Look;
using DeskKit.Core.Secrets;
using DeskKit.Core.Storage;
using DeskKit.Forms;
using DeskKit.UI.Forms;
using DeskKit.UI.Look;

namespace MyApp;

internal sealed record Settings(IReadOnlyDictionary<string, string> Values, Appearance Look);

internal sealed partial class SettingsWindow : Window
{
    private static readonly SettingField[] Fields =
    [
        new("server", "伺服器網址", FieldKind.Url) { IsRequired = true },
        new("password", "密碼", FieldKind.Secret) { IsRequired = true },
        new("room", "聊天室", FieldKind.Choice) { LoadsChoices = true },
    ];

    private readonly JsonStore<Settings> _settings;
    private readonly ISecretStore _secrets;

    public SettingsWindow(JsonStore<Settings> settings, ISecretStore secrets)
    {
        InitializeComponent();
        _settings = settings;
        _secrets = secrets;

        // 一定要在 InitializeComponent 之後，不然顏色會不見，而且沒有錯誤訊息
        new LookManager(this).Apply(settings.Current.Look);
        ShowSavedSettings();
    }

    // FormView 沒有自己的 DataContext，所以會用視窗的
    private void ShowSavedSettings() =>
        DataContext = new FormModel(Fields, _settings.Current.Values, hasSavedSecret: HasSavedSecret, loadChoices: LoadChoicesAsync);

    // 表單只需要知道有沒有存過，不會拿到密碼
    private bool HasSavedSecret(string field) => _secrets.Read(field) is not null;

    // 使用者按「載入清單」時呼叫。丟例外的話，訊息會顯示在欄位下面
    private async Task<IReadOnlyList<FieldChoice>> LoadChoicesAsync(string field, CancellationToken cancelled)
    {
        await Task.Delay(TimeSpan.FromSeconds(1), TimeProvider.System, cancelled); // 換成向伺服器要清單
        return [new("general", "大家聊天"), new("help", "問問題")];
    }

    private void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        var form = (FormModel)DataContext!;

        // 這次有輸入密碼，或以前存過，都算有填
        var problems = FormRules.Check(Fields, form.Values, field => form.TypedSecrets.ContainsKey(field) || HasSavedSecret(field));
        form.ShowProblems(problems);
        if (problems.Count > 0)
            return;

        _settings.Update(old => old with { Values = form.Values });
        foreach (var (field, secret) in form.TypedSecrets)
            _secrets.Write(field, secret);

        // 存好之後：先清掉輸入過的密碼，再用存好的值建立新的表單，HasChanges 才會變回 false
        form.ForgetTypedSecrets();
        ShowSavedSettings();
    }

    private void OnDiscardClick(object? sender, RoutedEventArgs e)
    {
        // 放棄修改也要清掉，不然輸入過的密碼會留在記憶體裡
        ((FormModel)DataContext!).ForgetTypedSecrets();
        ShowSavedSettings();
    }
}
