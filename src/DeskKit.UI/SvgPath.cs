using Avalonia.Media;

namespace DeskKit.UI;

/// <summary>讀程式給的 SVG path，寫錯時丟的例外看得出是哪個參數。</summary>
internal static class SvgPath
{
    public static Geometry Parse(string shape, string parameter)
    {
        ArgumentNullException.ThrowIfNull(shape, parameter);
        try
        {
            return Geometry.Parse(shape);
        }
        catch (Exception e) when (e is InvalidDataException or FormatException)
        {
            throw new ArgumentException($"圖案不是 SVG path：{shape}", parameter, e);
        }
    }
}
