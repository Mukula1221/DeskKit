using System.Diagnostics;

namespace Architecture.Tests;

/// <summary><c>samples/DeskKitSample</c> 也是 <c>dotnet new</c> 的範本，短名稱是 <c>deskkit-app</c>。</summary>
public sealed class TemplateTests : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(2);

    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("deskkit-template-");

    public void Dispose() => _temp.Delete(recursive: true);

    // 範本裝在測試自己的設定資料夾，不會出現在使用者的 dotnet new 清單裡
    private string Hive => Path.Combine(_temp.FullName, "hive");

    [Fact]
    public void NewProject_IsRenamed_AndUsesTheGivenPackages()
    {
        Dotnet("new", "install", Path.Combine(DependencyTests.RepoRoot(), "samples", "DeskKitSample"));

        var given = New("MyTool", "--deskkit-packages", "../packs");
        var byDefault = New("OtherTool");

        Assert.True(File.Exists(Path.Combine(given, "MyTool.csproj")));
        Assert.Empty(FilesMentioning(given, "DeskKitSample"));
        // 系統通知的登記名稱，和範例一樣的話，兩支程式的通知設定會混在一起
        Assert.Empty(FilesMentioning(given, "DeskKit.Sample"));
        var config = File.ReadAllText(Path.Combine(given, "nuget.config"));
        Assert.Contains("value=\"../packs\"", config, StringComparison.Ordinal);
        Assert.DoesNotContain("../../artifacts", config, StringComparison.Ordinal);
        Assert.Contains("value=\"../deskkit/artifacts/packages\"", File.ReadAllText(Path.Combine(byDefault, "nuget.config")), StringComparison.Ordinal);
        // 產生的專案編譯時也不能送匿名統計給 Avalonia
        Assert.Contains("<Target Name=\"AvaloniaStats\" />", File.ReadAllText(Path.Combine(given, "Directory.Build.targets")), StringComparison.Ordinal);
    }

    private string New(string name, params string[] options)
    {
        var output = Path.Combine(_temp.FullName, name);
        Dotnet(["new", "deskkit-app", "-n", name, "-o", output, "--no-update-check", .. options]);
        return output;
    }

    private static string[] FilesMentioning(string folder, string text) =>
        [.. Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Where(file => Path.GetFileName(file).Contains(text, StringComparison.Ordinal) || File.ReadAllText(file).Contains(text, StringComparison.Ordinal))
            .Select(file => Path.GetRelativePath(folder, file))];

    private void Dotnet(params string[] arguments)
    {
        // dotnet test 會把自己用的 dotnet 放在 DOTNET_HOST_PATH，直接執行測試時才從 PATH 找
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        start.ArgumentList.Add("--debug:custom-hive");
        start.ArgumentList.Add(Hive);
        start.Environment["DOTNET_NOLOGO"] = "1";
        start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Process.Start 回傳 null");
        var output = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var error = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        if (!process.WaitForExit(Patience))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail($"dotnet {string.Join(' ', arguments)} 超過 {Patience.TotalMinutes} 分鐘沒結束");
        }

        Assert.True(process.ExitCode == 0, $"dotnet {string.Join(' ', arguments)} 失敗：{output.Result}{error.Result}");
    }
}
