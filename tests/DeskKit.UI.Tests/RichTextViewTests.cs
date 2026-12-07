using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.VisualTree;
using DeskKit.Core.Look;
using DeskKit.Core.Text;
using DeskKit.UI.Look;

namespace DeskKit.UI.Tests;

public sealed class RichTextViewTests
{
    private static readonly RichLink Docs = Link("說明文件", "https://example.com/docs");
    private static readonly RichLink Issue = Link("問題單", "https://example.com/issues/12");
    private static readonly RichLink Board = Link("看板", "https://xn--fiq228c.example/board");

    [Fact]
    public Task EveryBlock_IsShown() => OnView(Everything(), window =>
    {
        var texts = window.Texts();

        Assert.Contains("標題", texts);
        Assert.Contains("一般的段落", texts);
        Assert.Contains("第一項", texts);
        Assert.Contains("•", texts);
        Assert.Contains("3.", texts);
        Assert.Contains("引用的話", texts);
        Assert.Contains("var x = 1;", texts);
        Assert.Contains("欄位", texts);
        Assert.Contains("值", texts);
        Assert.Single(window.View.GetVisualDescendants().OfType<ScrollViewer>());
    });

    [Fact]
    public Task EveryLook_IsReadable() => OnView([.. Everything(), .. Paragraphs(), Styled()], window =>
    {
        // 上下兩個按鈕是測試用的，沒套 DeskKit 的樣式
        (window.Before.IsVisible, window.After.IsVisible) = (false, false);

        foreach (var look in Looks.All)
        {
            window.Look.Apply(look);
            window.UpdateLayout();
            if (look.Accent == AccentColor.Teal)
                Picture.Of(window, $"rich-text-{look.Style}-{look.Mode}.png".ToLowerInvariant());
            Readable.Check(window, window.Look.Colors, $"{look}", window.View);
        }
    }, height: 900);

    [Fact]
    public Task TooDeepQuotes_AreFlattened_InsteadOfDisappearing()
    {
        RichBlock block = new RichParagraph([new RichTextSpan("最裡面", RichStyle.None)]);
        for (var i = 0; i < 30; i++) block = new RichQuote([block]);

        return OnView([block], window =>
            Assert.Contains("最裡面", window.Texts()));
    }

    [Fact]
    public Task ClickingALink_InvokesIt() => OnView(Paragraphs(), window =>
    {
        window.ClickOn(Issue);

        Assert.Equal([Issue], window.Invoked);
    });

    [Fact]
    public Task DraggingAcrossALink_SelectsText_WithoutInvokingIt() => OnView(Paragraphs(), window =>
    {
        var text = window.TextWith(Docs);
        var area = window.AreaOf(Docs);
        var from = new Point(area.X + 2, area.Center.Y);
        var to = new Point(area.Right + 40, area.Center.Y);

        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(to, RawInputModifiers.LeftMouseButton);
        window.MouseUp(to, MouseButton.Left);

        Assert.Empty(window.Invoked);
        Assert.NotEqual(text.SelectionStart, text.SelectionEnd);
        Assert.StartsWith("說明", text.SelectedText);
    });

    [Fact]
    public Task Tab_VisitsEveryLink_InOrder_ThenLeaves() => OnView(Paragraphs(), window =>
    {
        window.Before.Focus();

        window.Press(PhysicalKey.Tab);
        Assert.Same(Docs, window.CurrentLink);
        window.Press(PhysicalKey.Tab);
        Assert.Same(Issue, window.CurrentLink);
        window.Press(PhysicalKey.Tab);
        Assert.Same(Board, window.CurrentLink);
        window.Press(PhysicalKey.Tab);
        Assert.Same(window.After, window.Focused);
        Assert.Null(window.CurrentLink);

        window.Press(PhysicalKey.Tab, RawInputModifiers.Shift);
        Assert.Same(Board, window.CurrentLink);
        window.Press(PhysicalKey.Tab, RawInputModifiers.Shift);
        Assert.Same(Issue, window.CurrentLink);
        window.Press(PhysicalKey.Tab, RawInputModifiers.Shift);
        Assert.Same(Docs, window.CurrentLink);
        window.Press(PhysicalKey.Tab, RawInputModifiers.Shift);
        Assert.Same(window.Before, window.Focused);
    });

    [Fact]
    public Task EnterOrSpace_InvokesTheFocusedLink() => OnView(Paragraphs(), window =>
    {
        window.Before.Focus();
        window.Press(PhysicalKey.Tab);
        window.Press(PhysicalKey.Tab);

        window.Press(PhysicalKey.Enter);
        window.Press(PhysicalKey.Space);

        Assert.Equal([Issue, Issue], window.Invoked);
    });

    [Fact]
    public Task ParagraphsWithoutLinks_AreNotTabStops() => OnView(
        [new RichParagraph([new RichTextSpan("沒有連結", RichStyle.None)])],
        window =>
        {
            window.Before.Focus();
            window.Press(PhysicalKey.Tab);

            Assert.Same(window.After, window.Focused);
        });

    [Fact]
    public Task ClickingWithTheMouse_DoesNotDrawTheFocusOutline() => OnView(Paragraphs(), window =>
    {
        window.ClickOn(Docs);

        Assert.Null(window.CurrentLink);
    });

    [Fact]
    public Task ScreenReaders_HearWhichLinkIsFocused() => OnView(Paragraphs(), window =>
    {
        window.Before.Focus();
        window.Press(PhysicalKey.Tab);

        var peer = Avalonia.Automation.Peers.ControlAutomationPeer.CreatePeerForElement(window.TextWith(Docs));
        Assert.Equal("說明文件，連結", peer.GetName());
    });

