using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using DeskKit.Core.Look;
using DeskKit.UI.Look;

namespace DeskKit.UI.Tests;

public sealed class GalleryTests
{
    public static MatrixTheoryData<LookStyle, ColorMode, AccentColor> AllLooks =>
        new(Enum.GetValues<LookStyle>(), [ColorMode.Light, ColorMode.Dark], Enum.GetValues<AccentColor>());

    [Fact]
    public Task Gallery_IsDrawn_InEveryLook() => HeadlessApp.OnGallery(gallery =>
    {
        var drawn = new List<byte[]>();
        foreach (var look in Looks.All.Where(l => l.Accent == AccentColor.Teal))
        {
            gallery.Look.Apply(look);
            gallery.UpdateLayout();
            gallery.Choice.IsDropDownOpen = true;
            var picture = Picture.Of(gallery, $"kit-{look.Style}-{look.Mode}.png".ToLowerInvariant());
            gallery.Choice.IsDropDownOpen = false;

            Assert.All(drawn, other => Assert.False(picture.Pixels.SequenceEqual(other), $"{look} 和前面的外觀一模一樣。"));
            drawn.Add(picture.Pixels.ToArray());

            // 主題色是綠色，畫面上有藍色就是 Fluent 原本的顏色跑出來了
            var blue = picture.Points(new Rect(gallery.Bounds.Size)).Where(p => picture[p.X, p.Y] is var c && c.B > c.G + 30 && c.B > c.R + 30);
            Assert.Empty(blue);
        }
    });

    [Theory]
    [MemberData(nameof(AllLooks))]
    public Task EveryState_IsReadable_AndUsesThePalette(LookStyle style, ColorMode mode, AccentColor accent) => HeadlessApp.OnGallery(gallery =>
    {
        gallery.Look.Apply(new Appearance(style, mode, accent));
        Check(gallery, "平常", gallery);

        foreach (var control in InteractiveControls(gallery))
        {
            CheckWithMouse(gallery, control);

            control.Focus(NavigationMethod.Tab);
            Check(gallery, "有焦點", control);

            if (control is TextBox text)
            {
                // 清除、顯示密碼的小按鈕，有焦點才看得到。捲軸也是在這裡檢查
                foreach (var part in text.GetVisualDescendants().OfType<Control>().Where(c => c is Button or Thumb && c.IsEffectivelyEnabled && Shown.IsOnScreen(c)).ToList())
                    CheckWithMouse(gallery, part);
            }

            gallery.FocusManager!.Focus(null);
        }
    });

    [Theory]
    [MemberData(nameof(AllLooks))]
    public Task DropDown_IsReadable_AndUsesThePalette(LookStyle style, ColorMode mode, AccentColor accent) => HeadlessApp.OnGallery(gallery =>
    {
        gallery.Look.Apply(new Appearance(style, mode, accent));
        gallery.UpdateLayout();
        gallery.Choice.IsDropDownOpen = true;

        var items = gallery.Choice.GetRealizedContainers().ToList();
        Check(gallery, "打開選單", items[0].FindAncestorOfType<ScrollViewer>()!);
        Assert.Contains(items, i => i.Classes.Contains(":selected"));
        foreach (var item in items.Take(3))
        {
            CheckWithMouse(gallery, item);
            Assert.True(gallery.Choice.IsDropDownOpen);
        }
    });

