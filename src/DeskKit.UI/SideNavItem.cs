using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace DeskKit.UI;

/// <summary>放在 <see cref="SideNav"/> 的哪一塊。塊和塊之間有一條線。</summary>
public enum SideNavArea
{
    /// <summary>中間，放不下時只有這一塊會捲動。</summary>
    Middle,

    /// <summary>固定在上面。</summary>
    Top,

    /// <summary>固定在下面。</summary>
    Bottom,
}

/// <summary>
/// <see cref="SideNav"/> 的一列：圖示、文字和右邊的數字。也可以是群組，底下有好幾列。
/// 屬性和 <see cref="Children"/> 改了，選單會馬上跟著變。不能跨執行緒：只在畫面執行緒建立和修改。
/// </summary>
public sealed class SideNavItem : ObservableObject
{
    private string _text;
    private Geometry? _icon;
    private int _count;
    private bool _isExpanded = true;

    /// <summary>建立一列。</summary>
    /// <param name="key">程式自己用來認這一列的代號，畫面上不會顯示。</param>
    /// <param name="text">這一列的文字。</param>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> 或 <paramref name="text"/> 是 null。</exception>
    public SideNavItem(string key, string text)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(text);
        Key = key;
        _text = text;
    }

    /// <summary>程式自己用來認這一列的代號，畫面上不會顯示。</summary>
    public string Key { get; }

    /// <summary>這一列的文字。太長的話結尾會用「…」截掉，滑鼠移上去看得到全部。</summary>
    /// <exception cref="ArgumentNullException">設成 null。</exception>
    public string Text
    {
        get => _text;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            SetProperty(ref _text, value);
        }
    }

    /// <summary>
    /// 線條圖示，照 24x24 的座標畫，用這一列的文字顏色。整個格子縮成 20x20 對準 16x16 的位置，四邊各留 2 的圖示剛好畫滿 16x16。線的粗細不跟著縮。
    /// null 就不顯示圖示。
    /// </summary>
    public Geometry? Icon
    {
        get => _icon;
        set => SetProperty(ref _icon, value);
    }

    /// <summary>右邊的數字，放在圓角標籤裡。0 和負數不顯示，看 <see cref="CountText"/>。群組展開的時候也不顯示，底下各列已經有了。</summary>
    public int Count
    {
        get => _count;
        set
        {
            if (SetProperty(ref _count, value))
            {
                OnPropertyChanged(nameof(CountText));
                OnPropertyChanged(nameof(BadgeText));
            }
        }
    }

    /// <summary>畫面上的數字：<see cref="Count"/> 是 0 或負數時是 null，1 到 999 是數字，超過 999 是 <c>999+</c>。</summary>
    public string? CountText => Count switch
    {
        <= 0 => null,
        > 999 => "999+",
        _ => Count.ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>疊在圖示上的數字，位置小，超過 99 是 <c>99+</c>。</summary>
    internal string? BadgeText => Count > 99 ? "99+" : CountText;

    /// <summary>true 的話，右邊的數字是主題色底，不是灰底。給選單裡最重要的那個數字用，例如全部未讀的數量。</summary>
    public bool HighlightsCount { get; init; }

    /// <summary>放在選單的哪一塊，預設是中間。群組底下的跟著群組。</summary>
    public SideNavArea Area { get; init; }

    /// <summary>
    /// true 的話是群組：名稱是一行小標題，<see cref="Children"/> 列在底下，不縮排。選單收成只剩圖示時，底下的不顯示，點群組的圖示打開小視窗來選。
    /// </summary>
    public bool IsGroup { get; init; }

    /// <summary>
    /// true 的話，使用者可以拖動，看 <see cref="SideNav.Dropped"/>。不是群組的也可以按 Ctrl 或 Shift 選起來，看 <see cref="SideNav.PickedItems"/>。
    /// 只有中間那一塊的有用，群組底下的也要自己設。
    /// </summary>
    public bool CanDrag { get; init; }

    /// <summary>群組有沒有展開。預設是 true。不是群組的沒有作用。</summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetProperty(ref _isExpanded, value);
    }

    /// <summary>群組底下的列。只畫一層，裡面的群組不會再展開。不是群組的不會顯示。</summary>
    public ObservableCollection<SideNavItem> Children { get; } = [];
}
