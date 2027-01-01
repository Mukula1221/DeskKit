using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.VisualTree;

namespace DeskKit.UI.Forms;

/// <summary>多選的一個選項，<see cref="SwitchGrid"/> 和 <see cref="SwitchList"/> 共用的部分。</summary>
internal static class OptionSwitch
{
    /// <summary>名稱只有一行，放不下就用「…」，提示顯示全部的字。</summary>
    public static IDataTemplate Name { get; } = new FuncDataTemplate<OptionModel>((option, _) => new TrimmedText(ShowTip) { Text = option?.Label });

    /// <param name="look">樣式的 class，決定開關在名稱的哪一邊。</param>
    /// <param name="on">打開時寫在開關旁邊的字。</param>
    /// <param name="off">關掉時寫在開關旁邊的字。</param>
    public static ToggleSwitch Create(string look, string on, string off)
    {
        var box = new ToggleSwitch { Classes = { look }, OnContent = on, OffContent = off };
        box.Bind(ToggleButton.IsCheckedProperty, CompiledBinding.Create((OptionModel option) => option.IsChecked, mode: BindingMode.TwoWay));

        // 被上層蓋住的不能按，還是要看得到全名
        ToolTip.SetShowOnDisabled(box, true);
        return box;
    }

    private static void ShowTip(TrimmedText name)
    {
        if (name.FindAncestorOfType<ToggleSwitch>() is { } box)
            ToolTip.SetTip(box, name.IsTrimmed ? name.Text : null);
    }
}
