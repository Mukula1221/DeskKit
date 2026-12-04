using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;

namespace DeskKit.UI.Forms;

/// <summary>
/// 一列一個勾選框的清單，項目是 <see cref="OptionModel"/>。要放在有高度限制的 <see cref="ScrollViewer"/> 裡，只會做出看得到的那幾列，
/// 所以幾千個選項也不會慢。整個清單只是一個 Tab 停留點，在裡面用方向鍵、Home 和 End 移動。
/// </summary>
internal sealed class CheckList : ItemsControl
{
    public CheckList()
    {
        ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel());
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Once);
    }

    protected override Type StyleKeyOverride => typeof(ItemsControl);

    protected override bool NeedsContainerOverride(object? item, int index, out object? recycleKey) =>
        NeedsContainer<CheckBox>(item, out recycleKey);

    protected override Control CreateContainerForItemOverride(object? item, int index, object? recycleKey)
    {
        var box = new CheckBox();
        box.Bind(ToggleButton.IsCheckedProperty, CompiledBinding.Create((OptionModel option) => option.IsChecked, mode: BindingMode.TwoWay));
        return box;
    }
}
