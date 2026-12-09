using System.Text.Json;
using System.Xml.Linq;

namespace DeskKit.UI.Tests;

/// <summary>編譯時不能把統計送給 Avalonia。升級 Avalonia 之後 target 換了名稱，這裡會失敗。</summary>
public sealed class BuildStatisticsTests
{
    // 範例自己也要有一份，用 dotnet new deskkit-app 產生的專案才會帶著
    [Theory]
    [InlineData("Directory.Build.targets")]
    [InlineData("samples/DeskKitSample/Directory.Build.targets")]
    public void EveryTargetOfTheStatisticsPackage_IsReplacedByAnEmptyOne(string file)
    {
        var replaced = XDocument.Load(Path.Combine(Repo.Root, file)).Descendants("Target").ToList();

        var fromThePackage = PackageFiles("Avalonia.BuildServices").Where(f => f.EndsWith(".targets") || f.EndsWith(".props"))
            .SelectMany(f => XDocument.Load(f).Descendants().Where(e => e.Name.LocalName == "Target"))
            .Select(t => (string)t.Attribute("Name")!).Distinct().ToList();

        Assert.NotEmpty(fromThePackage);
        Assert.All(fromThePackage, name =>
        {
            var target = Assert.Single(replaced, t => (string?)t.Attribute("Name") == name);
            Assert.True(target.IsEmpty && target.Attributes().Count() == 1, $"{name} 不是空的，編譯時還是會執行。");
        });
    }

    // 從還原的結果找，才會是編譯真正用到的那個版本
    private static List<string> PackageFiles(string package)
    {
        var assetsFile = Path.Combine(Repo.Root, "tests", "DeskKit.UI.Tests", "obj", "project.assets.json");
        using var assets = JsonDocument.Parse(File.ReadAllText(assetsFile));
        var library = assets.RootElement.GetProperty("libraries").EnumerateObject().Single(l => l.Name.StartsWith(package + "/")).Value;
        var folder = assets.RootElement.GetProperty("packageFolders").EnumerateObject()
            .Select(f => Path.Combine(f.Name, library.GetProperty("path").GetString()!)).First(Directory.Exists);
        return library.GetProperty("files").EnumerateArray().Select(f => Path.Combine(folder, f.GetString()!)).ToList();
    }
}
