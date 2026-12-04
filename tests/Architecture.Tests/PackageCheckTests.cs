using System.IO.Compression;
using System.Text;

namespace Architecture.Tests;

public class PackageCheckTests
{
    private const string Account = "wang.xiaoming";
    private const string Home = @"C:\Users\wang.xiaoming";
    private const string Repo = @"D:\我的 程式\deskkit";

    /// <summary>發布前的檢查。平常不會執行，因為要先打包，指令在 CONTRIBUTING.md。資料夾不存在會失敗，不會略過。</summary>
    [Fact(Explicit = true)]
    public void PackedPackages_AreReadyToPublish()
    {
        var root = DependencyTests.RepoRoot();
        var packages = Directory.GetFiles(Path.Combine(root, "artifacts", "packages"), "*.nupkg")
            .ToDictionary(f => Path.GetFileName(f), File.ReadAllBytes);

        var problems = PackageCheck.FindProblems(
            packages, Environment.UserName, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), root);

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void GoodPackages_HaveNoProblems() => Assert.Empty(Find(Packages()));

    [Theory]
    [InlineData(Account)]
    [InlineData("WANG.Xiaoming")]
    [InlineData(@"C:\Users\wang.xiaoming\x.cs")]
    [InlineData("c:/users/wang.xiaoming/x.cs")]
    [InlineData(@"D:\我的 程式\deskkit\src\x.cs")]
    [InlineData("d:/我的 程式/DeskKit/src/x.cs")]
    [InlineData(@"""D:\\我的 程式\\deskkit\\src""")]
    [InlineData(@"""D:\\\u6211\u7684 \u7A0B\u5F0F\\deskkit\\src""")]
    [InlineData("file:///D:/%E6%88%91%E7%9A%84%20%E7%A8%8B%E5%BC%8F/deskkit/src/x.cs")]
    public void PrivateText_IsFound_InUtf8AndUtf16(string text)
    {
        // 前面多一個 byte：DLL 裡的 UTF-16 文字不一定從偶數的位置開始
        byte[][] files = [[1, .. Encoding.UTF8.GetBytes(text)], [1, .. Encoding.Unicode.GetBytes(text)], [1, 2, .. Encoding.Unicode.GetBytes(text)]];

        foreach (var file in files)
        {
            var problems = Find(Packages("DeskKit.Core", p => p.Files["lib/net10.0/DeskKit.Core.dll"] = file));

            Assert.NotEmpty(problems);
            Assert.All(problems, p => Assert.Contains("lib/net10.0/DeskKit.Core.dll", p));
        }
    }

    [Fact]
    public void PrivateText_IsFound_InFileNames_AndInTheNuspec()
    {
        Assert.NotEmpty(Find(Packages("DeskKit.UI", p => p.Files[$"content/{Account}.txt"] = [])));
        Assert.NotEmpty(Find(Packages("DeskKit.UI", p => p.Description = $"{Account} 做的")));
    }

    [Fact]
    public void PathOfTheRepo_IsFound_OnMacOS()
    {
        var packages = Packages("DeskKit.Core", p => p.Files["lib/net10.0/DeskKit.Core.xml"] = Encoding.UTF8.GetBytes("/Volumes/Code/deskkit/src/x.cs"));

        Assert.Single(PackageCheck.FindProblems(packages, "someone", "/Users/someone", "/Volumes/Code/deskkit"));
    }

    [Fact]
    public void Pdb_IsFound_InItsOwnFile_AndInsideTheDll()
    {
        Assert.Contains("pdb", Assert.Single(Find(Packages("DeskKit.Core", p => p.Files["lib/net10.0/DeskKit.Core.pdb"] = [1]))));
        Assert.Contains("pdb", Assert.Single(Find(Packages("DeskKit.Core", p => p.Files["lib/net10.0/DeskKit.Core.dll"] = [1, .. "MPDB"u8, 2]))));
    }

    [Fact]
    public void Problems_DoNotRepeatThePrivateText()
    {
        // 結果會出現在公開的 CI log
        var problems = Find(Packages("DeskKit.Core", p => p.Files["lib/net10.0/DeskKit.Core.dll"] = Encoding.UTF8.GetBytes(Home + Repo)));

        var fileName = Assert.Single(Find(Packages("DeskKit.Core", p => p.Files["content/WANG.xiaoming.txt"] = [])));

        Assert.Equal(3, problems.Count);
        Assert.All([.. problems, fileName], p => Assert.DoesNotContain(Account, p, StringComparison.OrdinalIgnoreCase));
        Assert.All(problems, p => Assert.DoesNotContain("我的 程式", p));
    }

    [Theory]
    [InlineData("", Home, Repo)]
    [InlineData(Account, "", Repo)]
    [InlineData(Account, Home, "")]
    public void UnknownAccountOrFolder_IsAnError(string account, string home, string repo) =>
        Assert.ThrowsAny<ArgumentException>(() => PackageCheck.FindProblems(Packages(), account, home, repo));

