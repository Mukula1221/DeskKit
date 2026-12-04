using System.ComponentModel;
using System.Text;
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
    private const string Password = "測試用的密碼";

    private readonly string _folder = Directory.CreateTempSubdirectory("DeskKitReadme").FullName;
    private readonly LimitedSecretStore _secrets = new();

    private string SettingsFile => Path.Combine(_folder, "settings.json");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public Task Save_ChecksFirst_ThenStoresAndForgetsThePassword() => OnWindow(window =>
    {
        Type(window, "伺服器網址（必填）", "https://example.com");
        Click(window, "儲存");
        Assert.Empty(Load().Current.Values);

        Type(window, "密碼（必填）", Password);
        var form = FormOf(window);
        Click(window, "儲存");

        Assert.Equal("https://example.com", Load().Current.Values["server"]);
        Assert.Equal(Password, _secrets.Read("password"));
        Assert.Empty(form.TypedSecrets);
        Assert.False(FormOf(window).HasChanges);
    });

    [Fact]
    public Task Discard_ForgetsThePassword_AndStoresNothing() => OnWindow(window =>
    {
        Type(window, "密碼（必填）", Password);
        var form = FormOf(window);
        Assert.NotEmpty(form.TypedSecrets);

        Click(window, "放棄修改");

        Assert.Empty(form.TypedSecrets);
        Assert.Null(_secrets.Read("password"));
        Assert.False(FormOf(window).HasChanges);
    });

    [Fact]
    public Task Close_ForgetsThePassword() => OnWindow(window =>
    {
        Type(window, "密碼（必填）", Password);
        var form = FormOf(window);
        Assert.NotEmpty(form.TypedSecrets);

        window.Close();

        Assert.Empty(form.TypedSecrets);
    });

    [Fact]
    public Task SettingsFileThatCannotBeWritten_IsExplained_AndCanBeSavedAgain() => OnWindow(window =>
    {
        Type(window, "伺服器網址（必填）", "https://example.com");
        Type(window, "密碼（必填）", Password);

        using (LockSettingsFile())
            Click(window, "儲存");

        AssertExplained(window, "沒有全部存好");
        Assert.True(FormOf(window).HasChanges);

        Click(window, "儲存");
        Assert.Equal("https://example.com", Load().Current.Values["server"]);
        Assert.False(FormOf(window).HasChanges);
    });

    [Fact]
    public Task PasswordThatCannotBeStored_IsExplained_AndChangesNothing() => OnWindow(window =>
    {
        Type(window, "伺服器網址（必填）", "https://example.com");
        Type(window, "密碼（必填）", new string('鑰', 1000));
        Click(window, "儲存");

        // 畫面會截斷很長的文字，所以找其中一小段
        AssertExplained(window, "太長", partOfThePassword: "鑰鑰");
        Assert.False(File.Exists(SettingsFile));
        Assert.Null(_secrets.Read("password"));
    });

    [Fact]
    public Task StoreThatDoesNotWork_IsExplained_AndCloseStillForgetsThePassword() => OnWindow(window =>
    {
        Type(window, "伺服器網址（必填）", "https://example.com");
        Type(window, "密碼（必填）", Password);
        var form = FormOf(window);
        _secrets.IsBroken = true;

        Click(window, "儲存");
        AssertExplained(window, "密碼庫壞了");
        Assert.False(File.Exists(SettingsFile));

        window.Close();
        Assert.Empty(form.TypedSecrets);
    });

    [Fact]
    public Task StoreThatCannotBeRead_DoesNotStopTheWindowFromOpening()
    {
        _secrets.IsBroken = true;
        return OnWindow(window => Assert.False(FormOf(window).HasChanges));
    }

    private static FormModel FormOf(SettingsWindow window) => Assert.IsType<FormModel>(window.DataContext);

    private static void AssertExplained(SettingsWindow window, string reason, string partOfThePassword = Password)
    {
        window.UpdateLayout();
        var shown = window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "").ToList();
        Assert.Contains(shown, t => t.Contains(reason));
        Assert.DoesNotContain(shown, t => t.Contains(partOfThePassword));
    }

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

    private JsonStore<Settings> Load() => new(SettingsFile, new Settings(new Dictionary<string, string>(), Appearance.Default));

    /// <summary>讓設定檔暫時寫不進去。Windows 上是別的程式正開著，其他系統不會因為這樣失敗，所以在同一個位置放資料夾。</summary>
    private IDisposable LockSettingsFile()
    {
        if (OperatingSystem.IsWindows())
            return new FileStream(SettingsFile, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read);

        Directory.CreateDirectory(SettingsFile);
        return new Cleanup(() => Directory.Delete(SettingsFile));
    }

    private sealed class Cleanup(Action action) : IDisposable
    {
        public void Dispose() => action();
    }

    /// <summary>
    /// 失敗的方式和 DeskKit.Platform 的 WindowsSecretStore 一樣：最多 2560 bytes，超過丟 ArgumentException。
    /// 不能用的時候，讀和寫都丟 Win32Exception。ArgumentException 的訊息故意放密碼，確認畫面上不會出現。
    /// </summary>
    private sealed class LimitedSecretStore : ISecretStore
    {
        private readonly MemorySecretStore _store = new();

        public bool IsBroken { get; set; }

        public string? Read(string name)
        {
            ThrowIfBroken();
            return _store.Read(name);
        }

        public void Write(string name, string value)
        {
            ThrowIfBroken();
            if (Encoding.UTF8.GetByteCount(value) > 2560)
                throw new ArgumentException($"密碼 {value} 太長", nameof(value));
            _store.Write(name, value);
        }

        public void Delete(string name) => _store.Delete(name);

        private void ThrowIfBroken()
        {
            if (IsBroken) throw new Win32Exception(1312, "密碼庫壞了");
        }
    }
}
