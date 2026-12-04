using DeskKit.Core.Storage;

namespace DeskKit.Core.Tests.ReadmeExamples;

public class SaveSettings : ReadmeExample
{
    private void Run()
    {
        #region README
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyApp");
        var log = new FileLog(Path.Combine(folder, "logs"), TimeProvider.System);
        var settings = new JsonStore<Settings>(Path.Combine(folder, "settings.json"), new Settings("小明", 0));

        if (settings.WasBroken)
            log.Write("設定", "設定檔壞了，改用預設值。舊的內容留在 settings.broken.json");

        settings.Update(old => old with { Starts = old.Starts + 1 });
        Console.WriteLine($"{settings.Current.Name}，這是第 {settings.Current.Starts} 次啟動");
        #endregion
    }

    #region README
    sealed record Settings(string Name, int Starts);
    #endregion

    [Fact]
    public void Example_KeepsTheSettings_AndLogsABrokenFile()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyApp");

        Run();
        Run();
        File.WriteAllText(Path.Combine(folder, "settings.json"), "壞掉了");
        Run();

        Assert.Equal(["小明，這是第 1 次啟動", "小明，這是第 2 次啟動", "小明，這是第 1 次啟動"], Console.Printed);
        Assert.Equal("壞掉了", File.ReadAllText(Path.Combine(folder, "settings.broken.json")));
        Assert.Contains("設定檔壞了", File.ReadAllText(Assert.Single(Directory.GetFiles(Path.Combine(folder, "logs")))));
    }
}
