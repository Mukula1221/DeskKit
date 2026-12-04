using Contract;
using DeskKit.Core.Plugins;

namespace DeskKit.Core.Tests.ReadmeExamples;

public class LoadPlugins : ReadmeExample
{
    private readonly PluginSandbox _box = new();

    // 範例寫的 AppContext 會用到這裡的，才會載入測試準備的插件
    private FakeAppContext AppContext => new(_box.Path);

    private void Run()
    {
        #region README
        var plugins = new PluginLoader<IGreeter>().LoadAll(Path.Combine(AppContext.BaseDirectory, "plugins"));
        foreach (var (folder, greeter, error) in plugins)
        {
            if (greeter is null)
            {
                Console.WriteLine(error!.Message); // 寫了是哪個資料夾、哪裡有問題
                continue;
            }

            try
            {
                Console.WriteLine($"{folder}：{greeter.Greet()}");
            }
            catch (Exception ex)
            {
                // 插件可能丟任何例外，一個插件壞掉不能讓整支程式結束
                Console.WriteLine($"{folder} 執行失敗：{ex.Message}");
            }
        }
        #endregion
    }

    [Fact]
    public void Example_UsesGoodPlugins_AndSurvivesBadOnes()
    {
        _box.Install("Greeter", "Good");
        Directory.CreateDirectory(Path.Combine(_box.Plugins, "Empty"));

        // Helper 到呼叫 Greet 的時候才載入，所以 LoadAll 會成功，呼叫的時候才丟例外。
        // 不能改成刪掉 Helper.dll：測試專案自己也有一份，插件會改用那一份，就不會失敗了
        File.WriteAllText(Path.Combine(_box.Install("Greeter", "Incomplete"), "Helper.dll"), "壞掉了");

        Run();

        Assert.Equal(3, Console.Printed.Count);
        Assert.Contains("Empty.dll", Console.Printed[0]);
        Assert.StartsWith("Good：Greeter", Console.Printed[1]);
        Assert.StartsWith("Incomplete", Console.Printed[2]);
        Assert.Contains("Helper", Console.Printed[2]);
    }

    private sealed record FakeAppContext(string BaseDirectory);
}
