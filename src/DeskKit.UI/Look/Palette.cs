using Avalonia.Media;
using DeskKit.Core.Look;

namespace DeskKit.UI.Look;

/// <summary>一種外觀用到的所有顏色。不可變，可以從多個執行緒使用。</summary>
/// <param name="Background">視窗的底色。</param>
/// <param name="Panel">側邊欄的底色。</param>
/// <param name="Card">卡片和輸入框的底色。</param>
/// <param name="Text">主要文字。</param>
/// <param name="Subtle">次要文字，例如時間和說明。</param>
/// <param name="Line">卡片的邊框和分隔線。</param>
/// <param name="Accent">主題色，用在圖示、選取的文字、主要按鈕和焦點外框。</param>
/// <param name="AccentBackground">主題色的底色，用在選取的項目。上面可以放 <paramref name="Text"/>、<paramref name="Subtle"/> 或 <paramref name="Accent"/>。</param>
public sealed record PaletteColors(
    Color Background, Color Panel, Color Card, Color Text, Color Subtle, Color Line, Color Accent, Color AccentBackground);

/// <summary>
/// DeskKit 的配色。文字顏色（<see cref="PaletteColors.Text"/>、<see cref="PaletteColors.Subtle"/>、<see cref="PaletteColors.Accent"/>）
/// 放在任何一種底色上，對比都在 4.5 以上。
/// </summary>
/// <remarks>可以從多個執行緒使用。</remarks>
public static class Palette
{
    /// <summary>「狀態正常」的圓點用的綠色。不跟著主題色變，不然選橘色時會看起來像警告。</summary>
    public static Color Ok { get; } = Color.Parse("#1D9E75");

    /// <summary>問題說明的顏色。每一種主題色都用同一個，放在任何一種底色上對比都在 4.5 以上。</summary>
    /// <param name="dark">深色是 true，淺色是 false。</param>
    internal static Color Problem(bool dark) => Color.Parse(dark ? "#FF9AA2" : "#B3122B");

    /// <summary>取得一組配色。</summary>
    /// <param name="dark">深色是 true，淺色是 false。</param>
    /// <param name="accent">主題色。</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="accent"/> 不是 <see cref="AccentColor"/> 定義的值。</exception>
    public static PaletteColors Get(bool dark, AccentColor accent)
    {
        var (accentColor, accentBackground) = (accent, dark) switch
        {
            (AccentColor.Teal, false) => ("#0F6E56", "#E1F5EE"),
            (AccentColor.Teal, true) => ("#5DCAA5", "#04342C"),
            (AccentColor.Blue, false) => ("#185FA5", "#E6F1FB"),
            (AccentColor.Blue, true) => ("#85B7EB", "#042C53"),
            (AccentColor.Coral, false) => ("#993C1D", "#FAECE7"),
            (AccentColor.Coral, true) => ("#F0997B", "#4A1B0C"),
            _ => throw new ArgumentOutOfRangeException(nameof(accent), accent, "沒有這種主題色。"),
        };

        return dark
            ? Create("#1C1D1F", "#242528", "#26282B", "#ECECE8", "#A9AAA5", "#3A3C40", accentColor, accentBackground)
            : Create("#FBFBFA", "#F3F3F0", "#FFFFFF", "#232321", "#62625D", "#DEDED8", accentColor, accentBackground);
    }

    /// <summary>
    /// 用 WCAG 的公式算兩個顏色的對比。1 是完全一樣，21 是黑配白。文字至少要 4.5，圖示和外框至少要 3。
    /// 兩個顏色的順序不影響結果。不看透明度，半透明的顏色要先和底色混好。
    /// </summary>
    /// <param name="a">其中一個顏色。</param>
    /// <param name="b">另一個顏色。</param>
    public static double Contrast(Color a, Color b)
    {
        var (first, second) = (Luminance(a), Luminance(b));
        return (Math.Max(first, second) + 0.05) / (Math.Min(first, second) + 0.05);
    }

    private static PaletteColors Create(
        string background, string panel, string card, string text, string subtle, string line, string accent, string accentBackground) =>
        new(Color.Parse(background), Color.Parse(panel), Color.Parse(card), Color.Parse(text),
            Color.Parse(subtle), Color.Parse(line), Color.Parse(accent), Color.Parse(accentBackground));

    private static double Luminance(Color color) =>
        (0.2126 * Linear(color.R)) + (0.7152 * Linear(color.G)) + (0.0722 * Linear(color.B));

    private static double Linear(byte channel)
    {
        var value = channel / 255.0;
        return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
    }
}
