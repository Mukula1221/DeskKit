using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DeskKit.Forms;
using DeskKit.UI.Forms;

namespace DeskKit.UI.Tests;

/// <summary>表單分成好幾張卡片、一個欄位一列，和收得起來的清單。</summary>
public sealed class FormSectionTests
{
    [Fact]
    public Task Sections_AreCardsWithATitle_AndTheFooterIsInTheFirst() => HeadlessApp.Run(() =>
    {
        using var window = new FormWindow(Divided());
        Assert.Equal(2, Cards(window).Count);

        window.View.FooterTemplate = new FuncDataTemplate<string>((text, _) => new Button { Content = text });
        window.View.Footer = "測試連線";
        window.UpdateLayout();
        var (connection, notices) = (Shown.Area(Cards(window)[0]), Shown.Area(Cards(window)[1]));
        var footer = Footer();
        Assert.True(connection.Contains(Shown.Area(footer)) && Shown.Area(footer).Top > Shown.Area(window.Input<TextBox>("帳號（必填）")).Bottom);
        Assert.True(connection.Contains(Shown.Area(window.Input<TextBox>("伺服器網址（必填）"))));
        Assert.True(notices.Contains(Shown.Area(window.Input<ToggleSwitch>("有新訊息時播放音效"))));
        Assert.True(Top("連線") < connection.Top && Top("通知") > connection.Bottom && Top("通知") < notices.Top);

        // 存好之後換成新的表單，按鈕還在
        window.View.DataContext = Divided();
        window.UpdateLayout();
        Assert.NotSame(footer, Footer());
        window.View.Footer = null;
        window.UpdateLayout();
        Assert.DoesNotContain(window.View.GetVisualDescendants().OfType<Button>(), b => b.IsEffectivelyVisible && b.Content is "測試連線");

        Button Footer() => Assert.Single(window.View.GetVisualDescendants().OfType<Button>(), b => b.IsEffectivelyVisible && b.Content is "測試連線");
        double Top(string title) => Shown.Area(Shown.Texts(window).Single(t => t.Control is TextBlock { Text: { } text } && text == title).Control).Top;
    });

    // 沒有設定要填，也要能測試連線
    [Fact]
    public Task WithoutFields_TheFooterStillShows() => HeadlessApp.Run(() =>
    {
        using var window = new FormWindow(FormWindow.Model(fields: []));
        window.View.FooterTemplate = new FuncDataTemplate<string>((text, _) => new Button { Content = text });
        window.View.Footer = "測試連線";
        window.UpdateLayout();

        Assert.Equal(0, Assert.Single(Rows(window)).BorderThickness.Top);
    });

    // 第一列上面沒有線。第一個欄位藏起來時，換看得到的那一個
    [Fact]
    public Task OnlyTheFirstVisibleRow_HasNoLineAbove() => HeadlessApp.Run(() =>
    {
        var model = FormWindow.Model(fields:
        [
            new("more", "進階設定", FieldKind.Toggle), new("a", "甲", FieldKind.Text) { VisibleWhen = new("more", "true") }, new("b", "乙", FieldKind.Text),
        ]);
        using var window = new FormWindow(model);
        Assert.Equal([0, 1], Rows(window).Select(r => r.BorderThickness.Top));
        window.Click(window.Input<ToggleSwitch>("進階設定"));
        Assert.Equal([0, 1, 1], Rows(window).Select(r => r.BorderThickness.Top));

        using var hidden = new FormWindow(FormWindow.Model(fields: [new("a", "甲", FieldKind.Text) { VisibleWhen = new("no", "1") }, new("b", "乙", FieldKind.Text)]));
        Assert.Equal([0], Rows(hidden).Select(r => r.BorderThickness.Top));
    });

