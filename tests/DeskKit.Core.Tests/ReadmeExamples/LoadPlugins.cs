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
        var plugins = new PluginLoader<IGreeter>().LoadAll(Path.Combine(AppContext.BaseDirectory, "plugins"));
        foreach (var (folder, greeter, error) in plugins)
            Console.WriteLine(greeter is null ? error!.Message : $"{folder}：{greeter.Greet()}");
    }

    [Fact]
    public void Example_UsesGoodPlugins_AndExplainsBadOnes()
    {
        _box.Install("Greeter");
        Directory.CreateDirectory(Path.Combine(_box.Plugins, "Empty"));

        Run();

        Assert.Equal(2, Console.Printed.Count);
        Assert.Contains("Empty.dll", Console.Printed[0]);
        Assert.StartsWith("Greeter：", Console.Printed[1]);
    }

    private sealed record FakeAppContext(string BaseDirectory);
}