    [Fact]
    public Task LongLinks_WrapInsideTheParagraph() => OnView(
        [new RichParagraph([Link("https://example.com/" + new string('a', 300), "https://example.com/" + new string('a', 300))])],
        window =>
        {
            var text = window.View.GetVisualDescendants().OfType<LinkText>().Single();
            var link = text.Links.Single();
            var areas = text.AreaOf(link);

            Assert.True(areas.Count > 1);
            Assert.All(areas, a => Assert.True(a.Right <= text.Bounds.Width + 0.5, $"{a} 超出 {text.Bounds.Width}"));
        },
        width: 240);

    [Fact]
    public Task HoveringALink_ShowsTheAddressWithPunycode() => OnView(Paragraphs(), window =>
    {
        var text = window.TextWith(Board);
        var area = window.AreaOf(Board);

        window.MouseMove(area.Center);

        Assert.Equal("https://xn--fiq228c.example/board", ToolTip.GetTip(text));
        Assert.NotNull(text.Cursor);

        window.MouseMove(new Point(2, 2));
        Assert.Null(ToolTip.GetTip(text));
    });

    private static string? TextOf(Control control) => control switch
    {
        TextBlock { Inlines.Count: > 0 } block => block.Inlines.Text,
        TextBlock block => block.Text,
        _ => null,
    };

    private static RichLink Link(string text, string address) =>
        RichLinks.TryCreate(address, out var target) ? new RichLink(text, target) : throw new ArgumentException(address);

    private static RichBlock[] Paragraphs() =>
    [
        new RichParagraph([new RichTextSpan("請看", RichStyle.None), Docs, new RichTextSpan("和", RichStyle.None), Issue, new RichTextSpan("。", RichStyle.None)]),
        new RichParagraph([new RichTextSpan("進度在", RichStyle.None), Board]),
    ];

    private static RichBlock[] Everything() =>
    [
        new RichHeading([new RichTextSpan("標題", RichStyle.None)]),
        new RichParagraph([new RichTextSpan("一般的段落", RichStyle.None)]),
        new RichList(false, 1, [[new RichParagraph([new RichTextSpan("第一項", RichStyle.None)])]]),
        new RichList(true, 3, [[new RichParagraph([new RichTextSpan("第三項", RichStyle.None)])]]),
        new RichQuote([new RichParagraph([new RichTextSpan("引用的話", RichStyle.None)])]),
        new RichCode("var x = 1;"),
        new RichTable([[[new RichTextSpan("欄位", RichStyle.None)]], [[new RichTextSpan("值", RichStyle.None)]]], true),
        new RichRule(),
    ];

    private static RichParagraph Styled() => new(
    [
        new RichTextSpan("粗體", RichStyle.Bold), new RichTextSpan(" "), new RichTextSpan("斜體", RichStyle.Italic), new RichTextSpan(" "),
        new RichTextSpan("刪除線", RichStyle.Strikethrough), new RichTextSpan(" "), new RichTextSpan("code", RichStyle.Code),
    ]);

    private static Task OnView(IReadOnlyList<RichBlock> blocks, Action<ViewWindow> test, double width = 480, double height = 600) => HeadlessApp.Run(() =>
    {
        using var window = new ViewWindow(blocks, width, height);
        test(window);
    });

    /// <summary>上下各有一個按鈕，中間是內文。</summary>
    private sealed class ViewWindow : Window, IDisposable
    {
        public ViewWindow(IReadOnlyList<RichBlock> blocks, double width, double height)
        {
            (Width, Height) = (width, height);
            View = new RichTextView { Blocks = blocks };
            View.LinkInvoked += (_, e) => Invoked.Add(e.Link);
            Before = new Button { Content = "上面" };
            After = new Button { Content = "下面" };
            Content = new StackPanel { Children = { Before, View, After }, HorizontalAlignment = HorizontalAlignment.Stretch };
            Look = new LookManager(this);
            Look.Apply(Looks.All[0]);
            Show();
            UpdateLayout();
        }

        public RichTextView View { get; }

        public LookManager Look { get; }

        public List<string?> Texts()
        {
            UpdateLayout();
            return [.. View.GetVisualDescendants().OfType<TextBlock>().Where(Shown.IsOnScreen).Select(TextOf)];
        }

        public Button Before { get; }

        public Button After { get; }

        public List<RichLink> Invoked { get; } = [];

        public Control? Focused => FocusManager?.GetFocusedElement() as Control;

        public RichLink? CurrentLink => (Focused as LinkText)?.CurrentLink;

        public LinkText TextWith(RichLink link) =>
            View.GetVisualDescendants().OfType<LinkText>().Single(t => t.Links.Contains(link));

        /// <summary>連結第一塊在視窗上的位置。</summary>
        public Rect AreaOf(RichLink link)
        {
            UpdateLayout();
            var text = TextWith(link);
            var area = text.AreaOf(link)[0];
            return area.Translate((Vector)text.TranslatePoint(default, this)!.Value);
        }

        public void ClickOn(RichLink link)
        {
            var center = AreaOf(link).Center;
            this.MouseDown(center, MouseButton.Left);
            this.MouseUp(center, MouseButton.Left);
            UpdateLayout();
        }

        public void Press(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            this.KeyPressQwerty(key, modifiers);
            this.KeyReleaseQwerty(key, modifiers);
            UpdateLayout();
        }

        public void Dispose() => Close();
    }
}
