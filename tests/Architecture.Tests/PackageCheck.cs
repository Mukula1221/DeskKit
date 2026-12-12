using System.IO.Compression;
using System.Text;
using System.Text.Encodings.Web;
using System.Xml.Linq;

namespace Architecture.Tests;

/// <summary>檢查打包好的 .nupkg 能不能公開：裡面沒有編譯那台電腦的資訊，授權、說明和依賴也都對。</summary>
/// <remarks>
/// 套件裡如果還有壓縮過的內容，例如圖片或另一個壓縮檔，裡面的文字檢查不到。pdb 就是因為這樣才整個不准放。
/// </remarks>
internal static class PackageCheck
{
    private const string RepositoryUrl = "https://github.com/Mukula1221/DeskKit";

    private static readonly Encoding[] Encodings = [Encoding.UTF8, Encoding.Unicode, Encoding.BigEndianUnicode];

    /// <summary>
    /// 回傳所有問題，沒問題就是空的。問題的說明不含帳號和路徑，因為結果會出現在公開的 CI log。
    /// </summary>
    /// <param name="packages">檔名和內容。</param>
    /// <param name="machine">編譯套件的電腦。帳號出現在任何地方都算，所以帳號剛好是常見的字時會誤報。</param>
    public static IReadOnlyList<string> FindProblems(IReadOnlyDictionary<string, byte[]> packages, BuildMachine machine)
    {
        var rules = new List<(string What, List<string> Spellings)>
        {
            Rule("這台電腦的家目錄", machine.Homes),
            Rule("repo 的路徑", machine.Repos),
        };
        if (!machine.HasSharedAccount) rules.Add(Rule("目前的帳號名稱", [machine.Account]));

        // 不用知道是誰：套件可能是在別台電腦打包的
        var anyHome = (What: "某個人的家目錄，也就是 Users 或 home 底下的路徑", Spellings: new[] { "/Users/", "/home/" }.SelectMany(SpellingsOf).ToList());
        var searches = rules.Append(anyHome)
            .Select(r => (r.What, Bytes: r.Spellings.SelectMany(s => Encodings.Select(e => ToLowerAscii(e.GetBytes(s)))).ToList())).ToList();
        var privateTexts = rules.SelectMany(r => r.Spellings).OrderByDescending(s => s.Length).ToList();

        var opened = packages.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => Open(p.Key, p.Value)).ToList();

        var problems = new List<string>();
        foreach (var package in opened)
        {
            foreach (var (name, content) in package.Files)
            {
                var searched = ToLowerAscii([.. Encoding.UTF8.GetBytes(name), 0, .. content]);
                var file = $"{package.FileName} 的 {privateTexts.Aggregate(name, (n, text) => n.Replace(text, "（不公開）", StringComparison.OrdinalIgnoreCase))}";
                problems.AddRange(searches.Where(s => s.Bytes.Any(b => searched.AsSpan().IndexOf(b) >= 0)).Select(s => $"{file} 裡有{s.What}"));

                // pdb 會把原始碼的路徑拆開存，放進 DLL 時還會壓縮（開頭是 MPDB），上面找不到
                if (name.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase) || (name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && content.AsSpan().IndexOf("MPDB"u8) >= 0))
                    problems.Add($"{file} 是 pdb，或裡面有 pdb，沒辦法確認有沒有編譯電腦的路徑");
            }

