using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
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

    // 小的不放大，寬的縮到這一欄的寬度，很高的不能把後面的文字推到看不見
    [Theory]
    [InlineData(100, 50, 100, 50)]
    [InlineData(960, 200, 480, 100)]
    [InlineData(300, 1920, 75, 480)]
    public Task Images_FitTheColumn_WithoutGrowing(int width, int height, double shownWidth, double shownHeight) => OnView([Image("截圖", width, height)], window =>
    {
        var bounds = window.Pictures().Single().Bounds;

        Assert.Equal((shownWidth, shownHeight, 0), (bounds.Width, bounds.Height, bounds.X));
    }, height: 900);

    [Fact]
    public Task Images_ShowTheirPixels() => OnView([Image("截圖", 100, 50)], window =>
    {
        var picture = window.Pictures().Single();
        var center = picture.TranslatePoint(picture.Bounds.WithX(0).WithY(0).Center, window)!.Value;

        Assert.Equal(Color.FromRgb(10, 120, 200), Picture.Of(window)[(int)center.X, (int)center.Y]);
    });

    [Fact]
    public Task Images_AreInvoked_ByMouseAndKeyboard()
    {
        RichImage first = Image("第一張", 60, 30), second = Image("第二張", 60, 30);
        return OnView([first, new RichParagraph([Docs]), second], window =>
        {
            window.Before.Focus();
            window.Press(PhysicalKey.Tab);
            Assert.Same(window.Pictures()[0], window.Focused);
            window.Press(PhysicalKey.Enter);
            window.Press(PhysicalKey.Space);
            window.Press(PhysicalKey.Tab);
            Assert.Same(Docs, window.CurrentLink);
            window.Press(PhysicalKey.Tab);
            Assert.Same(window.Pictures()[1], window.Focused);
            window.Press(PhysicalKey.Tab);
            Assert.Same(window.After, window.Focused);

            var center = window.Pictures()[1].TranslatePoint(new Point(30, 15), window)!.Value;
            window.MouseDown(center, MouseButton.Left);
            window.MouseUp(center, MouseButton.Left);

            // 按下之後移到外面才放開，和按鈕一樣不算
            window.MouseDown(center, MouseButton.Left);
            window.MouseUp(new Point(400, 500), MouseButton.Left);

            Assert.Equal([first, first, second], window.InvokedImages);
        });
    }

    [Theory, InlineData("登入畫面", "登入畫面"), InlineData("", "圖片")]
    public Task ScreenReaders_HearTheTextOfAnImage(string text, string expected) => OnView([Image(text, 60, 30)], window =>
    {
        var peer = Avalonia.Automation.Peers.ControlAutomationPeer.CreatePeerForElement(window.Pictures().Single());

        Assert.Equal(expected, peer.GetName());
        Assert.IsAssignableFrom<Avalonia.Automation.Provider.IInvokeProvider>(peer).Invoke();
        Assert.Single(window.InvokedImages);
    });

    // 內容是外面來的，寬高和像素對不起來時不能讀到別的記憶體
    [Theory, InlineData(60, 30, 100), InlineData(0, 30, 0), InlineData(-1, -1, 4)]
    public Task ImagesWithTheWrongNumberOfPixels_AreNotShown(int width, int height, int bytes) => OnView(
        [new RichImage("截圖", width, height, new byte[bytes]), new RichParagraph([new RichTextSpan("後面")])],
        window =>
        {
            Assert.Empty(window.Pictures());
            Assert.Contains("後面", window.Texts());
        });

    [Fact]
    public Task FocusedImage_HasAnOutline_InEveryLook() => OnView([Image("截圖", 60, 30)], window =>
    {
        window.Before.Focus();
        window.Press(PhysicalKey.Tab);
        var corner = window.Pictures().Single().TranslatePoint(new Point(30, 0), window)!.Value;
        foreach (var look in Looks.All)
        {
            window.Look.Apply(look);
            window.UpdateLayout();
            Assert.Equal(window.Look.Colors.Accent, Picture.Of(window)[(int)corner.X, (int)corner.Y]);
        }
    });

    [Fact]
    public Task Bitmap_IsMadeFromThePixels_OrNotAtAll() => HeadlessApp.Run(() =>
    {
        using var bitmap = RichImageBitmap.Create(Image("截圖", 7, 5))!;
        Assert.Equal(new PixelSize(7, 5), bitmap.PixelSize);

        Assert.Null(RichImageBitmap.Create(new RichImage("", 7, 5, new byte[4])));
    });

    // 一張 1920x1025 的截圖是 8 MB，看完一則就要放掉
    [Fact]
    public Task ReplacingTheBlocks_ReleasesTheOldImages() => OnView([Image("截圖", 60, 30)], window =>
    {
        var old = window.Pictures().Single();
        Assert.NotNull(old.Source);

        window.View.Blocks = Paragraphs();
        window.UpdateLayout();

        Assert.Null(old.Source);
        Assert.Empty(window.Pictures());
    });

    [Theory, InlineData(900, 480, 270), InlineData(320, 320, 180)]
    public Task Video_IsABoxThatFitsTheColumn_AndCanBePlayedWithMouseOrKeyboard(double width, double shownWidth, double shownHeight)
    {
        var video = new RichVideo("操作過程.mp4") { Key = "7" };
        return OnView([video], window =>
        {
            var box = window.View.GetVisualDescendants().OfType<RichVideoBox>().Single();
            Assert.Equal(new Size(shownWidth, shownHeight), box.Bounds.Size);

            var center = box.TranslatePoint(new Rect(box.Bounds.Size).Center, window)!.Value;
            window.MouseDown(center, MouseButton.Left);
            window.MouseUp(center, MouseButton.Left);
            window.Before.Focus();
            window.Press(PhysicalKey.Tab);
            window.Press(PhysicalKey.Enter);
            Assert.Equal([video, video], window.InvokedVideos);

            var peer = Avalonia.Automation.Peers.ControlAutomationPeer.CreatePeerForElement(box);
            Assert.Equal(("播放影片 操作過程.mp4", Avalonia.Automation.Peers.AutomationControlType.Button), (peer.GetName(), peer.GetAutomationControlType()));
        }, width);
    }

    private static RichImage Image(string text, int width, int height)
    {
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < pixels.Length; i += 4) (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (200, 120, 10, 255);
        return new RichImage(text, width, height, pixels);
    }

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
            View.ImageInvoked += (_, e) => InvokedImages.Add(e.Image);
            View.VideoInvoked += (_, e) => InvokedVideos.Add(e.Video);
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

        public List<RichImage> InvokedImages { get; } = [];

        public List<RichVideo> InvokedVideos { get; } = [];

        public List<RichPicture> Pictures() => [.. View.GetVisualDescendants().OfType<RichPicture>()];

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
