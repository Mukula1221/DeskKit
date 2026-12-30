using Avalonia.Animation;

namespace DeskKit.UI.Look;

/// <summary>
/// 數字的漸變，例如 <c>Opacity</c>。變到一半又改回去時，從現在的樣子接著變。寫法和 Avalonia 的 <see cref="DoubleTransition"/> 一樣：
/// <c>&lt;look:FadeTransition Property="Opacity" Duration="0:0:0.25" /&gt;</c>。
/// </summary>
/// <remarks>
/// <see cref="DoubleTransition"/> 還沒開始動、或還在等 <c>Delay</c> 時就改回去，會先跳到另一頭再變回來。
/// 例如滑鼠很快掃過一整排，每一個都會閃一下。只能在畫面執行緒使用。
/// </remarks>
public sealed class FadeTransition : InterpolatingTransitionBase<double>
{
    // Avalonia 12.2.2 的 Animatable 在改回去時，現在的值剛好等於要改回去的值，就改用上一次的目標當起點。
    // 所以一開始就先動看不出來的一點點，兩個值才不會剛好一樣
    private const double FirstStep = 0.001;

    /// <inheritdoc />
    protected override double Interpolate(double progress, double from, double to) => from + ((to - from) * Math.Max(progress, FirstStep));
}
