using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace DeskKit.UI;

// 在一列上打開選單
public sealed partial class SideNav
{
    /// <summary>使用者要打開選單。沒有處理的話什麼都不會出現。</summary>
    /// <remarks>在畫面執行緒上觸發。</remarks>
    public event EventHandler<SideNavMenuRequest>? MenuRequested;

    private void OnContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if ((e.Source as Visual)?.FindAncestorOfType<RadioButton>(includeSelf: true) is not { DataContext: SideNavItem item } row)
            return;

        // 手指長按時 Avalonia 也會要求打開選單。能拖的列要等放開才知道是不是要選單，看 OnDragReleased
        if (_press is { Timer: not null } || _drag is not null)
        {
            e.Handled = true;
            return;
        }

        // 在沒有選起來的列上打開，就是只要對那一列
        if (!_picked.Contains(item))
            ClearPicked();
        if (MenuRequested is not { } requested)
            return;

        CancelPress();
        requested(this, new SideNavMenuRequest(item, _picked.Count > 1 ? PickedItems : [item], row, e.TryGetPosition(row, out _)));
        e.Handled = true;
    }
}
