using Avalonia.Animation;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace DeskKit.UI.Look;

/// <summary>
/// 底色的漸變，中間的顏色疊在任何底色上，都在前後兩個顏色之間。寫法和 Avalonia 的 <see cref="BrushTransition"/> 一樣：
/// <c>&lt;look:BackgroundTransition Property="Background" Duration="0:0:0.083" /&gt;</c>。
/// </summary>
/// <remarks>
/// <see cref="BrushTransition"/> 的顏色和透明度分開算，而 <c>Transparent</c> 是完全透明的白色。從透明變成深灰時，
/// 中間是半透明的亮灰，在深色主題上看起來像閃了一下。
/// 單色的筆刷才會漸變，其他的筆刷（例如漸層）走到一半直接換掉。只能在畫面執行緒使用。
/// </remarks>
public sealed class BackgroundTransition : InterpolatingTransitionBase<IBrush?>
{
    /// <inheritdoc />
    protected override IBrush? Interpolate(double progress, IBrush? from, IBrush? to)
    {
        if (from is not ISolidColorBrush start || to is not ISolidColorBrush end)
            return progress < 0.5 ? from : to;

        // 先乘上透明度再混，混完再除回來（premultiplied alpha）。透明的那一邊乘完是 0，它的白色就不會混進來
        var (startAlpha, endAlpha) = (AlphaOf(start), AlphaOf(end));
        var alpha = startAlpha + ((endAlpha - startAlpha) * progress);
        if (alpha <= 0)
            return progress < 0.5 ? from : to;

        return new ImmutableSolidColorBrush(Color.FromArgb(
            ToByte(alpha * 255), Mix(start.Color.R, end.Color.R), Mix(start.Color.G, end.Color.G), Mix(start.Color.B, end.Color.B)));

        byte Mix(byte a, byte b) => ToByte(((a * startAlpha * (1 - progress)) + (b * endAlpha * progress)) / alpha);
    }

    private static double AlphaOf(ISolidColorBrush brush) => brush.Color.A / 255.0 * brush.Opacity;

    private static byte ToByte(double value) => (byte)Math.Clamp(Math.Round(value), 0, 255);
}
