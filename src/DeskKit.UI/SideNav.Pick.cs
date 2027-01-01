using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace DeskKit.UI;

// 按 Ctrl 或 Shift 一次選起來好幾列，和檔案總管、瀏覽器的分頁一樣。選起來不會換頁
public sealed partial class SideNav
{
    private readonly HashSet<SideNavItem> _picked = [];

    // Shift 從這一列開始選。null 是從現在這一頁
    private SideNavItem? _pickedFrom;

    /// <summary>
    /// 使用者選起來的列，由上到下，沒有是空的。能選的是 <see cref="SideNavItem.CanDrag"/> 而且不是群組的。
    /// 按住 Ctrl（macOS 是 ⌘）點一列加進來或拿掉，按住 Shift 點是選一整段。鍵盤用 Ctrl+空白鍵和 Shift+上下鍵。
    /// 點別的地方、按 Esc 就取消。拖其中一列會一起動，在其中一列打開選單是對全部，看 <see cref="SideNavMenuRequest.Items"/>。
    /// </summary>
    public IReadOnlyList<SideNavItem> PickedItems => [.. _shown.Where(_picked.Contains)];

    /// <summary>取消選起來的列，例如右鍵選單的動作做完之後。</summary>
    public void ClearPicked()
    {
        _pickedFrom = null;
        if (_picked.Count == 0)
            return;
        _picked.Clear();
        ShowPicked();
    }

    private bool CanPick(SideNavItem item) => item is { CanDrag: true, IsGroup: false } && _rows.TryGetValue(item, out var row) && row.Slot.Parent == _areas[SideNavArea.Middle];

    // 回傳 false 的話就是一般的點
    private bool PickWith(Row row, KeyModifiers keys)
    {
        var (adds, extends) = (keys.HasFlag(CommandKey), keys.HasFlag(KeyModifiers.Shift));
        if (!adds && !extends || !_rows.ContainsValue(row) || !CanPick(row.Item))
            return false;

        CloseFlyout();
        if (extends) PickTo(row.Item, keeps: adds);
        else Pick(row.Item);

        // 事件處理掉了，按鈕自己不會拿焦點。有焦點才能按 Esc 取消
        row.Button.Focus(NavigationMethod.Pointer);
        return true;
    }

    // macOS 的 Ctrl 加點一下是按右鍵，所以用 ⌘
    private KeyModifiers CommandKey => this.GetPlatformSettings()?.HotkeyConfiguration.CommandModifiers ?? KeyModifiers.Control;

    private void Pick(SideNavItem item)
    {
        // 現在這一頁看起來就是選著的，要算進去
        if (_picked.Count == 0 && MarkedItem() is { } current && current != item && CanPick(current))
            _picked.Add(current);
        if (!_picked.Remove(item))
            _picked.Add(item);
        _pickedFrom = item;
        ShowPicked();
    }

    private void PickTo(SideNavItem item, bool keeps = false)
    {
        var from = _shown.IndexOf(_pickedFrom ?? MarkedItem() ?? item);
        var to = _shown.IndexOf(item);
        if (from < 0)
            from = to;
        if (!keeps)
            _picked.Clear();
        _picked.UnionWith(_shown.Skip(Math.Min(from, to)).Take(Math.Abs(from - to) + 1).Where(CanPick));
        _pickedFrom ??= _shown[from];
        ShowPicked();
    }

    private bool PickWithKey(SideNavItem item, KeyEventArgs e)
    {
        if (e.Key == Key.Space && e.KeyModifiers == CommandKey && CanPick(item))
        {
            Pick(item);
            return true;
        }

        if (e.Key is not (Key.Up or Key.Down) || e.KeyModifiers != KeyModifiers.Shift)
            return false;

        var at = _shown.IndexOf(item);
        var next = e.Key == Key.Down ? _shown.Skip(at + 1).FirstOrDefault(CanPick) : _shown.Take(at).LastOrDefault(CanPick);
        if (next is not null)
        {
            if (_picked.Count == 0)
                _pickedFrom = item;
            PickTo(next);
            _rows[next].Button.Focus(NavigationMethod.Directional);
        }

        return true;
    }

    private void ShowPicked()
    {
        foreach (var (item, row) in _rows)
        {
            row.Button.Classes.Set("picked", _picked.Contains(item));
            if (!item.IsGroup)
                AutomationProperties.SetHelpText(row.Button, _picked.Contains(item) ? "已選取" : null);
        }
    }

    // 看不到的列不能留著，不然選單的動作會做到使用者不知道的東西
    private void TrimPicked()
    {
        if (_picked.RemoveWhere(item => !CanPick(item)) > 0 || _picked.Count > 0)
            ShowPicked();
    }

    // 比被點的東西先收到
    private void OnWindowPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is not Visual pressed)
            return;

        FinishRename(pressed);

        // 右鍵選單和點了會關掉選單的那一層都疊在內容旁邊，點那裡不算。內容沒有底色的地方，點到的是外面的視窗
        if (_picked.Count == 0 || (_window as ContentControl)?.Content is not Visual content || !(content == pressed || content.IsVisualAncestorOf(pressed) || pressed.IsVisualAncestorOf(content)))
            return;
        if (!_rows.Values.Any(row => row.Button == pressed || row.Button.IsVisualAncestorOf(pressed)))
            ClearPicked();
    }
}
