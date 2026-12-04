using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DeskKit.Core.Look;
using DeskKit.Core.Secrets;
using DeskKit.Core.Storage;
using DeskKit.UI.Forms;
using MyApp;

namespace DeskKit.UI.Tests.ReadmeExamples;

/// <summary>
/// 執行 src/DeskKit.UI/README.md 的範例視窗。範例和 README 要一樣，由 Architecture.Tests 的 ReadmeTests 檢查。
/// </summary>
public sealed class SettingsWindowTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("DeskKitReadme").FullName;
    private readonly MemorySecretStore _secrets = new();

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public Task Save_ChecksFirst_ThenStoresAndForgetsThePassword() => OnWindow(window =>
    {
        Type(window, "伺服器網址（必填）", "https://example.com");
        Click(window, "儲存");
        Assert.Empty(Load().Current.Values);

        Type(window, "密碼（必填）", "測試用的密碼");
        var form = (FormModel)window.DataContext!;
        Click(window, "儲存");

        Assert.Equal("https://example.com", Load().Current.Values["server"]);
        Assert.Equal("測試用的密碼", _secrets.Read("password"));
        Assert.Empty(form.TypedSecrets);
        Assert.False(Assert.IsType<FormModel>(window.DataContext).HasChanges);
    });

    [Fact]
    public Task Discard_ForgetsThePassword_AndStoresNothing() => OnWindow(window =>
    {
        Type(window, "密碼（必填）", "測試用的密碼");
        var form = (FormModel)window.DataContext!;
        Assert.NotEmpty(form.TypedSecrets);

        Click(window, "放棄修改");

        Assert.Empty(form.TypedSecrets);
        Assert.Null(_secrets.Read("password"));
        Assert.False(Assert.IsType<FormModel>(window.DataContext).HasChanges);
    });

    private static void Type(SettingsWindow window, string field, string text)
    {
        Assert.Single(window.GetVisualDescendants().OfType<TextBox>(), t => AutomationProperties.GetName(t) == field).Focus();
        window.KeyTextInput(text);
    }

    private static void Click(SettingsWindow window, string text)
    {
        window.UpdateLayout();
        var button = Assert.Single(window.GetVisualDescendants().OfType<Button>(), b => b.Content as string == text);
        var center = Shown.Area(button).Center;
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
        window.UpdateLayout();
    }

    private Task OnWindow(Action<SettingsWindow> test) => HeadlessApp.Run(() =>
    {
        var window = new SettingsWindow(Load(), _secrets);
        window.Show();
        try
        {
            test(window);
        }
        finally
        {
            window.Close();
        }
    });

    private JsonStore<Settings> Load() =>
        new(Path.Combine(_folder, "settings.json"), new Settings(new Dictionary<string, string>(), Appearance.Default));
}
