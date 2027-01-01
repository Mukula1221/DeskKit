using System.Diagnostics;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeskKit.Forms;
using DeskKit.UI.Forms;
using DeskKit.UI.Look;

namespace DeskKit.UI.Tests;

public sealed class FormViewTests
{
    [Fact]
    public Task EveryKindOfField_HasAControl() => HeadlessApp.Run(() =>
    {
        var model = FormWindow.Model(new()
        {
            ["server"] = "https://example.com", ["user"] = "ming", ["sound"] = "true", ["volume"] = "80", ["days"] = """["weekend"]""",
        });
        using var window = new FormWindow(model);

        Assert.Equal("https://example.com", window.Input<TextBox>("伺服器網址（必填）").Text);
        Assert.Equal("ming", window.Input<TextBox>("帳號（必填）").Text);
        Assert.NotEqual(default, window.Input<TextBox>("密碼").PasswordChar);
        Assert.Equal("帳號和密碼", window.Input<ComboBox>("登入方式（必填）").SelectedItem?.ToString());
        Assert.True(window.Input<ToggleSwitch>("有新訊息時播放音效").IsChecked);
        Assert.False(window.Option("哪幾天要通知", "星期一到星期五").IsChecked);
        Assert.True(window.Option("哪幾天要通知", "星期六和星期日").IsChecked);
        Assert.Equal("載入清單", window.LoadButton("預設頻道").Content);
        Assert.Equal(["星期六和星期日"], window.Chosen("哪幾天要通知"));

        // 還沒載入，也沒有選過的
        Assert.False(window.HasInput("要通知的頻道"));
        Assert.Empty(window.Options("要通知的頻道"));
        foreach (var field in FormWindow.Fields.Where(f => f.Help is not null))
            Assert.True(window.IsShown(field.Help!));

        // 光是打開表單，不能改到任何東西
        Assert.False(model.HasChanges);
    });

    // 插件可以沒有任何設定。只藏卡片，插件回報的其他錯誤還是要看得到
    [Fact]
    public Task WithoutFields_ShowsNoEmptyCard_ButStillShowsOtherProblems() => HeadlessApp.Run(() =>
    {
        var model = FormWindow.Model(fields: []);
        using var window = new FormWindow(model);
        var card = Assert.Single(window.View.GetVisualDescendants().OfType<Border>(), b => b.Classes.Contains("settings"));

        Assert.False(card.IsEffectivelyVisible);
        Assert.Equal(0, window.View.DesiredSize.Height);

        model.ShowProblems([new("不認識的", "連不到主機")]);
        window.UpdateLayout();
        Assert.True(window.IsShown("連不到主機"));
        Assert.False(card.IsEffectivelyVisible);
    });

    // 2026-12-09 使用者回報：視窗放大後，選到的字跑到選單中間
    [Fact]
    public Task Choice_InAWideForm_ShowsTheSelectedTextOnTheLeft() => HeadlessApp.Run(() =>
    {
        var longLabel = string.Concat(Enumerable.Repeat("很長的選項名稱", 30));
        var fields = new SettingField[]
        {
            new("login", "登入方式", FieldKind.Choice) { Default = "password", Choices = [new("password", "帳號和密碼"), new("long", longLabel)] },
        };
        using var window = new FormWindow(FormWindow.Model(fields: fields), width: 1400);
        var login = window.Input<ComboBox>("登入方式");

        var text = SelectedText(login);
        Assert.Equal("帳號和密碼", text.Text);
        Assert.InRange(text.TranslatePoint(default, login)!.Value.X, 0, 40);

        login.SelectedIndex = 1;
        window.UpdateLayout();
        text = SelectedText(login);
        Assert.InRange(text.TranslatePoint(default, login)!.Value.X, 0, 40);
        Assert.True(text.Bounds.Height < 30, $"收起來的選單換行了，高度 {text.Bounds.Height}");
    });

