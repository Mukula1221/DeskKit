using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using DeskKit.Core.Text;

namespace DeskKit.UI;

/// <summary><see cref="RichTextView.LinkInvoked"/> 的參數。</summary>
/// <param name="link">按了哪個連結。</param>
public sealed class RichLinkEventArgs(RichLink link) : EventArgs
{
    /// <summary>按了哪個連結：顯示的文字和要打開的網址。</summary>
    public RichLink Link { get; } = link;
}

/// <summary><see cref="RichTextView.ImageInvoked"/> 的參數。</summary>
/// <param name="image">按了哪張圖片。</param>
public sealed class RichImageEventArgs(RichImage image) : EventArgs
{
    /// <summary>按了哪張圖片。</summary>
    public RichImage Image { get; } = image;
}

/// <summary><see cref="RichTextView.VideoInvoked"/> 的參數。</summary>
/// <param name="video">按了哪部影片。</param>
public sealed class RichVideoEventArgs(RichVideo video) : EventArgs
{
    /// <summary>按了哪部影片。</summary>
    public RichVideo Video { get; } = video;
}

/// <summary>
/// 把一組 <see cref="RichBlock"/> 畫出來：段落、標題、清單、引言、程式碼、表格、分隔線、圖片、影片的位置。用來顯示外面來的內容，例如信件、說明文件。
/// </summary>
/// <remarks>
/// <para>
/// 沒有任何會連網、解開圖檔或執行程式的東西，圖片只畫已經解開的像素。連結按下去只觸發 <see cref="LinkInvoked"/>，自己不打開網頁。
/// 滑鼠移到連結上，tooltip 顯示真正的網址（主機用 punycode，見 <see cref="RichLinks.Display"/>）。
/// </para>
/// <para>
/// 每一段文字可以用滑鼠選取和複製，一次只能選一段。鍵盤用 Tab 依序停在每個連結上，Enter 或空白鍵打開。
/// 顏色都是 DeskKit 的 <c>DynamicResource</c>，跟著 <see cref="Look.LookManager"/> 的外觀變。
/// </para>
/// <para>
/// 圖片照比例縮到這一欄的寬度，最高 <see cref="MaxImageHeight"/>，不放大。按了觸發 <see cref="ImageInvoked"/>，要不要放大由程式決定。
/// 影片只畫一塊有播放圖示的方塊，按了觸發 <see cref="VideoInvoked"/>。
/// </para>
/// <para>清單和引言最多畫 8 層，更深的內容畫在第 8 層。表格比畫面寬時，表格自己左右捲動。只能在畫面執行緒使用。</para>
/// </remarks>
public sealed class RichTextView : Decorator
{
    /// <summary><see cref="Blocks"/> 的屬性。</summary>
    public static readonly StyledProperty<IReadOnlyList<RichBlock>?> BlocksProperty =
        AvaloniaProperty.Register<RichTextView, IReadOnlyList<RichBlock>?>(nameof(Blocks));

    /// <summary>圖片最高多少，太高的照比例縮小，才看得到後面的文字。</summary>
    public const double MaxImageHeight = 480;

    private const int MaxDepth = 8;
    private const double Indent = 20;
    private static readonly FontFamily Mono = new("Cascadia Mono, Consolas, Menlo, monospace");

    private readonly List<RichPicture> _pictures = [];

    /// <summary>要畫的內容。換成新的會整個重畫。null 或空的就什麼都不畫。</summary>
    public IReadOnlyList<RichBlock>? Blocks
    {
        get => GetValue(BlocksProperty);
        set => SetValue(BlocksProperty, value);
    }

    /// <summary>使用者按了連結：滑鼠點（沒有拖曳選文字），或鍵盤停在連結上按 Enter、空白鍵。在畫面執行緒上觸發。</summary>
    public event EventHandler<RichLinkEventArgs>? LinkInvoked;

    /// <summary>使用者按了圖片：滑鼠點，或鍵盤停在圖片上按 Enter、空白鍵。在畫面執行緒上觸發。</summary>
    public event EventHandler<RichImageEventArgs>? ImageInvoked;

