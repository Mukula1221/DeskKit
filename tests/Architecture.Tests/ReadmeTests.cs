using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Architecture.Tests;

/// <summary>
/// 說明文件裡標成 csharp 和 xml 的程式碼，都要是編譯過的程式碼，不然改了函式庫之後，文件會教人寫不能用的程式。
/// </summary>
/// <remarks>
/// <para>範例先寫在下面這些地方，再抄進文件，這裡檢查兩邊一樣：</para>
/// <list type="bullet">
/// <item>測試專案的 ReadmeExamples 資料夾：要抄所有的 using，加上每一段 <c>#region README</c>。沒有這種區段就是抄整個檔案。</item>
/// <item>tests/TestPlugins/Contract：要抄整個檔案。</item>
/// <item>samples：抄連續的幾行，括號要成對，最後一行要是完整的一句。</item>
/// </list>
/// <para>
/// 檢查不到的：把 C# 標成 bash 或 text，以及從 samples 抄的時候少抄了整句。
/// </para>
/// </remarks>
public class ReadmeTests
{
    private const string RegionStart = "#region README";
    private const string RegionEnd = "#endregion";

    private static readonly Regex Opening = new(@"^(?<indent> {0,3})```(?<language>\w*)$");

    // Markdown 還有其他寫法也會變成程式碼：~~~、四個 `、縮排、放在引用或清單符號後面、<pre>。
    // 這些一律不准用，不然裡面的程式碼不會檢查到
    private static readonly Regex OtherCode = new(
        @"^(?: {0,3}(?:>|(?:[-*+]|\d+[.)])(?=\s)) ?)*(?: {0,3}(?:```|~~~)| {4}|\t)|<pre", RegexOptions.IgnoreCase);

    private static readonly Regex Using = new(@"^using [\w.]+;$");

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
        // 測試裡的範例：using 加上所有 README 區段
        Assert.Empty(Find("csharp", "using A.B;\n\nvar x = 1;\nif (x > 0)\n    Run(x);\n\nrecord R(int X);"));

        // 沒有區段的範例：整個檔案
        Assert.Empty(Find("csharp", "namespace Contract;\n\npublic interface IGreeter\n{\n    string Greet();\n}"));
        Assert.Empty(Find("xml", "<Window>\n  <Button />\n</Window>"));

        // samples 是完整的程式，文件只抄其中幾行
        Assert.Empty(Find("csharp", "app.Exit += () =>\n{\n    Stop();\n};"));
        Assert.Empty(Find("xml", "<App.Styles>\n  <FluentTheme />\n</App.Styles>"));

