using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using DeskKit.UI.Look;

namespace DeskKit.UI.Tests;

/// <summary>檢查畫面看不看得清楚，以及用的是不是配色表的顏色。</summary>
internal static class Readable
{
    /// <summary><paramref name="area"/> 裡的文字和圖案要看得清楚，而且整個視窗只能用到配色表的顏色。</summary>
    public static void Check(Window window, PaletteColors colors, string state, Visual area)
    {
        var picture = Picture.Of(window);
        var problems = new List<string>();

        foreach (var (text, brush) in Shown.Texts(area))
        {
            var background = picture.MostCommon(Shown.Area(text));
            AddIfBelow(4.5, "文字", text, Shown.On(background, brush, Shown.Opacity(text)), background);
        }

        foreach (var (glyph, brush) in Shown.Glyphs(area))
        {
            var color = Shown.On(default, brush, 1);
            AddIfBelow(3, "圖案", glyph, color, picture.MostCommon(Shown.Area(glyph).Inflate(2), except: color));
        }

        foreach (var (visual, use, brush) in Shown.Brushes(window))
        {
            if (brush is null or ISolidColorBrush { Color.A: 0 } or ISolidColorBrush { Opacity: 0 })
                continue;
            // 輸入框的框是上下兩種顏色的漸層筆刷，兩種都要是配色表的
            var used = brush switch
            {
                ISolidColorBrush { Opacity: 1 } solid => [solid.Color],
                IGradientBrush { Opacity: 1 } gradient => gradient.GradientStops.Select(s => s.Color).ToArray(),
                _ => [],
            };
            if ((used.Length == 0 || !used.All(c => IsFromThePalette(colors, c))) && Shown.IsOnScreen(visual))
                problems.Add($"{Shown.Describe(visual)} 的 {use} 是 {brush}，不是配色表的顏色。");
        }

        var name = area is Control { Name: { } n } ? n : area.GetType().Name;
        Assert.True(problems.Count == 0, $"{name}，{state}：{Environment.NewLine}{string.Join(Environment.NewLine, problems.Distinct())}");

        void AddIfBelow(double limit, string kind, Visual visual, Color color, Color background)
        {
            var contrast = Palette.Contrast(color, background);
            if (contrast < limit)
                problems.Add($"{kind} {Shown.Describe(visual)} 是 {color}，底色是 {background}，對比只有 {contrast:0.0}。");
        }
    }

    // 有幾個顏色是配色表的兩個顏色混出來的，例如滑鼠移到主要按鈕上，或移到無框按鈕、選單上的淡灰底
    private static bool IsFromThePalette(PaletteColors colors, Color color) =>
        new[]
        {
            colors.Background, colors.Panel, colors.Card, colors.Text, colors.Subtle, colors.Line, colors.Accent,
            colors.AccentBackground, Palette.Ok, Palette.Problem(dark: Palette.Contrast(colors.Background, Colors.White) > 4.5),
        }.Contains(color)
        || IsBetween(colors.Accent, colors.Text, color)
        || IsBetween(colors.Line, colors.Text, color)
        || IsBetween(colors.Background, colors.Text, color);

    private static bool IsBetween(Color from, Color to, Color color)
    {
        var whole = new Vector3(to.R - from.R, to.G - from.G, to.B - from.B);
        var part = new Vector3(color.R - from.R, color.G - from.G, color.B - from.B);
        var amount = Vector3.Dot(part, whole) / whole.LengthSquared();
        return color.A == 255 && amount is > 0 and < 1 && (part - (whole * amount)).Length() <= 1;
    }
}
