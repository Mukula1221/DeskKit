using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using DeskKit.UI.Look;

namespace DeskKit.UI;

// 拖動換順序，和瀏覽器的分頁一樣：拖的列跟著滑鼠，別的列馬上滑開讓出位置，放開後滑進空位
public sealed partial class SideNav
{
    // 滑鼠按住之後移動這麼多才算拖，點的時候手抖一下不算
    private const double DragDistance = 6;

    // 手指按住時移動這麼多就不是要拖，是要捲動
    private const double StillDistance = 8;

    private const double ScrollEdge = 24;
    private const double ScrollStep = 6;

    private static readonly TimeSpan HoldTime = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan DragInterval = TimeSpan.FromMilliseconds(16);

    private Press? _press;
    private Drag? _drag;

    /// <summary>
    /// 使用者把 <see cref="SideNavItem.CanDrag"/> 的列拖到別的地方放開。滑鼠按住就能拖，手指要先按住 0.3 秒。拖到展開的群組裡就是放進去。
    /// 拖的途中畫面上的順序已經變了，但是 <see cref="Items"/> 沒有，由程式決定怎麼排。沒有改的話會滑回原本的地方。
    /// 只用鍵盤的人拖不了，所以程式要另外提供做得到一樣的事的方式，例如右鍵選單的「上移」「下移」。
    /// </summary>
    /// <remarks>在畫面執行緒上觸發。</remarks>
    public event EventHandler<SideNavDrop>? Dropped;

