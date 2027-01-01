using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DeskKit.Core.Look;
using DeskKit.Forms;
using DeskKit.UI.Forms;

namespace DeskKit.UI.Tests;

/// <summary>表單畫出來的樣子。</summary>
public sealed class FormLookTests
{
    [Fact]
    public Task Form_IsDrawn_InEveryLook() => HeadlessApp.RunAsync(async () =>
    {
        var model = FormWindow.Model(
            new()
            {
                ["server"] = "http://example.com", ["login"] = "token", ["sound"] = "true", ["volume"] = "80", ["room"] = "1",
                ["rooms"] = """["已經刪掉的頻道","2"]""",
            },
            hasSavedSecret: key => key == "password",
            loadChoices: (_, _) => Task.FromResult<IReadOnlyList<FieldChoice>>(
                [new("1", "一般"), .. Enumerable.Range(2, 20).Select(i => new FieldChoice($"{i}", $"頻道 {i}"))]));
        using var window = new FormWindow(model, width: 560, height: 1400);
        window.Click(window.LoadButton("預設頻道"));
        window.Click(window.LoadButton("要通知的頻道"));
        await HeadlessApp.Until(() => window.LoadButton("要通知的頻道").IsEffectivelyEnabled);
        window.FocusManager!.Focus(null);
        model.ShowProblems([.. FormRules.Check(FormWindow.Fields, model.Values, _ => true), new("", "連不上伺服器，設定還沒有存起來。")]);

        // 三種風格的表單一樣，和程式自己的設定畫面一致，所以只比深淺色
        var drawn = new Dictionary<ColorMode, byte[]>();
        foreach (var look in Looks.All.Where(l => l.Accent == AccentColor.Teal))
        {
            window.Look.Apply(look);
            window.UpdateLayout();
            var picture = Picture.Of(window, $"form-{look.Style}-{look.Mode}.png".ToLowerInvariant());

            Assert.All(drawn.Where(d => d.Key != look.Mode), other => Assert.False(picture.Pixels.SequenceEqual(other.Value), $"{look} 和前面的外觀一模一樣。"));
            drawn[look.Mode] = picture.Pixels.ToArray();

            // 主題色是綠色，畫面上有藍色就是 Fluent 原本的顏色跑出來了
            var blue = picture.Points(new Rect(window.Bounds.Size)).Where(p => picture[p.X, p.Y] is var c && c.B > c.G + 30 && c.B > c.R + 30);
            Assert.Empty(blue);
        }
    });

    [Fact]
    public Task EveryLook_IsReadable_AndUsesThePalette() => HeadlessApp.Run(() =>
    {
        var model = FormWindow.Model(
            new() { ["login"] = "token", ["sound"] = "true", ["days"] = """["weekday"]""" }, hasSavedSecret: _ => true);
        using var window = new FormWindow(model);
        model.ShowProblems([new("server", "還沒填"), new("days", "還沒填"), new("", "連不上伺服器")]);

        foreach (var look in Looks.All)
        {
            window.Look.Apply(look);
            window.UpdateLayout();
            Readable.Check(window, window.Look.Colors, $"{look}", window);
        }
    });

    [Fact]
    public Task NestedChoices_AreIndented_AndReadable() => HeadlessApp.Run(() =>
    {
        var model = FormWindow.Model(
            new() { ["folders"] = """["p"]""" },
            fields:
            [
                new("folders", "不用跳通知的資料夾", FieldKind.MultiChoice)
                {
                    Choices =
                    [
                        new("p", "專案"), new("p/a", "客戶A") { Parent = "p" }, new("p/a/x", "報價單") { Parent = "p/a" },
                        new("n", "電子報"), new("n/b", "廠商B") { Parent = "n" },
                    ],
                },
            ]);
        using var window = new FormWindow(model, width: 400, height: 450);

        // 被蓋住的開關不能按，不算進對比
        string[] labels = ["專案", "客戶A", "報價單", "電子報", "廠商B"];
        Assert.Equal(new double[] { 0, 20, 40, 0, 20 }, labels.Select(l => window.Option("不用跳通知的資料夾", l).Margin.Left));
        Assert.Equal(new[] { true, false, false, true, true }, labels.Select(l => window.Option("不用跳通知的資料夾", l).IsEnabled));
        Assert.Equal("第 3 層，上層「專案」打開了，不能單獨關掉", AutomationProperties.GetHelpText(window.Option("不用跳通知的資料夾", "報價單")));
        Assert.Equal("第 2 層", AutomationProperties.GetHelpText(window.Option("不用跳通知的資料夾", "廠商B")));
        Assert.Null(AutomationProperties.GetHelpText(window.Option("不用跳通知的資料夾", "專案")));

        foreach (var look in Looks.All)
        {
            window.Look.Apply(look);
            window.UpdateLayout();
            Readable.Check(window, window.Look.Colors, $"{look}", window);
            if (look.Accent == AccentColor.Teal)
                _ = Picture.Of(window, $"form-nested-{look.Style}-{look.Mode}.png".ToLowerInvariant());
        }
    });

