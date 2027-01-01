using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace DeskKit.UI;

// 直接在那一列改名稱
public sealed partial class SideNav
{
    private const uint TitleBarPressed = 0x00A1;
    private const uint TitleBarRightPressed = 0x00A4;

    private Row? _renaming;

    /// <summary>使用者改好名稱了，按 Enter 或點了視窗裡別的任何地方。按 Esc、清空或沒有改的話不會觸發。</summary>
    /// <remarks>在畫面執行緒上觸發。選單自己不會改 <see cref="SideNavItem.Text"/>。</remarks>
    public event EventHandler<SideNavRename>? Renamed;

    /// <summary>
    /// 把一列的名稱換成輸入框，讓使用者改。收成只剩圖示時，群組的名稱在小視窗裡改，選單不會跟著展開。看不到的列不做任何事。
    /// </summary>
    /// <param name="item">要改名的那一列。</param>
    /// <param name="maxLength">最多幾個字，0 是不限制。</param>
    /// <exception cref="ArgumentNullException"><paramref name="item"/> 是 null。</exception>
    public void Rename(SideNavItem item, int maxLength = 0)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!_rows.TryGetValue(item, out var row))
            return;

        UpdateLayout();
        if (IsCollapsed)
        {
            if (!item.IsGroup || item.Children.Count == 0)
                return;
            if (!IsFlyoutOf(item))
                OpenFlyout(row, takesFocus: false);
            row = _flyout?.Title;
        }

        if (row is null || row.IsRenaming)
            return;
        _renaming = row;
        if (_window is { } window && OperatingSystem.IsWindows())
        {
            // 視窗的標題列不算在畫面裡，按那裡不會有滑鼠事件
            Win32Properties.AddWndProcHookCallback(window, OnWindowMessage);
            row.RenameEnded = () => Win32Properties.RemoveWndProcHookCallback(window, OnWindowMessage);
        }

        row.StartRename(maxLength, text => Renamed?.Invoke(this, new SideNavRename(item, text)));
    }

    // 點不能有焦點的地方時，輸入框不會失去焦點，所以要自己看點了哪裡
    private void FinishRename(Visual? pressed)
    {
        if (_renaming is { IsRenaming: true } row && !row.HasInput(pressed))
            row.FinishRename();
    }

    private nint OnWindowMessage(nint window, uint message, nint wide, nint low, ref bool handled)
    {
        if (message is TitleBarPressed or TitleBarRightPressed)
            FinishRename(null);
        return 0;
    }

    private sealed partial class Row
    {
        private TextBox? _input;
        private Action<bool>? _endRename;

        public bool IsRenaming => _input is not null;

        /// <summary>不改了，或改好了。做一次就清掉。</summary>
        public Action? RenameEnded { get; set; }

        public bool HasInput(Visual? visual) => visual is not null && _input is { } input && (input == visual || input.IsVisualAncestorOf(visual));

        /// <summary>改好了，和按 Enter 一樣。輸入框的右鍵選單開著時不算，那是要貼上。</summary>
        public void FinishRename()
        {
            if (_input?.ContextFlyout is { IsOpen: true })
                return;

            // 輸入框不見之後鍵盤要知道在哪裡。點的東西可以有焦點的話，之後會再過去
            var hadFocus = _input?.IsKeyboardFocusWithin == true;
            _endRename?.Invoke(true);
            if (hadFocus)
                Button.Focus();
        }

        public void StartRename(int maxLength, Action<string> renamed)
        {
            if (_input is not null)
                return;

            // 疊在按鈕上面，不放在裡面：在按鈕裡面打空白鍵會變成按按鈕
            var input = _input = new TextBox { Classes = { "rename" }, Text = Item.Text, MaxLength = maxLength, Padding = new Thickness(5, 2) };
            AutomationProperties.SetName(input, $"{Item.Text}：名稱");

            // 輸入框裡的字和原本的名稱對齊
            if (_text.TranslatePoint(default, _body) is { } at)
                input.Margin = new Thickness(at.X - input.Padding.Left - 1, 0, 4, 0);
            _body.Children.Add(input);
            Button.Classes.Add("renaming");
            input.KeyDown += (_, e) =>
            {
                if (e.Key is not (Key.Enter or Key.Escape))
                    return;
                End(keeps: e.Key == Key.Enter);
                Button.Focus(NavigationMethod.Tab);
                e.Handled = true;
            };
            input.LostFocus += (_, _) =>
            {
                // 打開輸入框的右鍵選單也會失去焦點，那是要貼上，不是改好了
                if (input.ContextFlyout is not { IsOpen: true })
                    End(keeps: true);
            };
            TopLevel.GetTopLevel(input)?.UpdateLayout();
            input.Focus();
            input.SelectAll();

            _endRename = End;

            void End(bool keeps)
            {
                if (_input != input)
                    return;
                (_input, _endRename) = (null, null);
                RenameEnded?.Invoke();
                RenameEnded = null;
                _body.Children.Remove(input);
                Button.Classes.Remove("renaming");
                var text = input.Text?.Trim() ?? "";
                if (keeps && text.Length > 0 && text != Item.Text)
                    renamed(text);
            }
        }
    }
}
