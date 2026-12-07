using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using DeskKit.Core.Text;

namespace DeskKit.UI;

/// <summary>
/// 可以選取文字的一段，裡面的連結用 <see cref="Run"/> 畫，按下去觸發 <see cref="LinkInvoked"/>。
/// </summary>
/// <remarks>
/// 連結不用 <c>InlineUIContainer</c> 放按鈕：Avalonia 12.2.1 的 <see cref="SelectableTextBlock"/> 裡有 <c>InlineUIContainer</c> 時，
/// 整段文字用滑鼠拖曳選不起來，複製出來的連結也變成 U+FFFC。所以點到哪個連結、鍵盤停在哪個連結都自己處理：
/// Tab 在段落裡一個一個連結走，走完才離開這一段，焦點外框只框住目前那個連結。
/// </remarks>
internal sealed class LinkText : SelectableTextBlock
{
    private static readonly FontFamily Mono = new("Cascadia Mono, Consolas, Menlo, monospace");

    private readonly List<(int Start, int Length, RichLink Link)> _links = [];

    // 鍵盤停在第幾個連結，-1 是沒有。只有用鍵盤進來的才畫外框，用滑鼠點的只是在選文字
    private int _current = -1;
    private bool _showsFocus;
    private int _pressedOn = -1;
    private int _hovered = -1;

    public LinkText(IReadOnlyList<RichSpan> spans, bool isSubtle)
    {
        TextWrapping = TextWrapping.Wrap;
        FocusAdorner = null;
        if (isSubtle) this[!ForegroundProperty] = this.GetResourceObservable("DeskKitSubtleBrush").ToBinding();

        var at = 0;
        foreach (var span in spans)
        {
            var run = span switch
            {
                RichTextSpan text => Styled(new Run(text.Text), text.Style),
                RichLink link => LinkRun(link),
                _ => new Run("\n"),
            };
            if (span is RichLink found) _links.Add((at, run.Text!.Length, found));
            at += run.Text!.Length;
            Inlines!.Add(run);
        }

        IsTabStop = _links.Count > 0;
    }

    /// <summary>按了連結。滑鼠點（沒有拖曳選文字）或鍵盤停在連結上按 Enter、空白鍵。</summary>
    public event Action<RichLink>? LinkInvoked;

    /// <summary>這一段的連結，照出現的順序。</summary>
    public IReadOnlyList<RichLink> Links => [.. _links.Select(l => l.Link)];

    /// <summary>鍵盤停在哪個連結，沒有是 null。</summary>
    public RichLink? CurrentLink => _showsFocus && _current >= 0 ? _links[_current].Link : null;

    /// <summary>這個連結畫在哪裡，相對於這一段的左上角。換行的連結有好幾塊。</summary>
    public IReadOnlyList<Rect> AreaOf(RichLink link)
    {
        var (start, length, _) = _links.First(l => ReferenceEquals(l.Link, link));
        var offset = new Point(Padding.Left, Padding.Top);
        return [.. TextLayout.HitTestTextRange(start, length).Select(r => r.Translate(offset))];
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new LinkTextAutomationPeer(this);

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        if (e.NavigationMethod == NavigationMethod.Tab && _links.Count > 0)
            Show(e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? _links.Count - 1 : 0);
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        Show(-1);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (_links.Count > 0 && e.Key == Key.Tab && e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift)
        {
            var backward = e.KeyModifiers == KeyModifiers.Shift;
            var next = !_showsFocus ? (backward ? _links.Count - 1 : 0) : _current + (backward ? -1 : 1);
            if (next >= 0 && next < _links.Count)
            {
                Show(next);
                e.Handled = true;
                return;
            }
        }

        if (CurrentLink is { } link && e.Key is Key.Enter or Key.Space && e.KeyModifiers == KeyModifiers.None)
        {
            LinkInvoked?.Invoke(link);
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        _pressedOn = e.GetCurrentPoint(this).Properties.IsLeftButtonPressed ? LinkAt(e.GetPosition(this)) : -1;
        base.OnPointerPressed(e);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        var pressed = _pressedOn;
        _pressedOn = -1;

        // 拖曳選了文字就不是點連結
        if (pressed >= 0 && SelectionStart == SelectionEnd && LinkAt(e.GetPosition(this)) == pressed)
            LinkInvoked?.Invoke(_links[pressed].Link);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var hovered = LinkAt(e.GetPosition(this));
        if (hovered == _hovered) return;

        _hovered = hovered;
        Cursor = hovered >= 0 ? new Cursor(StandardCursorType.Hand) : null;
        ToolTip.SetTip(this, hovered >= 0 ? RichLinks.Display(_links[hovered].Link.Target) : null);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hovered = -1;
        Cursor = null;
        ToolTip.SetTip(this, null);
    }

    protected override void RenderTextLayout(DrawingContext context, Point origin)
    {
        base.RenderTextLayout(context, origin);
        if (CurrentLink is null || !this.TryFindResource("DeskKitAccentBrush", ActualThemeVariant, out var found) || found is not IBrush brush)
            return;

        var pen = new Pen(brush, 2);
        var (start, length, _) = _links[_current];
        foreach (var area in TextLayout.HitTestTextRange(start, length))
            context.DrawRectangle(null, pen, new RoundedRect(area.Translate(origin).Inflate(2), 2));
    }

    private void Show(int index)
    {
        _current = index;
        _showsFocus = index >= 0;

        // 報讀程式念出鍵盤停在哪個連結
        if (CurrentLink is { } link)
            AutomationProperties.SetName(this, $"{link.Text}，連結");
        else
            ClearValue(AutomationProperties.NameProperty);
        InvalidateVisual();
    }

    private int LinkAt(Point point)
    {
        if (_links.Count == 0) return -1;

        var hit = TextLayout.HitTestPoint(new Point(point.X - Padding.Left, point.Y - Padding.Top));
        if (!hit.IsInside) return -1;
        return _links.FindIndex(l => hit.TextPosition >= l.Start && hit.TextPosition < l.Start + l.Length);
    }

    private Run LinkRun(RichLink link)
    {
        var run = new Run(link.Text) { TextDecorations = Avalonia.Media.TextDecorations.Underline };
        run[!TextElement.ForegroundProperty] = this.GetResourceObservable("DeskKitAccentBrush").ToBinding();
        return run;
    }

    private Run Styled(Run run, RichStyle style)
    {
        if (style.HasFlag(RichStyle.Bold)) run.FontWeight = FontWeight.SemiBold;
        if (style.HasFlag(RichStyle.Italic)) run.FontStyle = FontStyle.Italic;
        if (style.HasFlag(RichStyle.Strikethrough)) run.TextDecorations = Avalonia.Media.TextDecorations.Strikethrough;
        if (style.HasFlag(RichStyle.Code))
        {
            run.FontFamily = Mono;
            run[!TextElement.BackgroundProperty] = this.GetResourceObservable("DeskKitSubtleHoverBrush").ToBinding();
        }

        return run;
    }
}

// TextBlock 的 peer 只念 Text，不看 AutomationProperties.Name，鍵盤停在連結上時要改念連結
internal sealed class LinkTextAutomationPeer(LinkText owner) : TextBlockAutomationPeer(owner)
{
    protected override string? GetNameCore() => AutomationProperties.GetName(Owner) is { Length: > 0 } name ? name : base.GetNameCore();
}
