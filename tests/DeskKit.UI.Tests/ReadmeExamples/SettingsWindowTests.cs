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
using DeskKit.Forms;
using DeskKit.UI.Forms;
using MyApp;

namespace DeskKit.UI.Tests.ReadmeExamples;

/// <summary>
/// 執行 src/DeskKit.UI/README.md 的範例視窗。範例和 README 要一樣，由 Architecture.Tests 的 ReadmeTests 檢查。
/// </summary>
public sealed class SettingsWindowTests : IDisposable
{
    private const string Password = "測試用的密碼";
    private const string OldPassword = "舊伺服器的密碼";
    private const string OldServer = "https://old.example.com";
    private const string OldName = "password@old.example.com:443";
    private const string Hint = "已儲存，要換才需要輸入";

    private readonly string _folder = Directory.CreateTempSubdirectory("DeskKitReadme").FullName;
    private readonly LimitedSecretStore _secrets = new();
    private readonly List<string> _loadedWith = [];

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
        Assert.Equal(["password@example.com:443"], _secrets.Names);
        Assert.Equal(Password, _secrets.Read("password@example.com:443"));
        Assert.Empty(form.TypedSecrets);
        Assert.False(FormOf(window).HasChanges);
    });

    [Fact]
    public Task SavedPassword_IsNotUsedForAnotherServer()
    {
        SaveOldServer();
        return OnWindow(window =>
        {
            Assert.Equal(Hint, Input(window, "密碼（必填）").PlaceholderText);

            // 改網址的途中也不能去讀舊的密碼
            _secrets.Reads.Clear();
            Replace(window, "伺服器網址（必填）", "https://evil.example");
            Assert.Null(Input(window, "密碼（必填）").PlaceholderText);
            Click(window, "儲存");
            Click(window, "載入清單");

            AssertExplained(window, "還沒填", partOfThePassword: OldPassword);
            AssertExplained(window, "要先填好伺服器網址和密碼", partOfThePassword: OldPassword);
            Assert.Contains("password@evil.example:443", _secrets.Reads);
            Assert.DoesNotContain(OldName, _secrets.Reads);
            Assert.Empty(_loadedWith);
            Assert.Equal(OldServer, Load().Current.Values["server"]);

            // 改回來就找得到
            Replace(window, "伺服器網址（必填）", OldServer);
            Assert.Equal(Hint, Input(window, "密碼（必填）").PlaceholderText);
            Assert.False(FormOf(window).HasChanges);
            Click(window, "載入清單");
            Assert.Equal([$"{OldServer}/ {OldPassword}"], _loadedWith);
        });
    }

    [Fact]
    public Task ImportedFileWithAnotherServer_NeedsThePasswordAgain()
    {
        SaveOldServer();
        Load().Update(s => s with { Values = new Dictionary<string, string>(s.Values) { ["server"] = "https://evil.example" } });
        _secrets.Reads.Clear();

        return OnWindow(window =>
        {
            Assert.Null(Input(window, "密碼（必填）").PlaceholderText);
            Click(window, "載入清單");

            Assert.Empty(_loadedWith);
            Assert.DoesNotContain(OldName, _secrets.Reads);
        });
    }

    [Fact]
    public Task SavingAnotherServer_DeletesTheOldPassword()
    {
        SaveOldServer();
        return OnWindow(window =>
        {
            Replace(window, "伺服器網址（必填）", "https://new.example.com:8443/chat");
            Type(window, "密碼（必填）", Password);
            using (LockSettingsFile())
                Click(window, "儲存");

            // 還沒存成功，舊的設定還要用舊的密碼
            Assert.Equal(OldPassword, _secrets.Read(OldName));

            Click(window, "儲存");
            Assert.Equal(["password@new.example.com:8443"], _secrets.Names);
            Assert.Equal(Password, _secrets.Read("password@new.example.com:8443"));
            Assert.False(FormOf(window).HasChanges);
            Assert.Equal(Hint, Input(window, "密碼（必填）").PlaceholderText);
        });
    }

    [Fact]
    public Task OldPasswordThatCannotBeDeleted_IsExplained_AndDeletedTheNextTime()
    {
        SaveOldServer();
        return OnWindow(window =>
        {
            Replace(window, "伺服器網址（必填）", "https://new.example.com");
            Type(window, "密碼（必填）", Password);
            _secrets.CannotDelete = true;
            Click(window, "儲存");
            AssertExplained(window, "密碼庫壞了");

            _secrets.CannotDelete = false;
            Click(window, "儲存");
            Assert.Equal(["password@new.example.com:443"], _secrets.Names);
        });
    }

    [Theory]
    [InlineData("HTTPS://Old.Example.COM:443/another/path", true)]
    [InlineData("https://old.example.com:8443", false)]
    [InlineData("https://old.example.com.evil.example", false)]
    [InlineData("https://old.example.com@evil.example", false)]
    [InlineData("https://old", false)]
    [InlineData("", false)]
    public Task OnlyTheSameServer_FindsThePassword(string address, bool isSame)
    {
        SaveOldServer();
        return OnWindow(window =>
        {
            Replace(window, "伺服器網址（必填）", address);

            Assert.Equal(isSame ? Hint : null, Input(window, "密碼（必填）").PlaceholderText);
        });
    }

    [Fact]
    public Task TypedPassword_IsUsedForLoading_WithoutSaving() => OnWindow(window =>
    {
        Type(window, "伺服器網址（必填）", "https://example.com");
        Type(window, "密碼（必填）", Password);

        Click(window, "載入清單");

        Assert.Equal([$"https://example.com/ {Password}"], _loadedWith);
        Assert.Empty(_secrets.Names);
    });

    [Fact]
    public Task NameOfTheRoom_IsShownAfterSaving()
    {
        SaveOldServer();
        return OnWindow(window =>
        {
            Click(window, "載入清單");
            var rooms = Assert.Single(window.GetVisualDescendants().OfType<ComboBox>());
            rooms.SelectedItem = rooms.Items.Single(i => $"{i}" == "大家聊天");
            Click(window, "儲存");

            // 新的表單還沒有載入過清單
            Assert.Equal("general", FormOf(window).Values["room"]);
            Assert.Equal("大家聊天", $"{Assert.Single(window.GetVisualDescendants().OfType<ComboBox>()).SelectedItem}");
            Assert.Equal(new FieldChoice("general", "大家聊天"), Load().Current.Room);
        });
    }

    [Fact]
    public Task NameOfTheRoom_IsKept_WhenSomethingElseIsSaved_WithoutLoading()
    {
        SaveOldServer();
        var room = new FieldChoice("general", "大家聊天");
        Load().Update(s => s with { Values = new Dictionary<string, string>(s.Values) { ["room"] = room.Value }, Room = room });
        return OnWindow(window =>
        {
            Assert.Equal("大家聊天", $"{Assert.Single(window.GetVisualDescendants().OfType<ComboBox>()).SelectedItem}");

            Type(window, "密碼（必填）", Password);
            Click(window, "儲存");

            Assert.Equal(Password, _secrets.Read(OldName));
            Assert.Equal(room, Load().Current.Room);
        });
    }

    [Fact]
    public Task Discard_ForgetsThePassword_AndStoresNothing() => OnWindow(window =>
    {
        Type(window, "密碼（必填）", Password);
        var form = FormOf(window);
        Assert.NotEmpty(form.TypedSecrets);

        Click(window, "放棄修改");

        Assert.Empty(form.TypedSecrets);
        Assert.Empty(_secrets.Names);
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
        AssertExplained(window, "密碼太長", partOfThePassword: "鑰鑰");
        Assert.False(File.Exists(SettingsFile));
        Assert.Empty(_secrets.Names);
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

    private static TextBox Input(SettingsWindow window, string field) =>
        Assert.Single(window.GetVisualDescendants().OfType<TextBox>(), t => AutomationProperties.GetName(t) == field);

    private static void Type(SettingsWindow window, string field, string text)
    {
        Input(window, field).Focus();
        window.KeyTextInput(text);
    }

    // 一個字一個字改，和使用者一樣
    private static void Replace(SettingsWindow window, string field, string text)
    {
        var input = Input(window, field);
        input.Focus();
        input.SelectAll();
        window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
        foreach (var c in text)
            window.KeyTextInput($"{c}");
        Assert.Equal(text, input.Text ?? "");
    }

    private void SaveOldServer()
    {
        Load().Update(s => s with { Values = new Dictionary<string, string> { ["server"] = OldServer } });
        _secrets.Write(OldName, OldPassword);
    }

    private Task<IReadOnlyList<FieldChoice>> LoadRooms(Uri server, string password, CancellationToken cancelled)
    {
        _loadedWith.Add($"{server} {password}");
        return Task.FromResult<IReadOnlyList<FieldChoice>>([new("general", "大家聊天"), new("help", "問問題")]);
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
        var window = new SettingsWindow(Load(), _secrets, LoadRooms);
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
            return new FileStream(SettingsFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);

        var kept = SettingsFile + ".kept";
        if (File.Exists(SettingsFile)) File.Move(SettingsFile, kept);
        Directory.CreateDirectory(SettingsFile);
        return new Cleanup(() =>
        {
            Directory.Delete(SettingsFile);
            if (File.Exists(kept)) File.Move(kept, SettingsFile);
        });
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
        private readonly SortedSet<string> _names = [];

        public bool IsBroken { get; set; }

        public bool CannotDelete { get; set; }

        /// <summary>讀過的名稱，包含沒有存過的。</summary>
        public List<string> Reads { get; } = [];

        public IReadOnlyCollection<string> Names => _names;

        public string? Read(string name)
        {
            ThrowIfBroken();
            Reads.Add(name);
            return _store.Read(name);
        }

        public void Write(string name, string value)
        {
            ThrowIfBroken();
            if (Encoding.UTF8.GetByteCount(value) > 2560)
                throw new ArgumentException($"密碼 {value} 太長", nameof(value));
            _store.Write(name, value);
            _names.Add(name);
        }

        public void Delete(string name)
        {
            if (CannotDelete) throw new Win32Exception(1312, "密碼庫壞了");
            _store.Delete(name);
            _names.Remove(name);
        }

        public void DeleteStartingWith(string prefix)
        {
            if (CannotDelete) throw new Win32Exception(1312, "密碼庫壞了");
            _store.DeleteStartingWith(prefix);
            _names.RemoveWhere(n => n.StartsWith(prefix, StringComparison.Ordinal));
        }

        private void ThrowIfBroken()
        {
            if (IsBroken) throw new Win32Exception(1312, "密碼庫壞了");
        }
    }
}
