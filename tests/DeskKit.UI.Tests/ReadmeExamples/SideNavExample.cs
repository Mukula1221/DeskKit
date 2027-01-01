using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using DeskKit.UI;

namespace MyApp;

// 筆記程式左邊的選單。視窗裡這樣放：<ui:SideNav Items="{Binding Menu.Items}" SelectedItem="{Binding Menu.Selected}" />
internal sealed class NotesMenu : ObservableObject
{
    private SideNavItem? _selected;

    public NotesMenu()
    {
        // 圖示是線條，照 24x24 的座標畫
        All = new SideNavItem("all", "全部筆記")
        {
            Icon = Geometry.Parse("M6 3h9l4 4v14H6z M9 11h7 M9 15h7"), Area = SideNavArea.Top,
        };
        Folders = new SideNavItem("folders", "資料夾") { IsGroup = true, Children = { new("work", "工作"), new("life", "生活") } };
        Items =
        [
            All,
            Folders,
            new("archive", "封存") { Icon = Geometry.Parse("M3 4h18v4H3z M5 8v12h14V8 M10 12h4") },
            new("settings", "設定") { Icon = Geometry.Parse("M12 8.5a3.5 3.5 0 1 0 0 7a3.5 3.5 0 1 0 0-7z M12 2.5v3 M12 18.5v3 M2.5 12h3 M18.5 12h3"), Area = SideNavArea.Bottom },
        ];
        _selected = All;
    }

    public SideNavItem All { get; }

    public SideNavItem Folders { get; }

    // 要用 ObservableCollection，加減列才會馬上顯示
    public ObservableCollection<SideNavItem> Items { get; }

    // 使用者點了別的列，或用鍵盤移動，選單都會改這裡
    public SideNavItem? Selected
    {
        get => _selected;
        set => SetProperty(ref _selected, value);
    }

    // 數字是 0 的資料夾不顯示數字
    public void ShowCounts(IReadOnlyDictionary<string, int> notesInFolder)
    {
        foreach (var folder in Folders.Children)
            folder.Count = notesInFolder.GetValueOrDefault(folder.Key);
        All.Count = Folders.Count = notesInFolder.Values.Sum();
    }
}
