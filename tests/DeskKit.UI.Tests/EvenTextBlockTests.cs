using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using DeskKit.UI.Look;

namespace DeskKit.UI.Tests;

public sealed class EvenTextBlockTests
{
    private const double Cell = 32;

    // 筆畫對齊像素的話，有的字每一筆變細、有的變粗，墨水占的比例就和放大很多倍時不一樣。看起來像缺了像素
    [Theory]
    [InlineData(1)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    public Task BoldText_KeepsItsStrokeThickness_AtEveryScreenScaling(double scaling) => HeadlessApp.Run(() =>
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "只有 Windows 會把筆畫對齊像素");
        const string letters = "所有通知稍後提醒已加星號回收桶插件設定";

        var (expected, seen) = (InkOf(letters, 8), InkOf(letters, scaling));

        var wrong = letters.Select((letter, i) => (letter, Share: seen[i] / expected[i])).Where(l => l.Share is < 0.95 or > 1.05).ToList();
        Assert.True(wrong.Count == 0, $"縮放 {scaling:P0}：{string.Join("、", wrong.Select(l => $"「{l.letter}」的墨水是該有的 {l.Share:P0}"))}");
    });

    [Theory]
    [InlineData(14, FontWeight.Normal, 1.25)]
    [InlineData(20, FontWeight.Normal, 1.25)]
    [InlineData(14, FontWeight.SemiBold, 1)]
    public Task ThinText_IsDrawnLikeATextBlock(double size, FontWeight weight, double scaling) => HeadlessApp.Run(() =>
        Assert.Equal(Draw<TextBlock>("測試環境好了 gjpqy", size, weight, scaling), Draw<EvenTextBlock>("測試環境好了 gjpqy", size, weight, scaling)));

    // 底線和文字底色是跟著字一起畫的，把字當成圖形畫的話會不見
    [Fact]
    public Task Underline_IsDrawnLikeOnATextBlock() => HeadlessApp.Run(() =>
        Assert.Equal(Draw<TextBlock>("已加星號", 20, FontWeight.SemiBold, 1.25, TextDecorations.Underline), Draw<EvenTextBlock>("已加星號", 20, FontWeight.SemiBold, 1.25, TextDecorations.Underline)));

    // 插件和資料夾的名稱是使用者打的，可能有 emoji。當成圖形畫的話會變成黑色的外框
    [Fact]
    public Task Emoji_KeepTheirColors() => HeadlessApp.Run(() =>
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "其他系統照原本的方式畫");
        using var window = new TextWindow<EvenTextBlock>("工作🎉", 20, FontWeight.SemiBold, 1.25);
        var picture = Picture.Of(window);

        Assert.Contains(picture.Points(new Rect(window.Bounds.Size)), p => picture[p.X, p.Y] is var c && Math.Abs(c.R - c.B) > 60);
    });

    [Fact]
    public Task ChangingTheScreenScaling_DrawsTheTextAgain() => HeadlessApp.Run(() =>
    {
        using var moved = new TextWindow<EvenTextBlock>("已加星號", 20, FontWeight.SemiBold, 1);
        Picture.Of(moved);

        moved.SetRenderScaling(1.25);

        Assert.Equal(Draw<EvenTextBlock>("已加星號", 20, FontWeight.SemiBold, 1.25), Picture.Of(moved).Pixels.ToArray());
    });

    [Fact]
    public Task Styles_ApplyLikeOnATextBlock() => HeadlessApp.OnGallery(gallery =>
    {
        Assert.Equal(20, gallery.Heading.FontSize);
        Assert.Equal(FontWeight.SemiBold, gallery.Heading.FontWeight);
        Assert.IsType<EvenTextBlock>(gallery.Heading);
    });

    // 每一個字的墨水量，除以縮放的平方，不同的縮放才能比
    private static List<double> InkOf(string letters, double scaling)
    {
        using var window = new TextWindow<EvenTextBlock>(letters.Select(l => l.ToString()), 20, FontWeight.SemiBold, scaling);
        var picture = Picture.Of(window);
        return [.. letters.Select((_, i) => picture.Points(new Rect(i * Cell, 0, Cell, Cell)).Sum(p => (255 - picture[p.X, p.Y].G) / 255.0) / (scaling * scaling))];
    }

    private static byte[] Draw<T>(string text, double size, FontWeight weight, double scaling, TextDecorationCollection? decorations = null)
        where T : TextBlock, new()
    {
        using var window = new TextWindow<T>(text, size, weight, scaling, decorations);
        return Picture.Of(window).Pixels.ToArray();
    }

    /// <summary>白底黑字，每一段字放一格。</summary>
    private sealed class TextWindow<T> : Window, IDisposable
        where T : TextBlock, new()
    {
        public TextWindow(string text, double size, FontWeight weight, double scaling, TextDecorationCollection? decorations = null)
            : this([text], size, weight, scaling, decorations)
        {
        }

        public TextWindow(IEnumerable<string> texts, double size, FontWeight weight, double scaling, TextDecorationCollection? decorations = null)
        {
            var blocks = texts.Select(text => new T { Text = text, FontSize = size, FontWeight = weight, Foreground = Brushes.Black, TextDecorations = decorations }).ToList();
            foreach (var (i, block) in blocks.Index())
                Canvas.SetLeft(block, i * Cell);
            (Width, Height, Content) = (Math.Max(200, blocks.Count * Cell), Cell, new Canvas());
            ((Canvas)Content).Children.AddRange(blocks);
            _ = new LookManager(this);
            Background = Brushes.White;
            Show();
            this.SetRenderScaling(scaling);
        }

        public void Dispose() => Close();
    }
}