            problems.AddRange(FindWrongDetails(package).Select(p => $"{package.FileName} {p}"));
        }

        foreach (var id in DependencyTests.Table.Keys.Union(opened.Select(p => p.Id)))
        {
            var count = opened.Count(p => p.Id == id);
            if (!DependencyTests.Table.ContainsKey(id)) problems.Add($"{id} 不是 DeskKit 的套件");
            else if (count != 1) problems.Add($"{id} 的套件要剛好有一個，現在有 {count} 個");
        }

        if (opened.Select(p => p.Version).Distinct().Count() > 1)
            problems.Add($"四個套件的版本要一樣，現在是 {string.Join("、", opened.Select(p => $"{p.Id} {p.Version}"))}");

        return problems;
    }

    private static IEnumerable<string> FindWrongDetails(Package package)
    {
        var license = package.Details.Elements().FirstOrDefault(e => e.Name.LocalName == "license");
        if (license?.Value != "MIT" || (string?)license.Attribute("type") != "expression")
            yield return "的授權不是 MIT";

        // 沒有寫 Description 的話，打包時會自動填上 Package Description
        if (package.Text("description") is "" or "Package Description")
            yield return "沒有寫用途（Description）";

        var repository = package.Details.Elements().FirstOrDefault(e => e.Name.LocalName == "repository");
        if ((string?)repository?.Attribute("url") != RepositoryUrl)
            yield return $"的 repo 網址不是 {RepositoryUrl}";

        // nuget.org 的頁面會顯示這兩項，讓人搜尋得到套件，也找得到說明
        if (package.Text("projectUrl") != RepositoryUrl)
            yield return $"的專案網址（PackageProjectUrl）不是 {RepositoryUrl}";
        if (package.Text("tags") is "")
            yield return "沒有寫標籤（PackageTags）";

        // 標題要是套件名稱，才不會放到別的套件的 README
        var readme = package.Files.TryGetValue(package.Text("readme"), out var content) ? Encoding.UTF8.GetString(content) : "";
        if (!readme.TrimStart('\uFEFF').StartsWith($"# {package.Id}\n", StringComparison.Ordinal))
            yield return $"沒有 README，或標題不是「# {package.Id}」";

        var actual = package.Details.Descendants().Where(e => e.Name.LocalName == "dependency")
            .Select(d => (Id: (string)d.Attribute("id")!, Version: (string)d.Attribute("version")!)).ToList();
        var allowed = DependencyTests.Table.TryGetValue(package.Id, out var table) ? table.Projects.Concat(table.Packages).ToList() : [];
        foreach (var id in actual.Select(d => d.Id).Except(allowed))
            yield return $"多了依賴 {id}";
        foreach (var id in allowed.Except(actual.Select(d => d.Id)))
            yield return $"少了依賴 {id}";
        foreach (var (id, version) in actual.Where(d => table?.Projects.Contains(d.Id) == true && d.Version != package.Version))
            yield return $"依賴 {id} {version}，要和自己一樣是 {package.Version}";
    }

    private static Package Open(string fileName, byte[] content)
    {
        using var zip = new ZipArchive(new MemoryStream(content));
        var files = zip.Entries.ToDictionary(e => e.FullName, e =>
        {
            using var stream = e.Open();
            using var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            return bytes.ToArray();
        });

        using var nuspec = new MemoryStream(files.Single(f => f.Key.EndsWith(".nuspec", StringComparison.Ordinal)).Value);
        return new Package(fileName, files, XDocument.Load(nuspec).Root!.Elements().Single(e => e.Name.LocalName == "metadata"));
    }

    private static (string What, List<string> Spellings) Rule(string what, IReadOnlyList<string> texts)
    {
        // 空的文字在每個檔案裡都找得到，會看不出真正的問題
        var trimmed = texts.Select(t => t.TrimEnd('/', '\\')).ToList();
        if (trimmed.Count == 0 || trimmed.Contains(""))
            throw new ArgumentException($"不知道{what}是什麼，沒辦法檢查。", nameof(texts));
        return (what, trimmed.SelectMany(SpellingsOf).Distinct().ToList());
    }

    /// <summary>同一段文字可能出現的寫法：兩種斜線、JSON 和網址，以及 Git Bash 的 <c>/d/</c>。</summary>
    private static IEnumerable<string> SpellingsOf(string text)
    {
        var slashes = text.Replace('\\', '/');
        string[] paths = slashes is [_, ':', '/', ..] ? [slashes, $"/{slashes[0]}{slashes[2..]}"] : [slashes];
        foreach (var path in paths)
        {
            var backslashes = path.Replace('/', '\\');
            yield return path;
            yield return backslashes;
            yield return backslashes.Replace(@"\", @"\\");
            yield return JavaScriptEncoder.Default.Encode(path);
            yield return JavaScriptEncoder.Default.Encode(backslashes);
            yield return string.Join('/', path.Split('/').Select(Uri.EscapeDataString)).Replace("%3A", ":");
            yield return Uri.EscapeDataString(path);
            yield return Uri.EscapeDataString(backslashes);
        }
    }

    // Windows 的帳號和路徑不分大小寫。直接在 byte 上轉換，DLL 裡的 UTF-16 文字從奇數的位置開始也找得到
    private static byte[] ToLowerAscii(byte[] bytes) =>
        Array.ConvertAll(bytes, b => b is >= (byte)'A' and <= (byte)'Z' ? (byte)(b + ('a' - 'A')) : b);

    private sealed record Package(string FileName, IReadOnlyDictionary<string, byte[]> Files, XElement Details)
    {
        public string Id { get; } = TextOf(Details, "id");

        public string Version { get; } = TextOf(Details, "version");

        public string Text(string name) => TextOf(Details, name);

        private static string TextOf(XElement details, string name) =>
            details.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim() ?? "";
    }
}