    private void BuildDrag()
    {
        AddHandler(PointerMovedEvent, OnDragMoved, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, OnDragReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(PointerCaptureLostEvent, OnDragCaptureLost, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    private void StartPress(Row row, PointerPressedEventArgs e)
    {
        if (_drag is not null || !row.Item.CanDrag || row.Slot.Parent != _areas[SideNavArea.Middle])
            return;
        CancelPress();
        var at = e.GetPosition(this);
        _press = new Press(row, e.Pointer, at, e.Pointer.Type == PointerType.Mouse ? null : DispatcherTimer.RunOnce(() => StartDrag(at), HoldTime));
    }

    private void StartDrag(Point at)
    {
        if (_press is not { } press)
            return;

        CancelPress();
        if (!_rows.ContainsValue(press.Row) || press.Row.IsRenaming)
            return;

        CloseFlyout();
        if (!_picked.Contains(press.Row.Item))
            ClearPicked();
        var items = _picked.Count > 1 ? PickedItems : [press.Row.Item];
        List<Row> rows = [.. _shown.Where(item => items.Contains(item) || _groups.GetValueOrDefault(item) is { } group && items.Contains(group)).Select(item => _rows[item])];
        var from = rows.ToDictionary(row => row, TopOf);
        foreach (var row in rows)
            row.Lift();

        UpdateLayout();
        var above = rows.TakeWhile(row => row != press.Row).Sum(HeightOf);
        var hold = PlaceOf(press.At) - TopInList(press.Row) + above;
        _drag = new Drag(items, rows, press.Pointer, press.At, hold, FindHome(items), DispatcherTimer.Run(OnDragTick, DragInterval)) { From = from };

        // 原本按著的是那一列的按鈕，放開時才不會算成點了它
        press.Pointer.Capture(this);
        TopLevel.GetTopLevel(this)?.AddHandler(KeyDownEvent, OnKeyWhileDragging, RoutingStrategies.Tunnel);
        ShowDrag(at);
    }

    private void OnDragMoved(object? sender, PointerEventArgs e)
    {
        // 放開時可能被別的視窗搶走，這裡收不到。沒有按著就不是在拖
        if (e.Pointer.Type == PointerType.Mouse && !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            CancelPress();
            CancelDrag();
            return;
        }

        var at = e.GetPosition(this);
        if (_press is { } press && press.Pointer == e.Pointer)
        {
            if (press.Timer is null && Math.Abs(at.Y - press.At.Y) > DragDistance)
                StartDrag(at);
            else if (press.Timer is not null && Math.Max(Math.Abs(at.X - press.At.X), Math.Abs(at.Y - press.At.Y)) > StillDistance)
                CancelPress();
        }

        if (_drag is { } drag && drag.Pointer == e.Pointer)
            ShowDrag(at);
    }

    private void OnDragReleased(object? sender, PointerReleasedEventArgs e)
    {
        CancelPress();
        if (_drag is not { } drag || drag.Pointer != e.Pointer)
            return;

        var drop = drag.Spot == drag.Home ? null : DropAt(drag);
        var row = drag.Rows[0];
        EndDrag();
        e.Handled = true;
        if (drop is not null)
            Dropped?.Invoke(this, drop);
        Update();

        // 放回原本的地方就是點了一下。手指長按沒有移動是要打開選單
        if (drop is not null || drag.Items.Count > 1)
            return;
        if (e.Pointer.Type == PointerType.Mouse)
            OnRowClick(row);
        else if (!drag.HasMoved)
            MenuRequested?.Invoke(this, new SideNavMenuRequest(row.Item, [row.Item], row.Button, AtPointer: true));
    }

    private void OnDragCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        // 開始拖動時，按鈕會先放掉
        if (e.Source != this)
            return;
        CancelPress();
        CancelDrag();
    }

    private void OnKeyWhileDragging(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
            CancelDrag();
        e.Handled = true;
    }

    private void CancelPress()
    {
        _press?.Timer?.Dispose();
        _press = null;
    }

    private void CancelDrag()
    {
        if (_drag is null)
            return;
        EndDrag();
        Update();
    }

    // 放開之後要再 Update 一次，拖的列才會滑到真正的位置
    private void EndDrag()
    {
        if (_drag is not { } drag)
            return;

        RememberPlaces();
        foreach (var row in drag.Rows)
        {
            if (_before is not null)
                _before[row] = new(TopOf(row), double.NaN);
            row.PutDown(slides: _before is not null);
        }

        _drag = null;
        drag.Ticking.Dispose();
        ShowGroupOfDrag(null);
        TopLevel.GetTopLevel(this)?.RemoveHandler(KeyDownEvent, OnKeyWhileDragging);
        drag.Pointer.Capture(null);
    }

    private void ShowDrag(Point at)
    {
        if (_drag is not { } drag)
            return;

        drag.At = at;
        drag.HasMoved |= Math.Abs(at.Y - drag.Start.Y) > (drag.Pointer.Type == PointerType.Mouse ? 0 : StillDistance);

        // 最上面和最下面的空位就是能拖到的範圍，不會拖出去
        var spots = FindSpots(drag);
        var top = PlaceOf(at) - drag.Hold;
        if (spots.Count > 0 && drag.HasMoved)
        {
            top = Math.Clamp(top, spots.Min(s => s.Top), spots.Max(s => s.Top));
            var nearest = spots.MinBy(s => Math.Abs(s.Top - top)).Spot;
            if (nearest != drag.Spot)
            {
                drag.Spot = nearest;
                Update();
                SlideRows();
                UpdateLayout();
            }

            ShowGroupOfDrag(nearest.Group);
        }
        else
        {
            top = TopInList(drag.Rows[0]);
        }

        drag.Top = top;
        PutDragged(drag);
    }

    private void PutDragged(Drag drag)
    {
        var shift = drag.Top - TopInList(drag.Rows[0]);

        // 一開始離得遠的，慢慢靠過來
        if (drag.From is { } from)
        {
            drag.Apart = drag.Rows.ToDictionary(row => row, row => Entrance.HasMotion(this) ? from[row] - (TopOf(row) - row.Shift + shift) : 0);
            (drag.From, drag.Since) = (null, Environment.TickCount64);
        }

        var left = 1 - Entrance.Decelerating.Ease(Math.Clamp((Environment.TickCount64 - drag.Since) / (double)MoveTime, 0, 1));
        foreach (var row in drag.Rows)
            row.MoveTo(shift + (drag.Apart[row] * left));
    }

    private bool OnDragTick()
    {
        if (_drag is not { } drag)
            return false;
        if (!drag.HasMoved || this.TranslatePoint(drag.At, _scroll) is not { } at)
            return true;

        var step = at.Y < ScrollEdge ? -ScrollStep : at.Y > _scroll.Bounds.Height - ScrollEdge ? ScrollStep : 0;
        var offset = Math.Clamp(_scroll.Offset.Y + step, 0, Math.Max(0, _scroll.Extent.Height - _scroll.Viewport.Height));
        if (offset != _scroll.Offset.Y)
        {
            _scroll.Offset = new Vector(0, offset);
            ShowDrag(drag.At);
        }
        else
        {
            PutDragged(drag);
        }

        return true;
    }

    /// <summary>拖的列可以放在哪些空位，和放在那裡時最上面那一列的位置。照排好之後的樣子算，不看現在滑到哪裡。</summary>
    private List<(Spot Spot, double Top)> FindSpots(Drag drag)
    {
        var spots = new List<(Spot, double)>();
        var isGroup = drag.Items[0].IsGroup;
        var line = drag.Rows[0].Line;
        var lineHeight = line.Height + line.Margin.Top + line.Margin.Bottom;
        var blocks = RestOf(drag);
        double y = 0;
        for (var i = 0; ; i++)
        {
            var (previous, next) = (i > 0 ? blocks[i - 1].Item : null, i < blocks.Count ? blocks[i].Item : null);
            var spot = new Spot(null, i);
            if (previous is { CanDrag: true } || next is { CanDrag: true } || spot == drag.Home)
                spots.Add((spot, y + (previous is { IsGroup: true } && !isGroup ? lineHeight : 0)));
            if (next is null)
                return spots;

            if (previous is { IsGroup: true } && !next.IsGroup)
                y += lineHeight;
            y += HeightOf(_rows[next]);
            if (!next.IsExpanded || !next.IsGroup || IsCollapsed)
                continue;
            for (var j = 0; j <= blocks[i].Children.Count; j++)
            {
                if (!isGroup)
                    spots.Add((new Spot(next, j), y));
                if (j < blocks[i].Children.Count)
                    y += HeightOf(_rows[blocks[i].Children[j]]);
            }
        }
    }

    // 沒有拖的時候在哪裡。選起來的列不在一起的話沒有，放在哪裡都算換了順序
    private Spot? FindHome(IReadOnlyList<SideNavItem> items)
    {
        var group = _groups.GetValueOrDefault(items[0]);
        var all = group is null ? [.. _shown.Where(item => item.Area == SideNavArea.Middle && _groups[item] is null)] : _shown.Where(item => _groups[item] == group).ToList();
        var at = all.IndexOf(items[0]);
        return all.Skip(at).Take(items.Count).SequenceEqual(items) ? new Spot(group, at) : null;
    }

    private List<Block> RestOf(Drag drag) =>
    [
        .. Blocks().Where(block => block.Item.Area == SideNavArea.Middle && !drag.Items.Contains(block.Item))
            .Select(block => block with { Children = [.. block.Children.Where(child => !drag.Items.Contains(child) && _groups.GetValueOrDefault(child) == block.Item)] }),
    ];

    private SideNavDrop? DropAt(Drag drag)
    {
        if (drag.Spot is not { } spot)
            return null;

        var blocks = RestOf(drag);
        if (spot.Group is { } group)
        {
            var children = blocks.First(block => block.Item == group).Children;
            return spot.Index < children.Count ? new(drag.Items, children[spot.Index], SideNavPlace.Before) : new(drag.Items, group, SideNavPlace.Into);
        }

        return spot.Index < blocks.Count && blocks[spot.Index].Item.CanDrag
            ? new(drag.Items, blocks[spot.Index].Item, SideNavPlace.Before)
            : new(drag.Items, blocks[spot.Index - 1].Item, SideNavPlace.After);
    }

    // 把拖的列搬到現在的空位。只影響畫面，不改 Items
    private void ShowDragIn(List<Block> blocks)
    {
        if (_drag is not { Spot: { } spot } drag)
            return;

        var moved = drag.Items.Select(item => blocks.Find(block => block.Item == item) ?? new Block(item, [])).ToList();
        blocks.RemoveAll(block => drag.Items.Contains(block.Item));
        foreach (var block in blocks)
            block.Children.RemoveAll(drag.Items.Contains);
        if (spot.Group is { } group)
        {
            blocks.First(block => block.Item == group).Children.InsertRange(spot.Index, drag.Items);
            return;
        }

        var middle = blocks.Where(block => block.Item.Area == SideNavArea.Middle).ToList();
        blocks.InsertRange(spot.Index < middle.Count ? blocks.IndexOf(middle[spot.Index]) : middle.Count > 0 ? blocks.IndexOf(middle[^1]) + 1 : blocks.Count, moved);
    }

    // 放進群組時，那個群組的標題亮起來
    private void ShowGroupOfDrag(SideNavItem? group)
    {
        foreach (var (item, row) in _rows)
            row.Button.Classes.Set("drop", item == group);
    }

    // 滑鼠在中間那一塊的哪個高度，包含捲動過的
    private double PlaceOf(Point at) => (this.TranslatePoint(at, _scroll)?.Y ?? 0) + _scroll.Offset.Y;

    // 排版的位置，不看現在畫在哪裡。上面可能還有一條線，不算在這一列裡
    private static double TopInList(Row row) => row.Slot.Bounds.Bottom - row.Button.Bounds.Height;

    private double HeightOf(Row row) => row.Button.Bounds.Height + _areas[SideNavArea.Middle].Spacing;

    /// <summary>按下去了，還不知道是要點還是要拖。</summary>
    /// <param name="Row">按的那一列。</param>
    /// <param name="Pointer">滑鼠或手指。</param>
    /// <param name="At">按下去的位置。</param>
    /// <param name="Timer">手指按住多久才能拖。滑鼠是 null，一移動就是拖。</param>
    private sealed record Press(Row Row, IPointer Pointer, Point At, IDisposable? Timer);

    /// <summary>一個空位。</summary>
    /// <param name="Group">在哪個群組裡，不在群組裡是 null。</param>
    /// <param name="Index">前面有幾個，不算正在拖的。</param>
    private sealed record Spot(SideNavItem? Group, int Index);

    /// <summary>正在拖動。</summary>
    /// <param name="Items">拖的列，一個群組或好幾個不是群組的。</param>
    /// <param name="Rows">跟著滑鼠走的，群組展開時包含底下的。</param>
    /// <param name="Pointer">滑鼠或手指。</param>
    /// <param name="Start">按下去的位置。</param>
    /// <param name="Hold">按的地方離最上面那一列的頂端多遠。</param>
    /// <param name="Home">原本的空位，看 <see cref="FindHome"/>。</param>
    /// <param name="Ticking">捲動和靠過來用的計時器。</param>
    private sealed record Drag(IReadOnlyList<SideNavItem> Items, IReadOnlyList<Row> Rows, IPointer Pointer, Point Start, double Hold, Spot? Home, IDisposable Ticking)
    {
        public Point At { get; set; }

        public bool HasMoved { get; set; }

        /// <summary>現在放開的話會在哪裡。</summary>
        public Spot? Spot { get; set; } = Home;

        /// <summary>最上面那一列要畫在哪個高度。</summary>
        public double Top { get; set; }

        /// <summary>開始拖之前每一列畫在哪裡，用過就清掉。</summary>
        public Dictionary<Row, double>? From { get; set; }

        /// <summary>開始拖時，每一列離要去的地方多遠。</summary>
        public Dictionary<Row, double> Apart { get; set; } = [];

        public long Since { get; set; }
    }
}
