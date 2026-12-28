using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace DeskKit.UI;

/// <summary>
/// <see cref="SideNav"/> 的一列：圖示、文字、右邊的數字，底下可以有子項目。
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

    /// <summary>右邊的數字，放在圓角標籤裡。0 和負數不顯示，看 <see cref="CountText"/>。</summary>
    public int Count
    {
        get => _count;
        set
        {
            if (SetProperty(ref _count, value))
                OnPropertyChanged(nameof(CountText));
        }
    }

    /// <summary>畫面上的數字：<see cref="Count"/> 是 0 或負數時是 null，1 到 999 是數字，超過 999 是 <c>999+</c>。</summary>
    public string? CountText => Count switch
    {
        <= 0 => null,
        > 999 => "999+",
        _ => Count.ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>true 的話，右邊的數字是主題色底，不是灰底。給選單裡最重要的那個數字用，例如全部未讀的數量。</summary>
    public bool HighlightsCount { get; init; }

    /// <summary>子項目有沒有展開。預設是 true。沒有子項目時沒有作用。</summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetProperty(ref _isExpanded, value);
    }

    /// <summary>true 的話，這一列上面畫一條分隔線。</summary>
    public bool StartsGroup { get; init; }

    /// <summary>底下的子項目。<see cref="SideNav"/> 只畫一層，子項目自己的 <see cref="Children"/> 不會顯示。</summary>
    public ObservableCollection<SideNavItem> Children { get; } = [];
}
