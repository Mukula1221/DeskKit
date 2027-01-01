using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Controls;
using Path = Avalonia.Controls.Shapes.Path;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using DeskKit.UI.Look;

namespace DeskKit.UI;

// 收成只剩圖示，和拖右邊改寬度
public sealed partial class SideNav
{
    /// <summary>收成只剩圖示時的寬度。</summary>
    public const double CollapsedWidth = 64;

    /// <summary>展開時最窄。</summary>
    public const double MinPaneWidth = 180;

    /// <summary>展開時最寬。</summary>
    public const double MaxPaneWidth = 400;

    /// <summary>展開時預設的寬度，在右邊按兩下會回到這個寬度。</summary>
    public const double DefaultPaneWidth = 224;

    /// <summary><see cref="CanCollapse"/> 的屬性。</summary>
    public static readonly StyledProperty<bool> CanCollapseProperty = AvaloniaProperty.Register<SideNav, bool>(nameof(CanCollapse));

    /// <summary><see cref="IsCollapsed"/> 的屬性，預設是雙向綁定。</summary>
    public static readonly StyledProperty<bool> IsCollapsedProperty =
        AvaloniaProperty.Register<SideNav, bool>(nameof(IsCollapsed), defaultBindingMode: BindingMode.TwoWay);

    /// <summary><see cref="PaneWidth"/> 的屬性，預設是雙向綁定。</summary>
    public static readonly StyledProperty<double> PaneWidthProperty =
        AvaloniaProperty.Register<SideNav, double>(nameof(PaneWidth), DefaultPaneWidth, defaultBindingMode: BindingMode.TwoWay);

    /// <summary><see cref="WidthLimit"/> 的屬性。</summary>
    public static readonly StyledProperty<double> WidthLimitProperty = AvaloniaProperty.Register<SideNav, double>(nameof(WidthLimit), double.PositiveInfinity);

    // 左右留一樣多，收合時圖示才會在正中間
    private const double SideSpace = 4;

    // 拖到比這個窄就收起來
    private const double CollapseBelow = 130;

    private const double KeyStep = 16;

    private readonly Button _toggle = new() { Classes = { "flat", "toggle" }, Content = new Path { Classes = { "toggle" } } };
    private readonly Border _grip = new() { Classes = { "grip" }, Focusable = true, Child = new Border { Classes = { "grip" } } };
    private readonly DockPanel _pane = new();
    private readonly Panel _all = new();
    private CancellationTokenSource? _widthRun;
    private bool _isGripping;

    // 按下去的地方離右邊多遠，拖動時寬度才不會一開始就跳一下
    private double _gripOffset;

    // 拖動之後才有，只按一下不算改過寬度
    private double? _dragWidth;

    /// <summary>true 的話有收合的按鈕，右邊可以拖動改寬度，寬度由選單自己決定，外面不要再設。預設是 false，寬度跟著外面。</summary>
    public bool CanCollapse
    {
        get => GetValue(CanCollapseProperty);
        set => SetValue(CanCollapseProperty, value);
    }

    /// <summary>收成只剩圖示。使用者按了按鈕，或拖到很窄時跟著變。<see cref="CanCollapse"/> 是 true 才有用。</summary>
    public bool IsCollapsed
    {
        get => GetValue(IsCollapsedProperty);
        set => SetValue(IsCollapsedProperty, value);
    }

    /// <summary>
    /// 展開時的寬度。使用者拖完、放開才會變，拖的途中不會，所以可以直接存起來。
    /// 超出 <see cref="MinPaneWidth"/> 到 <see cref="MaxPaneWidth"/> 的話，畫面用最接近的。
    /// </summary>
    public double PaneWidth
    {
        get => GetValue(PaneWidthProperty);
        set => SetValue(PaneWidthProperty, value);
    }

    /// <summary>現在最多可以多寬，例如視窗變窄時要留位置給右邊的內容。只影響畫面，不會改 <see cref="PaneWidth"/>。預設沒有限制。</summary>
    public double WidthLimit
    {
        get => GetValue(WidthLimitProperty);
        set => SetValue(WidthLimitProperty, value);
    }

    private double ExpandedWidth => Math.Clamp(_dragWidth ?? PaneWidth, MinPaneWidth, Math.Max(MinPaneWidth, Math.Min(MaxPaneWidth, WidthLimit)));

