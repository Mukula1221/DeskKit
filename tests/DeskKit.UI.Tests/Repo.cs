using Avalonia.Media.Imaging;
using DeskKit.Core.Storage;

namespace DeskKit.UI.Tests;

internal static class Repo
{
    public static string Root { get; } = FindRoot();

    /// <summary>把畫出來的圖存成 artifacts/looks/ 底下的檔案，給人打開來看。</summary>
    public static void SaveLook(Bitmap picture, string file)
    {
        // 先寫好再換掉，不直接寫進去：同時執行兩份測試時存的是同一個檔案，後來的會因為檔案正在用而失敗
        using var png = new MemoryStream();
        picture.Save(png, PngBitmapEncoderOptions.Default);
        AtomicFile.Write(Path.Combine(Root, "artifacts", "looks", file), png.ToArray());
    }

    private static string FindRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "DeskKit.slnx")))
            folder = folder.Parent ?? throw new DirectoryNotFoundException("找不到 DeskKit.slnx，無法定位 repo 根目錄。");
        return folder.FullName;
    }
}
