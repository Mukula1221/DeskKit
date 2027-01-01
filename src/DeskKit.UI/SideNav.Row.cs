using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Path = Avalonia.Controls.Shapes.Path;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using DeskKit.UI.Look;

namespace DeskKit.UI;

public sealed partial class SideNav
{
    /// <summary>
    /// 一列：chip 樣式的 RadioButton，裡面由左到右是圖示、文字和數字。群組展開的時候，圖示的位置是箭頭。
    /// 選單收成只剩圖示時，數字疊在圖示的右上角。
    /// </summary>
    private sealed partial class Row
    {
        private static readonly FuncMultiValueConverter<string?, string> SpokenName =
            new(parts => string.Join(" ", parts.Where(part => !string.IsNullOrEmpty(part))));

        private readonly SideNav _nav;
        private readonly bool _isInFlyout;
        private readonly Path _arrow = new() { Classes = { "expander" } };
        private readonly Panel _count;
        private readonly Panel _badge;
        private readonly TrimmedText _text;
        private readonly Panel _body;
        private bool _isMini;
        private bool _slidesAlone;

        /// <param name="nav">哪一個選單。</param>
        /// <param name="item">畫哪一個項目。</param>
        /// <param name="isInFlyout">在群組的小視窗裡。這時候群組是最上面的標題，沒有箭頭。</param>
        public Row(SideNav nav, SideNavItem item, bool isInFlyout = false)
        {
            (_nav, Item, _isInFlyout) = (nav, item, isInFlyout);
            Button = new RadioButton { Classes = { "chip", "nav" }, DataContext = item };
            Button.Classes.Set("group", item.IsGroup && !isInFlyout);
            Button.Classes.Set("title", item.IsGroup && isInFlyout);

            var icon = new Path { Classes = { "icon" } };
            icon.Bind(Path.DataProperty, CompiledBinding.Create((SideNavItem i) => i.Icon));
            _text = new TrimmedText(this) { Classes = { "label" }, TextTrimming = TextTrimming.CharacterEllipsis };
            _text.Bind(TextBlock.TextProperty, CompiledBinding.Create((SideNavItem i) => i.Text));
            _count = new Panel { Children = { NewCount("count", CompiledBinding.Create((SideNavItem i) => i.CountText)) } };
            _badge = new Panel { Children = { NewCount("badge", CompiledBinding.Create((SideNavItem i) => i.BadgeText)) }, IsVisible = false };

            Front = new Panel { Classes = { "front" }, Children = { icon } };
            DockPanel.SetDock(Front, Dock.Left);
            DockPanel.SetDock(_count, Dock.Right);
            var line = new DockPanel { Children = { Front, _count, _text } };
            Button.Content = new Panel { Children = { line, _badge } };
            if (item.IsGroup && !isInFlyout)
            {
                var area = new Border { Classes = { "expander" }, Child = _arrow };
                area.PointerPressed += OnArrowPressed;
                Front.Children.Add(area);
            }

            Button.Bind(AutomationProperties.NameProperty, new MultiBinding
            {
                Bindings = { CompiledBinding.Create((SideNavItem i) => i.Text), CompiledBinding.Create((SideNavItem i) => i.CountText) },
                Converter = SpokenName,
            });
            Button.Click += (_, _) => nav.OnRowClick(this);
            Button.AddHandler(PointerPressedEvent, (_, e) =>
            {
                IsPointerPressed = true;
                if (!e.GetCurrentPoint(Button).Properties.IsLeftButtonPressed)
                    return;
                if (nav.PickWith(this, e.KeyModifiers)) e.Handled = true;
                else nav.StartPress(this, e);
            }, RoutingStrategies.Tunnel);
            Button.AddHandler(KeyDownEvent, (_, _) => IsPointerPressed = false, RoutingStrategies.Tunnel);

            DockPanel.SetDock(Line, Dock.Top);
            _body = new Panel { Children = { Button } };
            Slot = new DockPanel { Children = { Line, _body } };
        }

        public SideNavItem Item { get; }

        public RadioButton Button { get; }

        /// <summary>放圖示或箭頭的地方。</summary>
        public Panel Front { get; }

        /// <summary>這一列上面的線，平常看不到。</summary>
        public Border Line { get; } = NewLine();

        /// <summary>樣式畫的主題色直條，選到這一列時才看得到。樣式還沒套用是 null。</summary>
        public Border? Indicator => Button.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Name == "Indicator");

        /// <summary>最後按這一列的是滑鼠或手指，不是鍵盤。</summary>
        public bool IsPointerPressed { get; set; }

        /// <summary>正在拖，跟著滑鼠走。</summary>
        public bool IsLifted { get; private set; }

        /// <summary>畫的地方離排版的位置多遠。</summary>
        public double Shift => Entrance.ShiftOf(Slot) + Entrance.ShiftOf(_body);

