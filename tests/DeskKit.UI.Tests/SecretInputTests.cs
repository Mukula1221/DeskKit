using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Input.TextInput;
using Avalonia.Logging;
using Avalonia.VisualTree;

namespace DeskKit.UI.Tests;

/// <summary>表單的密碼欄位：打進去的密碼只能從 <c>TypedSecrets</c> 拿到，其他地方都不能出現。</summary>
public sealed class SecretInputTests
{
    private const string Secret = "CorrectHorse42";

    [Fact]
    public Task SavedPassword_IsNeverShown() => HeadlessApp.Run(() =>
    {
        using var window = new FormWindow(FormWindow.Model(new() { ["password"] = Secret }, hasSavedSecret: key => key == "password"));

        var input = window.Input<TextBox>("密碼");
        Assert.True(string.IsNullOrEmpty(input.Text));
        Assert.Equal("已儲存，要換才需要輸入", input.PlaceholderText);
        Assert.True(window.IsShown("已儲存，要換才需要輸入"));
    });

    [Fact]
    public Task TypedPassword_IsNotInValues() => HeadlessApp.Run(() =>
    {
        var model = FormWindow.Model();
        using var window = new FormWindow(model);

        window.Type(window.Input<TextBox>("密碼"), Secret);

        Assert.Equal(new Dictionary<string, string> { ["password"] = Secret }, model.TypedSecrets);
        Assert.DoesNotContain("password", model.Values.Keys);
        Assert.DoesNotContain(Secret, model.Values.Values);
        Assert.True(model.HasChanges);
    });

    [Fact]
    public Task ForgetTypedSecrets_EmptiesTheInput() => HeadlessApp.Run(() =>
    {
        var isSaved = false;
        var model = FormWindow.Model(hasSavedSecret: _ => isSaved);
        using var window = new FormWindow(model);
        var input = window.Input<TextBox>("密碼");

        // 分幾次改，一般的輸入框會留下好幾個可以復原的步驟
        window.Type(input, Secret[..5]);
        window.Press(PhysicalKey.Backspace);
        window.Type(input, Secret[4..]);
        Assert.Equal(Secret, model.TypedSecrets["password"]);

        isSaved = true;
        model.ForgetTypedSecrets();
        ExpectEmpty();
        Assert.Equal("已儲存，要換才需要輸入", input.PlaceholderText);

        input.Focus();
        foreach (var (key, modifiers) in new[]
        {
            (PhysicalKey.Z, RawInputModifiers.Control), (PhysicalKey.Z, RawInputModifiers.Control), (PhysicalKey.Y, RawInputModifiers.Control),
            (PhysicalKey.Z, RawInputModifiers.Control | RawInputModifiers.Shift), (PhysicalKey.Backspace, RawInputModifiers.Alt),
        })
        {
            window.Press(key, modifiers);
            ExpectEmpty();
        }

        // 右鍵選單的復原
        input.Undo();
        ExpectEmpty();
        input.Redo();
        ExpectEmpty();

        void ExpectEmpty()
        {
            Assert.True(string.IsNullOrEmpty(input.Text));
            Assert.Empty(model.TypedSecrets);
        }
    });

    [Fact]
    public Task SecretDeletedByTheUser_CannotBeBroughtBack() => HeadlessApp.Run(() =>
    {
        // 先自己刪掉再存檔：輸入框本來就是空的，ForgetTypedSecrets 沒有東西可以清，復原的步驟也就不會被清掉
        var model = FormWindow.Model();
        using var window = new FormWindow(model);
        var input = window.Input<TextBox>("密碼");
        window.Type(input, Secret);
        window.Press(PhysicalKey.A, RawInputModifiers.Control);
        window.Press(PhysicalKey.Delete);
        Assert.Empty(model.TypedSecrets);

        model.ForgetTypedSecrets();
        window.Press(PhysicalKey.Z, RawInputModifiers.Control);

        Assert.True(string.IsNullOrEmpty(input.Text));
        Assert.Empty(model.TypedSecrets);
    });

    [Fact]
    public Task SecretInput_CannotBeCopied() => HeadlessApp.RunAsync(async () =>
    {
        using var window = new FormWindow(FormWindow.Model(new() { ["user"] = "ming" }));
        var clipboard = window.Clipboard!;

        // 先確認這樣按，一般的文字真的會複製
        window.Input<TextBox>("帳號（必填）").Focus();
        window.Press(PhysicalKey.A, RawInputModifiers.Control);
        window.Press(PhysicalKey.C, RawInputModifiers.Control);
        Assert.Equal("ming", await clipboard.TryGetTextAsync());

        var input = window.Input<TextBox>("密碼");
        window.Type(input, Secret);
        foreach (var (key, modifiers) in new[]
        {
            (PhysicalKey.C, RawInputModifiers.Control), (PhysicalKey.Insert, RawInputModifiers.Control),
            (PhysicalKey.X, RawInputModifiers.Control), (PhysicalKey.Delete, RawInputModifiers.Shift),
        })
        {
            input.SelectAll();
            window.Press(key, modifiers);
            Assert.Equal("ming", await clipboard.TryGetTextAsync());
            input.Text = Secret;
        }

        // 右鍵選單的複製和剪下，看這兩個決定能不能按
        input.SelectAll();
        Assert.False(input.CanCopy);
        Assert.False(input.CanCut);
    });

