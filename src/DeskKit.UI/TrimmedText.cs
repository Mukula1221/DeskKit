using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace DeskKit.UI;

/// <summary>
/// 只有一行的文字，放不下就用「…」。Avalonia 12.2.1 的 TextBlock 沒有屬性說文字有沒有被截掉，只能排好之後看每一行有沒有收起來的部分。
/// </summary>
internal sealed class TrimmedText : TextBlock
{
    private readonly Action<TrimmedText> _onArranged;

    /// <param name="onArranged">每次排好都會呼叫，用來決定要不要用提示顯示全部的字。</param>
    public TrimmedText(Action<TrimmedText> onArranged)
    {
        _onArranged = onArranged;
        (TextWrapping, TextTrimming) = (TextWrapping.NoWrap, TextTrimming.CharacterEllipsis);
    }

    public bool IsTrimmed { get; private set; }

    protected override Type StyleKeyOverride => typeof(TextBlock);

    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = base.ArrangeOverride(finalSize);
        IsTrimmed = TextLayout.TextLines.Any(line => line.HasCollapsed);
        _onArranged(this);
        return size;
    }
}
