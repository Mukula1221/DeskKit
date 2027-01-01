using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using DeskKit.UI.Look;

namespace DeskKit.UI;

/// <summary>
/// 視窗左邊切換頁面的選單，每一列是 <see cref="Items"/> 裡的一個 <see cref="SideNavItem"/>，顏色和 <c>RadioButton.chip</c> 一樣。
/// 分成上、中、下三塊，放不下時只有中間會捲動。中間可以有群組，群組可以收合。
/// 設了 <see cref="CanCollapse"/>，整個選單可以收成只剩圖示，也可以拖右邊改寬度。
/// 整個選單只是一個 Tab 停留點，停在選到的那一列。上下鍵在看得到的列之間移動並選取，Home 和 End 到第一列和最後一列，
/// 左鍵收合群組，或從群組底下回到群組，右鍵展開群組。按 Ctrl 或 Shift 可以選起來好幾列，看 <see cref="PickedItems"/>。只能在畫面執行緒使用。
/// </summary>
/// <remarks>不會自己改 <see cref="Items"/>。使用者拖動、改名時觸發事件，由程式決定怎麼改。</remarks>
public sealed partial class SideNav : Control
{
    /// <summary><see cref="Items"/> 的屬性。</summary>
    public static readonly StyledProperty<IList<SideNavItem>?> ItemsProperty =
        AvaloniaProperty.Register<SideNav, IList<SideNavItem>?>(nameof(Items));

    /// <summary><see cref="SelectedItem"/> 的屬性，預設是雙向綁定。</summary>
    public static readonly StyledProperty<SideNavItem?> SelectedItemProperty =
        AvaloniaProperty.Register<SideNav, SideNavItem?>(nameof(SelectedItem), defaultBindingMode: BindingMode.TwoWay);

    private const int ExpandTime = 250;
    private const int MoveTime = 167;

    private readonly Dictionary<SideNavArea, StackPanel> _areas = new()
    {
        [SideNavArea.Top] = NewPanel(), [SideNavArea.Middle] = NewPanel(), [SideNavArea.Bottom] = NewPanel(),
    };

    private readonly Border _topLine = NewLine();
    private readonly Border _bottomLine = NewLine();
    private readonly ScrollViewer _scroll;
    private readonly Grid _list;
    private readonly Dictionary<SideNavItem, Row> _rows = [];
    private readonly List<SideNavItem> _watched = [];
    private INotifyCollectionChanged? _watchedItems;
    private List<SideNavItem> _shown = [];
    private Dictionary<SideNavItem, SideNavItem?> _groups = [];
    private Dictionary<Row, Place>? _before;
    private int _moveTime = MoveTime;
    private Row? _marked;
    private TopLevel? _window;
    private bool _isAttached;

