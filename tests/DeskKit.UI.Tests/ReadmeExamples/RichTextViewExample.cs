using DeskKit.Core.Text;
using DeskKit.UI;

namespace MyApp;

internal sealed class MessagePage
{
    // 右邊放 <ui:RichTextView x:Name="Body" />
    private readonly RichTextView _body = new();

    public MessagePage() => _body.LinkInvoked += (_, e) => AskThenOpen(e.Link.Target);

    public bool IsTruncated { get; private set; }

    public void Show(string text)
    {
        var cleaned = MultilineText.Clean(text, 200_000);
        _body.Blocks = PlainTextBlocks.Parse(cleaned.Text);

        // 是 true 的話，在內文下面寫「內文太長，只顯示前面一部分」
        IsTruncated = cleaned.IsTruncated;
    }

    // 開瀏覽器之前先問使用者，問的時候用 RichLinks.Display(link) 顯示網址
    private static void AskThenOpen(Uri link)
    {
    }
}
