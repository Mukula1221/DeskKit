using System.Text.RegularExpressions;

namespace Architecture.Tests;

/// <summary>
/// 說明文件裡的 C# 和 XAML 都要是編譯過的程式碼，不然改了函式庫之後，文件會教人寫不能用的程式。
/// 範例先寫在測試專案的 ReadmeExamples 資料夾或 samples，再抄進文件，這裡檢查兩邊一樣。
/// </summary>
public class ReadmeTests
{
    // 清單裡的區塊會縮排，也要檢查
    private static readonly Regex Block = new(
        @"^[ \t]*```(?<language>\S*)[ \t]*\n(?<code>.*?)^[ \t]*```[ \t]*$", RegexOptions.Multiline | RegexOptions.Singleline);

    private static readonly Regex Using = new(@"^using [\w.]+;$");

    // 整個程式寫在一個檔案時，型別要放最後面。範例檔的型別在測試類別裡，中間會多一個大括號，所以分開比對
    private static readonly Regex TypeAtTheEnd = new(@"\n\n(?=((public|internal|sealed) )*(record|class|interface) )", RegexOptions.ExplicitCapture);

    private sealed record Source(string Path, string Text);

    public static TheoryData<string> Documents =>
    [
        .. Directory.GetFiles(DependencyTests.RepoRoot(), "*.md")
            .Concat(Directory.GetDirectories(Path.Combine(DependencyTests.RepoRoot(), "src")).SelectMany(library => Directory.GetFiles(library, "*.md")))
            .Select(RelativePath),
    ];

    [Theory]
    [MemberData(nameof(Documents))]
    public void Examples_AreCompiledCode(string document)
    {
        var problems = FindProblems(File.ReadAllText(Path.Combine(DependencyTests.RepoRoot(), document)), CompiledFiles());

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Theory]
    [InlineData("DeskKit.Forms")]
    [InlineData("DeskKit.Core")]
    [InlineData("DeskKit.Platform")]
    [InlineData("DeskKit.UI")]
    public void EveryLibrary_HasAnExample(string library) =>
        Assert.Contains("\n```csharp\n", File.ReadAllText(Path.Combine(DependencyTests.RepoRoot(), "src", library, "README.md")));

    [Fact]
    public void Check_AcceptsCopiedCode()
    {
        Assert.Empty(Find("csharp", "using A.B;\n\nvar x = 1;\nif (x > 0)\n    Run(x);"));
        Assert.Empty(Find("csharp", "using A.B;\n\nvar x = 1;\n\nrecord R(int X);"));
        Assert.Empty(Find("bash", "dotnet build"));

        // 同一個範例分成兩段時，第二段不用再寫一次 using
        Assert.Empty(FindProblems(Document("csharp", "using A.B;\n\nvar x = 1;") + Document("csharp", "Run(x);"), [Example]));

        // samples 是完整的程式，文件只抄其中幾行
        Assert.Empty(FindProblems(Document("csharp", "Run(x);"), [Example with { Path = "samples/App/Program.cs" }]));
    }

    [Theory]
    // 改了一個字
    [InlineData("csharp", "using A.B;\n\nvar x = 2;")]
    // 中間少了一行
    [InlineData("csharp", "using A.B;\n\nvar x = 1;\nRun(x);")]
    // 型別和範例不一樣
    [InlineData("csharp", "using A.B;\n\nvar x = 1;\n\nrecord R(string X);")]
    // using 少了、多了或沒寫，照抄的人編譯不過
    [InlineData("csharp", "using A;\n\nvar x = 1;")]
    [InlineData("csharp", "using A.B;\nusing C;\n\nvar x = 1;")]
    [InlineData("csharp", "var x = 1;")]
    // 只檢查認得的語言，所以不能用別的寫法躲過檢查
    [InlineData("cs", "var x = 1;")]
    [InlineData("", "var x = 1;")]
    [InlineData("xml", "<Window />")]
    public void Check_CatchesCodeThatIsNotCompiled(string language, string code)
    {
        Assert.Single(Find(language, code));
        Assert.Single(FindProblems(Document(language, code).Replace("\n", "\n  "), [Example]));
    }

    private static readonly Source Example = new("tests/ReadmeExamples/E.cs", """
        using A.B;

        namespace Tests;

        public class E
        {
            void M()
            {
                var x = 1;

                if (x > 0)
                    Run(x);
            }

            record R(int X);
        }
        """);

    private static string Document(string language, string code) => $"# 標題\n\n```{language}\n{code}\n```\n\n說明\n";

    private static IReadOnlyList<string> Find(string language, string code) => FindProblems(Document(language, code), [Example]);

    private static IReadOnlyList<string> FindProblems(string document, IReadOnlyList<Source> compiled)
    {
        var problems = new List<string>();
        var withUsings = new HashSet<string>();
        foreach (Match block in Block.Matches(document.ReplaceLineEndings("\n")))
        {
            var language = block.Groups["language"].Value;
            var code = block.Groups["code"].Value;
            if (language is "bash" or "text")
                continue;

            if (language is not ("csharp" or "xml"))
                problems.Add($"程式碼區塊的語言只能是 csharp、xml、bash 或 text，不能是「{language}」：\n{code}");
            else if (compiled.FirstOrDefault(source => IsFrom(source, code, withUsings)) is { } source)
                withUsings.Add(source.Path);
            else
                problems.Add($"這段程式碼不在任何編譯過的範例裡，或 using 和範例不一樣：\n{code}");
        }

        return problems;
    }

    private static bool IsFrom(Source source, string code, HashSet<string> withUsings)
    {
        var usings = Lines(code).Where(IsUsing).ToList();
        var usingsAreFine = usings.Count == 0
            ? withUsings.Contains(source.Path) || source.Path.StartsWith("samples/") || !Lines(source.Text).Any(IsUsing)
            : usings.SequenceEqual(Lines(source.Text).Where(IsUsing));
        return usingsAreFine && TypeAtTheEnd.Split(code, 2).All(part => Body(source.Text).Contains(Body(part)));
    }

    private static bool IsUsing(string line) => Using.IsMatch(line);

    // 縮排和空白行不影響編譯，所以不比對
    private static string Body(string code) => $"\n{string.Join('\n', Lines(code).Where(l => !IsUsing(l)))}\n";

    private static string[] Lines(string code) =>
        code.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string RelativePath(string file) => Path.GetRelativePath(DependencyTests.RepoRoot(), file).Replace('\\', '/');

    private static List<Source> CompiledFiles() =>
    [
        .. new[] { "tests", "samples" }
            .SelectMany(DependencyTests.ProductFiles)
            .Where(f => f.EndsWith(".cs") || f.EndsWith(".axaml"))
            .Select(f => new Source(RelativePath(f), File.ReadAllText(f)))
            .Where(s => s.Path.StartsWith("samples/") || s.Path.StartsWith("tests/TestPlugins/Contract/") || s.Path.Contains("/ReadmeExamples/")),
    ];
}
