using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DeskKit.UI.Look;

namespace DeskKit.UI.Tests;

/// <summary>照一般程式的用法，把側邊選單放在視窗左邊，右邊有一個按鈕。操作都是真的按鍵盤和滑鼠。</summary>
internal sealed class NavWindow : Window, IDisposable
{
    public NavWindow(IList<SideNavItem> items, SideNavItem? selected = null, double height = 480, bool canCollapse = false)
    {
        (Width, Height) = (480, height);
        Nav = new SideNav { Items = items, SelectedItem = selected, CanCollapse = canCollapse };
        Other = new Button { Content = "右邊的按鈕" };
        var panel = canCollapse ? new Border { Padding = new Thickness(0, 18), Child = Nav } : new Border { Width = SideNav.MinPaneWidth + 24, Padding = new Thickness(12, 18), Child = Nav };
        DockPanel.SetDock(panel, Dock.Left);
        panel.Bind(Border.BackgroundProperty, panel.GetResourceObservable("DeskKitPanelBrush"));
        Content = new DockPanel { Children = { panel, Other } };
        Look = new LookManager(this);
        Look.Apply(Looks.All[0]);
        Show();
        UpdateLayout();
    }

    public SideNav Nav { get; }

    public Button Other { get; }

    public LookManager Look { get; }

    public Control? Focused => FocusManager?.GetFocusedElement() as Control;

    /// <summary>畫面上的每一列，由上到下。</summary>
    public IReadOnlyList<RadioButton> Rows()
    {
        UpdateLayout();
        return [.. Nav.GetVisualDescendants().OfType<RadioButton>().Where(r => r.IsEffectivelyVisible)];
    }

    /// <summary>顯示這段文字的那一列。</summary>
    public RadioButton Row(string text) => Assert.Single(Rows(), r => TextOf(r).Text == text);

    /// <summary>這一列的文字，不包含右邊的數字。</summary>
    public static TextBlock TextOf(RadioButton row) =>
        Assert.Single(row.GetVisualDescendants().OfType<TextBlock>(), t => !t.Classes.Contains("caption"));

    /// <summary>這一列左邊的箭頭，按的範圍比畫出來的大一點。</summary>
    public Control Arrow(string text) =>
        Assert.Single(Row(text).GetVisualDescendants().OfType<Border>(), b => b.Classes.Contains("expander"));

    /// <summary>小視窗裡的每一列，第一個是群組自己。沒有打開是空的。</summary>
    public IReadOnlyList<RadioButton> FlyoutRows()
    {
        UpdateLayout();
        return Flyout is { } flyout ? [.. flyout.GetVisualDescendants().OfType<RadioButton>()] : [];
    }

    /// <summary>正在看得到的小視窗，不包含正在淡出的。</summary>
    public Border? Flyout => this.GetVisualDescendants().OfType<Border>().SingleOrDefault(b => b.Classes.Contains("flyout") && b.IsHitTestVisible);

    public RadioButton FlyoutRow(string text) => Assert.Single(FlyoutRows(), r => TextOf(r).Text == text);

    public bool IsShown(string text)
    {
        UpdateLayout();
        return Shown.Texts(Nav).Any(t => t.Control is TextBlock { Text: { } shown } && shown == text);
    }

    public void Press(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        this.KeyPressQwerty(key, modifiers);
        this.KeyReleaseQwerty(key, modifiers);
        UpdateLayout();
    }

    public void Click(Control control, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        UpdateLayout();
        var center = Shown.Area(control).Center;
        this.MouseDown(center, MouseButton.Left, modifiers);
        this.MouseUp(center, MouseButton.Left, modifiers);
        UpdateLayout();
    }

    /// <summary>用滑鼠按住一列不放。</summary>
    public Point Press(Control control)
    {
        UpdateLayout();
        var center = Shown.Area(control).Center;
        this.MouseDown(center, MouseButton.Left);
        return center;
    }

    /// <summary>按著左鍵移動滑鼠。</summary>
    public void MoveTo(Point to) => this.MouseMove(to, RawInputModifiers.LeftMouseButton);

    /// <summary>按住一列，拖到某個地方放開。</summary>
    public void Drag(Control control, Point to)
    {
        var from = Press(control);
        MoveTo(new Point(from.X, (from.Y + to.Y) / 2));
        MoveTo(to);
        UpdateLayout();
        this.MouseUp(to, MouseButton.Left);
        UpdateLayout();
    }

    public void Dispose() => Close();
}
