using System.IO.Compression;
using System.Text;

namespace Architecture.Tests;

public class PackageCheckTests
{
    // 家目錄不放在 C:\Users，帳號也不在路徑裡，才看得出是哪一條規則找到的
    private static readonly BuildMachine Machine = new(
        "Wang Xiaoming", [@"E:\同事 資料\number 10428", @"E:\F00D~1\NUMBER~1"], [@"D:\我的 程式\deskkit", @"D:\A1B2~1\deskkit"]);

    /// <summary>發布前的檢查。平常不會執行，因為要先打包，指令在 CONTRIBUTING.md。資料夾不存在會失敗，不會略過。</summary>
    [Fact(Explicit = true)]
    public void PackedPackages_AreReadyToPublish()
    {
        var root = DependencyTests.RepoRoot();
        var packages = Directory.GetFiles(Path.Combine(root, "artifacts", "packages"), "*.nupkg")
            .ToDictionary(f => Path.GetFileName(f), File.ReadAllBytes);

        var problems = PackageCheck.FindProblems(packages, BuildMachine.ThisOne(root));

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void GoodPackages_HaveNoProblems() => Assert.Empty(Find(Packages()));

    [Theory]
    [InlineData("Wang Xiaoming")]
    [InlineData("WANG xiaoming")]
    [InlineData("Wang%20Xiaoming")]
    public void Account_IsFound(string text) => AssertFound("帳號", text);

    [Theory]
    [InlineData(@"E:\同事 資料\number 10428\x.cs")]
    [InlineData("e:/同事 資料/NUMBER 10428/x.cs")]
    [InlineData("/e/同事 資料/number 10428/x.cs")]
    [InlineData(@"E:\F00D~1\NUMBER~1\x.cs")]
    [InlineData("e:/f00d~1/number~1/x.cs")]
    public void Home_IsFound(string text) => AssertFound("這台電腦的家目錄", text);

    [Theory]
    [InlineData(@"D:\我的 程式\deskkit\src\x.cs")]
    [InlineData("d:/我的 程式/DeskKit/src/x.cs")]
    [InlineData(@"""D:\\我的 程式\\deskkit\\src""")]
    [InlineData(@"""D:\\\u6211\u7684 \u7A0B\u5F0F\\deskkit\\src""")]
    [InlineData(@"""D:/\u6211\u7684 \u7A0B\u5F0F/deskkit/src""")]
    [InlineData("file:///D:/%E6%88%91%E7%9A%84%20%E7%A8%8B%E5%BC%8F/deskkit/src/x.cs")]
    [InlineData("?file=D%3A%2F%E6%88%91%E7%9A%84%20%E7%A8%8B%E5%BC%8F%2Fdeskkit%2Fsrc")]
    [InlineData("?file=D%3A%5C%E6%88%91%E7%9A%84%20%E7%A8%8B%E5%BC%8F%5Cdeskkit%5Csrc")]
    // Windows 的短檔名，例如 %TEMP% 會用
    [InlineData(@"D:\A1B2~1\deskkit\src\x.cs")]
    [InlineData(@"""D:\\A1B2~1\\deskkit\\src""")]
    // Git Bash 和 WSL
    [InlineData("/d/我的 程式/deskkit/src/x.cs")]
    [InlineData("/mnt/d/a1b2~1/deskkit/src/x.cs")]
    [InlineData("file:///d/%E6%88%91%E7%9A%84%20%E7%A8%8B%E5%BC%8F/deskkit/src/x.cs")]
    public void Repo_IsFound(string text) => AssertFound("repo 的路徑", text);

    [Theory]
    [InlineData(@"C:\Users\someone.else\x.cs")]
    [InlineData(@"C:\Users\SOMEON~1.ELS\AppData\Local\Temp\x.cs")]
    [InlineData("d:/users/someone.else/x.cs")]
    [InlineData(@"""C:\\Users\\someone.else""")]
    [InlineData("file:///C:/Users/someone.else/x.cs")]
    [InlineData("?file=C%3A%5CUsers%5Csomeone.else")]
    [InlineData("?file=C%3A%2FUsers%2Fsomeone.else")]
    [InlineData("/c/Users/someone.else/x.cs")]
    [InlineData("/Users/someone.else/x.cs")]
    [InlineData("/home/someone.else/x.cs")]
    public void HomeOfAnyoneElse_IsFound(string text) => AssertFound("某個人的家目錄", text);

    [Fact]
    public void PrivateText_IsFound_InFileNames_AndInTheNuspec()
    {
        Assert.NotEmpty(Find(Packages("DeskKit.UI", p => p.Files[$"content/{Machine.Account}.txt"] = [])));
        Assert.NotEmpty(Find(Packages("DeskKit.UI", p => p.Description = $"{Machine.Account} 做的")));
    }

    [Fact]
    public void PathOfTheRepo_IsFound_OnMacOS()
    {
        var packages = Packages("DeskKit.Core", p => p.Files["lib/net10.0/DeskKit.Core.xml"] = Encoding.UTF8.GetBytes("/Volumes/Code/deskkit/src/x.cs"));

        Assert.Single(PackageCheck.FindProblems(packages, new("someone", ["/Users/someone"], ["/Volumes/Code/deskkit/"])));
    }

    [Fact]
    public void SharedAccount_IsNotLookedFor_ButItsFoldersAre()
    {
        var runner = new BuildMachine("runner", ["/Users/runner"], ["/Users/runner/work/DeskKit/DeskKit"]);
        var shared = runner with { HasSharedAccount = true };

        Assert.Contains("帳號", Assert.Single(PackageCheck.FindProblems(With("T:DeskKit.Core.Work.JobRunner"), runner)));
        Assert.Empty(PackageCheck.FindProblems(With("T:DeskKit.Core.Work.JobRunner"), shared));
        Assert.Contains(PackageCheck.FindProblems(With("/Users/runner/x.cs"), shared), p => p.Contains("這台電腦的家目錄"));

        static Dictionary<string, byte[]> With(string text) =>
            Packages("DeskKit.Core", p => p.Files["lib/net10.0/DeskKit.Core.xml"] = Encoding.UTF8.GetBytes(text));
    }

    [Theory]
    [InlineData("runner", "true", true)]
    [InlineData("runner", null, false)]
    [InlineData("runneradmin", "true", false)]
    [InlineData("someone", "true", false)]
    public void OnlyTheAccountOfGitHubActions_IsShared(string account, string? gitHubActions, bool expected) =>
        Assert.Equal(expected, BuildMachine.IsSharedAccount(account, gitHubActions));

    [Fact]
    public void ThisMachine_IncludesTheShortForm_OfPathsOnWindows()
    {
        var programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var expected = Path.Combine(Path.GetPathRoot(programs) ?? "", "PROGRA~1");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(expected), "只有 Windows 有短檔名，而且磁碟可以關掉這個功能。");

        var machine = BuildMachine.ThisOne(programs);

        Assert.Equal([programs, expected], machine.Repos, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(Environment.UserName, machine.Account);
        Assert.Contains(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), machine.Homes);
        Assert.All(machine.Homes, home => Assert.True(Directory.Exists(home)));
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
        var everything = string.Join(' ', [Machine.Account, .. Machine.Homes, .. Machine.Repos, "/home/someone.else"]);
        Assert.Equal(4, AssertMasked(Find(Packages("DeskKit.Core", p => p.Files["lib/net10.0/DeskKit.Core.dll"] = Encoding.UTF8.GetBytes(everything)))).Count);

        // 檔名裡也可能有，包含打包時把空白換成 %20 的寫法
        foreach (var name in new[] { "WANG xiaoming.txt", "Wang%20Xiaoming.txt", "d/我的 程式/deskkit/x.txt", "d/A1B2~1/deskkit/x.txt" })
            Assert.NotEmpty(AssertMasked(Find(Packages("DeskKit.Core", p => p.Files[$"content/{name}"] = Encoding.UTF8.GetBytes(Machine.Account)))));

        static IReadOnlyList<string> AssertMasked(IReadOnlyList<string> problems)
        {
            foreach (var text in new[] { "Wang", "Xiaoming", "同事", "10428", "F00D", "我的", "程式", "A1B2", "someone" })
                Assert.All(problems, p => Assert.DoesNotContain(text, p, StringComparison.OrdinalIgnoreCase));
            return problems;
        }
    }

