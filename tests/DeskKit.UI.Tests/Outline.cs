using Avalonia;
using Avalonia.Media;
using DeskKit.UI.Look;

namespace DeskKit.UI.Tests;

/// <summary>從畫出來的圖檢查焦點外框，不管是哪一種控制項、用什麼方式畫的。</summary>
internal static class Outline
{
    /// <summary>
    /// 比較有焦點前後的圖。多出來的東西要圍成一圈，至少 2 個點粗，而且每一邊和外側、內側的顏色對比都至少 3。
    /// </summary>
    public static void Expect(Picture before, Picture after, Rect control, string where)
    {
        var fresh = after.Points(control.Inflate(4)).Where(p => Palette.Contrast(before[p.X, p.Y], after[p.X, p.Y]) >= 3).ToHashSet();
        Assert.True(fresh.Count > 0, $"{where}：有焦點時看不出差別。");

        var (left, right) = (fresh.Min(p => p.X), fresh.Max(p => p.X));
        var (top, bottom) = (fresh.Min(p => p.Y), fresh.Max(p => p.Y));
        for (var part = 4; part <= 8; part++)
        {
            // 避開圓角，只看每一邊中間的三分之一
            var x = left + ((right - left) * part / 12);
            var y = top + ((bottom - top) * part / 12);
            Side("左邊", (left, y), (1, 0));
            Side("右邊", (right, y), (-1, 0));
            Side("上面", (x, top), (0, 1));
            Side("下面", (x, bottom), (0, -1));
        }

        void Side(string name, (int X, int Y) edge, (int X, int Y) inward)
        {
            // 外框的邊緣不一定剛好在整數的位置，最外面那一排可能太淡，往內找幾個點
            var found = Enumerable.Range(0, 3).Select(i => (edge.X + (inward.X * i), edge.Y + (inward.Y * i))).Where(fresh.Contains).ToList();
            Assert.True(found.Count > 0, $"{where}：{name}沒有外框。");
            var point = found[^1];
            var line = after[point.Item1, point.Item2];
            var thickness = Enumerable.Range(-2, 5).Count(i => after[point.Item1 + (inward.X * i), point.Item2 + (inward.Y * i)] == line);
            Assert.True(thickness >= 2, $"{where}：{name}的外框只有 {thickness} 個點粗。");
            ExpectContrast(name + "外側", line, NextColor(point, (-inward.X, -inward.Y)));
            ExpectContrast(name + "內側", line, NextColor(point, inward));
        }

        // 沿著一個方向走，找到外框旁邊的顏色。連續兩點一樣才算，跳過外框邊緣混色的點
        Color NextColor((int X, int Y) point, (int X, int Y) step)
        {
            var line = after[point.X, point.Y];
            for (var i = 1; i <= 5; i++)
            {
                var color = after[point.X + (step.X * i), point.Y + (step.Y * i)];
                if (color != line && color == after[point.X + (step.X * (i + 1)), point.Y + (step.Y * (i + 1))])
                    return color;
            }

            return line;
        }

        void ExpectContrast(string name, Color line, Color next)
        {
            var contrast = Palette.Contrast(line, next);
            Assert.True(contrast >= 3, $"{where}：{name}的外框是 {line}，旁邊是 {next}，對比只有 {contrast:0.0}。");
        }
    }
}
