using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Input;

namespace DeskKit.UI.Forms;

/// <summary>
/// 一列一個勾選框的清單，項目是 <see cref="OptionModel"/>。要放在有高度限制的 <see cref="ScrollViewer"/> 裡，只會做出看得到的那幾列，
/// 所以幾千個選項也不會慢。整個清單只是一個 Tab 停留點，在裡面用方向鍵、Home 和 End 移動。
/// 巢狀的選項每一層縮排 <see cref="IndentPerLevel"/>。被上層蓋住的勾選框是 disabled，方向鍵會跳過。
/// </summary>
internal sealed class CheckList : ItemsControl
{
    private const double IndentPerLevel = 20;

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
        box.Bind(InputElement.IsEnabledProperty, CompiledBinding.Create((OptionModel option) => option.IsCoveredByParent, converter: BoolConverters.Not));
        box.Bind(AutomationProperties.HelpTextProperty, CompiledBinding.Create((OptionModel option) => option.HelpText));
        return box;
    }

    // 容器會被拿去給別的選項用，層數可能不一樣，所以每次都要重設
    protected override void PrepareContainerForItemOverride(Control container, object? item, int index)
    {
        base.PrepareContainerForItemOverride(container, item, index);
        container.Margin = new Thickness(item is OptionModel option ? option.Depth * IndentPerLevel : 0, 0, 0, 0);
    }
}