    [Fact]
    public Task RequiredFieldsAndProblems_DoNotDependOnColor() => HeadlessApp.Run(() =>
    {
        var model = FormWindow.Model();
        using var window = new FormWindow(model);

        // 大部分都必填，所以只標選填的。問題除了文字還有圖示
        Assert.True(window.IsShown("密碼（選填）"));
        Assert.False(window.IsShown("伺服器網址（選填）"));
        Assert.Empty(Icons());
        model.ShowProblems([new("server", "只接受 https 開頭的網址")]);
        window.UpdateLayout();
        var icon = Shown.Area(Assert.Single(Icons()));
        var (text, _) = Assert.Single(Shown.Texts(window), t => t.Control is TextBlock { Text: "只接受 https 開頭的網址" });
        Assert.True(icon.Right <= Shown.Area(text).Left && Math.Abs(icon.Center.Y - Shown.Area(text).Center.Y) <= 2);

        IEnumerable<Visual> Icons() => Shown.Glyphs(window.View).Select(g => g.Shape).Where(s => s.Classes.Contains("problem"));
    });

    [Theory]
    [InlineData(400, 1)]
    [InlineData(400, 1.5)]
    [InlineData(560, 1)]
    public Task NothingIsCutOff(double width, double screenScaling) => HeadlessApp.RunAsync(async () =>
    {
        const string longText = "這是一個很長的名稱，長到一行放不下，所以要換行才看得完，VeryLongWordWithoutAnySpaceThatHasToBreakSomewhereInTheMiddle，後面還有";
        IReadOnlyList<SettingField> fields =
        [
            .. from kind in Enum.GetValues<FieldKind>()
               select new SettingField($"{kind}", $"{kind} {longText}", kind)
               {
                   Help = $"說明 {longText}", IsRequired = true, Choices = [new("a", $"選項 {longText}"), new("b", "短的")], LoadsChoices = true,
               },
            new("grid", "兩欄", FieldKind.MultiChoice) { Choices = [new("a", $"兩欄 {longText}"), new("b", "短的"), new("c", "最後")] },
        ];
        var model = FormWindow.Model(
            new() { ["Choice"] = "a", ["MultiChoice"] = """["a"]""", ["grid"] = """["a"]""" }, hasSavedSecret: _ => true, fields: fields,
            loadChoices: (_, _) => Task.FromResult<IReadOnlyList<FieldChoice>>([new("c", longText)]));
        using var window = new FormWindow(model, width, height: 2100);
        window.SetRenderScaling(screenScaling);
        var load = window.LoadButton($"{FieldKind.Choice} {longText}");
        window.Click(load);
        await HeadlessApp.Until(() => load.IsEffectivelyEnabled);
        window.Click(window.LoadButton($"{FieldKind.MultiChoice} {longText}"));
        await HeadlessApp.Until(() => window.LoadButton($"{FieldKind.MultiChoice} {longText}").IsEffectivelyEnabled);
        model.ShowProblems([.. fields.Select(f => new FieldProblem(f.Key, $"問題 {longText}")), new("", $"問題 {longText}")]);

        foreach (var look in Looks.All.Where(l => l is { Accent: AccentColor.Teal, Mode: ColorMode.Light }))
        {
            window.Look.Apply(look);
            window.UpdateLayout();
            Assert.True(window.Scroll.Extent.Width <= window.Scroll.Viewport.Width + 0.5, $"{look}：表單比視窗寬。");
            if (width == 400)
                _ = Picture.Of(window, $"form-narrow-{look.Style}.png".ToLowerInvariant());

            // 表單可以捲動，所以不看有沒有捲到畫面上，只看有沒有超出左右，或自己的範圍不夠大
            foreach (var text in window.View.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c is TextBlock { Text.Length: > 0 } or TextPresenter))
            {
                var where = $"{look}，{width}：{(text as TextBlock)?.Text ?? Shown.Describe(text)}";
                var area = Shown.WholeArea(text);
                Assert.True(area.Left >= 0 && area.Right <= width + 0.5, $"{where} 超出視窗：{area}");
                if (text is TextBlock block)
                {
                    Assert.True(block.Bounds.Height >= block.TextLayout.Height - 0.5, $"{where} 的高度不夠。");
                    Assert.True(block.TextLayout.Width <= block.Bounds.Width + 0.5, $"{where} 的寬度不夠。");

                    // 選項的名稱可以截掉，但是要有提示
                    if (block.DataContext is OptionModel && block.FindAncestorOfType<ToggleSwitch>() is { } option && block.TextLayout.TextLines.Any(l => l.HasCollapsed))
                        Assert.Equal(block.Text, ToolTip.GetTip(option));
                    else
                        Assert.DoesNotContain(block.TextLayout.TextLines, l => l.HasCollapsed);
                }
            }
        }
    });

    [Theory]
    [InlineData(400)]
    [InlineData(1800)]
    public Task LongChoices_WrapInTheOpenList(double width) => HeadlessApp.Run(() =>
    {
        var label = string.Concat(Enumerable.Repeat("很長的頻道名稱 ", 30));
        var model = FormWindow.Model(fields: [new("a", "頻道", FieldKind.Choice) { Choices = [new("1", label), new("2", "短的")] }]);
        using var window = new FormWindow(model, width, height: 500);
        var combo = window.Input<ComboBox>("頻道");

        combo.IsDropDownOpen = true;
        window.UpdateLayout();
        if (width == 400)
            _ = Picture.Of(window, "form-open-list.png");

        Assert.All(combo.GetRealizedContainers(), item =>
        {
            var text = item.GetVisualDescendants().OfType<TextBlock>().Single();
            Assert.InRange(text.Bounds.Width, 0, 600);
            Assert.True(Shown.WholeArea(text).Right <= width && Shown.Area(text).Width >= Shown.WholeArea(text).Width - 0.5, $"{text.Text} 超出去了：{Shown.WholeArea(text)}");
            Assert.True(text.TextLayout.Width <= text.Bounds.Width + 0.5);
        });
    });

    [Fact]
    public Task FocusOutlines_AreNotCutOff() => HeadlessApp.Run(() =>
    {
        // 開關的焦點外框會超出 4 個單位。表單直接放進 ScrollViewer，使用的程式不用另外留空間
        var model = FormWindow.Model(fields:
        [
            new("a", "第一個", FieldKind.Toggle),
            new("b", "多選", FieldKind.MultiChoice) { Choices = [new("1", "一"), new("2", "二"), new("3", "三")] },
            new("c", "最後一個", FieldKind.Toggle),
        ]);
        using var window = new FormWindow(model, width: 400, height: 450);

        // 表單外面留一圈，看得到 ScrollViewer 的邊界有沒有切到
        window.Scroll.Margin = new Thickness(10);

        foreach (var look in Looks.All.Where(l => l.Accent == AccentColor.Teal))
        {
            window.Look.Apply(look);
            window.FocusManager!.Focus(null);
            window.UpdateLayout();
            var before = Picture.Of(window);
            foreach (var box in window.View.GetVisualDescendants().OfType<ToggleButton>())
            {
                box.Focus(NavigationMethod.Tab);
                Outline.Expect(before, Picture.Of(window), Shown.WholeArea(box), $"{look}，{box.DataContext}");
            }
        }
    });
}