        Assert.Empty(Find("bash", "dotnet build"));
        Assert.Empty(FindProblems(Document("bash", "dotnet build").Replace("\n", "\n   "), Compiled));
    }

    [Theory]
    // 改了一個字
    [InlineData("csharp", "using A.B;\n\nvar x = 2;\nif (x > 0)\n    Run(x);\n\nrecord R(int X);")]
    // 少了中間、最後或型別
    [InlineData("csharp", "using A.B;\n\nvar x = 1;\n    Run(x);\n\nrecord R(int X);")]
    [InlineData("csharp", "using A.B;\n\nvar x = 1;\n\nrecord R(int X);")]
    [InlineData("csharp", "using A.B;\n\nvar x = 1;\nif (x > 0)\n    Run(x);")]
    // using 少了、多了或沒寫，照抄的人編譯不過
    [InlineData("csharp", "using A;\n\nvar x = 1;\nif (x > 0)\n    Run(x);\n\nrecord R(int X);")]
    [InlineData("csharp", "using A.B;\nusing C;\n\nvar x = 1;\nif (x > 0)\n    Run(x);\n\nrecord R(int X);")]
    [InlineData("csharp", "var x = 1;\nif (x > 0)\n    Run(x);\n\nrecord R(int X);")]
    // 少了 namespace，另一段的 using Contract 就編譯不過
    [InlineData("csharp", "public interface IGreeter\n{\n    string Greet();\n}")]
    [InlineData("xml", "<Button />")]
    // 從 samples 抄的片段，結尾少了幾行
    [InlineData("csharp", "app.Exit += () =>\n{\n    Stop();")]
    [InlineData("csharp", "app.Exit += () =>")]
    [InlineData("xml", "<App.Styles>\n  <FluentTheme />")]
    // 只檢查認得的語言
    [InlineData("cs", "var x = 1;")]
    [InlineData("", "var x = 1;")]
    public void Check_CatchesCodeThatIsNotCompiled(string language, string code)
    {
        Assert.Single(Find(language, code));
        Assert.Single(FindProblems(Document(language, code).Replace("\n", "\n  "), Compiled));
    }

    [Theory]
    [InlineData("~~~csharp\nvar wrong = 1;\n~~~")]
    [InlineData("````csharp\nvar wrong = 1;\n````")]
    [InlineData("    var wrong = 1;")]
    [InlineData("\tvar wrong = 1;")]
    [InlineData("> ```csharp\n> var wrong = 1;\n> ```")]
    [InlineData(">     var wrong = 1;")]
    [InlineData("- ```csharp\n  var wrong = 1;\n  ```")]
    [InlineData("1. ```csharp\n   var wrong = 1;\n   ```")]
    [InlineData("-     var wrong = 1;")]
    [InlineData("```csharp\nvar wrong = 1;")]
    [InlineData("```csharp title\nvar wrong = 1;\n```")]
    [InlineData("``` csharp\nvar wrong = 1;\n```")]
    [InlineData("```bash\ndotnet build\n  ```\n```csharp\nvar wrong = 1;\n```")]
    [InlineData("```bash\ndotnet build\n````\n\n~~~csharp\nvar wrong = 1;\n~~~")]
    // 結尾多縮排 4 格不算結尾，後面那行也是 csharp 的內容
    [InlineData("```csharp\nRun();\n    ```\nvar wrong = 1;\n\n```bash\ndotnet build\n```")]
    [InlineData("<pre>\nvar wrong = 1;\n</pre>")]
    public void Check_RejectsBlocks_ThatItCannotRead(string block)
    {
        Assert.NotEmpty(FindProblems($"# 標題\n\n{block}\n", Compiled));
        Assert.NotEmpty(FindProblems($"# 標題\n\n{block}", Compiled));
        Assert.NotEmpty(FindProblems($"# 標題\n\n{block}\n\n說明\n\n```bash\ndotnet build\n```\n", Compiled));
        Assert.NotEmpty(FindProblems($"# 標題\r\n\r\n{block.ReplaceLineEndings("\r\n")}\r\n", Compiled));
    }

    private static readonly Source[] Compiled =
    [
        new("tests/X/ReadmeExamples/E.cs", """
            using A.B;

            namespace Tests;

            public class E
            {
                void M()
                {
                    #region README
                    var x = 1;

                    if (x > 0)
                        Run(x);
                    #endregion
                    Assert.Equal(1, x);
                }

                #region README
                record R(int X);
                #endregion
            }
            """),
        new("tests/TestPlugins/Contract/IGreeter.cs", "namespace Contract;\n\npublic interface IGreeter\n{\n    string Greet();\n}\n"),
        new("tests/X/ReadmeExamples/W.axaml", "<Window>\n  <Button />\n</Window>\n"),
        new("samples/App/App.cs", "using A;\n\nclass App\n{\n    void Start()\n    {\n        app.Exit += () =>\n        {\n            Stop();\n        };\n        Run();\n    }\n}\n"),
        new("samples/App/App.axaml", "<App>\n  <App.Styles>\n    <FluentTheme />\n  </App.Styles>\n</App>\n"),
    ];

    private static string Document(string language, string code) => $"# 標題\n\n```{language}\n{code}\n```\n\n說明\n";

    private static IReadOnlyList<string> Find(string language, string code) => FindProblems(Document(language, code), Compiled);

    private static IReadOnlyList<string> FindProblems(string document, IReadOnlyList<Source> compiled)
    {
        var problems = new List<string>();
        var code = new List<string>();
        Match? opening = null;
        foreach (var line in document.ReplaceLineEndings("\n").Split('\n'))
        {
            if (opening is null)
            {
                if (Opening.Match(line) is { Success: true } match)
                    opening = match;
                else if (OtherCode.IsMatch(line))
                    problems.Add($"這種程式碼區塊檢查不了，改成前後各一行 ```，開頭那行接著寫語言：{line}");
            }
            else if (line == opening.Groups["indent"].Value + "```")
            {
                if (ProblemWith(opening.Groups["language"].Value, string.Join('\n', code), compiled) is { } problem)
                    problems.Add(problem);
                code.Clear();
                opening = null;
            }
            else if (line.TrimStart().StartsWith("```"))
            {
                problems.Add($"區塊結尾的 ``` 要和開頭對齊，後面不能有別的字：{line}");
            }
            else
            {
                code.Add(line);
            }
        }

        if (opening is not null)
            problems.Add($"區塊沒有結尾的 ```：{string.Join('\n', code)}");
        return problems;
    }

    private static string? ProblemWith(string language, string code, IReadOnlyList<Source> compiled) => language switch
    {
        "bash" or "text" => null,
        "csharp" when compiled.Any(s => s.Path.EndsWith(".cs") && IsCopied(s, code)) => null,
        "xml" when compiled.Any(s => s.Path.EndsWith(".axaml") && IsCopied(s, code)) => null,
        "csharp" or "xml" => $"這段程式碼和編譯過的範例不一樣。要抄整個範例，包含 using 和 namespace：\n{code}",
        _ => $"程式碼區塊的語言只能是 csharp、xml、bash 或 text，不能是「{language}」：\n{code}",
    };

    // 縮排和空白行不影響編譯，所以不比對
    private static bool IsCopied(Source source, string code) => source.Path.StartsWith("samples/")
        ? $"\n{Joined(Lines(source.Text))}\n".Contains($"\n{Joined(Lines(code))}\n") && IsComplete(source, code)
        : Joined(ReadmePart(source)) == Joined(Lines(code));

    private static IEnumerable<string> ReadmePart(Source source)
    {
        var lines = Lines(source.Text);
        if (!lines.Contains(RegionStart))
            return lines;

        var isInside = false;
        return lines.Where(line =>
        {
            if (line is RegionStart or RegionEnd)
            {
                isInside = line == RegionStart;
                return false;
            }

            return isInside || Using.IsMatch(line);
        });
    }

    // 從 samples 抄的片段可以從任何一行開始，但是不能只抄到一半
    private static bool IsComplete(Source source, string code)
    {
        if (source.Path.EndsWith(".cs"))
            return code.TrimEnd().LastOrDefault() is ';' or '}' && new[] { "()", "[]", "{}" }.All(pair => code.Count(c => c == pair[0]) == code.Count(c => c == pair[1]));

        try
        {
            XElement.Parse(code);
            return true;
        }
        catch (XmlException)
        {
            return false;
        }
    }

    private static string Joined(IEnumerable<string> lines) => string.Join('\n', lines);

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