    private static TextBlock SelectedText(ComboBox box) =>
        Assert.Single(box.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text));

    [Fact]
    public Task Input_ChangesTheValues() => HeadlessApp.Run(() =>
    {
        var model = FormWindow.Model();
        using var window = new FormWindow(model);

        window.Type(window.Input<TextBox>("伺服器網址（必填）"), "https://example.com");
        window.Click(window.Input<ToggleSwitch>("有新訊息時播放音效"));
        window.Type(window.Input<TextBox>("音量"), "80");
        window.Click(window.Option("哪幾天要通知", "星期六和星期日"));
        window.Input<ComboBox>("登入方式（必填）").SelectedIndex = 1;

        Assert.Equal("https://example.com", model.Values["server"]);
        Assert.Equal("true", model.Values["sound"]);
        Assert.Equal("80", model.Values["volume"]);
        Assert.Equal("""["weekend"]""", model.Values["days"]);
        Assert.Equal("token", model.Values["login"]);
    });

    [Fact]
    public Task StoredText_IsNotAlteredByTheInput() => HeadlessApp.Run(() =>
    {
        const string strange = "  第一行\r\n第二行\t\u202E\u0007  ";
        var model = FormWindow.Model(new() { ["user"] = strange });
        using var window = new FormWindow(model);

        window.Input<TextBox>("帳號（必填）").Focus();
        window.Press(PhysicalKey.Tab);

        Assert.Equal(strange, model.Values["user"]);
        Assert.False(model.HasChanges);
    });

    [Fact]
    public Task ConditionalFields_AppearAndDisappear() => HeadlessApp.Run(() =>
    {
        var model = FormWindow.Model();
        using var window = new FormWindow(model);
        Assert.False(window.HasInput("Token"));
        Assert.False(window.HasInput("音量"));

        var login = window.Input<ComboBox>("登入方式（必填）");
        login.SelectedIndex = 1;
        window.UpdateLayout();
        window.Type(window.Input<TextBox>("Token"), "abc");
        Assert.Equal("abc", model.TypedSecrets["token"]);

        login.SelectedIndex = 0;
        window.UpdateLayout();
        Assert.False(window.HasInput("Token"));
        Assert.Empty(model.TypedSecrets);

        login.SelectedIndex = 1;
        window.UpdateLayout();
        Assert.Equal("abc", window.Input<TextBox>("Token").Text);
    });

    [Fact]
    public Task Problems_AreShownUnderTheirField_AndClearedOnEdit() => HeadlessApp.Run(() =>
    {
        var model = FormWindow.Model();
        using var window = new FormWindow(model);
        var (server, user, password) = (window.Input<TextBox>("伺服器網址（必填）"), window.Input<TextBox>("帳號（必填）"), window.Input<TextBox>("密碼"));
        Assert.Empty(Problems());

        model.ShowProblems(FormRules.Check(FormWindow.Fields, model.Values, _ => false));
        Assert.Equal(2, Problems().Count);
        Assert.True(Problems()[0].Top >= Shown.Area(server).Bottom && Problems()[0].Bottom <= Shown.Area(user).Top);
        Assert.True(Problems()[1].Top >= Shown.Area(user).Bottom && Problems()[1].Bottom <= Shown.Area(password).Top);

        // 螢幕報讀程式讀到輸入框時，也會讀到問題
        Assert.Contains("還沒填", HelpTextOf(server));
        Assert.Contains(FormWindow.Fields[0].Help!, HelpTextOf(server));

        window.Type(server, "h");
        Assert.Single(Problems());
        Assert.DoesNotContain("還沒填", HelpTextOf(server));
        Assert.Contains("還沒填", HelpTextOf(user));

        model.ShowProblems([]);
        Assert.Empty(Problems());

        List<Avalonia.Rect> Problems()
        {
            window.UpdateLayout();
            return [.. Shown.Texts(window).Where(t => t.Control is TextBlock { Text: "還沒填" }).Select(t => Shown.Area(t.Control)).OrderBy(a => a.Top)];
        }
    });

    [Fact]
    public Task ProblemWithoutAVisibleField_IsShownAtTheTop() => HeadlessApp.Run(() =>
    {
        var model = FormWindow.Model();
        using var window = new FormWindow(model);

        model.ShowProblems([new("token", "這個欄位現在看不到")]);
        window.UpdateLayout();

        var (text, _) = Assert.Single(Shown.Texts(window), t => t.Control is TextBlock { Text: "這個欄位現在看不到" });
        Assert.True(Shown.Area(text).Bottom <= Shown.Area(window.Input<TextBox>("伺服器網址（必填）")).Top);
    });

    [Fact]
    public Task Choices_AreLoadedOnRequest() => HeadlessApp.RunAsync(async () =>
    {
        var loads = new List<(string Key, bool OnUiThread)>();
        var results = new Dictionary<string, TaskCompletionSource<IReadOnlyList<FieldChoice>>> { ["room"] = new(), ["rooms"] = new() };
        var model = FormWindow.Model(loadChoices: (key, _) =>
        {
            loads.Add((key, Dispatcher.UIThread.CheckAccess()));
            return results[key].Task;
        });
        using var window = new FormWindow(model);
        Assert.Empty(loads);

        foreach (var (key, label) in new[] { ("room", "預設頻道"), ("rooms", "要通知的頻道") })
        {
            var button = window.LoadButton(label);
            window.Click(button);
            Assert.Equal((key, true), loads[^1]);
            Assert.False(button.IsEffectivelyEnabled);
            Assert.Equal("載入中…", button.Content);
            window.Click(button);
            Assert.Single(loads, l => l.Key == key);

            // 載入中，其他欄位照常可以用
            window.Type(window.Input<TextBox>("帳號（必填）"), "a");

            // 在別的執行緒完成
            await Task.Run(() => results[key].SetResult([new("1", "一般"), new("2", "測試 <b>")]), TestContext.Current.CancellationToken);
            await HeadlessApp.Until(() => button.IsEffectivelyEnabled);
            Assert.Equal("重新載入（共 2 個）", button.Content);
        }

        Assert.Equal("aa", model.Values["user"]);
        Assert.Equal(["（不選）", "一般", "測試 <b>"], window.Input<ComboBox>("預設頻道").Items.Select(i => i!.ToString()));
        window.Input<ComboBox>("預設頻道").SelectedIndex = 2;
        window.Click(window.Option("要通知的頻道", "測試 <b>"));
        Assert.Equal(("2", """["2"]"""), (model.Values["room"], model.Values["rooms"]));
    });

    [Fact]
    public Task Choices_ThatFailToLoad_ShowTheReason() => HeadlessApp.RunAsync(async () =>
    {
        var model = FormWindow.Model(
            new() { ["room"] = "old" },
            loadChoices: (key, _) => key == "room"
                ? throw new InvalidOperationException("還沒登入")
                : Task.FromException<IReadOnlyList<FieldChoice>>(new IOException("伺服器沒有回應")));
        using var window = new FormWindow(model);

        window.Click(window.LoadButton("預設頻道"));
        window.Click(window.LoadButton("要通知的頻道"));
        await HeadlessApp.Until(() => window.LoadButton("要通知的頻道").IsEffectivelyEnabled);
        window.UpdateLayout();

        Assert.True(window.IsShown("還沒登入"));
        Assert.True(window.IsShown("伺服器沒有回應"));
        Assert.Contains("還沒登入", HelpTextOf(window.Input<ComboBox>("預設頻道")));
        Assert.True(window.LoadButton("預設頻道").IsEffectivelyEnabled);

        window.Type(window.Input<TextBox>("帳號（必填）"), "ming");
        Assert.Equal(("ming", "old"), (model.Values["user"], model.Values["room"]));
    });

    [Fact]
    public Task SavedChoice_ThatIsNotInTheList_IsKept() => HeadlessApp.RunAsync(async () =>
    {
        var model = FormWindow.Model(
            new() { ["room"] = "old-room", ["rooms"] = """["old-1","2"]""" },
            loadChoices: (_, _) => Task.FromResult<IReadOnlyList<FieldChoice>>([new("1", "一般"), new("2", "測試")]));
        using var window = new FormWindow(model);
        Assert.Equal(["old-1", "2"], window.Chosen("要通知的頻道"));
        Assert.Equal("old-room", window.Input<ComboBox>("預設頻道").SelectedItem?.ToString());

        window.Click(window.LoadButton("預設頻道"));
        window.Click(window.LoadButton("要通知的頻道"));
        await HeadlessApp.Until(() => window.LoadButton("要通知的頻道").IsEffectivelyEnabled);
        Expect("測試");

        Assert.Equal(["old-1", "測試"], window.Chosen("要通知的頻道"));

        // 使用者可以拿掉
        window.Click(window.Option("要通知的頻道", "old-1"));
        window.Input<ComboBox>("預設頻道").SelectedIndex = 0;
        Assert.Equal(("", """["2"]"""), (model.Values["room"], model.Values["rooms"]));
        Assert.Equal(["測試"], window.Chosen("要通知的頻道"));

        void Expect(string second)
        {
            window.UpdateLayout();
            Assert.Equal("old-room", window.Input<ComboBox>("預設頻道").SelectedItem?.ToString());
            Assert.True(window.IsShown("old-room"));
            Assert.True(window.Option("要通知的頻道", "old-1").IsChecked);
            Assert.True(window.Option("要通知的頻道", second).IsChecked);
            Assert.Equal(("old-room", """["old-1","2"]"""), (model.Values["room"], model.Values["rooms"]));
            Assert.False(model.HasChanges);
        }
    });

    [Theory]
    [InlineData("close")]
    [InlineData("remove")]
    [InlineData("replace")]
    public Task Loading_IsCancelled_WhenTheFormGoesAway(string how) => HeadlessApp.RunAsync(async () =>
    {
        var token = CancellationToken.None;
        var result = new TaskCompletionSource<IReadOnlyList<FieldChoice>>();
        var model = FormWindow.Model(loadChoices: (_, t) =>
        {
            token = t;
            return result.Task;
        });
        using var window = new FormWindow(model);
        window.Click(window.LoadButton("預設頻道"));
        Assert.False(token.IsCancellationRequested);

        switch (how)
        {
            case "close":
                window.Close();
                break;
            case "remove":
                window.Scroll.Content = null;
                break;
            default:
                window.View.DataContext = FormWindow.Model();
                break;
        }

        Assert.True(token.IsCancellationRequested);
        result.SetException(new OperationCanceledException(token));
        await HeadlessApp.Until(() => true);
        Assert.Null(model.Fields.Single(f => f.Key == "room").Problem);
    });

    [Fact]
    public Task ReplacedForm_KeepsItsValues() => HeadlessApp.Run(() =>
    {
        // 換 DataContext 的時候，舊的控制項會先清空，不能把空的值寫回舊的表單
        var old = FormWindow.Model(new()
        {
            ["server"] = "https://example.com", ["login"] = "token", ["sound"] = "true", ["days"] = """["weekend"]""", ["room"] = "r",
        });
        using var window = new FormWindow(old);
        var next = FormWindow.Model(new() { ["login"] = "token", ["days"] = """["weekday"]""" });

        window.View.DataContext = next;
        window.UpdateLayout();

        Assert.False(old.HasChanges);
        Assert.False(next.HasChanges);
        Assert.Equal("個人 Token", window.Input<ComboBox>("登入方式（必填）").SelectedItem?.ToString());
        window.View.DataContext = null;
        window.UpdateLayout();
        Assert.False(next.HasChanges);
    });

    // 存好之後程式會換一份新的表單，不能要使用者再按一次「載入清單」
    [Fact]
    public Task ReplacedForm_KeepsTheLoadedChoices() => HeadlessApp.RunAsync(async () =>
    {
        var old = FormWindow.Model(
            new() { ["rooms"] = """["gone"]""" }, loadChoices: (_, _) => Task.FromResult<IReadOnlyList<FieldChoice>>([new("1", "一般"), new("2", "測試")]));
        using var window = new FormWindow(old);
        window.Click(window.LoadButton("要通知的頻道"));
        await HeadlessApp.Until(() => window.Options("要通知的頻道").Count == 3);
        window.Click(window.Option("要通知的頻道", "gone"));
        window.Click(window.Option("要通知的頻道", "測試"));

        var next = FormWindow.Model(new(old.Values.ToDictionary()));
        next.TakeLoadedChoices(old);
        window.View.DataContext = next;
        window.UpdateLayout();

        // 已經拿掉的不用再列出來
        Assert.Equal(["一般", "測試"], window.Options("要通知的頻道").Select(o => o.DataContext!.ToString()));
        Assert.Equal(["測試"], window.Chosen("要通知的頻道"));
        Assert.Equal("重新載入（共 2 個）", window.LoadButton("要通知的頻道").Content);
        Assert.Equal("載入清單", window.LoadButton("預設頻道").Content);
        Assert.False(next.HasChanges);
        Assert.Throws<ArgumentNullException>(() => next.TakeLoadedChoices(null!));
    });

    [Fact]
    public Task FormWithoutAModel_IsEmpty() => HeadlessApp.Run(() =>
    {
        // 程式還沒準備好資料，或 DataContext 是從視窗繼承來的別的東西
        var view = new FormView();
        var window = new Window { Content = view };
        _ = new LookManager(window);
        window.Show();
        ExpectEmpty();

        window.DataContext = "別的型別";
        ExpectEmpty();

        var model = FormWindow.Model();
        model.ShowProblems([new("server", "還沒填"), new("", "連不上伺服器")]);
        view.DataContext = model;
        window.UpdateLayout();
        Assert.Equal(2, Shown.Glyphs(view).Count(g => g.Shape.Classes.Contains("problem")));

        view.DataContext = null;
        ExpectEmpty();
        window.Close();

        void ExpectEmpty()
        {
            window.UpdateLayout();
            Assert.Empty(Shown.Glyphs(view));
            Assert.Empty(Shown.Texts(view));
        }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ClosedForm_IsNotKeptInMemory(bool isLoading) => HeadlessApp.RunAsync(async () =>
    {
        // 插件不理會取消，工作和 token 都還在它手上。表單裡有打過的密碼，不能因此留在記憶體裡
        var heldByThePlugin = new List<object>();
        var (window, model) = OpenAndClose(heldByThePlugin, isLoading);
        Assert.Equal(isLoading ? 2 : 0, heldByThePlugin.Count);

        await HeadlessApp.Until(() =>
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            return !window.IsAlive && !model.IsAlive;
        });
        GC.KeepAlive(heldByThePlugin);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static (WeakReference Window, WeakReference Model) OpenAndClose(List<object> heldByThePlugin, bool isLoading)
        {
            var model = FormWindow.Model(loadChoices: (_, token) =>
            {
                var never = new TaskCompletionSource<IReadOnlyList<FieldChoice>>();
                heldByThePlugin.AddRange([never, token]);
                return never.Task;
            });
            var window = new FormWindow(model);
            window.Type(window.Input<TextBox>("密碼"), "CorrectHorse42");
            if (isLoading)
                window.Click(window.LoadButton("預設頻道"));
            _ = Picture.Of(window);
            window.Close();
            return (new(window), new(model));
        }
    });

    [Fact]
    public Task MouseWheel_ScrollsTheForm_AndDoesNotChangeTheChoice() => HeadlessApp.Run(() =>
    {
        var model = FormWindow.Model(fields:
        [
            new("login", "登入方式", FieldKind.Choice) { Default = "0", IsRequired = true, Choices = [.. Enumerable.Range(0, 40).Select(i => new FieldChoice($"{i}", $"選項 {i}"))] },
            .. Enumerable.Range(0, 20).Select(i => new SettingField($"text{i}", $"文字 {i}", FieldKind.Text)),
        ]);
        using var window = new FormWindow(model, height: 500);
        var login = window.Input<ComboBox>("登入方式（必填）");

        // 選過之後焦點還在選單上，使用者接著往下捲
        login.Focus();
        window.Press(PhysicalKey.ArrowDown);
        Assert.Equal("1", model.Values["login"]);
        Wheel(login, -1);
        Assert.Equal("1", model.Values["login"]);
        var scrolled = window.Scroll.Offset.Y;
        Assert.True(scrolled > 0, "表單沒有捲動。");
        Wheel(login, 1);
        Assert.Equal("1", model.Values["login"]);
        Assert.Equal(0, window.Scroll.Offset.Y);

        // 打開的時候捲的是選單
        // 選單是另一層，要再排一次才有位置
        login.IsDropDownOpen = true;
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var item = login.GetRealizedContainers().First();
        var list = item.FindAncestorOfType<ScrollViewer>()!;
        Wheel(login.GetRealizedContainers().ElementAt(2), -3);
        Assert.True(list.Offset.Y > 0, "選單沒有捲動。");

        // 選單捲到底之後再捲，或滑鼠在輸入框上，都不能換成捲表單，不然選單會和輸入框分開
        for (var i = 0; i < 10; i++)
            Wheel(list, -20);
        Wheel(login, -1);
        Assert.Equal(list.ScrollBarMaximum.Y, list.Offset.Y);
        Assert.Equal("1", model.Values["login"]);
        Assert.Equal(0, window.Scroll.Offset.Y);
        Assert.True(login.IsDropDownOpen);

        void Wheel(Control over, double lines)
        {
            window.MouseWheel(Shown.Area(over).Center, new Vector(0, lines));
            window.UpdateLayout();
        }
    });

    [Fact]
    public Task HasChanges_IsFalse_AfterChangingBack() => HeadlessApp.Run(() =>
    {
        var model = FormWindow.Model(new() { ["user"] = "ming", ["login"] = "password" });
        using var window = new FormWindow(model);
        var user = window.Input<TextBox>("帳號（必填）");
        var sound = window.Input<ToggleSwitch>("有新訊息時播放音效");
        var weekend = window.Option("哪幾天要通知", "星期六和星期日");
        var login = window.Input<ComboBox>("登入方式（必填）");
        Assert.False(model.HasChanges);

        ChangeAndBack(() => window.Type(user, "x"), () => window.Press(PhysicalKey.Backspace));
        ChangeAndBack(() => window.Type(user, "y"), () => window.Press(PhysicalKey.Z, RawInputModifiers.Control));
        ChangeAndBack(() => window.Click(sound), () => window.Click(sound));
        ChangeAndBack(() => window.Click(weekend), () => window.Click(weekend));
        ChangeAndBack(() => login.SelectedIndex = 1, () => login.SelectedIndex = 0);
        ChangeAndBack(() => window.Type(window.Input<TextBox>("密碼"), "x"), () => window.Press(PhysicalKey.Backspace));

        void ChangeAndBack(Action change, Action back)
        {
            change();
            Assert.True(model.HasChanges);
            back();
            Assert.False(model.HasChanges);
        }
    });

    [Fact]
    public Task Keyboard_CanFillInTheWholeForm() => HeadlessApp.RunAsync(async () =>
    {
        // 等測試說好了才完成。載入中按鈕不能按，焦點不能因此不見
        var loading = new TaskCompletionSource<IReadOnlyList<FieldChoice>>();
        var model = FormWindow.Model(loadChoices: (_, _) => (loading = new()).Task);
        using var window = new FormWindow(model);

        window.Press(PhysicalKey.Tab);
        TypeAndGoOn("https://example.com");
        TypeAndGoOn("ming");
        TypeAndGoOn("CorrectHorse42");

        // 登入方式的選單
        window.Press(PhysicalKey.ArrowDown);
        window.Press(PhysicalKey.Tab);
        TypeAndGoOn("T0ken");

        // 音效的勾選
        window.Press(PhysicalKey.Space);
        window.Press(PhysicalKey.Tab);
        TypeAndGoOn("80");

        // 預設頻道：按鈕在選單後面，先往後走到按鈕載入，再走回來選
        window.Press(PhysicalKey.Tab);
        await LoadWithTheFocusedButton();
        window.Press(PhysicalKey.Tab, RawInputModifiers.Shift);
        window.Press(PhysicalKey.ArrowDown);
        window.Press(PhysicalKey.ArrowDown);
        window.Press(PhysicalKey.Tab);

        // 要通知的頻道：按鈕在名稱旁邊，清單在後面
        window.Press(PhysicalKey.Tab);
        await LoadWithTheFocusedButton();
        window.UpdateLayout();
        window.Press(PhysicalKey.Tab);
        Assert.Contains(":focus-visible", ((Control)window.FocusManager!.GetFocusedElement()!).Classes);
        window.Press(PhysicalKey.Home);
        window.Press(PhysicalKey.Space);
        window.Press(PhysicalKey.ArrowDown);
        window.Press(PhysicalKey.ArrowDown);
        window.Press(PhysicalKey.Space);
        window.Press(PhysicalKey.Tab);

        // 哪幾天要通知：在裡面也是用方向鍵換
        window.Press(PhysicalKey.Space);
        window.Press(PhysicalKey.ArrowRight);
        window.Press(PhysicalKey.Space);

        Assert.Equal(
            new Dictionary<string, string>
            {
                ["server"] = "https://example.com", ["user"] = "ming", ["login"] = "token", ["sound"] = "true", ["volume"] = "80",
                ["room"] = "2", ["rooms"] = """["1","3"]""", ["days"] = """["weekday","weekend"]""",
            },
            model.Values);
        Assert.Equal(new Dictionary<string, string> { ["password"] = "CorrectHorse42", ["token"] = "T0ken" }, model.TypedSecrets);

        void TypeAndGoOn(string text)
        {
            window.KeyTextInput(text);
            window.Press(PhysicalKey.Tab);
        }

        async Task LoadWithTheFocusedButton()
        {
            var button = Assert.IsType<Button>(window.FocusManager!.GetFocusedElement());
            window.Press(PhysicalKey.Space);
            Assert.False(button.IsEffectivelyEnabled);
            loading.SetResult([new("1", "一般"), new("2", "測試"), new("3", "公告")]);
            await HeadlessApp.Until(() => button.IsEffectivelyEnabled && button.IsFocused);
            Assert.Contains(":focus-visible", button.Classes);
        }
    });

    [Fact]
    public Task CoveredOption_IsSkippedByTheKeyboard() => HeadlessApp.Run(() =>
    {
        var model = FormWindow.Model(fields:
        [
            new("folders", "資料夾", FieldKind.MultiChoice)
            {
                Choices = [new("p", "專案"), new("p/a", "客戶A") { Parent = "p" }, new("n", "電子報")],
            },
        ]);
        using var window = new FormWindow(model, height: 400);

        window.Option("資料夾", "專案").Focus(NavigationMethod.Tab);
        window.Press(PhysicalKey.Space);
        Assert.Equal("""["p"]""", model.Values["folders"]);

        // 客戶A 被蓋住，方向鍵直接跳到電子報，按空白鍵打開的是電子報
        window.Press(PhysicalKey.ArrowDown);
        Assert.Same(window.Option("資料夾", "電子報"), window.FocusManager!.GetFocusedElement());
        window.Press(PhysicalKey.Space);
        Assert.Equal("""["p","n"]""", model.Values["folders"]);

        window.Press(PhysicalKey.ArrowUp);
        Assert.Same(window.Option("資料夾", "專案"), window.FocusManager!.GetFocusedElement());
        Assert.False(window.Option("資料夾", "客戶A").IsEnabled);
    });

    [Fact]
    public Task FocusMovedWhileLoading_IsLeftAlone() => HeadlessApp.RunAsync(async () =>
    {
        var result = new TaskCompletionSource<IReadOnlyList<FieldChoice>>();
        using var window = new FormWindow(FormWindow.Model(loadChoices: (_, _) => result.Task));
        window.Click(window.LoadButton("預設頻道"));
        var user = window.Input<TextBox>("帳號（必填）");
        user.Focus();

        result.SetResult([]);
        await HeadlessApp.Until(() => window.LoadButton("預設頻道").IsEffectivelyEnabled);

        Assert.True(user.IsFocused);
    });

    [Fact]
    public Task TwoThousandChoices_StayUsable() => HeadlessApp.RunAsync(async () =>
    {
        IReadOnlyList<FieldChoice> many = [.. Enumerable.Range(1, 2000).Select(i => new FieldChoice($"{i}", $"頻道 {i}"))];
        var model = FormWindow.Model(new() { ["rooms"] = """["5"]""" }, loadChoices: (_, _) => Task.FromResult(many));
        using var window = new FormWindow(model, height: 700);
        var watch = Stopwatch.StartNew();

        window.Click(window.LoadButton("要通知的頻道"));
        await HeadlessApp.Until(() => window.LoadButton("要通知的頻道").IsEffectivelyEnabled);
        window.UpdateLayout();

        // 只做出看得到的那幾列。高度也有限制，後面的欄位才不會跑到很遠的地方
        var list = window.Input<SwitchList>("要通知的頻道");
        Assert.InRange(Rows().Count, 3, 40);
        Assert.InRange(list.FindAncestorOfType<ScrollViewer>()!.Bounds.Height, 200, 340);

        // 清單只是一個 Tab 停留點，在裡面用方向鍵、Home 和 End 移動
        Rows()[0].Focus(NavigationMethod.Tab);
        PressAndWait(PhysicalKey.End);
        PressAndWait(PhysicalKey.Space);
        Assert.Equal("""["5","2000"]""", model.Values["rooms"]);
        PressAndWait(PhysicalKey.ArrowUp);
        PressAndWait(PhysicalKey.Space);
        Assert.Equal("""["5","2000","1999"]""", model.Values["rooms"]);

        // 捲出去再捲回來，開著的不能跑到別的選項上
        PressAndWait(PhysicalKey.Home);
        Assert.Equal(["頻道 5"], Rows().Where(c => c.IsChecked == true).Select(c => c.DataContext!.ToString()));
        Assert.Equal("""["5","2000","1999"]""", model.Values["rooms"]);

        PressAndWait(PhysicalKey.Tab);
        Assert.Same(window.Option("哪幾天要通知", "星期一到星期五"), window.FocusManager!.GetFocusedElement());

        // 單選的選單也一樣
        window.Click(window.LoadButton("預設頻道"));
        await HeadlessApp.Until(() => window.LoadButton("預設頻道").IsEffectivelyEnabled);
        var room = window.Input<ComboBox>("預設頻道");
        room.IsDropDownOpen = true;
        window.UpdateLayout();
        Assert.InRange(room.GetRealizedContainers().Count(), 3, 60);

        // 正常不到 1 秒
        Assert.InRange(watch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(20));

        List<ToggleSwitch> Rows() => [.. list.GetVisualDescendants().OfType<ToggleSwitch>().Where(c => c.IsEffectivelyVisible).OrderBy(c => c.Bounds.Top)];

        void PressAndWait(PhysicalKey key)
        {
            window.Press(key);
            window.UpdateLayout();
        }
    });

    [Fact]
    public Task EveryInput_HasAName_ForScreenReaders() => HeadlessApp.RunAsync(async () =>
    {
        var model = FormWindow.Model(
            new() { ["sound"] = "true", ["login"] = "token", ["room"] = "1", ["rooms"] = """["1"]""" }, hasSavedSecret: _ => true,
            loadChoices: (_, _) => Task.FromResult<IReadOnlyList<FieldChoice>>([new("1", "一般"), new("2", "測試")]));
        using var window = new FormWindow(model);
        window.Click(window.LoadButton("預設頻道"));
        window.Click(window.LoadButton("要通知的頻道"));
        await HeadlessApp.Until(() => window.LoadButton("要通知的頻道").IsEffectivelyEnabled);
        window.UpdateLayout();

        var inputs = window.View.GetVisualDescendants().OfType<Control>()
            .Where(c => c.Focusable && c.IsEffectivelyVisible && c.TemplatedParent is null).Select(ControlAutomationPeer.CreatePeerForElement).ToList();

        Assert.Equal(
            [
                "伺服器網址（必填）", "帳號（必填）", "密碼", "登入方式（必填）", "Token", "有新訊息時播放音效", "音量",
                "預設頻道", "預設頻道：重新載入（共 2 個）", "要通知的頻道：重新載入（共 2 個）", "一般", "測試", "星期一到星期五", "星期六和星期日",
            ],
            inputs.Select(p => p.GetName()));
        Assert.Equal("一般", inputs.Single(p => p.GetName() == "預設頻道").GetProvider<IValueProvider>()!.Value);
        Assert.Contains("已儲存", HelpTextOf(window.Input<TextBox>("密碼")));

        // 已經選了，不能再說「請選擇」
        Assert.DoesNotContain("請選擇", HelpTextOf(window.Input<ComboBox>("預設頻道")));
        Assert.Contains("電腦設成靜音", HelpTextOf(window.Input<ToggleSwitch>("有新訊息時播放音效")));
        Assert.Equal("要通知的頻道", ControlAutomationPeer.CreatePeerForElement(window.Input<SwitchList>("要通知的頻道")).GetName());
    });

    private static string HelpTextOf(Control control) => ControlAutomationPeer.CreatePeerForElement(control).GetHelpText();
}