    [Fact]
    public void EveryPackage_HasToBeThere_Once()
    {
        var missing = Packages();
        missing.Remove("DeskKit.Platform.0.1.0.nupkg");
        Assert.Contains("DeskKit.Platform", Assert.Single(Find(missing)));
        Assert.Equal(4, Find([]).Count);

        var old = Packages();
        old["DeskKit.Core.0.0.9.nupkg"] = new Package("DeskKit.Core") { Version = "0.0.9" }.Build();
        Assert.Contains(Find(old), p => p.Contains("DeskKit.Core") && p.Contains("2"));

        var unknown = Packages();
        unknown["DeskKit.Extra.0.1.0.nupkg"] = new Package("DeskKit.Extra").Build();
        Assert.Contains("DeskKit.Extra", Assert.Single(Find(unknown)));
    }

    [Fact]
    public void WrongDetails_AreFound()
    {
        AssertProblem("授權", p => p.License = "<license type=\"expression\">Apache-2.0</license>");
        AssertProblem("授權", p => p.License = "<license type=\"file\">MIT</license>");
        AssertProblem("授權", p => p.License = "");
        AssertProblem("用途", p => p.Description = "");
        AssertProblem("用途", p => p.Description = "Package Description");
        AssertProblem("repo", p => p.Repository = "");
        AssertProblem("repo", p => p.Repository = "<repository type=\"git\" url=\"https://github.com/someone/else\" />");
        AssertProblem("README", p => p.Readme = "");
        AssertProblem("README", p => p.Files.Remove("README.md"));
        AssertProblem("README", p => p.Files["README.md"] = Encoding.UTF8.GetBytes("# DeskKit.Core\n"));
        AssertProblem("版本", p => p.Version = "0.2.0");

        static void AssertProblem(string expected, Action<Package> change) =>
            Assert.Contains(Find(Packages("DeskKit.Platform", change)), p => p.Contains("DeskKit.Platform") && p.Contains(expected));
    }

    [Fact]
    public void WrongDependencies_AreFound()
    {
        Assert.Contains("Newtonsoft.Json", Assert.Single(Find(Packages("DeskKit.Core", p => p.Dependencies["Newtonsoft.Json"] = "1.0.0"))));
        Assert.Contains("DeskKit.Core", Assert.Single(Find(Packages("DeskKit.Forms", p => p.Dependencies["DeskKit.Core"] = "0.1.0"))));
        Assert.Contains("Avalonia", Assert.Single(Find(Packages("DeskKit.Platform", p => p.Dependencies["Avalonia"] = "12.2.1"))));
        Assert.Contains("CommunityToolkit.Mvvm", Assert.Single(Find(Packages("DeskKit.UI", p => p.Dependencies.Remove("CommunityToolkit.Mvvm")))));

        // 四個套件一起發布，只能依賴同一個版本
        Assert.Contains("0.0.9", Assert.Single(Find(Packages("DeskKit.UI", p => p.Dependencies["DeskKit.Core"] = "0.0.9"))));
    }

    private static IReadOnlyList<string> Find(Dictionary<string, byte[]> packages) => PackageCheck.FindProblems(packages, Account, Home, Repo);

    private static Dictionary<string, byte[]> Packages(string changed = "", Action<Package>? change = null)
    {
        var packages = DependencyTests.Table.Keys.Select(id => new Package(id)).ToList();
        if (change is not null)
            change(packages.Single(p => p.Id == changed));
        return packages.ToDictionary(p => $"{p.Id}.{p.Version}.nupkg", p => p.Build());
    }

    /// <summary>沒有問題的套件，測試改壞其中一個地方。</summary>
    private sealed class Package(string id)
    {
        public string Id => id;

        public string Version { get; set; } = "0.1.0";

        public string License { get; set; } = "<license type=\"expression\">MIT</license>";

        public string Readme { get; set; } = "<readme>README.md</readme>";

        public string Description { get; set; } = "做一件事";

        public string Repository { get; set; } = "<repository type=\"git\" url=\"https://github.com/Mukula1221/deskkit\" commit=\"0\" />";

        public Dictionary<string, string> Dependencies { get; } = DependencyTests.Table.GetValueOrDefault(id) is { } allowed
            ? allowed.Projects.Select(p => (p, "0.1.0")).Concat(allowed.Packages.Select(p => (p, "1.2.3"))).ToDictionary()
            : [];

        public Dictionary<string, byte[]> Files { get; } = new()
        {
            ["README.md"] = Encoding.UTF8.GetBytes($"# {id}\n\n說明。\n"),
            [$"lib/net10.0/{id}.dll"] = [1, 2, 3],
        };

        public byte[] Build()
        {
            var nuspec = $"""
                <?xml version="1.0" encoding="utf-8"?>
                <package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd">
                  <metadata>
                    <id>{id}</id>
                    <version>{Version}</version>
                    <authors>Mukula1221</authors>
                    {License}
                    {Readme}
                    <description>{Description}</description>
                    {Repository}
                    <dependencies>
                      <group targetFramework="net10.0">
                        {string.Concat(Dependencies.Select(d => $"<dependency id=\"{d.Key}\" version=\"{d.Value}\" exclude=\"Build,Analyzers\" />"))}
                      </group>
                    </dependencies>
                  </metadata>
                </package>
                """;

            using var bytes = new MemoryStream();
            using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create))
            {
                foreach (var (name, content) in Files.Append(new($"{id}.nuspec", Encoding.UTF8.GetBytes(nuspec))))
                {
                    using var entry = zip.CreateEntry(name).Open();
                    entry.Write(content);
                }
            }

            return bytes.ToArray();
        }
    }
}
