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

internal sealed record Settings(IReadOnlyDictionary<string, string> Values, Appearance Look, FieldChoice? Room = null);

// 向伺服器要聊天室的清單
internal delegate Task<IReadOnlyList<FieldChoice>> LoadRooms(Uri server, string password, CancellationToken cancelled);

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
    private readonly LoadRooms _loadRooms;
    private IReadOnlyDictionary<string, string> _shown = new Dictionary<string, string>();
    private IReadOnlyList<FieldChoice> _loadedRooms = [];

    public SettingsWindow(JsonStore<Settings> settings, ISecretStore secrets, LoadRooms loadRooms)
    {
        InitializeComponent();
        _settings = settings;
        _secrets = secrets;
        _loadRooms = loadRooms;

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
    private void ShowSavedSettings()
    {
        _shown = _settings.Current.Values;

        // 設定裡只有聊天室的代號。把存過的名稱也給表單，還沒按「載入清單」的時候看到的才是名稱
        FieldChoice[] knownRooms = _settings.Current.Room is { } room ? [room] : [];
        var fields = Fields.Select(f => f.Key == "room" ? f with { Choices = knownRooms } : f).ToList();
        DataContext = new FormModel(fields, _shown, hasSavedSecret: HasSavedSecret, loadChoices: LoadChoicesAsync);
    }

    // 密碼的名稱包含伺服器，例如 password@chat.example.com:443。換了伺服器就是另一個名稱，
    // 所以匯入別人給的設定檔，或網址被改掉的時候，存過的密碼不會送到新的伺服器。
    // 連線的程式也要用這個方法，拿存好的設定去找密碼
    internal static string? SecretName(string field, IReadOnlyDictionary<string, string> values)
    {
        try
        {
            var server = new FieldValues(values, readSecret: _ => null).Url("server");
            return $"{field}@{server.IdnHost}:{server.Port}";
        }
        catch (FormatException)
        {
            return null; // 網址還沒填好，不知道是哪一台伺服器
        }
    }

    // values 是表單裡現在填的，不是存過的設定
    private string? ReadSecret(string field, IReadOnlyDictionary<string, string> values) =>
        SecretName(field, values) is { } name ? _secrets.Read(name) : null;

    // 表單只需要知道有沒有存過，不會拿到密碼
    private bool HasSavedSecret(string field, IReadOnlyDictionary<string, string> values)
    {
        try
        {
            return ReadSecret(field, values) is not null;
        }
        catch (Win32Exception)
        {
            return false; // Windows 認證管理員讀不到，當作沒有存過，請使用者重新輸入
        }
    }

    // 使用者按「載入清單」時呼叫。丟例外的話，訊息會顯示在欄位下面
    private async Task<IReadOnlyList<FieldChoice>> LoadChoicesAsync(string field, CancellationToken cancelled)
    {
        var form = (FormModel)DataContext!;
        var values = new FieldValues(form.Values, readSecret: key => form.TypedSecrets.GetValueOrDefault(key) ?? ReadSecret(key, form.Values));
        if (SecretName("password", form.Values) is null || values.Secret("password") is not { } password)
            throw new InvalidOperationException("要先填好伺服器網址和密碼。");

        return _loadedRooms = await _loadRooms(values.Url("server"), password, cancelled);
    }

    private void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        var form = (FormModel)DataContext!;

        // 這次有輸入密碼，或這一台伺服器以前存過，都算有填
        var problems = FormRules.Check(Fields, form.Values, field => form.TypedSecrets.ContainsKey(field) || HasSavedSecret(field, form.Values));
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
                _secrets.Write(SecretName(field, form.Values)!, secret); // 網址檢查過了，所以一定有名稱

            var room = _loadedRooms.Append(_settings.Current.Room).FirstOrDefault(r => r?.Value == form.Values["room"]);
            _settings.Update(old => old with { Values = form.Values, Room = room });

            // 換了伺服器，舊伺服器的密碼就用不到了。要等設定存好才能刪，不然存不成功的時候，舊的設定會少了密碼
            var oldName = SecretName("password", _shown);
            if (oldName is not null && oldName != SecretName("password", form.Values))
                _secrets.Delete(oldName);
            return null;
        }
        catch (ArgumentException)
        {
            return "密碼太長，或有不能存的字元。"; // 不顯示例外的訊息，畫面上才不可能出現密碼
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
