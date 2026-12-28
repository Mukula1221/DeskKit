using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Path = Avalonia.Controls.Shapes.Path;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using DeskKit.UI.Look;

namespace DeskKit.UI;

/// <summary>
/// 視窗左邊切換頁面的選單，每一列是 <see cref="Items"/> 裡的一個 <see cref="SideNavItem"/>，顏色和 <c>RadioButton.chip</c> 一樣。
/// 有子項目的那一列左邊有箭頭，按箭頭只收合或展開，不會改選。只畫一層子項目，子項目自己的 <see cref="SideNavItem.Children"/> 不畫。
/// 整個選單只是一個 Tab 停留點，停在選到的那一列。上下鍵在看得到的列之間移動並選取，Home 和 End 到第一列和最後一列，
/// 左鍵收合展開的上層，或從子項目回到上層，右鍵展開收合的上層。
/// 列多到放不下時可以捲動，所以要放在有高度限制的地方。只能在畫面執行緒使用。
/// </summary>
public sealed class SideNav : Control
{
    /// <summary><see cref="Items"/> 的屬性。</summary>
    public static readonly StyledProperty<IList<SideNavItem>?> ItemsProperty =
        AvaloniaProperty.Register<SideNav, IList<SideNavItem>?>(nameof(Items));

    /// <summary><see cref="SelectedItem"/> 的屬性，預設是雙向綁定。</summary>
    public static readonly StyledProperty<SideNavItem?> SelectedItemProperty =
        AvaloniaProperty.Register<SideNav, SideNavItem?>(nameof(SelectedItem), defaultBindingMode: BindingMode.TwoWay);

    private readonly StackPanel _panel = new() { Spacing = 4 };
    private readonly Dictionary<SideNavItem, Row> _rows = [];
    private readonly List<SideNavItem> _watched = [];
    private INotifyCollectionChanged? _watchedItems;
    private List<SideNavItem> _shown = [];
    private Dictionary<SideNavItem, SideNavItem?> _parents = [];
    private Row? _marked;
    private bool _isAttached;

    /// <summary>建立空的選單。</summary>
    public SideNav()
    {
        KeyboardNavigation.SetTabNavigation(_panel, KeyboardNavigationMode.Once);
        var scroll = new ScrollViewer { Content = _panel, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        LogicalChildren.Add(scroll);
        VisualChildren.Add(scroll);

        // 捲動的地方也會處理上下鍵、Home 和 End，所以要比它先收到
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
    }

    /// <summary>最上層的列。要用 <see cref="System.Collections.ObjectModel.ObservableCollection{T}"/>，加減列才會馬上顯示。</summary>
    public IList<SideNavItem>? Items
    {
        get => GetValue(ItemsProperty);
        set => SetValue(ItemsProperty, value);
    }

    /// <summary>
    /// 選到的那一列，可以是子項目。使用者點了或用鍵盤移動時跟著變。
    /// 收合時選到的是它的子項目，改選這個上層。選到的那一列從 <see cref="Items"/> 或某個 <see cref="SideNavItem.Children"/> 拿掉，
    /// 有上層就改選上層，沒有就變成 null。設成收合起來的子項目，上層會展開。設成不在選單裡的項目，沒有任何一列是選到的樣子。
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
        Refresh();
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);

