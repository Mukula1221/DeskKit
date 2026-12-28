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
    private const double TextContrast = 4.5;

    /// <summary>「狀態正常」的圓點用的綠色。不跟著主題色變，不然選橘色時會看起來像警告。</summary>
    public static Color Ok { get; } = Color.Parse("#1D9E75");

    /// <summary>問題說明的顏色。每一種主題色都用同一個，放在任何一種底色上對比都在 4.5 以上。</summary>
    /// <param name="dark">深色是 true，淺色是 false。</param>
    internal static Color Problem(bool dark) => Color.Parse(dark ? "#FF9AA2" : "#B3122B");

    /// <summary>取得一組配色。</summary>
    /// <param name="dark">深色是 true，淺色是 false。</param>
    /// <param name="accent">主題色。</param>
    /// <param name="system">
    /// Windows 的主題色，只有 <paramref name="accent"/> 是 <see cref="AccentColor.System"/> 時才用。
    /// 對比不夠時會往深（淺色）或往淺（深色）調。<c>null</c> 表示拿不到，改用藍色。
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="accent"/> 不是 <see cref="AccentColor"/> 定義的值。</exception>
    public static PaletteColors Get(bool dark, AccentColor accent, Color? system = null)
    {
        var neutral = dark
            ? Create("#272727", "#202020", "#2D2D2D", "#FFFFFF", "#B4B4B4", "#3D3D3D", "#000000", "#000000")
            : Create("#F9F9F9", "#F3F3F3", "#FFFFFF", "#1B1B1B", "#5E5E5E", "#E5E5E5", "#000000", "#000000");

        if (accent == AccentColor.System)
            return system is { } color ? FromSystem(neutral, dark, color) : Get(dark, AccentColor.Blue);

        var (accentColor, accentBackground) = (accent, dark) switch
        {
            (AccentColor.Teal, false) => ("#0F6E56", "#E1F5EE"),
            (AccentColor.Teal, true) => ("#5DCAA5", "#04342C"),
            (AccentColor.Blue, false) => ("#005FB8", "#E6F1FB"),
            (AccentColor.Blue, true) => ("#60CDFF", "#042C53"),
            (AccentColor.Coral, false) => ("#993C1D", "#FAECE7"),
            (AccentColor.Coral, true) => ("#F0997B", "#4A1B0C"),
            (AccentColor.Purple, false) => ("#744DA9", "#F3EEFB"),
            (AccentColor.Purple, true) => ("#C5A3F5", "#2E1A47"),
            _ => throw new ArgumentOutOfRangeException(nameof(accent), accent, "沒有這種主題色。"),
        };
        return neutral with { Accent = Color.Parse(accentColor), AccentBackground = Color.Parse(accentBackground) };
    }

    /// <summary>
    /// 把主題色換成外面給的顏色，例如每個插件自己的顏色，其他顏色不變。對比不夠時會往深（淺色）或往淺（深色）調，
    /// 所以 <see cref="PaletteColors.Accent"/> 放在任何一種底色上都看得清楚。
    /// </summary>
    /// <param name="colors">現在用的配色，例如 <see cref="LookManager.Colors"/>。</param>
    /// <param name="accent">外面給的顏色。不看透明度。</param>
    public static PaletteColors WithAccent(PaletteColors colors, Color accent)
    {
        ArgumentNullException.ThrowIfNull(colors);
        var isDark = Contrast(colors.Text, Colors.Black) > Contrast(colors.Text, Colors.White);
        return FromSystem(colors, isDark, Color.FromRgb(accent.R, accent.G, accent.B));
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

    /// <summary>從 <paramref name="from"/> 往 <paramref name="to"/> 混 <paramref name="amount"/>（0 到 1）。</summary>
    internal static Color Mix(Color from, Color to, double amount)
    {
        return Color.FromRgb(Channel(from.R, to.R), Channel(from.G, to.G), Channel(from.B, to.B));

        byte Channel(byte a, byte b) => (byte)Math.Round(a + ((b - a) * amount));
    }

    // 使用者可能選很淺的黃或很深的藍，插件的顏色也是，所以先定淡底，再把主題色往黑或往白推，推到放在每一種底色上都讀得清楚
    private static PaletteColors FromSystem(PaletteColors neutral, bool dark, Color system)
    {
        var tintBase = dark ? neutral.Panel : neutral.Card;
        var amount = dark ? 0.3 : 0.12;
        var background = Mix(tintBase, system, amount);
        while (amount > 0 && !BackgroundIsReadable(background))
        {
            amount = Math.Max(0, amount - 0.02);
            background = Mix(tintBase, system, amount);
        }

        var push = dark ? Colors.White : Colors.Black;
        Color[] backgrounds = [neutral.Background, neutral.Panel, neutral.Card, background];
        var accent = system;
        for (var step = 0.05; backgrounds.Any(b => Contrast(accent, b) < TextContrast) && step <= 1; step += 0.05)
            accent = Mix(system, push, step);

        return neutral with { Accent = accent, AccentBackground = background };

        bool BackgroundIsReadable(Color candidate) =>
            Contrast(neutral.Text, candidate) >= TextContrast && Contrast(neutral.Subtle, candidate) >= TextContrast
            && Contrast(Problem(dark), candidate) >= TextContrast && Contrast(Ok, candidate) >= (dark ? 3 : 2.9);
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