    [Fact]
    public Task SecretInput_HasNoButtonToRevealIt() => HeadlessApp.Run(() =>
    {
        using var window = new FormWindow(FormWindow.Model());
        var input = window.Input<TextBox>("密碼");
        window.Type(input, Secret);
        window.UpdateLayout();

        Assert.False(input.RevealPassword);
        Assert.DoesNotContain(input.GetVisualDescendants(), v => v is Button or ToggleButton && v.IsEffectivelyVisible);
        Assert.DoesNotContain(Shown.Texts(window), t => t.Control is TextBlock { Text: { } text } && text.Contains(Secret));
    });

    [Fact]
    public Task SecretInput_IsMarkedAsAPassword_ForInputMethods() => HeadlessApp.Run(() =>
    {
        using var window = new FormWindow(FormWindow.Model());
        var input = window.Input<TextBox>("密碼");

        var options = TextInputOptions.FromStyledElement(input);
        Assert.Equal(TextInputContentType.Password, options.ContentType);
        Assert.True(options.IsSensitive);
        Assert.False(options.ShowSuggestions);

        // Avalonia 12.2.1 在 Windows 上不理會上面的標示，所以整個不經過輸入法
        Assert.False(InputMethod.GetIsInputMethodEnabled(input));
        Assert.True(InputMethod.GetIsInputMethodEnabled(window.Input<TextBox>("帳號（必填）")));
    });

    [Fact]
    public Task SecretInput_IsNotReadByScreenReaders() => HeadlessApp.Run(() =>
    {
        using var window = new FormWindow(FormWindow.Model(new() { ["user"] = "ming" }));
        var input = window.Input<TextBox>("密碼");
        var announced = new List<string>();
        foreach (var peer in Peers(window))
            peer.PropertyChanged += (_, e) => announced.Add($"{e.OldValue} {e.NewValue}");

        window.Type(input, Secret[..5]);
        window.Type(input, Secret[5..]);
        input.SelectAll();

        // 一般欄位的內容讀得到，代表這個檢查找得到東西
        var readable = Peers(window).SelectMany(TextsOf).ToList();
        Assert.Contains("ming", readable);
        Assert.NotEmpty(announced);
        Assert.DoesNotContain(readable.Concat(announced), t => t.Contains(Secret[..5]) || t.Contains(Secret[5..]));
    });

    [Fact]
    public Task TypedPassword_IsNotInAnyLog() => HeadlessApp.Run(() =>
    {
        var before = Logger.Sink;
        var log = new EverythingLog();
        using var trace = new TraceText();
        try
        {
            Logger.Sink = log;
            var model = FormWindow.Model();
            using var window = new FormWindow(model);
            var login = window.Input<ComboBox>("登入方式（必填）");
            login.SelectedIndex = 1;
            window.UpdateLayout();
            window.Type(window.Input<TextBox>("密碼"), Secret);
            window.Type(window.Input<TextBox>("Token"), Secret);
            login.SelectedIndex = 0;
            model.ShowProblems([new("password", "登入失敗")]);
            model.ForgetTypedSecrets();
            window.View.DataContext = FormWindow.Model();
            window.UpdateLayout();
        }
        finally
        {
            Logger.Sink = before;
        }

        // Avalonia 在最細的等級會記下每個屬性的值，任何密碼輸入框都一樣。這裡擋不了，所以寫在 FormView 的說明裡
        var others = log.Lines.Where(l => !l.StartsWith("Property Verbose Avalonia.Controls.", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(others);
        Assert.DoesNotContain(others, l => l.Contains(Secret[..4]));
        Assert.DoesNotContain(Secret[..4], trace.Text);

        // 綁定寫錯的話，畫面不會出錯，只會寫在 log，而且可能帶著值
        Assert.DoesNotContain(log.Lines, l => l.StartsWith(LogArea.Binding, StringComparison.Ordinal));
    });

    private static IEnumerable<AutomationPeer> Peers(Window window) => All(ControlAutomationPeer.CreatePeerForElement(window));

    private static IEnumerable<AutomationPeer> All(AutomationPeer peer) => peer.GetChildren().SelectMany(All).Prepend(peer);

    private static IEnumerable<string> TextsOf(AutomationPeer peer) =>
        new[]
        {
            peer.GetName(), peer.GetHelpText(), peer.GetItemStatus(), peer.GetItemType(), peer.GetAutomationId(), peer.GetClassName(),
            peer.GetPlaceholderText(), peer.GetProvider<IValueProvider>()?.Value,
        }.OfType<string>();

    private sealed class EverythingLog : ILogSink
    {
        public List<string> Lines { get; } = [];

        public bool IsEnabled(LogEventLevel level, string area) => true;

        public void Log(LogEventLevel level, string area, object? source, string messageTemplate) =>
            Lines.Add($"{area} {level} {source} {messageTemplate}");

        public void Log(LogEventLevel level, string area, object? source, string messageTemplate, params object?[] propertyValues) =>
            Lines.Add($"{area} {level} {source} {messageTemplate} {string.Join(" ", propertyValues)}");
    }
}