    private void BuildPane()
    {
        DockPanel.SetDock(_toggle, Dock.Top);
        _pane.Children.Add(_list);
        _all.Children.Add(_pane);
        _toggle.Click += (_, _) => SetCurrentValue(IsCollapsedProperty, !IsCollapsed);
        AutomationProperties.SetName(_grip, "側邊選單的寬度");
        _grip.PointerPressed += OnGripPressed;
        _grip.PointerMoved += OnGripMoved;
        _grip.PointerReleased += (_, _) => EndGrip();
        _grip.PointerCaptureLost += (_, _) => EndGrip();
        _grip.DoubleTapped += (_, _) => ResizeTo(DefaultPaneWidth);
        _grip.KeyDown += OnGripKeyDown;

        LogicalChildren.Add(_all);
        VisualChildren.Add(_all);
        ShowToggle();
    }

    private void OnPanePropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        if (change.Property == CanCollapseProperty)
        {
            if (CanCollapse)
            {
                _pane.Children.Insert(0, _toggle);
                _all.Children.Add(_grip);
            }
            else
            {
                _pane.Children.Remove(_toggle);
                _all.Children.Remove(_grip);
            }

            ClipToBounds = CanCollapse;
            _pane.Margin = new Thickness(CanCollapse ? SideSpace : 0, 0);
            _pane.HorizontalAlignment = CanCollapse ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
            ShowWidth(slides: false);
        }
        else if (change.Property == IsCollapsedProperty)
        {
            ShowToggle();
            CloseFlyout();
            CancelDrag();
            _moveTime = ExpandTime;
            Update();
            ShowWidth(slides: _dragWidth is null);
        }
        else if (change.Property == PaneWidthProperty || change.Property == WidthLimitProperty)
        {
            ShowWidth(slides: false);
        }
    }

    private void ShowToggle()
    {
        var text = IsCollapsed ? "展開側邊選單" : "收合側邊選單";
        AutomationProperties.SetName(_toggle, text);
        ToolTip.SetTip(_toggle, text);
        _toggle.Classes.Set("mini", IsCollapsed);
    }

    private void ShowWidth(bool slides)
    {
        if (!CanCollapse)
        {
            (Width, _pane.Width) = (double.NaN, double.NaN);
            return;
        }

        _widthRun?.Cancel();
        _widthRun = null;
        var (from, to) = (Bounds.Width, IsCollapsed ? CollapsedWidth : ExpandedWidth);
        if (!slides || from <= 0 || Math.Abs(from - to) < 1 || !Entrance.HasMotion(this))
        {
            Settle(to);
            return;
        }

        // 途中裡面維持展開的寬度，只是被蓋住一部分，文字才不會一直重新截斷
        _pane.Width = ExpandedWidth - SideSpace * 2;
        Width = from;
        _ = SlideWidthAsync(from, to, (_widthRun = new CancellationTokenSource()).Token);
    }

    private async Task SlideWidthAsync(double from, double to, CancellationToken cancelled)
    {
        var animation = new Animation
        {
            Duration = TimeSpan.FromMilliseconds(ExpandTime), Easing = Entrance.Decelerating, FillMode = FillMode.Both,
            Children = { Frame(0, from), Frame(1, to) },
        };
        await animation.RunAsync(this, cancelled);
        if (!cancelled.IsCancellationRequested)
            Settle(to);

        static KeyFrame Frame(double cue, double width) => new() { Cue = new Cue(cue), Setters = { new Setter(WidthProperty, width) } };
    }

    private void Settle(double width)
    {
        Width = width;
        _pane.Width = width - SideSpace * 2;
    }

    private void OnGripPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        e.Pointer.Capture(_grip);
        _isGripping = true;
        _gripOffset = Bounds.Width - e.GetPosition(this).X;
        e.Handled = true;
    }

    private void OnGripMoved(object? sender, PointerEventArgs e)
    {
        if (!_isGripping)
            return;

        var width = e.GetPosition(this).X + _gripOffset;
        _dragWidth = width < CollapseBelow ? _dragWidth ?? PaneWidth : Math.Clamp(width, MinPaneWidth, MaxPaneWidth);
        SetCurrentValue(IsCollapsedProperty, width < CollapseBelow);
        ShowWidth(slides: false);
    }

    private void EndGrip()
    {
        _isGripping = false;
        if (_dragWidth is not { } width)
            return;

        // 收起來的話，下次展開還是原本的寬度
        if (!IsCollapsed)
            SetCurrentValue(PaneWidthProperty, Math.Round(Math.Min(width, ExpandedWidth)));
        _dragWidth = null;
        ShowWidth(slides: false);
    }

    private void OnGripKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None || e.Key is not (Key.Left or Key.Right) || IsCollapsed)
            return;
        ResizeTo(Math.Clamp(ExpandedWidth + (e.Key == Key.Left ? -KeyStep : KeyStep), MinPaneWidth, MaxPaneWidth));
        e.Handled = true;
    }

    private void ResizeTo(double width)
    {
        SetCurrentValue(PaneWidthProperty, width);
        SetCurrentValue(IsCollapsedProperty, false);
    }
}
