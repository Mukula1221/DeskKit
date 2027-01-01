using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DeskKit.Core.Look;
using DeskKit.Forms;
using DeskKit.UI.Forms;
using DeskKit.UI.Look;

namespace DeskKit.UI.Tests;

/// <summary>照一般程式的用法，把表單放在可以捲動的視窗裡。操作都是真的按鍵盤和滑鼠。</summary>
internal sealed class FormWindow : Window, IDisposable
{
    public FormWindow(FormModel model, double width = 560, double height = 1500)
    {
        (Width, Height) = (width, height);
        View = new FormView { DataContext = model };
        Scroll = new ScrollViewer { Content = View };
        Content = Scroll;
        Look = new LookManager(this);
        Look.Apply(new Appearance(LookStyle.Cards, ColorMode.Light, AccentColor.Teal));
        Show();
        UpdateLayout();
    }

    /// <summary>六種欄位都有的表單。</summary>
    public static IReadOnlyList<SettingField> Fields { get; } =
    [
        new("server", "伺服器網址", FieldKind.Url) { IsRequired = true, Help = "瀏覽器登入時用的網址，不含後面的路徑" },
        new("user", "帳號", FieldKind.Text) { IsRequired = true },
        new("password", "密碼", FieldKind.Secret) { Help = "只存在這台電腦的認證管理員，不會寫進設定檔" },
        new("login", "登入方式", FieldKind.Choice)
        {
            Default = "password", IsRequired = true, Choices = [new("password", "帳號和密碼"), new("token", "個人 Token")],
        },
        new("token", "Token", FieldKind.Secret) { VisibleWhen = new("login", "token") },
        new("sound", "有新訊息時播放音效", FieldKind.Toggle) { Help = "電腦設成靜音時不會有聲音" },
        new("volume", "音量", FieldKind.Text) { VisibleWhen = new("sound", "true") },
        new("room", "預設頻道", FieldKind.Choice) { LoadsChoices = true },
        new("rooms", "要通知的頻道", FieldKind.MultiChoice) { LoadsChoices = true },
        new("days", "哪幾天要通知", FieldKind.MultiChoice) { Choices = [new("weekday", "星期一到星期五"), new("weekend", "星期六和星期日")] },
    ];

    public FormView View { get; }

    public ScrollViewer Scroll { get; }

    public LookManager Look { get; }

    public static FormModel Model(
        Dictionary<string, string>? values = null, Func<string, bool>? hasSavedSecret = null,
        Func<string, CancellationToken, Task<IReadOnlyList<FieldChoice>>>? loadChoices = null, IReadOnlyList<SettingField>? fields = null) =>
        new(fields ?? Fields, values ?? [], (key, _) => hasSavedSecret?.Invoke(key) ?? false, loadChoices ?? ((_, _) => throw new NotSupportedException()));

    /// <summary>用螢幕報讀程式會讀到的名稱找，所以找得到就代表名稱是對的。</summary>
    public T Input<T>(string name) where T : Control => Assert.Single(VisibleInputs().OfType<T>(), c => AutomationProperties.GetName(c) == name);

    public Button LoadButton(string field) =>
        Assert.Single(VisibleInputs().OfType<Button>(), b => b.Content is string && b.DataContext is FieldModel f && f.Definition.Label == field);

    /// <summary>多選的每一個開關，照畫面上的順序。</summary>
    public IReadOnlyList<ToggleSwitch> Options(string field) =>
        [.. VisibleInputs().OfType<ItemsControl>().Where(l => l is SwitchGrid or SwitchList && AutomationProperties.GetName(l) == field)
            .SelectMany(l => l.GetRealizedContainers().OrderBy(l.IndexFromContainer)).Cast<ToggleSwitch>()];

    public ToggleSwitch Option(string field, string label) => Assert.Single(Options(field), s => s.DataContext is OptionModel o && o.Label == label);

    /// <summary>多選打開了哪些。</summary>
    public IEnumerable<string> Chosen(string field) => Options(field).Where(s => s.IsChecked == true).Select(s => ((OptionModel)s.DataContext!).Label);

    public bool HasInput(string name) => VisibleInputs().Any(c => AutomationProperties.GetName(c) == name);

    public bool IsShown(string text) => Shown.Texts(this).Any(t => t.Control is TextBlock { Text: { } shown } && shown.Contains(text));

    public void Press(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        this.KeyPressQwerty(key, modifiers);
        this.KeyReleaseQwerty(key, modifiers);
    }

    public void Type(Control input, string text)
    {
        input.Focus();
        this.KeyTextInput(text);
    }

    public void Click(Control control)
    {
        UpdateLayout();
        control.BringIntoView();
        UpdateLayout();
        var center = Shown.Area(control).Center;
        this.MouseDown(center, MouseButton.Left);
        this.MouseUp(center, MouseButton.Left);
        UpdateLayout();
    }

    public void Dispose() => Close();

    private IEnumerable<Control> VisibleInputs() =>
        View.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c.TemplatedParent is null);
}
