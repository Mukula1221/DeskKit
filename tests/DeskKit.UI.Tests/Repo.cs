namespace DeskKit.UI.Tests;

internal static class Repo
{
    public static string Root { get; } = FindRoot();

    /// <summary>放畫出來的圖的資料夾，不存在就建立。</summary>
    public static string LooksFolder => Directory.CreateDirectory(Path.Combine(Root, "artifacts", "looks")).FullName;

    private static string FindRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "DeskKit.slnx")))
            folder = folder.Parent ?? throw new DirectoryNotFoundException("找不到 DeskKit.slnx，無法定位 repo 根目錄。");
        return folder.FullName;
    }
}
