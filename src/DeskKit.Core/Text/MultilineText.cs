using System.Buffers;
using System.Globalization;
using System.Text;

namespace DeskKit.Core.Text;

/// <summary>整理好的多行文字。</summary>
/// <param name="Text">整理好的文字，換行一律是 <c>\n</c>。</param>
/// <param name="IsTruncated">原文太長，只留了開頭。</param>
public sealed record CleanedText(string Text, bool IsTruncated);

/// <summary>
/// 整理「外面來的多行文字」再顯示，例如信的內文、聊天訊息。規則和 <see cref="DisplayText.Clean(string, int)"/> 一樣，
/// 只是換行和空白留著：Markdown 的縮排和程式碼要靠空白，段落要靠換行。
/// </summary>
/// <remarks>只用在顯示。可以從多個執行緒呼叫。</remarks>
public static class MultilineText
{
    // 原文很長的話不用整份看完，整理後的長度超過上限這麼多就停。後面的整理只會讓文字變短
    private const int ExtraBeforeStopping = 4096;

    private static readonly char[] TrailingSpace = [' ', '\t', '\u00A0', '\u1680', '\u2000', '\u2001', '\u2002', '\u2003', '\u2004', '\u2005', '\u2006', '\u2007', '\u2008', '\u2009', '\u200A', '\u202F', '\u205F', '\u3000'];

    /// <summary>整理多行文字。</summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item><c>\r\n</c>、<c>\r</c>、U+0085、U+2028、U+2029 都換成 <c>\n</c>。</item>
    /// <item>控制字元拿掉，只留 <c>\n</c> 和 tab。</item>
    /// <item>改變文字方向的字元、看不見的字元、多餘的組合符號，照 <see cref="DisplayText.Clean(string, int)"/> 的規則拿掉。壞掉的字元變成 U+FFFD。</item>
    /// <item>空白保留，點字的空白（U+2800）變成一般空白。每行結尾的空白拿掉。</item>
    /// <item>開頭和結尾的空行拿掉。連續三行以上的空行併成一行。</item>
    /// <item>超過 <paramref name="maxLength"/> 就截斷，不會把 emoji 或組合字元切成一半，結尾不加 …。</item>
    /// </list>
    /// </remarks>
    /// <param name="text">外面來的文字。</param>
    /// <param name="maxLength">結果最多幾個 UTF-16 單位。</param>
    /// <returns>整理好的文字，以及有沒有截斷。</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> 是 null。</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxLength"/> 小於 1。</exception>
    public static CleanedText Clean(string text, int maxLength)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLength, 1);

        var lines = new List<string>();
        var line = new StringBuilder();
        var marks = 0;
        var kept = 0;
        var stoppedEarly = false;

        for (var at = 0; at < text.Length;)
        {
            if (kept > maxLength + ExtraBeforeStopping)
            {
                stoppedEarly = true;
                break;
            }

            var isBroken = Rune.DecodeFromUtf16(text.AsSpan(at), out var rune, out var length) != OperationStatus.Done;
            var part = isBroken ? "�" : text.AsSpan(at, length);
            at += length;

            if (IsLineBreak(rune.Value))
            {
                // \r\n 算一個換行
                if (rune.Value == '\r' && at < text.Length && text[at] == '\n') at++;
                lines.Add(line.ToString());
                kept += line.Length + 1;
                line.Clear();
                marks = 0;
                continue;
            }

            if (rune.Value == '\t' || DisplayText.IsSpace(rune.Value))
            {
                line.Append(rune.Value == 0x2800 ? " " : part);
                marks = 0;
                continue;
            }

            if (Rune.IsControl(rune) || DisplayText.ChangesDirection(rune.Value) || DisplayText.IsInvisible(rune.Value))
                continue;

            var previous = line.Length > 0 ? line[^1] : '\n';
            if (DisplayText.AppliesToThePreviousCharacter(rune.Value) && (previous == '\n' || DisplayText.IsSpace(previous) || previous == '\t'))
                continue;

            if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark)
            {
                if (++marks > DisplayText.MaxMarks)
                    continue;
            }
            else if (!DisplayText.IsJoiner(rune.Value))
            {
                marks = 0;
            }

            if (rune.Value == DisplayText.BlackFlag)
            {
                var tags = DisplayText.LengthOfFlagTags(text.AsSpan(at));
                part = text.AsSpan(at - length, length + tags);
                at += tags;
            }

            line.Append(part);
        }

        lines.Add(line.ToString());
        var joined = Join(lines);
        if (joined.Length <= maxLength) return new CleanedText(joined, stoppedEarly);
        return new CleanedText(Shorten(joined, maxLength), IsTruncated: true);
    }

    private static bool IsLineBreak(int value) => value is '\n' or '\r' or '\v' or '\f' or 0x85 or 0x2028 or 0x2029;

    private static string Join(List<string> lines)
    {
        var result = new StringBuilder();
        var blanks = 0;
        foreach (var raw in lines)
        {
            var trimmed = raw.TrimEnd(TrailingSpace);
            if (trimmed.Length == 0)
            {
                blanks++;
                continue;
            }

            if (result.Length > 0)
            {
                // 三行以上的空行可以把後面的字推到很下面，一律當成一行空行
                var keptBlanks = blanks >= 3 ? 1 : blanks;
                result.Append('\n', keptBlanks + 1);
            }

            blanks = 0;
            result.Append(trimmed);
        }

        return result.ToString();
    }

    private static string Shorten(string text, int maxLength)
    {
        var kept = 0;
        while (kept < text.Length && StringInfo.GetNextTextElementLength(text.AsSpan(kept)) is var next && kept + next <= maxLength)
            kept += next;
        return text[..kept].TrimEnd(TrailingSpace).TrimEnd('\n');
    }
}
