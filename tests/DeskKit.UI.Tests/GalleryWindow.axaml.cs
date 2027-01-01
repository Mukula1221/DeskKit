using Avalonia.Controls;
using Avalonia.Media;
using DeskKit.UI.Look;

namespace DeskKit.UI.Tests;

/// <summary>把 DeskKit.UI 的所有樣式，和會跟著配色的 Fluent 控制項，放在同一個視窗。</summary>
internal sealed partial class GalleryWindow : Window, IDisposable
{
    public GalleryWindow()
    {
        InitializeComponent();
        Look = new LookManager(this);

        // 選到的是有數字的子項目，選到時數字的顏色也會檢查到
        var work = new SideNavItem("work", "工作") { Count = 3 };
        Nav.Items =
        [
            new SideNavItem("all", "全部筆記") { Icon = (Geometry?)Resources["NotesIcon"], Count = 12, HighlightsCount = true, Area = SideNavArea.Top },
            new SideNavItem("folders", "資料夾") { IsGroup = true, Children = { work, new("life", "生活") } },
            new SideNavItem("archive", "封存") { Icon = (Geometry?)Resources["ArchiveIcon"] },
            new SideNavItem("chat", "聊天紀錄") { Icon = (Geometry?)Resources["ChatIcon"], Area = SideNavArea.Bottom },
        ];
        Nav.SelectedItem = work;

        // 預設 5 秒會關掉，檢查可讀性要看得到
        Bar.ShowFor = TimeSpan.FromDays(1);
        Bar.Show("已封存「週末買菜」", "復原", () => { });
    }

    public LookManager Look { get; }

    public void Dispose() => Close();
}
