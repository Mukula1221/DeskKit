using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace DeskKit.UI;

/// <summary>
/// 粗體字用的 <see cref="TextBlock"/>，每一筆的粗細都均勻。用法和樣式都和 <see cref="TextBlock"/> 一樣，
/// 例如 <c>&lt;ui:EvenTextBlock Classes="heading" Text="設定" /&gt;</c>。只能在畫面執行緒使用。
/// </summary>
/// <remarks>
/// 用 <see cref="TextBlock"/> 的話，Windows 會把微軟正黑體粗體的每一筆湊成整數像素，同一行裡有的字粗、有的字細，
/// 看起來像缺了像素。一般粗細和很小的粗體、emoji、有底線的字，和其他作業系統，都照 <see cref="TextBlock"/> 的方式畫。
/// </remarks>
public sealed class EvenTextBlock : TextBlock
{
    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(TextBlock);

    /// <inheritdoc />
    protected override void RenderTextLayout(DrawingContext context, Point origin)
    {
        var scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        if (EvenText.IsNeeded(TextLayout, scaling)) EvenText.Draw(context, TextLayout, origin, scaling);
        else base.RenderTextLayout(context, origin);
    }
}
