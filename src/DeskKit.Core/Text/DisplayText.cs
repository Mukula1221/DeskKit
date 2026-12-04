using System.Globalization;
using System.Text;

namespace DeskKit.Core.Text;

/// <summary>
/// 整理「外面來的文字」，再顯示給使用者看，例如別人寄來的信的標題、伺服器回傳的名稱、例外訊息。
/// 這種文字可以用看不見的字元騙人，例如 <c>photo</c> 和 <c>gpj.exe</c> 中間夾一個 U+202E，看起來就是 <c>photoexe.jpg</c>。
/// </summary>
/// <remarks>只用在顯示。要存起來或拿去比對的值不要經過這裡。可以從多個執行緒呼叫。</remarks>
public static class DisplayText
{
    private const char Ellipsis = '…';

    /// <summary>
    /// 把文字變成一行，拿掉看不見的危險字元，太長就截斷。
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item>控制字元和改變文字方向的字元會拿掉。</item>
    /// <item>換行和 tab 變成一個空白，CR LF 算一個換行。</item>
    /// <item>壞掉的字元（只有一半的 surrogate）變成 U+FFFD。</item>
    /// <item>截斷時結尾加上 …，不會把 emoji 或組合字元切成一半。</item>
    /// </list>
    /// 不處理 HTML、XML 或 Markdown 的標籤，那是顯示的地方要做的事。
    /// </remarks>
    /// <param name="text">外面來的文字。很長也沒關係，只會處理需要的部分。</param>
    /// <param name="maxLength">結果最多幾個 UTF-16 單位（和 <see cref="string.Length"/> 的算法一樣），包含結尾的 …。</param>
    /// <returns>整理好的文字，長度一定不超過 <paramref name="maxLength"/>。</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> 是 null。</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxLength"/> 小於 1。</exception>
    public static string Clean(string text, int maxLength)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLength, 1);

        var cleaned = new StringBuilder();
        var previous = default(Rune);
        foreach (var rune in text.EnumerateRunes())
        {
            if (IsLineBreakOrTab(rune.Value))
            {
                if (rune.Value != '\n' || previous.Value != '\r')
                    cleaned.Append(' ');
            }
            else if (!Rune.IsControl(rune) && !ChangesDirection(rune.Value))
            {
                cleaned.Append(rune);
            }

            previous = rune;

            // 超過一個單位就夠了：放得下的最後一個字，後面有沒有接著組合字元也看得出來
            if (cleaned.Length > maxLength)
                break;
        }

        return cleaned.Length <= maxLength ? cleaned.ToString() : Shorten(cleaned.ToString(), maxLength);
    }

    private static string Shorten(string text, int maxLength)
    {
        var kept = 0;
        while (StringInfo.GetNextTextElementLength(text.AsSpan(kept)) is var next && kept + next < maxLength)
            kept += next;
        return string.Concat(text.AsSpan(0, kept), [Ellipsis]);
    }

    private static bool IsLineBreakOrTab(int value) => value is (>= '\t' and <= '\r') or 0x85 or 0x2028 or 0x2029;

    private static bool ChangesDirection(int value) =>
        value is 0x061C or 0x200E or 0x200F or (>= 0x202A and <= 0x202E) or (>= 0x2066 and <= 0x2069);
}
