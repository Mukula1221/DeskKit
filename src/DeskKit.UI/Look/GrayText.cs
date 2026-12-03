using Avalonia;
using Avalonia.Media;

namespace DeskKit.UI.Look;

/// <summary>
/// 讓樣式可以指定「文字用灰階平滑」。<see cref="TextOptions"/> 的設定不是 <see cref="AvaloniaProperty"/>，不能直接寫在樣式裡。
/// </summary>
internal static class GrayText
{
    public static readonly AttachedProperty<bool> IsOnProperty =
        AvaloniaProperty.RegisterAttached<Visual, bool>("IsOn", typeof(GrayText));

    static GrayText() => IsOnProperty.Changed.AddClassHandler<Visual>((visual, e) =>
        TextOptions.SetTextRenderingMode(
            visual, e.GetNewValue<bool>() ? TextRenderingMode.Antialias : TextRenderingMode.Unspecified));

    public static bool GetIsOn(Visual visual) => visual.GetValue(IsOnProperty);

    public static void SetIsOn(Visual visual, bool value) => visual.SetValue(IsOnProperty, value);
}
