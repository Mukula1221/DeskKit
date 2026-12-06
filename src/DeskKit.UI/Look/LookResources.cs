using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace DeskKit.UI.Look;

/// <summary>
/// <see cref="LookManager"/> 放進視窗的資源：DeskKit 自己的顏色，加上同名的 Fluent 資源。
/// Fluent 的控制項會先找視窗裡的資源，所以這裡有的就不會用 Fluent 原本的顏色。
/// </summary>
internal sealed class LookResources : ResourceDictionary
{
    public LookResources(PaletteColors colors, Color problem)
    {
        // 往文字的顏色靠，和 Background 的對比只會更高，所以放在主題色上的字不會變得難讀
        var accentHover = Mix(colors.Accent, colors.Text, 0.15);
        var accentPressed = Mix(colors.Accent, colors.Text, 0.3);

        // 輸入框和勾選框沒有邊框就看不出在哪裡，Line 太淡，要深到對比 3 以上
        var controlBorder = Mix(colors.Line, colors.Text, 0.45);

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

        // 視窗，以及下拉選單這類另外開的小視窗
        SetBrush(colors.Background, "SystemRegionBrush", "SystemControlBackgroundAltHighBrush");
        SetBrush(colors.Text, "SystemControlForegroundBaseHighBrush");
        this["ContentControlThemeFontFamily"] = new FontFamily("Microsoft JhengHei UI, PingFang TC");
        this["ControlCornerRadius"] = new CornerRadius(6);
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

    private static Color Mix(Color from, Color to, double amount)
    {
        return Color.FromRgb(Channel(from.R, to.R), Channel(from.G, to.G), Channel(from.B, to.B));

        byte Channel(byte a, byte b) => (byte)Math.Round(a + ((b - a) * amount));
    }

    private void SetBrush(Color color, params ReadOnlySpan<string> keys)
    {
        var brush = new SolidColorBrush(color);
        foreach (var key in keys)
            this[key] = brush;
    }
}
