using System.Xml.Linq;

namespace Architecture.Tests;

/// <summary>
/// 安全相關的編譯設定不能被關掉：有已知漏洞的套件要讓編譯失敗，套件只能從 nuget.org 來，範例的 DeskKit 只能從自己打包的資料夾來。
/// 關掉之後編譯照樣成功，沒有人會發現，所以用測試檢查。
/// </summary>
public class BuildSettingsTests
{
    private const string NugetOrg = "https://api.nuget.org/v3/index.json";

    // 每一個都要和這裡一樣。任何地方寫了別的值，都算關掉
    private static readonly Dictionary<string, string> Required = new()
    {
        ["TreatWarningsAsErrors"] = "true", ["NuGetAudit"] = "true", ["NuGetAuditMode"] = "all", ["NuGetAuditLevel"] = "low",
    };

    // 這些可以放過特定的警告，NU1901 到 NU1904 是有漏洞的套件
    private static readonly string[] WarningLists = ["NoWarn", "WarningsNotAsErrors", "MSBuildWarningsAsMessages", "MSBuildWarningsNotAsErrors"];

    [Fact]
    public void Repo_AndSample_KeepTheSecuritySettings()
    {
        var problems = FindProblems(Files());

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    // 拿真正的檔案，一次改壞一個地方。要改的文字不見了也算失敗，不然這個測試會什麼都沒檢查
    [Theory]
    [InlineData("Directory.Build.props", "<NuGetAudit>true</NuGetAudit>", "<NuGetAudit>false</NuGetAudit>")]
    [InlineData("Directory.Build.props", "<NuGetAudit>true</NuGetAudit>", "")]
    [InlineData("Directory.Build.props", "<NuGetAudit>true</NuGetAudit>", "<NuGetAudit Condition=\"'$(X)' != ''\">true</NuGetAudit>")]
    [InlineData("Directory.Build.props", "<NuGetAuditMode>all</NuGetAuditMode>", "<NuGetAuditMode>direct</NuGetAuditMode>")]
    [InlineData("Directory.Build.props", "<NuGetAuditLevel>low</NuGetAuditLevel>", "<NuGetAuditLevel>critical</NuGetAuditLevel>")]
    [InlineData("Directory.Build.props", "<TreatWarningsAsErrors>true</TreatWarningsAsErrors>", "<TreatWarningsAsErrors>false</TreatWarningsAsErrors>")]
    [InlineData("Directory.Build.props", "<TreatWarningsAsErrors>true</TreatWarningsAsErrors>", "")]
    [InlineData("Directory.Build.props", "<Nullable>enable</Nullable>", "<Nullable>enable</Nullable><NoWarn>$(NoWarn);NU1903</NoWarn>")]
    [InlineData("src/Directory.Build.props", "<Version>0.14.0</Version>", "<Version>0.14.0</Version><NuGetAudit>false</NuGetAudit>")]
    [InlineData("src/DeskKit.Core/DeskKit.Core.csproj", "<PropertyGroup>", "<PropertyGroup><TreatWarningsAsErrors>false</TreatWarningsAsErrors>")]
    [InlineData("src/DeskKit.UI/DeskKit.UI.csproj", "<PropertyGroup>", "<PropertyGroup><WarningsNotAsErrors>NU1901;NU1902</WarningsNotAsErrors>")]
    [InlineData("Directory.Packages.props", "<ItemGroup>", "<ItemGroup><NuGetAuditSuppress Include=\"https://github.com/advisories/GHSA-x\" />")]
    [InlineData("Directory.Build.targets", "<Target Name=\"AvaloniaStats\" />", "<PropertyGroup><NuGetAuditLevel>high</NuGetAuditLevel></PropertyGroup>")]
    [InlineData(".github/workflows/ci.yml", "run: dotnet build DeskKit.slnx", "run: dotnet build DeskKit.slnx -p:NuGetAudit=false")]
    [InlineData("samples/DeskKitSample/DeskKitSample.csproj", "<NuGetAudit>true</NuGetAudit>", "")]
    [InlineData("samples/DeskKitSample/DeskKitSample.csproj", "<NuGetAudit>true</NuGetAudit>", "<NuGetAudit>false</NuGetAudit>")]
    [InlineData("samples/DeskKitSample/DeskKitSample.csproj", "<NuGetAuditMode>all</NuGetAuditMode>", "<NuGetAuditMode>direct</NuGetAuditMode>")]
    [InlineData("samples/DeskKitSample/DeskKitSample.csproj", "<NuGetAuditLevel>low</NuGetAuditLevel>", "")]
    [InlineData("samples/DeskKitSample/DeskKitSample.csproj", "<TreatWarningsAsErrors>true</TreatWarningsAsErrors>", "")]
    [InlineData("samples/DeskKitSample/Directory.Build.props", "<Project>", "<Project><PropertyGroup><NuGetAudit>false</NuGetAudit></PropertyGroup>")]
    // 沒有 clear 的話，會加上每台電腦自己的套件來源，例如公司內部的
    [InlineData("nuget.config", "<clear />", "")]
    [InlineData("nuget.config", "<clear />", "<add key=\"other\" value=\"https://example.com/index.json\" /><clear />")]
    [InlineData("nuget.config", "</packageSources>", "<add key=\"other\" value=\"https://example.com/index.json\" /></packageSources>")]
    [InlineData("nuget.config", NugetOrg, "https://example.com/v3/index.json")]
    [InlineData("nuget.config", "<package pattern=\"*\" />", "")]
    [InlineData("nuget.config", "<packageSourceMapping>", "<auditSources><clear /></auditSources><packageSourceMapping>")]
    [InlineData("samples/DeskKitSample/nuget.config", "<packageSources>\n    <clear />", "<packageSources>")]
    [InlineData("samples/DeskKitSample/nuget.config", "<packageSourceMapping>\n    <clear />", "<packageSourceMapping>")]
    [InlineData("samples/DeskKitSample/nuget.config", "<package pattern=\"DeskKit.*\" />", "<package pattern=\"*\" />")]
    [InlineData("samples/DeskKitSample/nuget.config", "<package pattern=\"*\" />", "<package pattern=\"*\" /><package pattern=\"DeskKit.*\" />")]
    [InlineData("samples/DeskKitSample/nuget.config", NugetOrg, "https://example.com/v3/index.json")]
    [InlineData("samples/DeskKitSample/nuget.config", "value=\"../../artifacts/packages\"", "value=\"https://example.com/v3/index.json\"")]
    public void Check_CatchesSettingsThatAreTurnedOff(string file, string from, string to)
    {
        var files = Files();
        var broken = files[file].Replace(from, to);
        Assert.NotEqual(files[file], broken);

        files[file] = broken;

        Assert.Contains(FindProblems(files), p => p.StartsWith(file, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("tests/nuget.config")]
    [InlineData("src/DeskKit.Core/NuGet.Config")]
    public void Check_CatchesAnotherPackageConfiguration(string file)
    {
        // 裡面的資料夾有自己的 nuget.config，就會用那一個的來源
        var files = Files();
        files[file] = "<configuration />";

        Assert.Contains(FindProblems(files), p => p.StartsWith(file, StringComparison.Ordinal));
    }

    private static List<string> FindProblems(Dictionary<string, string> files)
    {
        var problems = new List<string>();
        foreach (var (file, text) in files)
        {
            if (file.EndsWith(".yml") || file.EndsWith(".rsp"))
            {
                // 命令列給的值比專案檔裡的優先
                problems.AddRange(Required.Keys.Concat(WarningLists).Where(text.Contains).Select(name => $"{file} 不能指定 {name}"));
            }
            else if (Path.GetFileName(file).Equals("nuget.config", StringComparison.OrdinalIgnoreCase))
            {
                problems.AddRange(FindPackageSourceProblems(file, XDocument.Parse(text).Root!));
            }
            else
            {
                problems.AddRange(FindWeakerValues(file, XDocument.Parse(text)));
            }
        }

        // 範例用不到 repo 的設定，所以自己要有一份
        foreach (var file in new[] { "Directory.Build.props", "samples/DeskKitSample/DeskKitSample.csproj" })
        {
            var always = XDocument.Parse(files[file]).Root!.Elements("PropertyGroup").Where(g => g.Attribute("Condition") is null)
                .Elements().Where(p => p.Attribute("Condition") is null).Select(p => p.Name.LocalName).ToList();
            problems.AddRange(Required.Where(r => !always.Contains(r.Key)).Select(r => $"{file} 要有 <{r.Key}>{r.Value}</{r.Key}>，而且不能有條件"));
        }

        return problems;
    }

    private static IEnumerable<string> FindWeakerValues(string file, XDocument project)
    {
        foreach (var element in project.Descendants())
        {
            var name = element.Name.LocalName;
            if (Required.TryGetValue(name, out var expected) && !element.Value.Trim().Equals(expected, StringComparison.OrdinalIgnoreCase))
                yield return $"{file} 的 {name} 要是 {expected}，現在是「{element.Value}」";
            if (WarningLists.Contains(name) && element.Value.Contains("NU19", StringComparison.OrdinalIgnoreCase))
                yield return $"{file} 的 {name} 放過了有漏洞的套件：{element.Value}";
            if (name == "NuGetAuditSuppress")
                yield return $"{file} 放過了一個漏洞：{(string?)element.Attribute("Include")}";
        }
    }

    private static IEnumerable<string> FindPackageSourceProblems(string file, XElement config)
    {
        (Dictionary<string, string> Sources, Dictionary<string, string> Patterns)? expected = file switch
        {
            "nuget.config" => (new() { ["nuget.org"] = NugetOrg }, new() { ["nuget.org"] = "*" }),
            "samples/DeskKitSample/nuget.config" => (
                new() { ["nuget.org"] = NugetOrg, ["deskkit"] = "../../artifacts/packages" }, new() { ["nuget.org"] = "*", ["deskkit"] = "DeskKit.*" }),
            _ => null,
        };
        if (expected is not var (sources, patterns))
        {
            yield return $"{file} 會蓋掉最上層的 nuget.config，不能有";
            yield break;
        }

        var sourceSection = config.Element("packageSources");
        if (sourceSection?.Elements().FirstOrDefault()?.Name.LocalName != "clear")
            yield return $"{file} 的 packageSources 第一個要是 <clear />，不然會加上這台電腦自己的來源";
        if (!IsSame(sourceSection?.Elements("add").Select(a => ((string)a.Attribute("key")!, (string)a.Attribute("value")!)), sources))
            yield return $"{file} 的套件來源只能有 {string.Join("、", sources.Values)}";

        var mapping = config.Element("packageSourceMapping");
        if (!IsSame(mapping?.Elements("packageSource").SelectMany(s => s.Elements("package").Select(p => ((string)s.Attribute("key")!, (string)p.Attribute("pattern")!))), patterns))
            yield return $"{file} 的 packageSourceMapping 要限制每個來源可以裝什麼：{string.Join("、", patterns)}";
        if (sources.Count > 1 && mapping?.Elements().FirstOrDefault()?.Name.LocalName != "clear")
            yield return $"{file} 的 packageSourceMapping 第一個要是 <clear />，不然會加上這台電腦自己的規則";

        // auditSources 是另外指定去哪裡查漏洞，指到沒有資料的地方就等於關掉
        foreach (var section in config.Elements().Where(e => e.Name.LocalName is not ("packageSources" or "packageSourceMapping" or "config")))
            yield return $"{file} 不能有 {section.Name.LocalName}";
    }

    private static bool IsSame(IEnumerable<(string Key, string Value)>? actual, Dictionary<string, string> expected) =>
        actual is not null && actual.Order().SequenceEqual(expected.Select(e => (e.Key, e.Value)).Order());

    // 所有會影響編譯和套件來源的檔案，路徑用 / 分開
    private static Dictionary<string, string> Files()
    {
        var root = DependencyTests.RepoRoot();
        var files = Directory.GetFiles(root)
            .Concat(new[] { "src", "tests", "samples", ".github" }.SelectMany(folder => DependencyTests.FilesIn(folder)))
            .Where(f => Path.GetExtension(f).ToLowerInvariant() is ".csproj" or ".props" or ".targets" or ".config" or ".yml" or ".rsp")
            .ToDictionary(f => Path.GetRelativePath(root, f).Replace('\\', '/'), f => File.ReadAllText(f).ReplaceLineEndings("\n"));

        // 找的方法壞了的話，會變成什麼都沒檢查
        Assert.Contains("src/DeskKit.Core/DeskKit.Core.csproj", files.Keys);
        Assert.Contains(".github/workflows/ci.yml", files.Keys);
        return files;
    }
}
