namespace DeskKit.Core.Text;

/// <summary>把純文字轉成 <see cref="RichBlock"/>，網址變成連結。可以從多個執行緒呼叫。</summary>
public static class PlainTextBlocks
{
    /// <summary>一份內容最多幾個區塊，超過的部分併進最後一段。</summary>
    public const int MaxBlocks = 2000;

    private const string FullWidthStops = "，。、；：！？「」『』（）【】《》〈〉";
    private const string TrailingPunctuation = ".,;:!?";
    private const string Closings = ")]}";

    /// <summary>純文字轉成段落。</summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item>空行分段，段落裡的單一換行是 <see cref="RichLineBreak"/>。</item>
    /// <item><c>https://</c> 和 <c>http://</c> 開頭的網址變成 <see cref="RichLink"/>，前面緊接著英文字母或數字的不算。</item>
    /// <item>網址遇到空白、<c>&lt;&gt;"'</c> 或全形標點就結束。結尾的 <c>.,;:!?</c> 和沒有成對的 <c>)]}</c> 不算進網址。</item>
    /// <item><see cref="RichLinks.TryCreate"/> 不收的網址、第 <see cref="RichLinks.MaxLinks"/> 個以後的網址，留成文字。</item>
    /// <item>超過 <see cref="MaxBlocks"/> 段的部分，原樣併進最後一段。</item>
    /// </list>
    /// 輸入應該先用 <see cref="MultilineText.Clean"/> 整理過，換行是 <c>\n</c>。
    /// </remarks>
    /// <param name="text">純文字。</param>
    /// <returns>段落。空的文字回傳空的清單。</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> 是 null。</exception>
    public static IReadOnlyList<RichBlock> Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var paragraphs = new List<List<string>>();
        List<string>? current = null;
        foreach (var line in text.Replace("\r\n", "\n").Split('\n'))
        {
            if (line.Trim().Length == 0)
            {
                current = null;
                continue;
            }

            if (current is null)
            {
                // 最後一段收下剩下的所有行，連空行也原樣留著
                if (paragraphs.Count == MaxBlocks)
                {
                    current = paragraphs[^1];
                    current.Add("");
                }
                else
                {
                    paragraphs.Add(current = []);
                }
            }

            current.Add(line);
        }

        var links = 0;
        return [.. paragraphs.Select(lines => new RichParagraph(SpansOf(lines, ref links)))];
    }

    /// <summary>
    /// 從 <paramref name="at"/> 開始的網址有幾個字，不是網址的開頭就是 0。規則和 <see cref="Parse"/> 一樣，給自己拆文字的程式用，例如解析 Markdown。
    /// 只看寫法，能不能當連結要再用 <see cref="RichLinks.TryCreate"/> 檢查。
    /// </summary>
    /// <param name="text">文字。</param>
    /// <param name="at">從第幾個字開始看。</param>
    /// <param name="maxLength">
    /// 看了這麼多字還沒結束，就當成不是網址。每個字都要問一次的程式要給，例如 <see cref="RichLinks.MaxTargetLength"/>：
    /// 有人故意送一長串 <c>https://</c> 時，每一個都一路看到最後會卡住好幾秒。
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="at"/> 不在文字的範圍裡。</exception>
    public static int LinkLengthAt(ReadOnlySpan<char> text, int at, int maxLength = int.MaxValue)
    {
        var rest = text[at..];
        if (!rest.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !rest.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) return 0;
        if (at > 0 && char.IsAsciiLetterOrDigit(text[at - 1])) return 0;

        var end = at;
        while (end < text.Length && !EndsLink(text[end]))
        {
            if (end - at == maxLength) return 0;
            end++;
        }

        // 每一種右括號多出來幾個。只數一次，往回退的時候跟著扣：每退一個字都重數的話，一長串右括號會卡住好幾十秒
        var link = text[at..end];
        Span<int> unpaired = [link.Count(')') - link.Count('('), link.Count(']') - link.Count('['), link.Count('}') - link.Count('{')];
        while (end > at)
        {
            var closing = Closings.IndexOf(text[end - 1]);
            if (closing >= 0 && unpaired[closing] > 0) unpaired[closing]--;
            else if (!TrailingPunctuation.Contains(text[end - 1])) break;
            end--;
        }

        return end - at;
    }

    private static List<RichSpan> SpansOf(List<string> lines, ref int links)
    {
        var spans = new List<RichSpan>();
        for (var i = 0; i < lines.Count; i++)
        {
            if (i > 0) spans.Add(new RichLineBreak());
            AddLine(spans, lines[i], ref links);
        }

        return spans;
    }

    private static void AddLine(List<RichSpan> spans, string line, ref int links)
    {
        var textStart = 0;
        for (var at = 0; at < line.Length;)
        {
            var length = links < RichLinks.MaxLinks ? LinkLengthAt(line, at) : 0;
            if (length > 0 && RichLinks.TryCreate(line.Substring(at, length), out var target))
            {
                if (at > textStart) spans.Add(new RichTextSpan(line[textStart..at]));
                spans.Add(new RichLink(line.Substring(at, length), target));
                links++;
                at += length;
                textStart = at;
                continue;
            }

            at += Math.Max(length, 1);
        }

        if (textStart < line.Length) spans.Add(new RichTextSpan(line[textStart..]));
    }

    private static bool EndsLink(char c) => char.IsWhiteSpace(c) || c is '<' or '>' or '"' or '\'' || FullWidthStops.Contains(c);
}