    /// <summary>建立空的選單。</summary>
    public SideNav()
    {
        _scroll = new ScrollViewer { Content = _areas[SideNavArea.Middle], HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

        // 照由上到下的順序放，螢幕報讀程式才會照這個順序念
        _list = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto") };
        foreach (var part in new Control[] { _areas[SideNavArea.Top], _topLine, _scroll, _bottomLine, _areas[SideNavArea.Bottom] })
        {
            Grid.SetRow(part, _list.Children.Count);
            _list.Children.Add(part);
        }

        KeyboardNavigation.SetTabNavigation(_list, KeyboardNavigationMode.Once);
        BuildPane();

        // 捲動的地方也會處理上下鍵、Home 和 End，所以要比它先收到
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        AddHandler(ContextRequestedEvent, OnContextRequested);
        BuildDrag();
    }

    /// <summary>每一塊的列和群組。要用 <see cref="System.Collections.ObjectModel.ObservableCollection{T}"/>，加減列才會馬上顯示。</summary>
    public IList<SideNavItem>? Items
    {
        get => GetValue(ItemsProperty);
        set => SetValue(ItemsProperty, value);
    }

    /// <summary>
    /// 選到的那一列，可以是群組或群組底下的。使用者點了或用鍵盤移動時跟著變，其他時候不會自己變：
    /// 那一列從選單拿掉的話，由程式決定改選哪一列。選到的列在收合的群組裡時，群組顯示成選到的樣子。
    /// </summary>
    public SideNavItem? SelectedItem
    {
        get => GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    /// <summary>
    /// 使用者點了某一列：滑鼠點、焦點在那一列按 Enter 或空白鍵都算，點已經選到的那一列也算。用方向鍵、Home、End 移動選取不算。
    /// 觸發時 <see cref="SelectedItem"/> 已經是那一列。例如畫面開了一層「詳細內容」時，再點一次目前那一列就回到清單。
    /// </summary>
    /// <remarks>在畫面執行緒上觸發。點已經選到的那一列時 <see cref="SelectedItem"/> 沒有變，不會通知屬性改變，只有這個事件。</remarks>
    public event EventHandler<SideNavItem>? ItemInvoked;

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _isAttached = true;
        _window = TopLevel.GetTopLevel(this);
        _window?.AddHandler(PointerPressedEvent, OnWindowPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        Refresh();
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);

        // 不在畫面上就不訂閱項目的事件。項目通常活得比視窗久，關掉的視窗才不會被項目拉著不能回收
        _isAttached = false;
        _window?.RemoveHandler(PointerPressedEvent, OnWindowPressed);
        _window = null;
        Unwatch();
        CancelPress();
        EndDrag();
        CloseFlyout();
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ItemsProperty)
            Refresh();
        else if (change.Property == SelectedItemProperty)
        {
            _pickedFrom = null;
            Mark();
        }
        else
            OnPanePropertyChanged(change);
    }

    private static StackPanel NewPanel() => new() { Spacing = 2 };

    private static Border NewLine() => new() { Classes = { "line" }, IsVisible = false };

    private static Control Docked(Control control, Dock dock)
    {
        DockPanel.SetDock(control, dock);
        return control;
    }

    private void Refresh()
    {
        CancelDrag();
        Unwatch();
        if (_isAttached)
            Watch();
        Update();
    }

    private void Watch()
    {
        if (Items is INotifyCollectionChanged items)
        {
            _watchedItems = items;
            items.CollectionChanged += OnItemsChanged;
        }

        foreach (var item in Items ?? [])
        {
            item.PropertyChanged += OnItemChanged;
            item.Children.CollectionChanged += OnChildrenChanged;
            _watched.Add(item);
        }
    }

