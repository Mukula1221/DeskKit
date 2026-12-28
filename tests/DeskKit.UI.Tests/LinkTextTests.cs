using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.VisualTree;
using DeskKit.Core.Text;
using DeskKit.UI.Look;

namespace DeskKit.UI.Tests;

/// <summary>內文裡的粗體。看真正畫出來的墨水量，不看屬性：屬性寫的是粗體，畫出來的字型還是可能不是。</summary>
public sealed class LinkTextTests
{
    // 主要字型沒有中文字。Avalonia 會沿用前一段找到的中文字型，連粗細一起沿用：中間的粗體沒有變粗，開頭的粗體讓後面整句都變粗
    [Theory]
    [InlineData("中間", "這一句只有中間的|*重點四字|要用粗體畫")]
    [InlineData("開頭", "*重點四字|後面這一段都是一般的字")]
    [InlineData("結尾", "前面這一段都是一般的字|*重點四字")]
    [InlineData("夾英文", "請看|*Release 版本說明|再按|*OK 確定|就完成了")]
    [InlineData("連結", "*重點四字|[說明文件|後面是一般的字")]
    public Task EverySpan_HasItsOwnWeight(string where, string text) => HeadlessApp.Run(() =>
    {
        var spans = Spans(text);
        using var window = new BlocksWindow([new RichParagraph(spans)], 1.25);
        var picture = Picture.Of(window, $"bold-{where}.png");

        var at = 0;
        foreach (var span in spans)
        {
            var words = span is RichLink link ? link.Text : ((RichTextSpan)span).Text;
            var seen = InkOf(picture, window, window.Texts[0], at, words.Length);
            // 連結有底線，墨水比較多。和一樣有底線的比，再加上粗體多出來的
            var expected = AloneInk(span);
            var bolder = AloneInk(new RichTextSpan(words, RichStyle.Bold)) - AloneInk(new RichTextSpan(words));
            var other = expected + (IsBold(span) ? -bolder : bolder);
            Assert.True(Math.Abs(seen - expected) < Math.Abs(seen - other), $"{where}：「{words}」的墨水是 {seen:0}，{(IsBold(span) ? "粗體" : "一般")}應該是 {expected:0}，另一種是 {other:0}");
            at += words.Length;
        }
    });

    // 為了指定字型，中文會拆成自己的一段。選取、複製和連結的位置都不能變
    [Fact]
    public Task SplitSpans_KeepTheText_AndTheLinks() => HeadlessApp.Run(() =>
    {
        const string text = "先看|*重點 A👩‍👩‍👧🎉四字|再點|[說明文件 v2|，結束。";
        using var window = new BlocksWindow([new RichParagraph(Spans(text))], 1);
        var line = window.Texts[0];

        line.SelectAll();

        var whole = text.Replace("|", "").Replace("*", "").Replace("[", "");
        Assert.Equal(whole, line.SelectedText);
        var link = Assert.Single(line.Links);
        Assert.Equal("說明文件 v2", link.Text);
        var start = whole.IndexOf("說明文件", StringComparison.Ordinal);
        Assert.Equal(line.TextLayout.HitTestTextRange(start, link.Text.Length).First(), line.AreaOf(link)[0]);
    });

    // 粗體裡的 emoji 不能跟著拆開或變成單色
    [Fact]
    public Task EmojiInBold_KeepsItsColors() => HeadlessApp.Run(() =>
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "其他系統照原本的方式畫");
        using var window = new BlocksWindow([new RichParagraph(Spans("一般|*完成🎉了"))], 1.25);
        var picture = Picture.Of(window);

        Assert.Contains(picture.Points(new Rect(window.Bounds.Size)), p => picture[p.X, p.Y] is var c && Math.Abs(c.R - c.B) > 60);
    });

    // 和畫面上的大標題一樣：Windows 會把粗體的每一筆湊成整數像素，有的字變細，看起來像缺了像素
    [Theory]
    [InlineData(1.25)]
    [InlineData(1.5)]
    public Task BoldText_KeepsItsStrokeThickness(double scaling) => HeadlessApp.Run(() =>
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "只有 Windows 會把筆畫對齊像素");
        const string letters = "所有通知稍後提醒已加星號整行都是粗體的字";

        var (expected, seen) = (InkOfHeadings(letters, 8), InkOfHeadings(letters, scaling));

        var wrong = letters.Select((letter, i) => (letter, Share: seen[i] / expected[i])).Where(l => l.Share is < 0.94 or > 1.06).ToList();
        Assert.True(wrong.Count == 0, $"縮放 {scaling:P0}：{string.Join("、", wrong.Select(l => $"「{l.letter}」的墨水是該有的 {l.Share:P0}"))}");
    });

    // * 開頭是粗體，[ 開頭是連結
    private static List<RichSpan> Spans(string text) =>
    [
        .. text.Split('|').Select(part => part[0] switch
        {
            '*' => new RichTextSpan(part[1..], RichStyle.Bold),
            '[' => new RichLink(part[1..], new Uri("https://example.com/docs")),
            _ => (RichSpan)new RichTextSpan(part, RichStyle.None),
        }),
    ];

    private static bool IsBold(RichSpan span) => span is RichTextSpan { Style: RichStyle.Bold };

    // 同樣的字自己一段，整段只有一種粗細，字型一定對
    private static double AloneInk(RichSpan span)
    {
        using var window = new BlocksWindow([new RichParagraph([span])], 1.25);
        return InkOf(Picture.Of(window), window, window.Texts[0], 0, span is RichLink link ? link.Text.Length : ((RichTextSpan)span).Text.Length);
    }

    private static List<double> InkOfHeadings(string letters, double scaling)
    {
        using var window = new BlocksWindow([.. letters.Select(l => new RichHeading([new RichTextSpan(l.ToString())]))], scaling);
        var picture = Picture.Of(window);
        return [.. window.Texts.Select(t => InkOf(picture, window, t, 0, 1) / (scaling * scaling))];
    }

    // 連結是主題色，不是黑色，所以照這一段最深的顏色算比例
    private static double InkOf(Picture picture, Window window, LinkText text, int start, int length)
    {
        var points = text.TextLayout.HitTestTextRange(start, length)
            .SelectMany(area => picture.Points(area.Translate((Vector)text.TranslatePoint(default, window)!.Value)))
            .Select(p => 255.0 - picture[p.X, p.Y].G).ToList();
        return points.Sum() / points.Max();
    }

    /// <summary>白底，內文上面和左邊留一點空間。</summary>
    private sealed class BlocksWindow : Window, IDisposable
    {
        public BlocksWindow(IReadOnlyList<RichBlock> blocks, double scaling)
        {
            (Width, Height) = (640, Math.Max(80, blocks.Count * 34));
            var view = new RichTextView { Blocks = blocks, Margin = new Thickness(8) };
            Content = view;
            _ = new LookManager(this);
            Background = Brushes.White;
            Show();
            this.SetRenderScaling(scaling);
            UpdateLayout();
            Texts = [.. view.GetVisualDescendants().OfType<LinkText>()];
        }

        public IReadOnlyList<LinkText> Texts { get; }

        public void Dispose() => Close();
    }
}