    /// <summary>使用者按了影片的方塊：滑鼠點，或鍵盤停在上面按 Enter、空白鍵。在畫面執行緒上觸發。</summary>
    public event EventHandler<RichVideoEventArgs>? VideoInvoked;

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != BlocksProperty) return;

        List<RichPicture> old = [.. _pictures];
        _pictures.Clear();
        Child = Build(Blocks ?? [], depth: 0, isSubtle: false);

        // 一張全螢幕的截圖有好幾 MB，不等垃圾回收
        foreach (var picture in old) picture.Release();
    }

    private StackPanel Build(IReadOnlyList<RichBlock> blocks, int depth, bool isSubtle)
    {
        var panel = new StackPanel { Spacing = 8 };
        foreach (var block in blocks)
        {
            foreach (var control in Controls(block, depth, isSubtle))
                panel.Children.Add(control);
        }

        return panel;
    }

    private IEnumerable<Control> Controls(RichBlock block, int depth, bool isSubtle)
    {
        switch (block)
        {
            case RichParagraph paragraph:
                yield return Text(paragraph.Spans, isSubtle);
                break;
            case RichHeading heading:
                var title = Text(heading.Spans, isSubtle);
                title.FontWeight = FontWeight.SemiBold;
                yield return title;
                break;
            case RichList list when depth >= MaxDepth:
                foreach (var item in list.Items)
                {
                    foreach (var inner in item)
                    {
                        foreach (var control in Controls(inner, depth, isSubtle)) yield return control;
                    }
                }

                break;
            case RichList list:
                yield return List(list, depth, isSubtle);
                break;
            case RichQuote quote when depth >= MaxDepth:
                foreach (var inner in quote.Blocks)
                {
                    foreach (var control in Controls(inner, depth, isSubtle: true)) yield return control;
                }

                break;
            case RichQuote quote:
                var line = new Border { BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(12, 0, 0, 0), Child = Build(quote.Blocks, depth + 1, isSubtle: true) };
                line[!Border.BorderBrushProperty] = line.GetResourceObservable("DeskKitLineBrush").ToBinding();
                yield return line;
                break;
            case RichCode code:
                yield return Code(code.Text);
                break;
            case RichTable table:
                yield return Table(table, isSubtle);
                break;
            case RichImage image when RichImageBitmap.IsValid(image):
                var picture = new RichPicture(image);
                picture.Invoked += () => ImageInvoked?.Invoke(this, new RichImageEventArgs(image));
                _pictures.Add(picture);
                yield return picture;
                break;
            case RichVideo video:
                var box = new RichVideoBox(video);
                box.Invoked += () => VideoInvoked?.Invoke(this, new RichVideoEventArgs(video));
                yield return box;
                break;
            case RichRule:
                var rule = new Border { Height = 1 };
                rule[!Border.BackgroundProperty] = rule.GetResourceObservable("DeskKitLineBrush").ToBinding();
                yield return rule;
                break;
        }
    }

    private LinkText Text(IReadOnlyList<RichSpan> spans, bool isSubtle)
    {
        var text = new LinkText(spans, isSubtle);
        text.LinkInvoked += link => LinkInvoked?.Invoke(this, new RichLinkEventArgs(link));
        return text;
    }

    private Grid List(RichList list, int depth, bool isSubtle)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions($"{Indent},*"), RowSpacing = 4 };
        for (var i = 0; i < list.Items.Count; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var marker = new TextBlock { Text = list.IsOrdered ? $"{list.Start + i}." : "•" };
            if (isSubtle) marker[!TextBlock.ForegroundProperty] = marker.GetResourceObservable("DeskKitSubtleBrush").ToBinding();
            var content = Build(list.Items[i], depth + 1, isSubtle);
            Grid.SetRow(marker, i);
            Grid.SetRow(content, i);
            Grid.SetColumn(content, 1);
            grid.Children.Add(marker);
            grid.Children.Add(content);
        }

        // 編號超過兩位數時，第一欄放不下
        if (list.IsOrdered && list.Start + list.Items.Count > 99) grid.ColumnDefinitions[0].Width = GridLength.Auto;
        return grid;
    }

    private static Border Code(string text)
    {
        var code = new SelectableTextBlock { Text = text, FontFamily = Mono, TextWrapping = TextWrapping.Wrap, IsTabStop = false };
        var box = new Border { BorderThickness = new Thickness(1), Padding = new Thickness(8), Child = code };
        box[!Border.BackgroundProperty] = box.GetResourceObservable("DeskKitCardBrush").ToBinding();
        box[!Border.BorderBrushProperty] = box.GetResourceObservable("DeskKitLineBrush").ToBinding();
        box[!Border.CornerRadiusProperty] = box.GetResourceObservable("DeskKitControlCornerRadius").ToBinding();
        return box;
    }

    private ScrollViewer Table(RichTable table, bool isSubtle)
    {
        var columns = table.Rows.Count == 0 ? 0 : table.Rows.Max(r => r.Count);
        var grid = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        for (var c = 0; c < columns; c++) grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));

        for (var r = 0; r < table.Rows.Count; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (var c = 0; c < columns; c++)
            {
                var spans = c < table.Rows[r].Count ? table.Rows[r][c] : [];
                var text = Text(spans, isSubtle);
                text.MaxWidth = 320;
                if (r == 0 && table.HasHeader) text.FontWeight = FontWeight.SemiBold;

                var cell = new Border
                {
                    BorderThickness = new Thickness(c == 0 ? 1 : 0, r == 0 ? 1 : 0, 1, 1),
                    Padding = new Thickness(8, 4),
                    Child = text,
                };
                cell[!Border.BorderBrushProperty] = cell.GetResourceObservable("DeskKitLineBrush").ToBinding();
                Grid.SetRow(cell, r);
                Grid.SetColumn(cell, c);
                grid.Children.Add(cell);
            }
        }

        return new ScrollViewer
        {
            Content = grid,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
    }
}
