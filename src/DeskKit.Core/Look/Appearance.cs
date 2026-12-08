namespace DeskKit.Core.Look;

/// <summary>畫面的風格，決定清單怎麼排。</summary>
public enum LookStyle
{
    /// <summary>每一列是一張卡片，標題在上，內容在下。</summary>
    Cards,

    /// <summary>沒有卡片，列和列之間只有分隔線。</summary>
    Lines,

    /// <summary>標題和內容放在同一行，一個畫面能看到最多列。</summary>
    Compact,
}

/// <summary>畫面用淺色還是深色。</summary>
public enum ColorMode
{
    /// <summary>跟著程式目前的明暗。程式沒有另外指定的話，就是跟著作業系統。</summary>
    System,

    /// <summary>一律淺色。</summary>
    Light,

    /// <summary>一律深色。</summary>
    Dark,
}

/// <summary>主題色。用在主要按鈕、選取的項目和焦點外框。</summary>
public enum AccentColor
{
    /// <summary>綠色。</summary>
    Teal,

    /// <summary>藍色。</summary>
    Blue,

    /// <summary>橘色。</summary>
    Coral,

    /// <summary>跟著 Windows「個人化 &gt; 色彩」選的主題色。對比不夠時會自動調深或調淺。</summary>
    System,

    /// <summary>紫色。</summary>
    Purple,
}

/// <summary>
/// 使用者選的外觀。放在 DeskKit.Core，設定檔才能存外觀，又不用依賴畫面函式庫。
/// 可以直接用 <see cref="Storage.JsonStore{T}"/> 存檔，也可以放在別的設定裡面。
/// </summary>
/// <remarks>不可變，可以從多個執行緒使用。</remarks>
/// <param name="Style">清單的風格。</param>
/// <param name="Mode">淺色、深色，或跟著系統。</param>
/// <param name="Accent">主題色。</param>
public sealed record Appearance(LookStyle Style, ColorMode Mode, AccentColor Accent)
{
    /// <summary>使用者還沒選過時用的外觀：卡片、跟著系統的明暗、跟著 Windows 的主題色。</summary>
    public static Appearance Default { get; } = new(LookStyle.Cards, ColorMode.System, AccentColor.System);
}
