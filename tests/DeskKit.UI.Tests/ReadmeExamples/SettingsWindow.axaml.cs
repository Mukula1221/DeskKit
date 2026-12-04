using System.ComponentModel;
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

        // 一定要在 InitializeComponent 之後，不然顏色可能會不見，而且沒有錯誤訊息
        new LookManager(this).Apply(settings.Current.Look);
        ShowSavedSettings();
    }

    protected override void OnClosed(EventArgs e)
    {
        // 沒有儲存就關掉視窗，輸入過的密碼也要清掉，不然會留在記憶體裡
        ((FormModel)DataContext!).ForgetTypedSecrets();
        base.OnClosed(e);
    }

    // FormView 沒有自己的 DataContext，所以會用視窗的
    private void ShowSavedSettings() =>
        DataContext = new FormModel(Fields, _settings.Current.Values, hasSavedSecret: HasSavedSecret, loadChoices: LoadChoicesAsync);

    // 表單只需要知道有沒有存過，不會拿到密碼
    private bool HasSavedSecret(string field)
    {
        try
        {
            return _secrets.Read(field) is not null;
        }
        catch (Win32Exception)
        {
            return false; // Windows 認證管理員讀不到，當作沒有存過，請使用者重新輸入
        }
    }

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
        if (problems.Count == 0 && Save(form) is { } reason)
            problems = [new FieldProblem("", $"沒有全部存好。{reason}")];

        form.ShowProblems(problems);
        if (problems.Count > 0)
            return;

        // 存好之後：先清掉輸入過的密碼，再用存好的值建立新的表單，HasChanges 才會變回 false
        form.ForgetTypedSecrets();
        ShowSavedSettings();
    }

    // 全部存好就回傳 null，不然回傳給使用者看的原因
    private string? Save(FormModel form)
    {
        try
        {
            // 先存密碼。密碼太長的話，再按幾次儲存都一樣，要在改到設定之前就停下來。
            // 設定寫不進去，通常是別的程式暫時開著檔案，再按一次儲存就好
            foreach (var (field, secret) in form.TypedSecrets)
                _secrets.Write(field, secret);

            _settings.Update(old => old with { Values = form.Values });
            return null;
        }
        catch (ArgumentException)
        {
            return "內容太長，或有不能存的字元。"; // 不顯示例外的訊息，畫面上才不可能出現密碼
        }
        catch (Exception error) when (error is Win32Exception or IOException or UnauthorizedAccessException)
        {
            return error.Message;
        }
    }

    private void OnDiscardClick(object? sender, RoutedEventArgs e)
    {
        ((FormModel)DataContext!).ForgetTypedSecrets();
        ShowSavedSettings();
    }
}
