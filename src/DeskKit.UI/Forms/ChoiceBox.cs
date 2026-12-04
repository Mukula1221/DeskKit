using Avalonia.Controls;
using Avalonia.Input;

namespace DeskKit.UI.Forms;

/// <summary>
/// 滑鼠滾輪不會改變選取的下拉選單。選過之後焦點還在選單上，Avalonia 的 <see cref="ComboBox"/> 這時候遇到滾輪會換成下一個，
/// 使用者只是要往下捲表單，存的值就被改掉了。
/// </summary>
internal sealed class ChoiceBox : ComboBox
{
    protected override Type StyleKeyOverride => typeof(ComboBox);

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        // 沒打開的時候不處理，外面的 ScrollViewer 才會捲動
        if (IsDropDownOpen)
            base.OnPointerWheelChanged(e);
    }
}