        // 不在畫面上就不訂閱項目的事件。項目通常活得比視窗久，關掉的視窗才不會被項目拉著不能回收
        _isAttached = false;
        Unwatch();
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ItemsProperty)
            Refresh();
        else if (change.Property == SelectedItemProperty)
            Update();
    }

    private void Refresh()
    {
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

    private void OnChildrenChanged(object? sender, NotifyCollectionChangedEventArgs e) => Update();

    // 子項目要和上層的文字對齊，所以上層的圖示有沒有也會影響
    private void OnItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SideNavItem.IsExpanded) or nameof(SideNavItem.Icon))
            Update();
    }

    private void Update()
    {
        if (!_isAttached)
            return;

        var items = Items ?? [];
        var parents = new Dictionary<SideNavItem, SideNavItem?>();
        foreach (var item in items)
        {
            parents.TryAdd(item, null);
            foreach (var child in item.Children)
                parents.TryAdd(child, item);
        }

        // 改了選到的列或展開了上層，會再進來一次，用新的狀態畫
        if (FixSelection(parents))
            return;

        var hadRows = _rows.Count > 0;
        _parents = parents;
        _shown = [.. items.SelectMany(item => item.IsExpanded ? item.Children.Prepend(item) : [item]).Distinct()];

        foreach (var gone in _rows.Keys.Except(_shown).ToList())
        {
            _panel.Children.Remove(_rows[gone].Slot);
            _rows.Remove(gone);
        }

        var hasArrows = items.Any(item => item.Children.Count > 0);
        for (var i = 0; i < _shown.Count; i++)
        {
            var isNew = !_rows.TryGetValue(_shown[i], out var row);
            if (isNew)
                _rows[_shown[i]] = row = new Row(this, _shown[i]);
            row!.Update(parents[_shown[i]], hasArrows);

            var at = _panel.Children.IndexOf(row.Slot);
            if (at < 0)
                _panel.Children.Insert(i, row.Slot);
            else if (at != i)
                _panel.Children.Move(at, i);

            // 展開時新出現的子項目淡入。第一次畫出選單時不動
            if (isNew && hadRows && parents[_shown[i]] is not null)
                Entrance.Play(row.Slot, EntranceKind.Fade);
        }

        foreach (var (item, row) in _rows)
            row.Button.IsChecked = item == SelectedItem;
        SlideIndicator();
        KeyboardNavigation.SetTabOnceActiveElement(_panel, SelectedItem is { } selected && _rows.TryGetValue(selected, out var current) ? current.Button : null);
    }

    // 直條從原本選到的那一列滑到新的那一列，和 Windows 11 的 NavigationView 一樣，看得出是從哪裡換到哪裡
    private void SlideIndicator()
    {
        var old = _marked;
        _marked = SelectedItem is { } selected ? _rows.GetValueOrDefault(selected) : null;
        if (_marked is not { } now || old is null || old == now || !Entrance.HasMotion(this))
            return;

        // 收合起來的和剛出現還沒排版的列不知道在哪裡，直條直接顯示
        if (!_rows.ContainsValue(old) || now.Button.Bounds.Height == 0 || now.Indicator is not { } indicator)
            return;

        if (old.Button.TranslatePoint(default, now.Button) is { } from)
            _ = Entrance.Run(indicator, 167, Entrance.Decelerating, (1, 0, from.Y), (1, 0, 0));
    }

    // 選到的那一列一定要看得到，不然使用者不知道現在在哪一頁
    private bool FixSelection(Dictionary<SideNavItem, SideNavItem?> parents)
    {
        if (SelectedItem is not { } selected)
            return false;

        if (!parents.TryGetValue(selected, out var parent))
        {
            // 之前也不在選單裡的不動，可能是先設了 SelectedItem，Items 還沒設
            if (!_parents.TryGetValue(selected, out var oldParent))
                return false;
            SetCurrentValue(SelectedItemProperty, oldParent is not null && parents.ContainsKey(oldParent) ? oldParent : null);
            return true;
        }

        if (parent is not { IsExpanded: false })
            return false;
        if (_shown.Contains(selected))
            SetCurrentValue(SelectedItemProperty, parent);
        else
            parent.IsExpanded = true;
        return true;
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None || _rows.Values.FirstOrDefault(r => r.Button == e.Source) is not { } row)
            return;

        var item = row.Item;
        var at = _shown.IndexOf(item);
        var parent = _parents.GetValueOrDefault(item);
        var canExpand = parent is null && item.Children.Count > 0;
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
            case Key.Left when canExpand && item.IsExpanded:
                item.IsExpanded = false;
                break;
            case Key.Left when parent is not null:
                Go(parent);
                break;
            case Key.Right when canExpand && !item.IsExpanded:
                item.IsExpanded = true;
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void Go(SideNavItem item)
    {
        SetCurrentValue(SelectedItemProperty, item);
        if (_rows.TryGetValue(item, out var row))
            row.Button.Focus(NavigationMethod.Directional);
    }

    /// <summary>一列：chip 樣式的 RadioButton，裡面由左到右是箭頭、圖示、文字和數字。</summary>
    private sealed class Row
    {
        private static readonly FuncMultiValueConverter<string?, string> SpokenName =
            new(parts => string.Join(" ", parts.Where(part => !string.IsNullOrEmpty(part))));

        private readonly Border _arrowArea = new() { Classes = { "expander" } };
        private readonly Path _arrow = new() { Classes = { "expander" } };
        private readonly Panel _iconSpace = new() { Classes = { "icon" } };
        private bool _canExpand;

        public Row(SideNav nav, SideNavItem item)
        {
            Item = item;
            Button = new RadioButton { Classes = { "chip", "nav" }, DataContext = item };

            var icon = new Path { Classes = { "icon" } };
            icon.Bind(Path.DataProperty, CompiledBinding.Create((SideNavItem i) => i.Icon));
            icon.Bind(IsVisibleProperty, CompiledBinding.Create((SideNavItem i) => i.Icon, converter: ObjectConverters.IsNotNull));

            var count = new EvenTextBlock { Classes = { "caption" } };
            count.Bind(TextBlock.TextProperty, CompiledBinding.Create((SideNavItem i) => i.CountText));
            var label = new Border { Classes = { "count" }, Child = count };
            label.Classes.Set("highlighted", item.HighlightsCount);
            label.Bind(IsVisibleProperty, CompiledBinding.Create((SideNavItem i) => i.CountText, converter: ObjectConverters.IsNotNull));

            var text = new TrimmedText(Button) { TextTrimming = TextTrimming.CharacterEllipsis };
            text.Bind(TextBlock.TextProperty, CompiledBinding.Create((SideNavItem i) => i.Text));

            _arrowArea.Child = _arrow;
            _arrowArea.PointerPressed += OnArrowPressed;
            DockPanel.SetDock(_arrowArea, Dock.Left);
            DockPanel.SetDock(_iconSpace, Dock.Left);
            DockPanel.SetDock(icon, Dock.Left);
            DockPanel.SetDock(label, Dock.Right);
            Button.Content = new DockPanel { Children = { _arrowArea, _iconSpace, icon, label, text } };
            Button.Bind(AutomationProperties.NameProperty, new MultiBinding
            {
                Bindings = { CompiledBinding.Create((SideNavItem i) => i.Text), CompiledBinding.Create((SideNavItem i) => i.CountText) },
                Converter = SpokenName,
            });
            Button.Click += (_, _) =>
            {
                nav.SetCurrentValue(SelectedItemProperty, item);
                nav.ItemInvoked?.Invoke(nav, item);
            };

            Slot = Button;
            if (item.StartsGroup)
            {
                var line = new Border { Classes = { "group" } };
                DockPanel.SetDock(line, Dock.Top);
                Slot = new DockPanel { Children = { line, Button } };
            }
        }

        public SideNavItem Item { get; }

        public RadioButton Button { get; }

        /// <summary>樣式畫的主題色直條，選到這一列時才看得到。樣式還沒套用是 null。</summary>
        public Border? Indicator => Button.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Name == "Indicator");

        /// <summary>放進選單的東西：這一列，或上面有分隔線的這一列。</summary>
        public Control Slot { get; }

        /// <param name="parent">上層，最上層的列是 null。</param>
        /// <param name="hasArrows">有任何一列有箭頭。每一列都留箭頭的位置，圖示和文字才會對齊。</param>
        public void Update(SideNavItem? parent, bool hasArrows)
        {
            _canExpand = parent is null && Item.Children.Count > 0;
            _arrowArea.IsVisible = hasArrows;
            _arrow.IsVisible = _canExpand;
            _arrow.Classes.Set("open", Item.IsExpanded);
            _iconSpace.IsVisible = parent?.Icon is not null;
        }

        // 處理掉按下去的事件，這一列才不會被選起來
        private void OnArrowPressed(object? sender, PointerPressedEventArgs e)
        {
            if (!_canExpand || !e.GetCurrentPoint(_arrowArea).Properties.IsLeftButtonPressed)
                return;
            Item.IsExpanded = !Item.IsExpanded;
            e.Handled = true;
        }
    }

    // Avalonia 12.2.1 的 TextBlock 沒有屬性說文字有沒有被截掉，只能排好之後看每一行有沒有收起來的部分
    private sealed class TrimmedText(Control tipOwner) : TextBlock
    {
        protected override Type StyleKeyOverride => typeof(TextBlock);

        protected override Size ArrangeOverride(Size finalSize)
        {
            var size = base.ArrangeOverride(finalSize);
            ToolTip.SetTip(tipOwner, TextLayout.TextLines.Any(line => line.HasCollapsed) ? Text : null);
            return size;
        }
    }
}