    [Theory]
    [InlineData(560, true)]
    [InlineData(300, false)]
    public Task Inputs_AreNextToTheName_UnlessTheFormIsNarrow(double width, bool isNextTo) => HeadlessApp.Run(() =>
    {
        using var window = new FormWindow(FormWindow.Model(), width);
        var (name, input) = (TextArea(window, "伺服器網址"), Shown.Area(window.Input<TextBox>("伺服器網址（必填）")));

        Assert.Equal(isNextTo, input.Left > name.Right);
        Assert.Equal(!isNextTo, input.Top >= name.Bottom);
        Assert.Equal(isNextTo ? 280 : width - 34, input.Width, 1.0);

        // 開關和「載入清單」永遠在右邊
        foreach (var (label, control) in new[] { ("有新訊息時播放音效", (Control)window.Input<ToggleSwitch>("有新訊息時播放音效")), ("要通知的頻道", window.LoadButton("要通知的頻道")) })
            Assert.True(Shown.Area(control).Left >= TextArea(window, label).Right, $"{label} 的控制項不在右邊");
    });

    [Fact]
    public Task NoChoices_SaysSo() => HeadlessApp.Run(() =>
    {
        using var window = new FormWindow(FormWindow.Model(fields: [new("a", "哪些單", FieldKind.MultiChoice)]));
        Assert.True(window.IsShown("沒有選項。"));
    });

    // 欄位自己給的選項不多，不用按任何東西就看得到全部，照左右左右的順序排。開關在名稱左邊，兩個才靠在一起
    [Theory]
    [InlineData(3, 560, 2)]
    [InlineData(9, 560, 2)]
    [InlineData(9, 320, 1)]
    public Task FixedChoices_AreSwitches_InTwoColumnsUnlessNarrow(int choices, double width, int columns) => HeadlessApp.Run(() =>
    {
        var model = FormWindow.Model(fields: [Topics with { Choices = [.. Topics.Choices.Take(choices)] }]);
        using var window = new FormWindow(model, width);
        var title = TextArea(window, "要通知的事");
        var options = window.Options("要通知的事");
        var cells = options.Select(Shown.WholeArea).ToList();

        Assert.Equal(columns, cells.Select(c => c.Left).Distinct().Count());
        Assert.All(options, o => Assert.IsType<ToggleSwitch>(o));
        Assert.Equal(title.Left, cells[0].Left, 1.0);
        Assert.True(cells[0].Top >= title.Bottom);
        for (var i = 0; i < cells.Count; i++)
        {
            Assert.Equal(cells[i % columns].Left, cells[i].Left);
            Assert.Equal(cells[i - (i % columns)].Top, cells[i].Top);
            Assert.InRange(cells[i].Height, 30, 36);
            var (knob, name) = (Knob(options[i]), TextArea(window, options[i].DataContext!.ToString()!));
            Assert.Equal(12, name.Left - knob.Right, 1.0);
            Assert.InRange(name.Center.Y, knob.Top, knob.Bottom);
        }

        // 按開關、名稱和名稱右邊空的地方都可以
        PressAt(Knob(options[0]).Center);
        PressAt(TextArea(window, "提到我").Center);
        PressAt(new Point(cells[2].Right - 4, cells[2].Center.Y));
        Assert.Equal("""["1","2","3"]""", model.Values["topics"]);
        Assert.Equal(cells, window.Options("要通知的事").Select(Shown.WholeArea));

        void PressAt(Point at)
        {
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
            window.UpdateLayout();
        }
    });