    [Fact]
    public Task FocusedControls_ShowAnOutline_InEveryStyle() => HeadlessApp.OnGallery(gallery =>
    {
        foreach (var look in Looks.All)
        {
            gallery.Look.Apply(look);
            gallery.FocusManager!.Focus(null);
            var before = Picture.Of(gallery);

            var missing = InteractiveControls(gallery).ToHashSet();
            for (var presses = 0; missing.Count > 0 && presses < 60; presses++)
            {
                Press(gallery, PhysicalKey.Tab);
                ExpectOutline();

                // 側邊選單整個只是一個 Tab 停留點，其他列要用方向鍵走到
                if (Focused() is { } row && row.FindAncestorOfType<SideNav>() is not null)
                {
                    Press(gallery, PhysicalKey.Home);
                    ExpectOutline();
                    for (Control? previous = null; Focused() != previous;)
                    {
                        previous = Focused();
                        Press(gallery, PhysicalKey.ArrowDown);
                        ExpectOutline();
                    }
                }
            }

            Assert.True(missing.Count == 0, $"{look}：用鍵盤走不到 {string.Join("、", missing.Select(NameOf))}");

            Control? Focused() => gallery.FocusManager.GetFocusedElement() as Control;

            void ExpectOutline()
            {
                if (Focused() is { } control && missing.Remove(control))
                    Outline.Expect(before, Picture.Of(gallery), Shown.Area(control), $"{look}，{NameOf(control)}");
            }
        }

        static string? NameOf(Control control) => control.Name ?? AutomationProperties.GetName(control);
    });

    [Fact]
    public Task OutlineOutsideTheControl_DoesNotCoverIt() => HeadlessApp.OnGallery(gallery =>
    {
        var before = Picture.Of(gallery);
        foreach (var control in new Control[] { gallery.Unchecked, gallery.Checked, gallery.Off, gallery.On })
        {
            control.Focus(NavigationMethod.Tab);
            var after = Picture.Of(gallery);

            var area = Shown.Area(control);
            var empty = before.MostCommon(area);
            var covered = after.Points(area).Where(p => before[p.X, p.Y] != empty && before[p.X, p.Y] != after[p.X, p.Y]);
            Assert.True(!covered.Any(), $"{control.Name} 的焦點外框蓋到文字或圖案了。");
        }
    });

    [Fact]
    public Task FocusedItem_InADropDown_ShowsAnOutline() => HeadlessApp.OnGallery(gallery =>
    {
        // 全部都看得到就不會捲動。捲動的話整個選單都會變，分不出哪裡是外框
        gallery.Choice.MaxDropDownHeight = 400;
        foreach (var look in Looks.All)
        {
            gallery.Look.Apply(look);
            gallery.UpdateLayout();
            gallery.Choice.Focus(NavigationMethod.Tab);
            Press(gallery, PhysicalKey.F4);
            Assert.True(gallery.Choice.IsDropDownOpen);
            var before = Picture.Of(gallery);

            // 往下兩格，才不會和原本有焦點的那一項相鄰
            Press(gallery, PhysicalKey.ArrowDown);
            Press(gallery, PhysicalKey.ArrowDown);

            var item = Assert.IsType<ComboBoxItem>(gallery.FocusManager!.GetFocusedElement());
            Assert.Equal(3, gallery.Choice.IndexFromContainer(item));
            Outline.Expect(before, Picture.Of(gallery), Shown.Area(item), $"{look}，{item.Content}");
            Check(gallery, "有焦點", item);
            gallery.Choice.IsDropDownOpen = false;
        }
    });

    [Fact]
    public Task InputControls_HaveAVisibleEdge() => HeadlessApp.OnGallery(gallery =>
    {
        Control[] inputs =
        [
            gallery.Input, gallery.EmptyInput, gallery.Password, gallery.ManyLines, gallery.Choice, gallery.EmptyChoice,
            gallery.Unchecked, gallery.Checked, gallery.Indeterminate, gallery.Off, gallery.On, gallery.Plain,
        ];
        foreach (var look in Looks.All)
        {
            gallery.Look.Apply(look);
            var picture = Picture.Of(gallery);
            foreach (var input in inputs)
            {
                var area = Shown.Area(input);
                var (left, middle) = ((int)Math.Round(area.Left), (int)area.Center.Y);
                var best = Enumerable.Range(left, 3).Max(x => Palette.Contrast(picture[x, middle], picture[left - 3, middle]));
                Assert.True(best >= 3, $"{look}：{input.Name} 的邊緣和底色的對比只有 {best:0.0}，看不出在哪裡。");
            }
        }
    });

