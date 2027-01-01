using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;

namespace DeskKit.UI.Forms;

/// <summary>
/// 一個選項一個開關，開關在名稱左邊，排成兩欄，全部直接看得到。項目是 <see cref="OptionModel"/>。窄於 <see cref="FieldRow.NarrowBelow"/> 時是一欄。
/// 整組只是一個 Tab 停留點，在裡面用方向鍵、Home 和 End 移動。
/// 每一個都會做出來，所以只給幾十個以內的選項用，不能有上下層。很多的用 <see cref="SwitchList"/>。
/// </summary>
internal sealed class SwitchGrid : ItemsControl
{
    public SwitchGrid()
    {
        ItemsPanel = new FuncTemplate<Panel?>(() => new Columns());
        ItemTemplate = OptionSwitch.Name;
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Once);
    }

    protected override Type StyleKeyOverride => typeof(ItemsControl);

    protected override bool NeedsContainerOverride(object? item, int index, out object? recycleKey) => NeedsContainer<ToggleSwitch>(item, out recycleKey);

    // 開著還是關著，看圓點在哪一邊就知道，不寫「開」「關」
    protected override Control CreateContainerForItemOverride(object? item, int index, object? recycleKey) => OptionSwitch.Create("cell", on: "", off: "");

    // ItemsControl 的方向鍵是一直線的，這裡有兩欄
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!e.Handled && e is { KeyModifiers: KeyModifiers.None, Source: ToggleSwitch from } && IndexFromContainer(from) is >= 0 and var index)
        {
            var to = e.Key switch
            {
                Key.Left => ContainerFromIndex(index - 1),
                Key.Right => ContainerFromIndex(index + 1),
                Key.Home => ContainerFromIndex(0),
                Key.End => ContainerFromIndex(ItemCount - 1),
                Key.Up => Nearest(from, isBelow: false),
                Key.Down => Nearest(from, isBelow: true),
                _ => null,
            };
            if (to is not null)
            {
                to.Focus(NavigationMethod.Directional);
                e.Handled = true;
            }
        }

        base.OnKeyDown(e);
    }

    private Control? Nearest(ToggleSwitch from, bool isBelow) => GetRealizedContainers()
        .Where(c => isBelow ? c.Bounds.Top >= from.Bounds.Bottom : c.Bounds.Bottom <= from.Bounds.Top)
        .OrderBy(c => Math.Abs(c.Bounds.Top - from.Bounds.Top)).ThenBy(c => Math.Abs(c.Bounds.Center.X - from.Bounds.Center.X)).FirstOrDefault();

    /// <summary>照左右左右的順序排，不夠寬的時候是一欄。</summary>
    private sealed class Columns : Panel
    {
        private const double ColumnGap = 24;
        private const double RowGap = 2;

        protected override Size MeasureOverride(Size availableSize)
        {
            var (count, width) = Divide(availableSize.Width);
            foreach (var child in Children)
                child.Measure(new Size(width, double.PositiveInfinity));
            var rows = Children.Chunk(count).Select(row => row.Max(c => c.DesiredSize.Height)).ToList();
            return new Size(
                double.IsInfinity(width) ? Children.Select(c => c.DesiredSize.Width).DefaultIfEmpty().Max() : availableSize.Width,
                rows.Sum() + (RowGap * Math.Max(0, rows.Count - 1)));
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var (count, width) = Divide(finalSize.Width);
            var top = 0.0;
            foreach (var row in Children.Chunk(count))
            {
                var height = row.Max(c => c.DesiredSize.Height);
                for (var i = 0; i < row.Length; i++)
                    row[i].Arrange(new Rect(i * (width + ColumnGap), top, width, height));
                top += height + RowGap;
            }

            return finalSize;
        }

        private static (int Count, double Width) Divide(double width) =>
            width is >= FieldRow.NarrowBelow and < double.PositiveInfinity ? (2, (width - ColumnGap) / 2) : (1, width);
    }
}
