using System.Buffers;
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
    private const int MaxMarks = 4;
    private const int MaxJoiners = 2;
    internal const int BlackFlag = 0x1F3F4;

    // 和 MultilineText 認的換行一樣
    private static readonly SearchValues<char> LineBreaks = SearchValues.Create(['\r', '\n', (char)0x85, (char)0x2028, (char)0x2029]);

    /// <summary>
    /// 把文字變成一行，拿掉看不見的危險字元，太長就截斷。
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item>控制字元和改變文字方向的字元會拿掉。</item>
    /// <item>看不見的字元會拿掉，例如寬度是 0 的空白（U+200B）、soft hyphen（U+00AD）、韓文的填充字元（U+3164）和 BOM。
    /// tag 字元只留下組成旗子的，例如英格蘭的旗子。</item>
    /// <item>換行、tab 和點字的空白（U+2800）變成一個空白。</item>
    /// <item>兩個以上的空白連在一起，變成一個一般的空白，不然可以用一長串空白把後面的字推到看不見的地方。
    /// 全形空白和不換行空白也算。只有一個的時候維持原樣。</item>
    /// <item>開頭和結尾的空白會拿掉。</item>
    /// <item>一個字最多留 4 個組合符號，多的拿掉，不然可以疊到蓋住別行的字。</item>
    /// <item>組成 emoji 和一些語言需要的字元會留下：ZWJ（U+200D）、ZWNJ（U+200C）和 variation selector。
    /// 開頭和空白後面的例外，前面沒有字可以接，所以會拿掉。一個字最多留 2 個 ZWJ 或 ZWNJ，不然可以排出看不見的一長串。</item>
    /// <item>壞掉的字元（只有一半的 surrogate）變成 U+FFFD。</item>
    /// <item>截斷時結尾加上 …，不會把 emoji 或組合字元切成一半。</item>
    /// </list>
    /// 整段都是空白和會拿掉的字元時，結果是空字串，所以要準備好沒有文字可以顯示的情況。
    /// 不處理 HTML、XML 或 Markdown 的標籤，那是顯示的地方要做的事。
    /// </remarks>
    /// <param name="text">外面來的文字。很長也沒關係，最多從頭看過一次，只留下需要的部分。</param>
    /// <param name="maxLength">結果最多幾個 UTF-16 單位（和 <see cref="string.Length"/> 的算法一樣），包含結尾的 …。</param>
    /// <returns>整理好的文字，長度一定不超過 <paramref name="maxLength"/>。</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> 是 null。</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxLength"/> 小於 1。</exception>
    public static string Clean(string text, int maxLength)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLength, 1);
        return CleanLine(text, maxLength);
    }

    /// <summary>
    /// 和 <see cref="Clean(string, int)"/> 一樣整理文字，但是最多留下 <paramref name="maxLines"/> 行。例如通知的內文，第一行是主旨，第二行是信件內文的開頭。
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item>換行是 <c>\r\n</c>、<c>\r</c>、<c>\n</c>、U+0085、U+2028、U+2029，結果裡一律是 <c>\n</c>。tab 和其他空白照舊變成一個空白。</item>
    /// <item>每一行照 <see cref="Clean(string, int)"/> 的規則整理。整理完是空的行拿掉，所以不能用一串空行把字推到看不見的地方。</item>
    /// <item>放滿 <paramref name="maxLines"/> - 1 行之後，剩下的文字全部接成最後一行，字不會丟掉。</item>
    /// <item>換行算進長度。放不下下一行時停在上一行。</item>
    /// </list>
    /// <paramref name="maxLines"/> 是 1 時和 <see cref="Clean(string, int)"/> 一樣。
    /// </remarks>
    /// <param name="text">外面來的文字。很長也沒關係，花的時間和長度成正比，不會複製一份。</param>
    /// <param name="maxLength">結果最多幾個 UTF-16 單位，包含換行和結尾的 …。</param>
    /// <param name="maxLines">最多幾行。</param>
    /// <returns>整理好的文字，長度一定不超過 <paramref name="maxLength"/>。</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> 是 null。</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxLength"/> 或 <paramref name="maxLines"/> 小於 1。</exception>
    public static string Clean(string text, int maxLength, int maxLines)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLength, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLines, 1);

        var lines = new StringBuilder();
        var rest = text.AsSpan();
        var count = 0;
        while (count < maxLines - 1 && rest.IndexOfAny(LineBreaks) is var end and >= 0)
        {
            var line = rest[..end];
            var next = rest[end] == '\r' && end + 1 < rest.Length && rest[end + 1] == '\n' ? end + 2 : end + 1;
            rest = rest[next..];
            if (line.IsEmpty) continue;
            if (!TryAppendLine(lines, line, maxLength, out var added)) return lines.ToString();
            if (added) count++;
        }

        TryAppendLine(lines, rest, maxLength, out _);
        return lines.ToString();
    }

    /// <summary>
    /// 整理一句話中間的一小段，例如 Markdown 裡的一段粗體。拿掉的字元和 <see cref="Clean(string, int)"/> 一樣，
    /// 換行、tab 和點字的空白變成一個空白。其他空白原樣留著，開頭和結尾的也留，不然和前後的文字接起來會少掉空白。
    /// </summary>
    /// <remarks>
    /// 解開跳脫寫法之後才用得到。整篇先用 <see cref="MultilineText.Clean"/> 整理過也不夠：那時候 <c>&amp;#x202E;</c> 還是一般文字，
    /// Markdown 或 HTML 解開之後才變成真正的 U+202E。
    /// </remarks>
    /// <param name="text">外面來的文字，不限制長度。</param>
    /// <returns>整理好的文字，裡面沒有換行。</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> 是 null。</exception>
    public static string CleanFragment(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var cleaned = new StringBuilder(text.Length);
        var attached = new Attached();
        for (var at = 0; at < text.Length;)
        {
            var isBroken = Rune.DecodeFromUtf16(text.AsSpan(at), out var rune, out var length) != OperationStatus.Done;
            var part = isBroken ? "�" : text.AsSpan(at, length);
            at += length;

            if (IsSpace(rune.Value))
            {
                // \r\n 算一個換行
                if (rune.Value == '\r' && at < text.Length && text[at] == '\n') at++;
                cleaned.Append(BecomesNormalSpace(rune.Value) ? " " : part);
                attached = default;
                continue;
            }

            if (Rune.IsControl(rune) || ChangesDirection(rune.Value) || IsInvisible(rune.Value) || !attached.Keeps(rune))
                continue;

            if (rune.Value == BlackFlag)
            {
                var tags = LengthOfFlagTags(text.AsSpan(at));
                part = text.AsSpan(at - length, length + tags);
                at += tags;
            }

            cleaned.Append(part);
        }

        return cleaned.ToString();
    }

    // 回傳 false 代表已經放不下了，後面的不用再看
    private static bool TryAppendLine(StringBuilder lines, ReadOnlySpan<char> text, int maxLength, out bool added)
    {
        added = false;
        var room = maxLength - lines.Length - (lines.Length > 0 ? 1 : 0);
        if (room < 1) return false;

        var line = CleanLine(text, room);
        if (line.Length == 0) return true;

        if (lines.Length > 0) lines.Append('\n');
        lines.Append(line);
        added = true;
        return true;
    }

    private static string CleanLine(ReadOnlySpan<char> text, int maxLength)
    {
        var cleaned = new StringBuilder();
        var attached = new Attached();

        // 看到空白先記著，後面還有字才放進去，結尾的空白就不會留下
        char? space = null;

        // 超過一個單位就夠了：放得下的最後一個字，後面有沒有接著組合字元也看得出來
        for (var at = 0; at < text.Length && cleaned.Length <= maxLength;)
        {
            var isBroken = Rune.DecodeFromUtf16(text[at..], out var rune, out var length) != OperationStatus.Done;
            var part = isBroken ? "�" : text.Slice(at, length);
            at += length;

            if (IsSpace(rune.Value))
            {
                space = space is null && !BecomesNormalSpace(rune.Value) ? (char)rune.Value : ' ';
                attached = default;
                continue;
            }

            if (Rune.IsControl(rune) || ChangesDirection(rune.Value) || IsInvisible(rune.Value))
                continue;

            if (AppliesToThePreviousCharacter(rune.Value) && (space is not null || cleaned.Length == 0))
                continue;

            if (!attached.Keeps(rune))
                continue;

            if (rune.Value == BlackFlag)
            {
                var tags = LengthOfFlagTags(text[at..]);
                part = text.Slice(at - length, length + tags);
                at += tags;
            }

            if (space is { } waiting && cleaned.Length > 0)
                cleaned.Append(waiting);
            space = null;
            cleaned.Append(part);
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

    internal static bool ChangesDirection(int value) =>
        value is 0x061C or 0x200E or 0x200F or (>= 0x202A and <= 0x202E) or (>= 0x2066 and <= 0x2069);

    internal static bool IsSpace(int value) =>
        BecomesNormalSpace(value) || value is ' ' or 0xA0 or 0x1680 or (>= 0x2000 and <= 0x200A) or 0x202F or 0x205F or 0x3000;

    // 換行和 tab，以及看起來是空白的點字
    private static bool BecomesNormalSpace(int value) => value is (>= '\t' and <= '\r') or 0x85 or 0x2028 or 0x2029 or 0x2800;

    // Unicode 的 Default_Ignorable_Code_Point，扣掉換行、改變方向和要接在字後面的。還沒有分配的也要算，畫面一樣不會畫出來
    internal static bool IsInvisible(int value) => value is
        0xAD or 0x034F or 0x115F or 0x1160 or 0x180E or 0x200B or (>= 0x2060 and <= 0x2065) or (>= 0x206A and <= 0x206F) or 0x3164
        or 0xFEFF or 0xFFA0 or (>= 0xFFF0 and <= 0xFFFB) or (>= 0x1BCA0 and <= 0x1BCA3) or (>= 0x1D173 and <= 0x1D17A)
        or (>= 0xE0000 and <= 0xE00FF) or (>= 0xE01F0 and <= 0xE0FFF);

    // ZWNJ 和 ZWJ
    private static bool IsJoiner(int value) => value is 0x200C or 0x200D;

    // 自己看不見，只改變前面那個字的樣子。放在空白之間的話，連續的空白就合不起來了
    internal static bool AppliesToThePreviousCharacter(int value) =>
        IsJoiner(value) || value is (>= 0x180B and <= 0x180D) or 0x180F or (>= 0xFE00 and <= 0xFE0F) or (>= 0xE0100 and <= 0xE01EF);

    /// <summary>
    /// 有些地區的旗子是 🏴 接上看不見的地區代碼和結束標記，例如英格蘭是 <c>gbeng</c>。回傳這一段的長度，不是完整的旗子就是 0。
    /// 代碼是 2 到 3 個字的國家加上 1 到 4 個字的地區。不限制的話，後面可以藏一整段看不見的文字。
    /// </summary>
    internal static int LengthOfFlagTags(ReadOnlySpan<char> text)
    {
        const int cancel = 0xE007F;
        for (var count = 0; count <= 7; count++)
        {
            // 每個 tag 字元都是兩個 char
            if (Rune.DecodeFromUtf16(text[(count * 2)..], out var tag, out _) != OperationStatus.Done)
                return 0;
            if (tag.Value == cancel)
                return count >= 3 ? (count + 1) * 2 : 0;
            if (tag.Value is not ((>= 0xE0030 and <= 0xE0039) or (>= 0xE0061 and <= 0xE007A)))
                return 0;
        }

        return 0;
    }

    /// <summary>
    /// 數一個字後面接了幾個組合符號和 ZWJ、ZWNJ，超過上限的不留。中間夾別的也不會重新算，換下一個字才從頭算。
    /// </summary>
    internal struct Attached
    {
        private int _marks;
        private int _joiners;

        public bool Keeps(Rune rune)
        {
            if (IsJoiner(rune.Value))
                return ++_joiners <= MaxJoiners;
            if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark)
                return ++_marks <= MaxMarks;

            (_marks, _joiners) = (0, 0);
            return true;
        }
    }
}
