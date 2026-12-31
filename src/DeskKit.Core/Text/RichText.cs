namespace DeskKit.Core.Text;

/// <summary>
/// 一段要顯示的文字區塊。只有這幾種：<see cref="RichParagraph"/>、<see cref="RichHeading"/>、<see cref="RichList"/>、
/// <see cref="RichQuote"/>、<see cref="RichCode"/>、<see cref="RichTable"/>、<see cref="RichRule"/>、<see cref="RichImage"/>、<see cref="RichVideo"/>。
/// </summary>
/// <remarks>
/// 外面來的文字（Markdown、純文字、說明文件）先轉成這些區塊，畫面只認得這幾種，所以畫不出網頁，也不會執行程式。
/// 圖片只收已經解開的像素，不收圖檔，也不收網址。
/// 物件不可變，可以從多個執行緒讀取。
/// </remarks>
public abstract record RichBlock;

/// <summary>一個段落。</summary>
/// <param name="Spans">段落裡的文字、連結和換行。</param>
public sealed record RichParagraph(IReadOnlyList<RichSpan> Spans) : RichBlock;

/// <summary>標題。和段落一樣，只是字比較粗。</summary>
/// <param name="Spans">標題的文字和連結。</param>
public sealed record RichHeading(IReadOnlyList<RichSpan> Spans) : RichBlock;

/// <summary>清單。</summary>
/// <param name="IsOrdered">true 是有編號的清單，false 是前面一個點。</param>
/// <param name="Start">有編號的清單從幾號開始。</param>
/// <param name="Items">每一項是一組區塊。</param>
public sealed record RichList(bool IsOrdered, int Start, IReadOnlyList<IReadOnlyList<RichBlock>> Items) : RichBlock;

/// <summary>引言，左邊有一條直線。</summary>
/// <param name="Blocks">引言裡的區塊。</param>
public sealed record RichQuote(IReadOnlyList<RichBlock> Blocks) : RichBlock;

/// <summary>程式碼，用等寬字型原樣顯示。</summary>
/// <param name="Text">程式碼，換行是 <c>\n</c>。</param>
public sealed record RichCode(string Text) : RichBlock;

/// <summary>表格。</summary>
/// <param name="Rows">每一列的每一格。每一列的格數可以不一樣，少的當成空的。</param>
/// <param name="HasHeader">第一列是標題列，用粗體。</param>
public sealed record RichTable(IReadOnlyList<IReadOnlyList<IReadOnlyList<RichSpan>>> Rows, bool HasHeader) : RichBlock;

/// <summary>分隔線。</summary>
public sealed record RichRule : RichBlock;

/// <summary>圖片，已經解開成像素。</summary>
/// <remarks>
/// 圖檔的格式很複雜，解開別人給的圖檔有風險，所以這裡不收圖檔。解開要在不怕出事的地方做，例如沙箱裡的程式。
/// </remarks>
/// <param name="Text">替代文字，給報讀程式念。沒有的話是空字串。</param>
/// <param name="Width">寬，幾個像素。</param>
/// <param name="Height">高，幾個像素。</param>
/// <param name="Pixels">
/// 從左上角開始，一列一列排。每個像素 4 bytes，順序是藍、綠、紅、透明度，顏色沒有先乘上透明度。
/// 長度要剛好是 <c>Width * Height * 4</c>，不對的話不會顯示。
/// </param>
public sealed record RichImage(string Text, int Width, int Height, ReadOnlyMemory<byte> Pixels) : RichBlock
{
    /// <summary>程式自己認這是哪一張用的，畫面不顯示。</summary>
    public string? Key { get; init; }
}

/// <summary>影片的位置，畫成一塊有播放圖示的方塊。只有名稱，怎麼播由程式決定。</summary>
/// <param name="Text">顯示在方塊裡的名稱，通常是檔名。</param>
public sealed record RichVideo(string Text) : RichBlock
{
    /// <summary>程式自己認這是哪一部用的，畫面不顯示。</summary>
    public string? Key { get; init; }
}

/// <summary>文字的樣式，可以組合。</summary>
[Flags]
public enum RichStyle
{
    /// <summary>一般文字。</summary>
    None = 0,

    /// <summary>粗體。</summary>
    Bold = 1,

    /// <summary>斜體。</summary>
    Italic = 2,

    /// <summary>刪除線。</summary>
    Strikethrough = 4,

    /// <summary>行內程式碼，用等寬字型。</summary>
    Code = 8,
}

/// <summary>段落裡的一小段：<see cref="RichTextSpan"/>、<see cref="RichLink"/> 或 <see cref="RichLineBreak"/>。</summary>
public abstract record RichSpan;

/// <summary>一段文字。</summary>
/// <param name="Text">文字，不含換行。</param>
/// <param name="Style">樣式。</param>
public sealed record RichTextSpan(string Text, RichStyle Style = RichStyle.None) : RichSpan;

/// <summary>可以點的連結。用 <see cref="RichLinks.TryCreate"/> 建立目標，才確定是 <c>https</c> 或 <c>http</c> 的完整網址。</summary>
/// <param name="Text">顯示的文字。</param>
/// <param name="Target">按下去要打開的網址。</param>
public sealed record RichLink(string Text, Uri Target) : RichSpan;

/// <summary>段落裡換行。</summary>
public sealed record RichLineBreak : RichSpan;
