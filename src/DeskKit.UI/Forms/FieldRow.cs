using Avalonia;
using Avalonia.Controls;

namespace DeskKit.UI.Forms;

/// <summary>
/// 設定表單的一列，第一個子項目是名稱和說明，第二個是輸入框這類控制項。名稱在左、控制項在右。
/// 窄於 <see cref="NarrowBelow"/> 時控制項換到名稱下面，寬度拉滿。
/// </summary>
internal sealed class FieldRow : Panel
{
    /// <summary>控制項最寬多少。</summary>
    public const double ControlWidth = 280;

    /// <summary>比這個窄的話，名稱旁邊放不下控制項。</summary>
    public const double NarrowBelow = 420;

    /// <summary>控制項固定用 <see cref="ControlWidth"/>，例如輸入框。false 的話照內容的寬度。</summary>
    public static readonly StyledProperty<bool> FillsWidthProperty = AvaloniaProperty.Register<FieldRow, bool>(nameof(FillsWidth));

    /// <summary>不管多窄都留在右邊，例如開關。</summary>
    public static readonly StyledProperty<bool> StaysOnTheRightProperty = AvaloniaProperty.Register<FieldRow, bool>(nameof(StaysOnTheRight));

    private const double ColumnGap = 16;
    private const double RowGap = 6;
    private const double NarrowestLabel = 60;

    // 名稱一行、說明一行還算矮，控制項放中間。再高的話兩邊都靠上，才看得出控制項是哪一個名稱的
    private const double TallLabel = 64;
    private const double OneControl = 40;
    private const double LabelTop = 6;

    static FieldRow() => AffectsMeasure<FieldRow>(FillsWidthProperty, StaysOnTheRightProperty);

    public bool FillsWidth
    {
        get => GetValue(FillsWidthProperty);
        set => SetValue(FillsWidthProperty, value);
    }

    public bool StaysOnTheRight
    {
        get => GetValue(StaysOnTheRightProperty);
        set => SetValue(StaysOnTheRightProperty, value);
    }

    private Control Label => Children[0];

    private Control Field => Children[1];

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = availableSize.Width;
        if (IsStacked(width))
        {
            Label.Measure(new Size(width, double.PositiveInfinity));
            Field.Measure(new Size(width, double.PositiveInfinity));
            return new Size(width, Label.DesiredSize.Height + RowGap + Field.DesiredSize.Height);
        }

        // 太窄的時候，名稱可以換行，按鈕的字不行，所以先給右邊
        var most = width < NarrowBelow ? Math.Clamp(width - ColumnGap - NarrowestLabel, 0, ControlWidth) : ControlWidth;
        Field.Measure(new Size(most, double.PositiveInfinity));
        var used = FillsWidth ? most : Field.DesiredSize.Width;
        Label.Measure(new Size(Math.Max(0, width - ColumnGap - used), double.PositiveInfinity));
        var top = IsTopAligned ? LabelTop : 0;
        return new Size(
            double.IsInfinity(width) ? Label.DesiredSize.Width + ColumnGap + used : width, Math.Max(Label.DesiredSize.Height + top, Field.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (width, height) = finalSize;
        var (label, field) = (Label.DesiredSize, Field.DesiredSize);
        if (IsStacked(width))
        {
            Label.Arrange(new Rect(0, 0, width, label.Height));
            Field.Arrange(new Rect(0, label.Height + RowGap, width, field.Height));
            return finalSize;
        }

        var used = FillsWidth ? Math.Min(ControlWidth, width) : field.Width;
        Field.Arrange(new Rect(width - used, IsTopAligned ? 0 : (height - field.Height) / 2, used, field.Height));
        Label.Arrange(new Rect(0, IsTopAligned ? LabelTop : (height - label.Height) / 2, Math.Max(0, width - ColumnGap - used), label.Height));
        return finalSize;
    }

    private bool IsTopAligned => Label.DesiredSize.Height > TallLabel || Field.DesiredSize.Height > OneControl;

    private bool IsStacked(double width) => !StaysOnTheRight && width < NarrowBelow;
}
