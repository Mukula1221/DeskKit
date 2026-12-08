using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using DeskKit.Core.Look;

namespace DeskKit.UI.Look;

/// <summary>
/// <see cref="LookManager"/> 放進視窗的資源：DeskKit 自己的顏色，加上同名的 Fluent 資源。
/// Fluent 的控制項會先找視窗裡的資源，所以這裡有的就不會用 Fluent 原本的顏色。
/// </summary>
internal sealed class LookResources : ResourceDictionary
{
    public LookResources(PaletteColors colors, Color problem, IReadOnlyDictionary<AccentColor, Color> swatches)
    {
        // 往文字的顏色靠，和 Background 的對比只會更高，所以放在主題色上的字不會變得難讀
        var accentHover = Palette.Mix(colors.Accent, colors.Text, 0.15);
        var accentPressed = Palette.Mix(colors.Accent, colors.Text, 0.3);

        // 輸入框和勾選框沒有邊框就看不出在哪裡，Line 太淡，要深到對比 3 以上
        var controlBorder = Palette.Mix(colors.Line, colors.Text, 0.45);

        // Windows 11 的無框按鈕和選單：滑鼠移過、按下只換成淡淡的灰底，字不變色
        var subtleHover = Palette.Mix(colors.Background, colors.Text, 0.06);
        var subtlePressed = Palette.Mix(colors.Background, colors.Text, 0.04);

        SetBrush(colors.Background, "DeskKitBackgroundBrush");
        SetBrush(colors.Panel, "DeskKitPanelBrush");
        SetBrush(colors.Card, "DeskKitCardBrush");
        SetBrush(colors.Text, "DeskKitTextBrush");
        SetBrush(colors.Subtle, "DeskKitSubtleBrush");
        SetBrush(colors.Line, "DeskKitLineBrush");
        SetBrush(colors.Accent, "DeskKitAccentBrush");
        SetBrush(colors.AccentBackground, "DeskKitAccentBackgroundBrush");
        SetBrush(accentHover, "DeskKitAccentHoverBrush");
        SetBrush(accentPressed, "DeskKitAccentPressedBrush");
        SetBrush(problem, "DeskKitProblemBrush");
        SetBrush(Palette.Ok, "DeskKitOkBrush");
        SetBrush(subtleHover, "DeskKitSubtleHoverBrush");
        SetBrush(subtlePressed, "DeskKitSubtlePressedBrush");

        // 讓使用者挑主題色的色塊：每一種主題色在現在的明暗下長什麼樣子
        foreach (var (accent, color) in swatches)
            SetBrush(color, $"DeskKitSwatch{accent}Brush");

        // Windows 11 只用兩種圓角：按鈕、輸入框、清單項目 4，卡片、浮在上面的東西 8
        this["DeskKitControlCornerRadius"] = new CornerRadius(4);
        this["DeskKitCardCornerRadius"] = new CornerRadius(8);

        // 視窗，以及下拉選單這類另外開的小視窗
        SetBrush(colors.Background, "SystemRegionBrush", "SystemControlBackgroundAltHighBrush");
        SetBrush(colors.Text, "SystemControlForegroundBaseHighBrush");
        // 英文和數字用 Segoe UI，中文沒有字形，一個字一個字往後找到正黑體。
        // 不用 Segoe UI Variable：放在清單裡 Avalonia 找不到，整行都會變成正黑體
        this["ContentControlThemeFontFamily"] = new FontFamily("Segoe UI, Microsoft JhengHei UI, PingFang TC");
        this["ControlCornerRadius"] = new CornerRadius(4);
        this["OverlayCornerRadius"] = new CornerRadius(8);

        // 沒有自己的焦點外框時，Fluent 畫的那一圈，例如下拉選單打開之後的每一項
        SetBrush(colors.Accent, "SystemControlFocusVisualPrimaryBrush");
        SetBrush(colors.Background, "SystemControlFocusVisualSecondaryBrush");

        // TextBox
        SetBrush(colors.Text, "TextControlForeground", "TextControlForegroundPointerOver", "TextControlForegroundFocused");
        SetBrush(colors.Subtle, "TextControlPlaceholderForeground", "TextControlButtonForeground");
        this["TextControlPlaceholderOpacity"] = 1.0;
        SetBrush(colors.Card, "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused");
        SetBrush(controlBorder, "TextControlBorderBrush");
        SetBrush(colors.Subtle, "TextControlBorderBrushPointerOver");
        SetBrush(colors.Accent,
            "TextControlBorderBrushFocused", "TextControlSelectionHighlightColor",
            "TextControlButtonForegroundPointerOver", "TextControlButtonBackgroundPressed");
        SetBrush(colors.Background, "TextControlButtonForegroundPressed");
        SetBrush(colors.Panel, "TextControlBackgroundDisabled");
        SetBrush(colors.Line, "TextControlBorderBrushDisabled");

        // 沒有指定 class 的 Button：Windows 11 的一般按鈕，和輸入框一樣是卡片色的底加細框
        SetBrush(colors.Text, "ButtonForeground", "ButtonForegroundPointerOver", "ButtonForegroundPressed");
        SetBrush(colors.Subtle, "ButtonForegroundDisabled");
        SetBrush(colors.Card, "ButtonBackground");
        SetBrush(subtleHover, "ButtonBackgroundPointerOver");
        SetBrush(subtlePressed, "ButtonBackgroundPressed");
        SetBrush(colors.Panel, "ButtonBackgroundDisabled");
        SetBrush(controlBorder, "ButtonBorderBrush", "ButtonBorderBrushPointerOver", "ButtonBorderBrushPressed");
        SetBrush(colors.Line, "ButtonBorderBrushDisabled");

        // 框線 1 加內距，剛好和 primary（內距 14、9，沒有框線）一樣大，並排時上下對齊
        this["ButtonPadding"] = new Thickness(13, 8);

        // ComboBox
        SetBrush(colors.Text, "ComboBoxForeground", "ComboBoxForegroundFocused", "ComboBoxForegroundFocusedPressed");
        SetBrush(colors.Subtle,
            "ComboBoxPlaceHolderForeground", "ComboBoxPlaceHolderForegroundFocusedPressed", "ComboBoxDropDownGlyphForeground",
            "ComboBoxDropDownGlyphForegroundFocused", "ComboBoxDropDownGlyphForegroundFocusedPressed");
        SetBrush(colors.Card,
            "ComboBoxBackground", "ComboBoxBackgroundPointerOver", "ComboBoxBackgroundPressed", "ComboBoxBackgroundUnfocused",
            "ComboBoxDropDownBackground");
        SetBrush(controlBorder, "ComboBoxBorderBrush", "ComboBoxDropDownBorderBrush");
        SetBrush(colors.Subtle, "ComboBoxBorderBrushPointerOver", "ComboBoxBorderBrushPressed");
        SetBrush(colors.Accent, "ComboBoxBackgroundBorderBrushFocused");
        SetBrush(colors.Panel, "ComboBoxBackgroundDisabled");
        SetBrush(colors.Line, "ComboBoxBorderBrushDisabled");

        // ComboBox 打開之後的每一項
        SetBrush(colors.Text, "ComboBoxItemForeground", "ComboBoxItemForegroundPointerOver", "ComboBoxItemForegroundPressed");
        SetBrush(colors.Line, "ComboBoxItemBackgroundPointerOver", "ComboBoxItemBackgroundPressed");
        SetBrush(colors.Accent,
            "ComboBoxItemForegroundSelected", "ComboBoxItemForegroundSelectedPointerOver", "ComboBoxItemForegroundSelectedPressed");
        SetBrush(colors.AccentBackground,
            "ComboBoxItemBackgroundSelected", "ComboBoxItemBackgroundSelectedPointerOver", "ComboBoxItemBackgroundSelectedPressed");

        // CheckBox
        SetBrush(colors.Text,
            "CheckBoxForegroundUnchecked", "CheckBoxForegroundUncheckedPointerOver", "CheckBoxForegroundUncheckedPressed",
            "CheckBoxForegroundChecked", "CheckBoxForegroundCheckedPointerOver", "CheckBoxForegroundCheckedPressed",
            "CheckBoxForegroundIndeterminate", "CheckBoxForegroundIndeterminatePointerOver", "CheckBoxForegroundIndeterminatePressed");
        SetBrush(controlBorder, "CheckBoxCheckBackgroundStrokeUnchecked");
        SetBrush(colors.Subtle, "CheckBoxCheckBackgroundStrokeUncheckedPointerOver", "CheckBoxCheckBackgroundStrokeUncheckedPressed");
        SetBrush(colors.Line, "CheckBoxCheckBackgroundFillUncheckedPressed");
        SetBrush(colors.Accent,
            "CheckBoxCheckBackgroundFillChecked",
            "CheckBoxCheckBackgroundFillIndeterminate", "CheckBoxCheckBackgroundStrokeIndeterminate");
        SetBrush(accentHover,
            "CheckBoxCheckBackgroundFillCheckedPointerOver", "CheckBoxCheckBackgroundStrokeCheckedPointerOver",
            "CheckBoxCheckBackgroundFillIndeterminatePointerOver", "CheckBoxCheckBackgroundStrokeIndeterminatePointerOver");
        SetBrush(accentPressed,
            "CheckBoxCheckBackgroundFillCheckedPressed", "CheckBoxCheckBackgroundStrokeCheckedPressed",
            "CheckBoxCheckBackgroundFillIndeterminatePressed", "CheckBoxCheckBackgroundStrokeIndeterminatePressed");
        SetBrush(colors.Background,
            "CheckBoxCheckGlyphForegroundChecked", "CheckBoxCheckGlyphForegroundCheckedPointerOver",
            "CheckBoxCheckGlyphForegroundCheckedPressed", "CheckBoxCheckGlyphForegroundIndeterminate",
            "CheckBoxCheckGlyphForegroundIndeterminatePointerOver", "CheckBoxCheckGlyphForegroundIndeterminatePressed");

        // ToggleSwitch
        SetBrush(colors.Text, "ToggleSwitchContentForeground");
        SetBrush(controlBorder, "ToggleSwitchStrokeOff");
        SetBrush(colors.Subtle,
            "ToggleSwitchKnobFillOff", "ToggleSwitchKnobFillOffPointerOver", "ToggleSwitchKnobFillOffPressed",
            "ToggleSwitchStrokeOffPointerOver", "ToggleSwitchStrokeOffPressed");
        SetBrush(colors.Line, "ToggleSwitchFillOffPressed");
        SetBrush(colors.Accent, "ToggleSwitchFillOn");
        SetBrush(accentHover, "ToggleSwitchFillOnPointerOver");
        SetBrush(accentPressed, "ToggleSwitchFillOnPressed");
        SetBrush(colors.Background, "ToggleSwitchKnobFillOn", "ToggleSwitchKnobFillOnPointerOver", "ToggleSwitchKnobFillOnPressed");

        // ScrollBar
        SetBrush(colors.Panel, "ScrollBarTrackFill", "ScrollBarTrackFillPointerOver", "ScrollViewerScrollBarsSeparatorBackground");
        SetBrush(controlBorder, "ScrollBarPanningThumbBackground");
        this["ScrollBarThumbBackgroundColor"] = controlBorder;
        SetBrush(colors.Subtle, "ScrollBarThumbFillPointerOver", "ScrollBarButtonArrowForeground");
        SetBrush(colors.Text,
            "ScrollBarThumbFillPressed", "ScrollBarButtonArrowForegroundPointerOver", "ScrollBarButtonArrowForegroundPressed");
        SetBrush(colors.Line, "ScrollBarButtonBackgroundPointerOver", "ScrollBarButtonBackgroundPressed");
    }

    private void SetBrush(Color color, params ReadOnlySpan<string> keys)
    {
        var brush = new SolidColorBrush(color);
        foreach (var key in keys)
            this[key] = brush;
    }
}
