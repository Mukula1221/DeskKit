using Avalonia.Controls;

namespace DeskKit.UI;

/// <summary>拖動的列放在目標的哪裡。</summary>
public enum SideNavPlace
{
    /// <summary>目標的前面。目標在群組裡的話，也會在那個群組裡。</summary>
    Before,

    /// <summary>目標的後面。目標是群組的話，是整個群組的後面，不在群組裡。</summary>
    After,

    /// <summary>目標是群組，放在裡面的最後。</summary>
    Into,
}

/// <summary>使用者把一列，或選起來的好幾列，拖到別的地方放開了。</summary>
/// <param name="Items">拖動的列，由上到下。群組一次只會有一個。</param>
/// <param name="Target">放在哪一列旁邊或裡面，不會是 <paramref name="Items"/> 裡的。</param>
/// <param name="Place">放在目標的哪裡。拖動群組時不會是 <see cref="SideNavPlace.Into"/>。</param>
public sealed record SideNavDrop(IReadOnlyList<SideNavItem> Items, SideNavItem Target, SideNavPlace Place);

/// <summary>使用者改好名稱了。</summary>
/// <param name="Item">改名的那一列，<see cref="SideNavItem.Text"/> 還是原本的。</param>
/// <param name="Text">打的名稱，前後沒有空白，不是空的，也和原本的不一樣。</param>
public sealed record SideNavRename(SideNavItem Item, string Text);

/// <summary>使用者要打開選單：按右鍵、按選單鍵，或用手指長按後放開。</summary>
/// <param name="Item">在哪一列打開的。</param>
/// <param name="Items">要對哪些列做事，由上到下。在選起來的其中一列打開時是全部選起來的，不然只有 <paramref name="Item"/>。</param>
/// <param name="Row">畫面上的那一列，選單打開在它旁邊。可能在群組的小視窗裡。</param>
/// <param name="AtPointer">選單打開在滑鼠或手指的位置。用鍵盤的是 false。</param>
public sealed record SideNavMenuRequest(SideNavItem Item, IReadOnlyList<SideNavItem> Items, Control Row, bool AtPointer);