    // 一行放不下就用「…」，滑鼠移上去看得到全名。放得下的不用提示
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task LongNames_StayOnOneLine_AndShowTheRestInATip(bool isLoaded) => HeadlessApp.RunAsync(async () =>
    {
        const string longName = "PR 的審查結果：核准、要求修改、留言，還有很多很多很多很多很多很多很多很多很多很多很多很多很多很多很多很多很多很多很多很多";
        IReadOnlyList<FieldChoice> choices = [new("1", longName), new("2", "提到我"), new("3", "留言")];
        SettingField field = new("topics", "要通知的事", FieldKind.MultiChoice) { LoadsChoices = isLoaded, Choices = isLoaded ? [] : choices };
        using var window = new FormWindow(FormWindow.Model(fields: [field], loadChoices: (_, _) => Task.FromResult(choices)));
        if (isLoaded)
            window.Click(window.LoadButton("要通知的事"));
        await HeadlessApp.Until(() => window.Options("要通知的事").Count == 3);
        window.UpdateLayout();

        var line = Assert.Single(NameOf(longName).TextLayout.TextLines);
        Assert.True(line.HasCollapsed);
        Assert.Equal(longName, ToolTip.GetTip(window.Option("要通知的事", longName)));
        Assert.Null(ToolTip.GetTip(window.Option("要通知的事", "提到我")));
        Assert.Single(window.Options("要通知的事").Select(o => o.Bounds.Height).Distinct());

        // 視窗拉寬到放得下，提示就不見
        window.Width = 2400;
        await HeadlessApp.Until(() => window.ClientSize.Width == 2400);
        window.UpdateLayout();
        Assert.Null(ToolTip.GetTip(window.Option("要通知的事", longName)));

        TextBlock NameOf(string name) => window.Option("要通知的事", name).GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == name);
    });

    // 十幾個選項只是一個 Tab 停留點，在裡面用方向鍵移動
    [Fact]
    public Task Options_AreOneTabStop_WithArrowKeysInside() => HeadlessApp.Run(() =>
    {
        var model = FormWindow.Model(fields: [new("a", "甲", FieldKind.Toggle), Topics, new("b", "乙", FieldKind.Toggle)]);
        using var window = new FormWindow(model, width: 560);
        var options = window.Options("要通知的事");
        window.Input<ToggleSwitch>("甲").Focus(NavigationMethod.Tab);

        window.Press(PhysicalKey.Tab);
        Assert.Same(options[0], Focused());
        window.Press(PhysicalKey.ArrowRight);
        Assert.Same(options[1], Focused());
        window.Press(PhysicalKey.Space);
        Assert.Equal("""["2"]""", model.Values["topics"]);

        // 往下一行，到最靠近的那一個，再回來
        window.Press(PhysicalKey.ArrowDown);
        var below = (Control)Focused()!;
        Assert.True(below.Bounds.Top > options[1].Bounds.Top);
        Assert.Equal(options.Where(o => o.Bounds.Top == below.Bounds.Top).Min(Distance), Distance(below));
        window.Press(PhysicalKey.ArrowUp);
        Assert.Equal(options[0].Bounds.Top, ((Control)Focused()!).Bounds.Top);

        window.Press(PhysicalKey.End);
        Assert.Same(options[^1], Focused());
        window.Press(PhysicalKey.ArrowLeft);
        Assert.Same(options[^2], Focused());
        window.Press(PhysicalKey.Home);
        Assert.Same(options[0], Focused());
        window.Press(PhysicalKey.Tab);
        Assert.Same(window.Input<ToggleSwitch>("乙"), Focused());

        IInputElement? Focused() => window.FocusManager!.GetFocusedElement();
        double Distance(Control option) => Math.Abs(option.Bounds.Center.X - options[1].Bounds.Center.X);
    });

    // 從伺服器載入的清單，名稱在左、開關在右，和其他列一樣
    [Theory]
    [InlineData(560)]
    [InlineData(300)]
    public Task LoadedChoices_AreListedOnePerRow_WithTheSwitchOnTheRight(double width) => HeadlessApp.RunAsync(async () =>
    {
        SettingField[] fields = [new("sound", "播放音效", FieldKind.Toggle), new("rooms", "要通知的頻道", FieldKind.MultiChoice) { LoadsChoices = true }];
        IReadOnlyList<FieldChoice> rooms = [.. Enumerable.Range(1, 6).Select(i => new FieldChoice($"{i}", $"頻道 {i}"))];
        var model = FormWindow.Model(fields: fields, loadChoices: (_, _) => Task.FromResult(rooms));
        using var window = new FormWindow(model, width);
        window.Click(window.LoadButton("要通知的頻道"));
        await HeadlessApp.Until(() => window.Options("要通知的頻道").Count == 6);
        window.UpdateLayout();
        var knob = Knob(window.Input<ToggleSwitch>("播放音效"));
        var top = TextArea(window, "要通知的頻道").Bottom;

        foreach (var option in window.Options("要通知的頻道"))
        {
            var (name, row) = (TextArea(window, option.DataContext!.ToString()!), Shown.WholeArea(option));
            Assert.Equal(TextArea(window, "要通知的頻道").Left + 16, name.Left, 1.0);
            Assert.Equal(knob.Left, Knob(option).Left, 1.0);
            Assert.InRange(name.Center.Y, Knob(option).Top, Knob(option).Bottom);
            Assert.InRange(row.Height, 32, 40);
            Assert.True(row.Top >= top, $"{option.DataContext} 和上面的疊在一起");
            top = row.Bottom;
        }

        // 按名稱和按開關都可以
        window.Click(window.Option("要通知的頻道", "頻道 2"));
        var at = Knob(window.Option("要通知的頻道", "頻道 6")).Center;
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        Assert.Equal("""["2","6"]""", model.Values["rooms"]);
    });

    // 可能要連線又要等，所以使用者按了才載入
    [Fact]
    public Task ChoicesToLoad_ShowTheChosenOnes_AndAButtonNextToTheName() => HeadlessApp.Run(() =>
    {
        SettingField[] fields =
        [
            new("rooms", "要通知的頻道", FieldKind.MultiChoice) { LoadsChoices = true, Choices = [new("1", "一般")] },
            new("repos", "要通知的專案", FieldKind.MultiChoice) { LoadsChoices = true },
        ];
        using var window = new FormWindow(FormWindow.Model(new() { ["rooms"] = """["1"]""" }, fields: fields));

        Assert.Equal(["一般"], window.Chosen("要通知的頻道"));
        Assert.Empty(window.Options("要通知的專案"));
        Assert.Equal(2, Shown.Texts(window).Count(t => t.Control is TextBlock { Text: "載入清單" }));
        foreach (var label in new[] { "要通知的頻道", "要通知的專案" })
        {
            var (name, button) = (TextArea(window, label), Shown.Area(window.LoadButton(label)));
            Assert.True(button.Left > name.Right && name.Center.Y > button.Top && name.Center.Y < button.Bottom, $"{label} 的按鈕不在名稱旁邊");
        }
    });

    // 視窗很窄、旁邊又有別的東西時，表單可能不到 300 寬
    [Fact]
    public Task LoadButton_IsNotCutOff_WhenTheFormIsVeryNarrow() => HeadlessApp.RunAsync(async () =>
    {
        IReadOnlyList<FieldChoice> many = [.. Enumerable.Range(1, 2000).Select(i => new FieldChoice($"{i}", $"資料夾 {i}"))];
        var model = FormWindow.Model(fields: [new("folders", "不用跳通知的資料夾", FieldKind.MultiChoice) { LoadsChoices = true }], loadChoices: (_, _) => Task.FromResult(many));
        using var window = new FormWindow(model, width: 286);
        window.Click(window.LoadButton("不用跳通知的資料夾"));
        await HeadlessApp.Until(() => window.LoadButton("不用跳通知的資料夾").Content is "重新載入（共 2000 個）");
        window.UpdateLayout();

        var text = (TextBlock)Shown.Texts(window).Single(t => t.Control is TextBlock { Text: "重新載入（共 2000 個）" }).Control;
        var button = window.LoadButton("不用跳通知的資料夾");
        Assert.True(button.Bounds.Width >= text.TextLayout.Width + button.Padding.Left + button.Padding.Right - 0.5, $"字寬 {text.TextLayout.Width}，按鈕只有 {button.Bounds.Width}。");
        Assert.True(Shown.Area(text).Left >= TextArea(window, "不用跳通知的資料夾").Right);
    });

    // 表單比視窗長的時候，按了儲存要看得到為什麼沒有存
    [Fact]
    public Task GoToFirstProblem_ScrollsToTheField_AndFocusesIt() => HeadlessApp.Run(() =>
    {
        var fields = Enumerable.Range(1, 80).Select(i => new SettingField($"f{i}", $"第 {i} 項", FieldKind.Text)).ToList();
        var model = FormWindow.Model(fields: fields);
        using var window = new FormWindow(model);
        var scroll = window.Scroll;
        window.View.GoToFirstProblem();
        Assert.Equal(0, scroll.Offset.Y);

        model.ShowProblems([new("f60", "還沒填"), new("f70", "還沒填")]);
        window.View.GoToFirstProblem(NavigationMethod.Tab);
        window.UpdateLayout();
        var input = window.Input<TextBox>("第 60 項");
        Assert.Same(input, window.FocusManager!.GetFocusedElement());
        Assert.True(scroll.Offset.Y > 0);
        Assert.True(window.IsShown("還沒填"));

        // 沒有對應的欄位，寫在表單最上面
        model.ShowProblems([new("", "連不上伺服器")]);
        window.View.GoToFirstProblem();
        window.UpdateLayout();
        Assert.Equal(0, scroll.Offset.Y);
        Assert.Same(input, window.FocusManager!.GetFocusedElement());
    });

    // 選項全部列出來會比視窗高，要看得到是哪一項、為什麼沒有存
    [Fact]
    public Task GoToFirstProblem_ShowsTheNameOfALongList() => HeadlessApp.Run(() =>
    {
        SettingField[] fields =
        [
            .. Enumerable.Range(1, 10).Select(i => new SettingField($"f{i}", $"第 {i} 項", FieldKind.Text)),
            new("topics", "要通知的事", FieldKind.MultiChoice) { IsRequired = true, Choices = [.. Enumerable.Range(1, 20).Select(i => new FieldChoice($"{i}", $"選項 {i}"))] },
        ];
        var model = FormWindow.Model(fields: fields);
        using var window = new FormWindow(model, height: 400);

        model.ShowProblems([new("topics", "還沒填")]);
        window.View.GoToFirstProblem(NavigationMethod.Tab);
        window.UpdateLayout();

        Assert.Same(window.Option("要通知的事（必填）", "選項 1"), window.FocusManager!.GetFocusedElement());
        Assert.True(TextArea(window, "要通知的事").Height > 10 && TextArea(window, "還沒填").Height > 10);
    });

    private static SettingField Topics { get; } = new("topics", "要通知的事", FieldKind.MultiChoice)
    {
        Choices =
        [
            new("1", "指派給我"), new("2", "提到我"), new("3", "留言"), new("4", "狀態改變"), new("5", "優先度、到期日改變"),
            new("6", "改指派給別人"), new("7", "修復版本、Sprint 改變"), new("8", "標題、描述改變"), new("9", "新的附件"),
        ],
    };

    private static FormModel Divided() => new(
        FormWindow.Fields, new Dictionary<string, string>(), (_, _) => false, (_, _) => throw new NotSupportedException(),
        sectionOf: field => field.Key is "server" or "user" or "password" ? "連線" : "通知");

    private static List<Border> Cards(FormWindow window) =>
        [.. window.View.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("settings") && b.IsEffectivelyVisible)];

    private static List<Border> Rows(FormWindow window)
    {
        window.UpdateLayout();
        return [.. window.View.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("setting") && b.IsEffectivelyVisible)];
    }

    /// <summary>開關那塊圓角長方形，不含旁邊的「開」「關」和名稱。</summary>
    private static Rect Knob(ToggleSwitch input) => Shown.Area(input.GetVisualDescendants().OfType<Border>().First(b => b.Name == "OuterBorder"));

    private static Rect TextArea(FormWindow window, string text) => Shown.Area(Shown.Texts(window).First(t => t.Control is TextBlock { Text: { } shown } && shown == text).Control);
}