    [Fact]
    public void UnknownAccountOrFolder_IsAnError()
    {
        BuildMachine[] unknown =
        [
            Machine with { Account = "" }, Machine with { Homes = [] }, Machine with { Homes = [""] }, Machine with { Repos = [] }, Machine with { Repos = ["/"] },
        ];

        Assert.All(unknown, m => Assert.ThrowsAny<ArgumentException>(() => PackageCheck.FindProblems(Packages(), m)));
    }

    [Fact]
    public void EveryPackage_HasToBeThere_Once()
    {
        var missing = Packages();
        missing.Remove("DeskKit.Platform.0.1.0.nupkg");
        Assert.Contains("DeskKit.Platform", Assert.Single(Find(missing)));
        Assert.Equal(5, Find([]).Count);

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
        AssertProblem("專案網址", p => p.ProjectUrl = "");
        AssertProblem("專案網址", p => p.ProjectUrl = "<projectUrl>https://github.com/someone/else</projectUrl>");
        AssertProblem("標籤", p => p.Tags = "");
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

    /// <summary>不管用哪種編碼寫在檔案裡，都只有 <paramref name="what"/> 這一種問題。</summary>
    private static void AssertFound(string what, string text)
    {
        // 前面多一或兩個 byte：DLL 裡的 UTF-16 文字不一定從偶數的位置開始
        foreach (var encoding in new[] { Encoding.UTF8, Encoding.Unicode, Encoding.BigEndianUnicode })
        {
            foreach (var before in new byte[][] { [1], [1, 2] })
            {
                var problem = Assert.Single(Find(Packages("DeskKit.Core", p => p.Files["lib/net10.0/DeskKit.Core.dll"] = [.. before, .. encoding.GetBytes(text)])));

                Assert.Contains(what, problem);
                Assert.Contains("DeskKit.Core.0.1.0.nupkg 的 lib/net10.0/DeskKit.Core.dll", problem);
            }
        }
    }

    private static IReadOnlyList<string> Find(Dictionary<string, byte[]> packages) => PackageCheck.FindProblems(packages, Machine);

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

        public string Repository { get; set; } = "<repository type=\"git\" url=\"https://github.com/Mukula1221/DeskKit\" commit=\"0\" />";

        public string ProjectUrl { get; set; } = "<projectUrl>https://github.com/Mukula1221/DeskKit</projectUrl>";

        public string Tags { get; set; } = "<tags>desktop</tags>";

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
                    {ProjectUrl}
                    {Tags}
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
