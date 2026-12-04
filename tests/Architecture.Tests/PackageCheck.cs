using System.IO.Compression;
using System.Text;
using System.Text.Encodings.Web;
using System.Xml.Linq;

namespace Architecture.Tests;

/// <summary>檢查打包好的 .nupkg 能不能公開：裡面沒有編譯那台電腦的資訊，授權、說明和依賴也都對。</summary>
internal static class PackageCheck
{
    private const string RepositoryUrl = "https://github.com/Mukula1221/deskkit";

    /// <summary>
    /// 回傳所有問題，沒問題就是空的。問題的說明不含帳號和路徑，因為結果會出現在公開的 CI log。
    /// </summary>
    /// <param name="packages">檔名和內容。</param>
    /// <param name="account">目前的帳號名稱。出現在任何地方都算，所以帳號剛好是常見的字時會誤報。</param>
    /// <param name="home">家目錄。</param>
    /// <param name="repo">repo 的資料夾。</param>
    public static IReadOnlyList<string> FindProblems(IReadOnlyDictionary<string, byte[]> packages, string account, string home, string repo)
    {
        // 空的文字在每個檔案裡都找得到，會看不出真正的問題
        ArgumentException.ThrowIfNullOrEmpty(account);
        ArgumentException.ThrowIfNullOrEmpty(home);
        ArgumentException.ThrowIfNullOrEmpty(repo);

        var privateTexts = new (string What, List<byte[]> Forms)[]
        {
            ("目前的帳號名稱", FormsOf(account)),
            ("家目錄的路徑", FormsOf(home)),
            ("repo 的路徑", FormsOf(repo)),
        };
        var opened = packages.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => Open(p.Key, p.Value)).ToList();

        var problems = new List<string>();
        foreach (var package in opened)
        {
            foreach (var (name, content) in package.Files)
            {
                var searched = ToLowerAscii([.. Encoding.UTF8.GetBytes(name), 0, .. content]);
                problems.AddRange(privateTexts
                    .Where(t => t.Forms.Any(f => searched.AsSpan().IndexOf(f) >= 0))
                    .Select(t => $"{package.FileName} 的 {name.Replace(account, "（帳號）", StringComparison.OrdinalIgnoreCase)} 裡有{t.What}"));

                // pdb 會把原始碼的路徑拆開存，放進 DLL 時還會壓縮（開頭是 MPDB），上面找不到，所以乾脆不能有
                if (name.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase) || (name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && content.AsSpan().IndexOf("MPDB"u8) >= 0))
                    problems.Add($"{package.FileName} 的 {name} 是 pdb，或裡面有 pdb，沒辦法確認有沒有編譯電腦的路徑");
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

        // 標題要是套件名稱，才不會放到別的套件的 README
        var readme = package.Files.TryGetValue(package.Text("readme"), out var content) ? Encoding.UTF8.GetString(content) : "";
        if (!readme.TrimStart('﻿').StartsWith($"# {package.Id}\n", StringComparison.Ordinal))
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

    /// <summary>同一段文字可能出現的樣子：兩種斜線、JSON 和網址的寫法，各有 UTF-8 和 UTF-16。</summary>
    private static List<byte[]> FormsOf(string text)
    {
        var slashes = text.Replace('\\', '/').TrimEnd('/');
        var backslashes = slashes.Replace('/', '\\');
        string[] forms =
        [
            slashes,
            backslashes,
            backslashes.Replace(@"\", @"\\"),
            JavaScriptEncoder.Default.Encode(slashes),
            JavaScriptEncoder.Default.Encode(backslashes),
            string.Join('/', slashes.Split('/').Select(Uri.EscapeDataString)).Replace("%3A", ":"),
        ];
        return [.. forms.Distinct().SelectMany(f => new[] { Encoding.UTF8.GetBytes(f), Encoding.Unicode.GetBytes(f) }).Select(ToLowerAscii)];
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
