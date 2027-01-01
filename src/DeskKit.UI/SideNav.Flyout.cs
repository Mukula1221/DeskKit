using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using DeskKit.UI.Look;

namespace DeskKit.UI;

// 收成只剩圖示時，點群組打開的小視窗
public sealed partial class SideNav
{
    private const int FlyoutOpenTime = 167;
    private const int FlyoutCloseTime = 83;
    private const double FlyoutGap = SideSpace + 4;
    private const double ShadowSpace = 16;

    private Flyout? _flyout;

    private bool IsFlyoutOf(SideNavItem group) => _flyout?.Group == group;

    private void OpenFlyout(Row row, bool takesFocus)
    {
        if (TopLevel.GetTopLevel(this) is not { } window)
            return;

        CloseFlyout();
        _flyout = new Flyout(this, row, window);
        row.Button.Classes.Add("open");
        MarkFlyout();
        _flyout.Open();
        if (takesFocus)
            _flyout.FocusFirst();
    }

    /// <param name="returnsFocus">焦點回到群組的圖示，用鍵盤關的時候要。</param>
    private void CloseFlyout(bool returnsFocus = false)
    {
        if (_flyout is not { } flyout)
            return;

        _flyout = null;
        flyout.Owner.Button.Classes.Remove("open");

        // 有焦點的列跟著不見的話，鍵盤就不知道在哪裡了。要在關掉之前，不然關掉時會先被放到別的地方
        if (returnsFocus || flyout.HasFocus)
            flyout.Owner.Button.Focus(returnsFocus ? NavigationMethod.Tab : NavigationMethod.Unspecified);
        flyout.Close();
    }

    private void UpdateFlyout()
    {
        if (_flyout is not { } flyout)
            return;
        if (!IsCollapsed || !_rows.ContainsValue(flyout.Owner) || flyout.Group.Children.Count == 0)
            CloseFlyout();
        else
            flyout.ShowRows();
    }

    private void MarkFlyout() => _flyout?.Mark(SelectedItem);

    /// <summary>
    /// 第一列是群組，底下是群組裡的每一列。畫在視窗裡面，不另外開視窗，所以不會超出螢幕，動畫也和視窗裡的一樣。
    /// </summary>
    private sealed class Flyout
    {
        private readonly SideNav _nav;
        private readonly TopLevel _window;
        private readonly Popup _popup;
        private readonly Border _card;
        private readonly Row _title;
        private readonly StackPanel _panel = NewPanel();
        private readonly Dictionary<SideNavItem, Row> _rows = [];

