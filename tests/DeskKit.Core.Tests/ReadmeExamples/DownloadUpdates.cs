using System.Text;
using System.Text.Json;
using DeskKit.Core.Updates;

namespace DeskKit.Core.Tests.ReadmeExamples;

// 範例會連網路，只檢查編譯得過。Downloader 和 SignatureCheck 的行為由各自的測試檢查
public class DownloadUpdates : ReadmeExample
{
    private static readonly ReadOnlyMemory<byte>[] TrustedKeys = [];

    public async Task RunAsync()
    {
        #region README
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyApp", "downloads");
        Directory.CreateDirectory(folder);
        using var downloader = new Downloader(TimeProvider.System, "MyApp/1.2.0");

        // 更新清單和簽章都很小，整份抓進記憶體。TrustedKeys 是寫在程式裡的公鑰
        var list = await downloader.GetBytesAsync(new Uri("https://example.com/releases/update.json"), 256 * 1024, TimeSpan.FromSeconds(30));
        var signature = Convert.FromBase64String(Encoding.ASCII.GetString(
            await downloader.GetBytesAsync(new Uri("https://example.com/releases/update.json.sig"), 1024, TimeSpan.FromSeconds(30))));
        if (!SignatureCheck.IsValid(list, signature, TrustedKeys))
        {
            Console.WriteLine("更新清單沒有正確的簽章，不用");
            return;
        }

        // 大小和 SHA-256 從簽過章的清單拿，檔案本身不用另外簽
        using var update = JsonDocument.Parse(list);
        var file = update.RootElement.GetProperty("file").GetString()!;
        try
        {
            await downloader.DownloadFileAsync(
                new Uri($"https://example.com/releases/{file}"),
                Path.Combine(folder, file),
                update.RootElement.GetProperty("size").GetInt64(),
                Convert.FromHexString(update.RootElement.GetProperty("sha256").GetString()!),
                TimeSpan.FromMinutes(5));
        }
        catch (DownloadException ex) when (ex.Failure == DownloadFailure.Network)
        {
            // 留著 .part，下次接著下載
            Console.WriteLine("連不上，之後再試");
        }
        #endregion
    }
}