    // 主要按鈕旁邊放一般按鈕和扁平按鈕，高度不一樣的話並排起來上下不齊
    [Fact]
    public Task Buttons_SideBySide_HaveTheSameHeight() => HeadlessApp.OnGallery(gallery =>
    {
        foreach (var look in Looks.All)
        {
            gallery.Look.Apply(look);
            gallery.UpdateLayout();
            Assert.Equal(gallery.Primary.Bounds.Height, gallery.Plain.Bounds.Height);
            Assert.Equal(gallery.Primary.Bounds.Height, gallery.Flat.Bounds.Height);
        }
    });

    // Avalonia 沒有跟著 Windows 的「文字大小」設定，只跟著螢幕的縮放比例。文字放大 1.5 倍是留給程式自己設大字
    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 1.25)]
    [InlineData(1, 1.5)]
    [InlineData(1, 1.75)]
    [InlineData(1.5, 1)]
    [InlineData(1.5, 1.25)]
    public Task Text_IsNotCutOff(double textSize, double screenScaling) => HeadlessApp.Run(() =>
    {
        foreach (var look in Looks.All.Where(l => l.Accent == AccentColor.Teal))
        {
            // 字放大之後整頁比較高，macOS 的中文字型行高又比較大。視窗不夠高的話，最下面的訊息列會被視窗切掉
            using var gallery = new GalleryWindow { Height = 1200 };
            gallery.Look.Apply(look);
            gallery.Show();
            gallery.SetRenderScaling(screenScaling);

            var texts = Shown.Texts(gallery).Select(t => t.Control).ToList();
            foreach (var (text, size) in texts.Select(t => (t, TextElement.GetFontSize(t))).ToList())
                TextElement.SetFontSize(text, size * textSize);
            gallery.UpdateLayout();

            foreach (var text in texts.Where(t => t.FindAncestorOfType<TextBox>() != gallery.ManyLines))
            {
                var where = $"{look}，{Shown.Describe(text)}";
                var needed = text is TextBlock block ? block.TextLayout.Height : ((TextPresenter)text).TextLayout.Height;
                Assert.True(text.Bounds.Height >= needed - 0.5, $"{where} 需要高度 {needed}，只有 {text.Bounds.Height}。");
                Assert.True(Shown.Area(text).Height >= Shown.WholeArea(text).Height - 0.5, $"{where} 的上面或下面被切掉了。");
            }
        }
    });

    [Fact]
    public Task LongTitlesAndPreviews_EndWithAnEllipsis() => HeadlessApp.OnGallery(gallery =>
    {
        foreach (var look in Looks.All)
        {
            gallery.Look.Apply(look);
            gallery.UpdateLayout();

            foreach (var text in new[] { gallery.LongTitle, gallery.LongPreview })
            {
                var line = Assert.Single(text.TextLayout.TextLines);
                Assert.True(line.HasCollapsed, $"{look}：{text.Name} 太長，但是結尾沒有省略符號。");
                Assert.True(line.Width <= text.Bounds.Width, $"{look}：{text.Name} 超出範圍。");
            }
        }
    });

    [Fact]
    public Task SelectedText_IsReadable() => HeadlessApp.OnGallery(gallery =>
    {
        foreach (var look in Looks.All)
        {
            gallery.Look.Apply(look);

            // 選取的底色是主題色，文字要換成放在上面看得清楚的顏色
            gallery.Selectable.SelectAll();
            ExpectReadable(gallery.Selectable, gallery.Selectable.SelectionBrush, gallery.Selectable.SelectionForegroundBrush);

            gallery.Input.Focus();
            gallery.Input.SelectAll();
            var presenter = gallery.Input.GetVisualDescendants().OfType<TextPresenter>().Single();
            ExpectReadable(presenter, presenter.SelectionBrush, presenter.SelectionForegroundBrush);
            gallery.Input.ClearSelection();
        }

        void ExpectReadable(Control text, IBrush? background, IBrush? foreground)
        {
            var color = Shown.On(default, background, 1);
            Assert.InRange(Palette.Contrast(Shown.On(default, foreground, 1), color), 4.5, 21);

            var picture = Picture.Of(gallery);
            Assert.Contains(picture.Points(Shown.Area(text)), p => picture[p.X, p.Y] == color);
        }
    });

    // 形狀都不一樣，分不出顏色的人也看得出差別。「正常」用 Ok 的綠色，不跟著主題色變，選橘色時才不會像出錯
    [Fact]
    public Task StatusIcons_HaveTheirOwnShapeAndColor() => HeadlessApp.OnGallery(gallery =>
    {
        (string Class, string Shape, string Brush)[] expected =
        [
            ("ok", "DeskKitStatusOkIcon", "DeskKitOkBrush"),
            ("idle", "DeskKitStatusIdleIcon", "DeskKitSubtleBrush"),
            ("attention", "DeskKitStatusAttentionIcon", "DeskKitProblemBrush"),
            ("notloaded", "DeskKitStatusNotLoadedIcon", "DeskKitProblemBrush"),
        ];
        foreach (var look in Looks.All)
        {
            gallery.Look.Apply(look);
            gallery.UpdateLayout();
            foreach (var (name, shape, brush) in expected)
            {
                var icon = Assert.Single(gallery.StatusIcons.Children.OfType<Avalonia.Controls.Shapes.Path>(), p => p.Classes.Contains(name));
                Assert.True(Shown.IsOnScreen(icon), $"{look}：{name} 沒有畫出來。");
                Assert.Same(icon.FindResource(shape), icon.Data);
                Assert.Same(icon.FindResource(brush), icon.Fill ?? icon.Stroke);
            }

            Assert.Equal(Palette.Ok, Assert.IsAssignableFrom<ISolidColorBrush>(gallery.FindResource("DeskKitOkBrush")).Color);
        }

        Assert.Equal(4, expected.Select(e => gallery.FindResource(e.Shape)).OfType<Geometry>().Distinct().Count());
    });

    [Fact]
    public Task Text_IsSmoothedInGray() => HeadlessApp.OnGallery(gallery =>
    {
        gallery.Look.Apply(new Appearance(LookStyle.Cards, ColorMode.Light, AccentColor.Teal));
        var picture = Picture.Of(gallery);

        // 黑字白底用灰階平滑，每個點的紅綠藍都差不多。彩色平滑的話，筆畫邊緣會差很多
        var colored = picture.Points(Shown.Area(gallery.Heading)).Where(p => picture[p.X, p.Y] is var c && Math.Abs(c.R - c.B) > 8);
        Assert.Empty(colored);
    });

    private static List<Control> InteractiveControls(GalleryWindow gallery) => gallery.GetVisualDescendants().OfType<Control>()
        .Where(c => c.Focusable && c.TemplatedParent is null && c.IsEffectivelyEnabled).ToList();

    private static void Press(GalleryWindow gallery, PhysicalKey key)
    {
        gallery.KeyPressQwerty(key, RawInputModifiers.None);
        gallery.KeyReleaseQwerty(key, RawInputModifiers.None);
    }

    private static void CheckWithMouse(GalleryWindow gallery, Control control)
    {
        var center = Shown.Area(control).Center;
        gallery.MouseMove(center);
        Assert.True(control.IsPointerOver, $"滑鼠移不到 {Shown.Describe(control)}。");
        Check(gallery, "滑鼠移過去", control);

        gallery.MouseDown(center, MouseButton.Left);
        Assert.True(control is TextBox || control.Classes.Contains(":pressed"), $"按不到 {Shown.Describe(control)}。");
        Check(gallery, "滑鼠按著", control);

        // 到外面才放開，就不會真的按下去。只有 ComboBox 還是會打開
        gallery.MouseMove(new Point(1, 1));
        gallery.MouseUp(new Point(1, 1), MouseButton.Left);
        if (control is ComboBox combo)
            combo.IsDropDownOpen = false;
    }

    private static void Check(GalleryWindow gallery, string state, Visual area) => Readable.Check(gallery, gallery.Look.Colors, state, area);
}