        /// <summary>放進選單的東西：這一列，和上面可能有的線。</summary>
        public Control Slot { get; }

        /// <summary>項目或選單的樣子變了，重新決定要顯示什麼。</summary>
        /// <param name="isMini">選單收成只剩圖示。</param>
        public void ShowState(bool isMini)
        {
            _isMini = isMini;
            Button.Classes.Set("mini", isMini);
            _count.IsVisible = !isMini && (!Item.IsGroup || _isInFlyout || !Item.IsExpanded);
            _badge.IsVisible = isMini;
            _arrow.Classes.Set("open", Item.IsExpanded);
            ShowTip();
        }

        /// <summary>開始拖，疊在別的列上面。</summary>
        public void Lift()
        {
            IsLifted = true;
            Entrance.Reset(Slot);
            Entrance.Reset(_body);
            Slot.ZIndex = 1;
            Button.Classes.Add("dragging");
        }

        /// <summary>拖到離排版的位置 <paramref name="shift"/> 的地方。只有這一列動，上面的線留在空位那裡。</summary>
        public void MoveTo(double shift) => Entrance.Put(_body, (1, 0, shift));

        /// <summary>放開了。</summary>
        /// <param name="slides">接著會 <see cref="Slide"/> 到空位。</param>
        public void PutDown(bool slides)
        {
            (IsLifted, _slidesAlone) = (false, slides);
            Entrance.Reset(_body);
            Button.Classes.Remove("dragging");
            if (!slides)
                Slot.ZIndex = 0;
        }

        /// <summary>從離排版的位置 <paramref name="distance"/> 的地方滑回來。</summary>
        public void Slide(double distance, int time)
        {
            Entrance.Reset(Slot);
            Entrance.Reset(_body);
            _ = SlideAsync(_slidesAlone ? _body : Slot, distance, time);
            _slidesAlone = false;
        }

        private async Task SlideAsync(Control moving, double distance, int time)
        {
            if (Math.Abs(distance) > 0.5)
                await Entrance.Settle(moving, time, distance);
            if (!IsLifted)
                Slot.ZIndex = 0;
        }

        // 名稱看得到全部時不用提示
        private void ShowTip()
        {
            ToolTip.SetPlacement(Button, _isMini ? PlacementMode.Right : PlacementMode.Pointer);
            ToolTip.SetTip(Button, _isMini ? SpokenText() : _text.IsTrimmed ? Item.Text : null);
        }

        private string SpokenText() => Item.CountText is { } count ? $"{Item.Text} {count}" : Item.Text;

        private Border NewCount(string kind, BindingBase number)
        {
            var text = new EvenTextBlock { Classes = { "caption" } };
            text.Bind(TextBlock.TextProperty, number);
            text.PropertyChanged += (_, e) =>
            {
                if (_isMini && e.Property == TextBlock.TextProperty)
                    ShowTip();
            };
            var label = new Border { Classes = { kind }, Child = text };
            label.Classes.Set("highlighted", Item.HighlightsCount);
            label.Bind(IsVisibleProperty, CompiledBinding.Create((SideNavItem i) => i.CountText, converter: ObjectConverters.IsNotNull));
            return label;
        }

        // 處理掉按下去的事件，這一列才不會被選起來
        private void OnArrowPressed(object? sender, PointerPressedEventArgs e)
        {
            if (_isMini || !e.GetCurrentPoint(Button).Properties.IsLeftButtonPressed)
                return;
            Item.IsExpanded = !Item.IsExpanded;
            e.Handled = true;
        }

        // Avalonia 12.2.1 的 TextBlock 沒有屬性說文字有沒有被截掉，只能排好之後看每一行有沒有收起來的部分
        private sealed class TrimmedText(Row owner) : TextBlock
        {
            public bool IsTrimmed { get; private set; }

            protected override Type StyleKeyOverride => typeof(TextBlock);

            protected override Size ArrangeOverride(Size finalSize)
            {
                var size = base.ArrangeOverride(finalSize);
                IsTrimmed = TextLayout.TextLines.Any(line => line.HasCollapsed);
                owner.ShowTip();
                return size;
            }
        }
    }

    private void OnRowClick(Row row)
    {
        if (row.Item.IsGroup && IsCollapsed && _rows.ContainsValue(row))
        {
            // 收成只剩圖示時，底下的連線只有在小視窗裡選得到
            Mark();
            if (IsFlyoutOf(row.Item))
                CloseFlyout();
            else
                OpenFlyout(row, takesFocus: !row.IsPointerPressed);
            row.IsPointerPressed = false;
            return;
        }

        ClearPicked();

        // 在小視窗裡選好就關掉
        if (!_rows.ContainsValue(row))
            CloseFlyout();
        Invoke(row.Item);
    }
}