        public Flyout(SideNav nav, Row owner, TopLevel window)
        {
            (_nav, Owner, _window) = (nav, owner, window);
            _title = NewRow(Group);
            var line = NewLine();
            line.IsVisible = true;
            var list = new DockPanel
            {
                Children =
                {
                    Docked(_title.Slot, Dock.Top), Docked(line, Dock.Top),
                    new ScrollViewer { Content = _panel, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
                },
            };
            KeyboardNavigation.SetTabNavigation(list, KeyboardNavigationMode.Cycle);
            _card = new Border { Classes = { "floating", "flyout" }, Child = list, MaxHeight = Math.Max(120, window.ClientSize.Height - ShadowSpace * 2) };
            AutomationProperties.SetName(_card, Group.Text);
            _card.AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
            _popup = new Popup
            {
                // 四周留位置給陰影，不然會被切成直角
                Child = new Border { Padding = new Thickness(ShadowSpace), Child = _card },
                PlacementTarget = owner.Button, Placement = PlacementMode.RightEdgeAlignedTop, HorizontalOffset = FlyoutGap - ShadowSpace, VerticalOffset = -ShadowSpace,
                ShouldUseOverlayLayer = true, IsLightDismissEnabled = false, TakesFocusFromNativeControl = false,
            };
            ShowRows();
        }

        public Row Owner { get; }

        public Row Title => _title;

        public SideNavItem Group => Owner.Item;

        public bool HasFocus => _card.IsKeyboardFocusWithin;

        private IEnumerable<Row> Rows => _panel.Children.Select(slot => _rows.Values.First(row => row.Slot == slot)).Prepend(_title);

        public void Open()
        {
            _nav.LogicalChildren.Add(_popup);
            _nav.VisualChildren.Add(_popup);
            _popup.IsOpen = true;
            _window.AddHandler(PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
            _window.PropertyChanged += OnWindowChanged;
            if (_window is Window window)
                window.Deactivated += OnDeactivated;
            if (Entrance.HasMotion(_nav))
                _ = Entrance.Run(_card, FlyoutOpenTime, Entrance.Decelerating, (0, -12, 0), (1, 0, 0));
        }

        public void Close()
        {
            _window.RemoveHandler(PointerPressedEvent, OnPressed);
            _window.PropertyChanged -= OnWindowChanged;
            if (_window is Window window)
                window.Deactivated -= OnDeactivated;

            // 正在關掉的不能再按
            _card.IsHitTestVisible = false;
            if (!Entrance.HasMotion(_nav))
            {
                Remove();
                return;
            }

            _ = FadeAsync();
        }

        public void ShowRows()
        {
            var wanted = Group.Children.Distinct().ToList();
            foreach (var gone in _rows.Keys.Except(wanted).ToList())
            {
                _panel.Children.Remove(_rows[gone].Slot);
                _rows.Remove(gone);
            }

            foreach (var item in wanted)
            {
                if (!_rows.ContainsKey(item))
                    _rows[item] = NewRow(item);
            }

            Arrange(_panel, [.. wanted.Select(item => _rows[item])]);
            _title.ShowState(isMini: false);
            Mark(_nav.SelectedItem);
        }

        public void Mark(SideNavItem? selected)
        {
            _title.Button.IsChecked = Group == selected;
            foreach (var (item, row) in _rows)
                row.Button.IsChecked = item == selected;
        }

        public void FocusFirst()
        {
            _window.UpdateLayout();
            (Rows.ElementAtOrDefault(1) ?? _title).Button.Focus(NavigationMethod.Directional);
        }

        private Row NewRow(SideNavItem item)
        {
            var row = new Row(_nav, item, isInFlyout: true);
            row.ShowState(isMini: false);
            return row;
        }

        private async Task FadeAsync()
        {
            await Entrance.Run(_card, FlyoutCloseTime, new Avalonia.Animation.Easings.LinearEasing(), (1, 0, 0), (0, 0, 0), staysAtTheEnd: true);
            Remove();
        }

        private void Remove()
        {
            _popup.IsOpen = false;
            _nav.VisualChildren.Remove(_popup);
            _nav.LogicalChildren.Remove(_popup);
        }

        // 右鍵選單也是疊在視窗上的一層，按那裡不算按外面
        private void OnPressed(object? sender, PointerPressedEventArgs e)
        {
            if (e.Source is not Visual pressed || pressed == _card || _card.IsVisualAncestorOf(pressed) || Owner.Button == pressed || Owner.Button.IsVisualAncestorOf(pressed))
                return;
            if (pressed.FindAncestorOfType<OverlayPopupHost>() is not null)
                return;
            _nav.CloseFlyout();
        }

        private void OnDeactivated(object? sender, EventArgs e) => _nav.CloseFlyout();

        private void OnWindowChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == TopLevel.ClientSizeProperty)
                _nav.CloseFlyout();
        }

        private void OnKeyDown(object? sender, KeyEventArgs e)
        {
            var rows = Rows.ToList();
            var at = rows.FindIndex(row => row.Button == e.Source);
            if (e.KeyModifiers != KeyModifiers.None || at < 0)
                return;

            switch (e.Key)
            {
                case Key.Escape or Key.Left:
                    _nav.CloseFlyout(returnsFocus: true);
                    break;
                case Key.Up when at > 0:
                    rows[at - 1].Button.Focus(NavigationMethod.Directional);
                    break;
                case Key.Down when at < rows.Count - 1:
                    rows[at + 1].Button.Focus(NavigationMethod.Directional);
                    break;
                case Key.Home:
                    rows[0].Button.Focus(NavigationMethod.Directional);
                    break;
                case Key.End:
                    rows[^1].Button.Focus(NavigationMethod.Directional);
                    break;
                case Key.Up or Key.Down:
                    break;
                default:
                    return;
            }

            e.Handled = true;
        }
    }
}
