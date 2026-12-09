using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Architecture.Tests;

public class DependencyTests
{
    internal sealed record Allowed(string[] Projects, string[] Packages);

    // 表裡列了還沒建立的專案是故意的：只檢查 src/ 底下真的存在的專案
    internal static readonly Dictionary<string, Allowed> Table = new()
    {
        ["DeskKit.Forms"] = new([], []),
        ["DeskKit.Core"] = new([], []),
        ["DeskKit.Platform"] = new(["DeskKit.Core"], ["Microsoft.Win32.SystemEvents"]),
        ["DeskKit.UI"] = new(
            ["DeskKit.Core", "DeskKit.Forms"],
            ["Avalonia", "Avalonia.Themes.Fluent", "Avalonia.Labs.Notifications", "CommunityToolkit.Mvvm"]),
        ["DeskKit.Updates"] = new(["DeskKit.Core"], ["Velopack"]),
    };

    // 這個檔案是唯一可以寫出產品名稱的地方
    private static readonly string[] ForbiddenNames = ["DeskNotifier", "Desk Notifier", "Mattermost", "Mail2000"];

    private static readonly Regex FixedVersion = new(@"^\d+(\.\d+){1,3}$", RegexOptions.Compiled);

    internal static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "DeskKit.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("找不到 DeskKit.slnx，無法定位 repo 根目錄。");
    }

    private static IEnumerable<string> LibraryProjectFiles() =>
        Directory.EnumerateFiles(Path.Combine(RepoRoot(), "src"), "*.csproj", SearchOption.AllDirectories);

    // 別的測試同時在執行，會在自己的 bin 裡暫時放讀不到的資料夾和連結，碰到了要跳過，不能失敗
    private static readonly EnumerationOptions AllFolders = new()
    {
        RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint,
    };

    internal static IEnumerable<string> ProductFiles(string folder) =>
        FilesIn(folder).Where(f => f.EndsWith(".cs") || f.EndsWith(".axaml") || f.EndsWith(".md"));

    internal static IEnumerable<string> FilesIn(string folder) =>
        !Directory.Exists(Path.Combine(RepoRoot(), folder))
            ? []
            : Directory.EnumerateFiles(Path.Combine(RepoRoot(), folder), "*", AllFolders)
                .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                         && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"));

    // 回傳這個專案違反表格的地方，沒問題就是空的
    internal static IReadOnlyList<string> FindViolations(string projectName, string csprojXml)
    {
        if (!Table.TryGetValue(projectName, out var allowed))
            return [$"{projectName} 不在 DependencyTests 的表格裡，新增專案要先登記它可以用什麼。"];

        var doc = XDocument.Parse(csprojXml);
        var problems = new List<string>();

        foreach (var r in doc.Descendants("ProjectReference"))
        {
            var include = (string?)r.Attribute("Include") ?? "";
            var name = Path.GetFileNameWithoutExtension(include.Replace('\\', '/'));
            if (!allowed.Projects.Contains(name))
                problems.Add($"{projectName} 不可以參考專案 {name}");
        }

        foreach (var r in doc.Descendants("PackageReference"))
        {
            var name = (string?)r.Attribute("Include") ?? "";
            if (!allowed.Packages.Contains(name))
                problems.Add($"{projectName} 不可以安裝套件 {name}");
        }

        return problems;
    }

    // 回傳版本寫得不固定的套件
    internal static IReadOnlyList<string> FindFloatingVersions(string propsXml) =>
        XDocument.Parse(propsXml).Descendants().Where(e => e.Name.LocalName is "PackageVersion" or "PackageReference")
            .Select(p => (Name: (string?)p.Attribute("Include") ?? "", Version: (string?)p.Attribute("Version") ?? ""))
            .Where(p => !FixedVersion.IsMatch(p.Version))
            .Select(p => $"{p.Name} 的版本 \"{p.Version}\" 不是固定版本")
            .ToList();

    [Fact]
    public void EveryProject_UsesOnlyWhatItMay()
    {
        var files = LibraryProjectFiles().ToList();
        Assert.NotEmpty(files);

        // 沒登記的專案由 EveryProject_IsInTheTable 負責回報
        var problems = files
            .Where(f => Table.ContainsKey(Path.GetFileNameWithoutExtension(f)))
            .SelectMany(f => FindViolations(Path.GetFileNameWithoutExtension(f), File.ReadAllText(f)))
            .ToList();

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void EveryProject_IsInTheTable()
    {
        var files = LibraryProjectFiles().ToList();
        Assert.NotEmpty(files);

        var missing = files.Select(Path.GetFileNameWithoutExtension).Where(n => !Table.ContainsKey(n!)).ToList();

        Assert.True(missing.Count == 0, $"這些專案沒有登記在表格裡：{string.Join("、", missing)}");
    }

    [Fact]
    public void Check_CatchesAForbiddenProjectReference()
    {
        const string xml = """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup><ProjectReference Include="..\DeskKit.UI\DeskKit.UI.csproj" /></ItemGroup>
            </Project>
            """;

        var problems = FindViolations("DeskKit.Core", xml);

        Assert.Single(problems);
        Assert.Contains("DeskKit.UI", problems[0]);
    }

    [Fact]
    public void Check_CatchesAForbiddenPackage()
    {
        const string xml = """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup><PackageReference Include="Avalonia" /></ItemGroup>
            </Project>
            """;

        var problems = FindViolations("DeskKit.Forms", xml);

        Assert.Single(problems);
        Assert.Contains("Avalonia", problems[0]);
    }

    [Fact]
    public void Check_AcceptsWhatTheTableAllows()
    {
        const string xml = """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <ProjectReference Include="../DeskKit.Core/DeskKit.Core.csproj" />
                <PackageReference Include="Microsoft.Win32.SystemEvents" />
              </ItemGroup>
            </Project>
            """;

        Assert.Empty(FindViolations("DeskKit.Platform", xml));
    }

    [Fact]
    public void Check_RejectsAProjectThatIsNotInTheTable()
    {
        Assert.Single(FindViolations("DeskKit.Unlisted", "<Project />"));
    }

    [Fact]
    public void Libraries_DoNotMentionAnyProduct()
    {
        var files = new[] { "src", "tests", "samples" }
            .SelectMany(ProductFiles)
            .Concat(Directory.GetFiles(RepoRoot(), "*.md"))
            .Where(f => Path.GetFileName(f) != nameof(DependencyTests) + ".cs")
            .ToList();
        Assert.NotEmpty(files);

        var hits = files
            .SelectMany(f =>
            {
                var text = File.ReadAllText(f);
                return ForbiddenNames
                    .Where(n => text.Contains(n, StringComparison.OrdinalIgnoreCase))
                    .Select(n => $"{Path.GetRelativePath(RepoRoot(), f)} 提到 {n}");
            })
            .ToList();

        Assert.True(hits.Count == 0, string.Join(Environment.NewLine, hits));
    }

    // 範例不用 repo 的 Directory.Packages.props，版本寫在自己的 csproj
    [Theory]
    [InlineData("Directory.Packages.props", "PackageVersion")]
    [InlineData("samples/DeskKitSample/DeskKitSample.csproj", "PackageReference")]
    public void Packages_HaveFixedVersions(string file, string element)
    {
        var xml = File.ReadAllText(Path.Combine(RepoRoot(), file));
        Assert.NotEmpty(XDocument.Parse(xml).Descendants(element));

        var problems = FindFloatingVersions(xml);

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Theory]
    [InlineData("*")]
    [InlineData("1.*")]
    [InlineData("[1.0,2.0)")]
    [InlineData("1.0.0-preview.1")]
    [InlineData("")]
    public void FixedVersionCheck_CatchesFloatingVersions(string version)
    {
        var xml = $"""<Project><ItemGroup><PackageVersion Include="X" Version="{version}" /></ItemGroup></Project>""";

        Assert.Single(FindFloatingVersions(xml));
        Assert.Single(FindFloatingVersions(xml.Replace("PackageVersion", "PackageReference")));
    }
}