    private void Unwatch()
    {
        if (_watchedItems is not null)
            _watchedItems.CollectionChanged -= OnItemsChanged;
        _watchedItems = null;

        foreach (var item in _watched)
        {
            item.PropertyChanged -= OnItemChanged;
            item.Children.CollectionChanged -= OnChildrenChanged;
        }

        _watched.Clear();
    }

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e) => Refresh();

    private void OnChildrenChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // 拖到一半時排法變了，原本的空位就不對了
        CancelDrag();
        Update();
    }

    private void OnItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SideNavItem.IsExpanded))
            return;
        CancelDrag();
        _moveTime = ExpandTime;
        Update();
    }

    // 每一列和它底下的，還沒有整理過
    private List<Block> Blocks() => [.. (Items ?? []).Distinct().Select(item => new Block(item, item.IsGroup ? [.. item.Children] : []))];

    private void Update()
    {
        if (!_isAttached)
            return;

        RememberPlaces();
        var blocks = Blocks();
        ShowDragIn(blocks);
        _groups = [];
        foreach (var (item, children) in blocks)
        {
            _groups.TryAdd(item, null);
            foreach (var child in children)
                _groups.TryAdd(child, item);
        }

        var hadRows = _rows.Count > 0;
        _shown = [];
        var wanted = new HashSet<SideNavItem>();
        var added = new List<Row>();
        foreach (var area in new[] { SideNavArea.Top, SideNavArea.Middle, SideNavArea.Bottom })
        {
            var here = new List<Row>();
            SideNavItem? previous = null;
            foreach (var (item, children) in blocks.Where(block => block.Item.Area == area))
            {
                Add(item, hasLineAbove: previous is { IsGroup: true } && !item.IsGroup);
                previous = item;
                if (!item.IsGroup || !item.IsExpanded || IsCollapsed)
                    continue;
                foreach (var child in children.Where(child => _groups[child] == item))
                    Add(child, hasLineAbove: false);
            }

            Arrange(_areas[area], here);

            void Add(SideNavItem item, bool hasLineAbove)
            {
                // 同一列放了兩次的話只畫第一次
                if (!wanted.Add(item))
                    return;
                var isNew = !_rows.TryGetValue(item, out var row);
                if (isNew)
                    added.Add(_rows[item] = row = new Row(this, item));
                if (hasLineAbove && !row!.Line.IsVisible && !isNew)
                    Entrance.Play(row.Line, EntranceKind.Fade);
                row!.Line.IsVisible = hasLineAbove;
                row.ShowState(IsCollapsed);
                here.Add(row);
                _shown.Add(item);
            }
        }

        // 展開時新出現的淡入。第一次畫出選單時不動
        foreach (var row in hadRows ? added : [])
            Entrance.Play(row.Slot, EntranceKind.Fade);

        foreach (var gone in _rows.Keys.Where(item => !wanted.Contains(item)).ToList())
        {
            (_rows[gone].Slot.Parent as Panel)?.Children.Remove(_rows[gone].Slot);
            _rows.Remove(gone);
        }

        _topLine.IsVisible = _areas[SideNavArea.Top].Children.Count > 0 && _areas.Any(a => a.Key != SideNavArea.Top && a.Value.Children.Count > 0);
        _bottomLine.IsVisible = _areas[SideNavArea.Bottom].Children.Count > 0 && _areas[SideNavArea.Middle].Children.Count > 0;
        Mark();
        TrimPicked();
        UpdateFlyout();
    }

    private static void Arrange(StackPanel panel, List<Row> rows)
    {
        for (var i = 0; i < rows.Count; i++)
        {
            var slot = rows[i].Slot;
            var at = panel.Children.IndexOf(slot);
            if (at == i)
                continue;
            if (at >= 0)
            {
                panel.Children.Move(at, i);
                continue;
            }

            (slot.Parent as Panel)?.Children.Remove(slot);
            panel.Children.Insert(i, slot);
        }
    }

    // 換位置的列從原本的地方滑過去，看得出是從哪裡搬到哪裡。排版完、畫出來之前才算得出新的位置
    private void RememberPlaces()
    {
        if (_before is not null || _rows.Count == 0 || !Entrance.HasMotion(this))
            return;

        _before = _rows.Values.Where(row => row.Slot.Bounds.Height > 0).ToDictionary(row => row, row => new Place(TopOf(row), TopOf(row) - row.Shift));
        Dispatcher.UIThread.Post(SlideRows, DispatcherPriority.Normal);
    }

    // 現在畫在哪裡，不算上面可能有的線
    private double TopOf(Row row) => row.Button.TranslatePoint(default, this)?.Y ?? 0;

    private void SlideRows()
    {
        var (before, time) = (_before ?? [], _moveTime);
        (_before, _moveTime) = (null, MoveTime);
        if (!_isAttached || before.Count == 0)
            return;

        UpdateLayout();
        foreach (var row in _rows.Values.Where(row => !row.IsLifted))
        {
            // 排版的位置沒變的，還在滑的就讓它滑完
            if (before.TryGetValue(row, out var old) && TopOf(row) - row.Shift is var now && !(Math.Abs(old.Layout - now) <= 0.5))
                row.Slide(old.Top - now, time);
        }
    }

    // 選到的那一列看不到時，由它的群組顯示，使用者才知道現在在哪一頁
    private SideNavItem? MarkedItem() =>
        SelectedItem is not { } selected ? null
        : _rows.ContainsKey(selected) ? selected
        : _groups.GetValueOrDefault(selected);

    private void Mark()
    {
        var marked = MarkedItem();
        foreach (var (item, row) in _rows)
            row.Button.IsChecked = item == marked;
        MarkFlyout();
        SlideIndicator(marked is null ? null : _rows.GetValueOrDefault(marked));
        KeyboardNavigation.SetTabOnceActiveElement(_list, _marked?.Button);
    }

    // 直條從原本選到的那一列滑到新的那一列，和 Windows 11 的 NavigationView 一樣，看得出是從哪裡換到哪裡
    private void SlideIndicator(Row? now)
    {
        var old = _marked;
        _marked = now;
        if (now is null || old is null || old == now || !Entrance.HasMotion(this))
            return;

        // 收合起來的和剛出現還沒排版的列不知道在哪裡，直條直接顯示
        if (!_rows.ContainsValue(old) || now.Button.Bounds.Height == 0 || now.Indicator is not { } indicator)
            return;

        if (old.Button.TranslatePoint(default, now.Button) is { } from)
            _ = Entrance.Run(indicator, 167, Entrance.Decelerating, (1, 0, from.Y), (1, 0, 0));
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (_rows.Values.FirstOrDefault(r => r.Button == e.Source) is not { } row)
            return;

        var item = row.Item;
        if (PickWithKey(item, e))
        {
            e.Handled = true;
            return;
        }

        if (e.KeyModifiers != KeyModifiers.None)
            return;
        var at = _shown.IndexOf(item);
        var group = _groups.GetValueOrDefault(item);
        switch (e.Key)
        {
            case Key.Up when at > 0:
                Go(_shown[at - 1]);
                break;
            case Key.Down when at < _shown.Count - 1:
                Go(_shown[at + 1]);
                break;
            case Key.Home:
                Go(_shown[0]);
                break;
            case Key.End:
                Go(_shown[^1]);
                break;
            case Key.Right when IsFlyoutOf(item):
                _flyout!.FocusFirst();
                break;
            case Key.Right when item.IsGroup && IsCollapsed:
                OpenFlyout(row, takesFocus: true);
                break;

            // 用滑鼠點開的，焦點還在圖示上，小視窗自己收不到
            case Key.Escape when _flyout is not null:
                CloseFlyout(returnsFocus: true);
                break;
            case Key.Escape when _picked.Count > 0:
                ClearPicked();
                break;
            case Key.Left when item.IsGroup && item.IsExpanded && !IsCollapsed:
                item.IsExpanded = false;
                break;
            case Key.Left when group is not null:
                Go(group);
                break;
            case Key.Right when item.IsGroup && !item.IsExpanded:
                item.IsExpanded = true;
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void Go(SideNavItem item)
    {
        CloseFlyout();
        ClearPicked();
        SetCurrentValue(SelectedItemProperty, item);
        if (_rows.TryGetValue(item, out var row))
            row.Button.Focus(NavigationMethod.Directional);
    }

    private void Invoke(SideNavItem item)
    {
        SetCurrentValue(SelectedItemProperty, item);

        // 點到已經選到的，或由群組代表的，按鈕自己改過勾選，要改回來
        Mark();
        ItemInvoked?.Invoke(this, item);
    }

    /// <summary>最外層的一列，和它底下的。</summary>
    private sealed record Block(SideNavItem Item, List<SideNavItem> Children);

    /// <summary>一列在換位置之前的地方。</summary>
    /// <param name="Top">畫在哪裡，可能正在滑。</param>
    /// <param name="Layout">滑完之後會在哪裡。</param>
    private readonly record struct Place(double Top, double Layout);
}
