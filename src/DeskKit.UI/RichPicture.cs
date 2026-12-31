using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.TextFormatting;
using DeskKit.Core.Text;

namespace DeskKit.UI;

/// <summary>內文裡可以按的一塊：滑鼠點，或用 Tab 停在上面按 Enter、空白鍵，觸發 <see cref="Invoked"/>。</summary>
internal abstract class RichPressable : Control
{
    protected const double Corner = 4;

    private bool _showsFocus;
    private bool _isPressed;

    protected RichPressable()
    {
        Focusable = true;
        FocusAdorner = null;
        HorizontalAlignment = HorizontalAlignment.Left;
        Cursor = new Cursor(StandardCursorType.Hand);
        this[!LineProperty] = this.GetResourceObservable("DeskKitLineBrush").ToBinding();
        this[!AccentProperty] = this.GetResourceObservable("DeskKitAccentBrush").ToBinding();
    }

    static RichPressable() => AffectsRender<RichPressable>(LineProperty, AccentProperty);

    private static readonly StyledProperty<IBrush?> LineProperty = AvaloniaProperty.Register<RichPressable, IBrush?>("Line");
    private static readonly StyledProperty<IBrush?> AccentProperty = AvaloniaProperty.Register<RichPressable, IBrush?>("Accent");

    /// <summary>滑鼠按了，或鍵盤停在上面按 Enter、空白鍵。</summary>
    public event Action? Invoked;

    /// <summary>給報讀程式念的名稱。</summary>
    public abstract string SpokenName { get; }

    /// <summary>是影片的方塊還是圖片，給報讀程式。</summary>
    public abstract AutomationControlType SpokenType { get; }

    public void Invoke() => Invoked?.Invoke();

    /// <summary>畫框線，鍵盤停在上面時畫焦點。</summary>
    protected void DrawFrame(DrawingContext context)
    {
        var area = new Rect(Bounds.Size);
        if (_showsFocus) context.DrawRectangle(null, new Pen(GetValue(AccentProperty), 2), new RoundedRect(area.Deflate(1), Corner));
        else context.DrawRectangle(null, new Pen(GetValue(LineProperty)), new RoundedRect(area.Deflate(0.5), Corner));
    }

    protected override Size ArrangeOverride(Size finalSize) => MeasureOverride(finalSize);

    protected override AutomationPeer OnCreateAutomationPeer() => new RichPressableAutomationPeer(this);

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        _showsFocus = e.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional;
        InvalidateVisual();
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        _showsFocus = false;
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.Key is not (Key.Enter or Key.Space) || e.KeyModifiers != KeyModifiers.None) return;
        Invoke();
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _isPressed = true;
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_isPressed) return;
        _isPressed = false;
        e.Handled = true;
        if (new Rect(Bounds.Size).Contains(e.GetPosition(this))) Invoke();
    }
}

/// <summary><see cref="RichTextView"/> 裡的一張圖片。照比例縮到放得下，不放大。</summary>
internal sealed class RichPicture : RichPressable
{
    public RichPicture(RichImage image)
    {
        Image = image;
        Source = RichImageBitmap.Create(image);
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);
    }

    public RichImage Image { get; }

    /// <summary>要畫的點陣圖，<see cref="Release"/> 之後是 null。</summary>
    public Bitmap? Source { get; private set; }

    public override string SpokenName => Image.Text.Length > 0 ? Image.Text : "圖片";

    public override AutomationControlType SpokenType => AutomationControlType.Image;

    /// <summary>放掉點陣圖的記憶體，之後不會再畫出來。</summary>
    public void Release()
    {
        Source?.Dispose();
        Source = null;
    }

    public override void Render(DrawingContext context)
    {
        if (Source is not { } source) return;

        var area = new Rect(Bounds.Size);
        using (context.PushClip(new RoundedRect(area, Corner))) context.DrawImage(source, area);

        // 白底的截圖放在白底的畫面上，沒有框線看不出範圍
        DrawFrame(context);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var scale = Math.Min(1, Math.Min(availableSize.Width / Image.Width, Math.Min(availableSize.Height, RichTextView.MaxImageHeight) / Image.Height));
        return new Size(Image.Width * scale, Image.Height * scale);
    }
}

/// <summary><see cref="RichTextView"/> 裡一部影片的位置：16:9 的方塊，中間是播放圖示，下面是名稱。</summary>
internal sealed class RichVideoBox : RichPressable
{
    private const double Widest = 480;
    private const double Radius = 26;

    private static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<RichVideoBox, IBrush?>("Fill");
    private static readonly StyledProperty<IBrush?> InkProperty = AvaloniaProperty.Register<RichVideoBox, IBrush?>("Ink");

    static RichVideoBox() => AffectsRender<RichVideoBox>(FillProperty, InkProperty);

    public RichVideoBox(RichVideo video)
    {
        Video = video;
        this[!FillProperty] = this.GetResourceObservable("DeskKitCardBrush").ToBinding();
        this[!InkProperty] = this.GetResourceObservable("DeskKitTextBrush").ToBinding();
    }

    public RichVideo Video { get; }

    public override string SpokenName => Video.Text.Length > 0 ? $"播放影片 {Video.Text}" : "播放影片";

    public override AutomationControlType SpokenType => AutomationControlType.Button;

    public override void Render(DrawingContext context)
    {
        var area = new Rect(Bounds.Size);
        var ink = GetValue(InkProperty);
        context.DrawRectangle(GetValue(FillProperty), null, new RoundedRect(area, Corner));
        DrawFrame(context);

        var center = area.Center;
        context.DrawEllipse(null, new Pen(ink, 2), center, Radius, Radius);
        var triangle = new StreamGeometry();
        using (var draw = triangle.Open())
        {
            // 三角形的重心在圓心，看起來才在正中間
            draw.BeginFigure(center + new Point(-7, -12), isFilled: true);
            draw.LineTo(center + new Point(14, 0));
            draw.LineTo(center + new Point(-7, 12));
            draw.EndFigure(isClosed: true);
        }

        context.DrawGeometry(ink, null, triangle);
        if (Video.Text.Length == 0) return;

        var typeface = new Typeface(TextElement.GetFontFamily(this));
        using var name = new TextLayout(
            Video.Text, typeface, TextElement.GetFontSize(this), ink, TextAlignment.Center, textTrimming: TextTrimming.CharacterEllipsis,
            maxWidth: Math.Max(0, area.Width - 32), maxLines: 1);
        name.Draw(context, new Point(16, area.Bottom - name.Height - 14));
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = Math.Min(Widest, availableSize.Width);
        return new Size(width, width * 9 / 16);
    }
}

internal sealed class RichPressableAutomationPeer(RichPressable owner) : ControlAutomationPeer(owner), IInvokeProvider
{
    public void Invoke() => owner.Invoke();

    protected override string GetNameCore() => owner.SpokenName;

    protected override AutomationControlType GetAutomationControlTypeCore() => owner.SpokenType;

    protected override bool IsContentElementCore() => true;

    protected override bool IsControlElementCore() => true;
}
