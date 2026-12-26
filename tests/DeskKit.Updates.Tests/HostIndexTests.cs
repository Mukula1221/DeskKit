using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using DeskKit.Core.Updates;

namespace DeskKit.Updates.Tests;

public sealed class HostIndexTests : IDisposable
{
    private static readonly Uri Source = new("https://github.com/owner/tool/releases");

    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public void Dispose() => _key.Dispose();

    private ReadOnlyMemory<byte>[] Trusted => [_key.ExportSubjectPublicKeyInfo()];

    private static JsonObject Full() => new()
    {
        ["kind"] = "full",
        ["file"] = "MyApp-0.5.1-full.nupkg",
        ["size"] = 47219000,
        ["sha256"] = new string('a', 64),
    };

    private static JsonObject Delta() => new()
    {
        ["kind"] = "delta",
        ["from"] = "0.5.0",
        ["file"] = "MyApp-0.5.1-delta.nupkg",
        ["size"] = 3120000,
        ["sha256"] = new string('b', 64),
    };

    private static JsonObject Index() => new()
    {
        ["format"] = 1,
        ["source"] = Source.AbsoluteUri,
        ["serial"] = 2,
        ["tag"] = "v0.5.1",
        ["published"] = "2026-12-20T08:00:00Z",
        ["version"] = "0.5.1",
        ["notes"] = new JsonArray("修正搜尋有時候找不到剛收到的通知"),
        ["packages"] = new JsonArray(Full(), Delta()),
        ["setup"] = new JsonObject { ["file"] = "MyApp-win-Setup.exe", ["size"] = 52000000, ["sha256"] = new string('c', 64) },
        ["portable"] = new JsonObject { ["file"] = "MyApp-win-Portable.zip", ["size"] = 49500000, ["sha256"] = new string('d', 64) },
    };

    private byte[] Sign(byte[] json) =>
        Encoding.ASCII.GetBytes(Convert.ToBase64String(_key.SignData(json, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation)) + "\n");

    private HostIndex Read(JsonObject index, Uri? source = null, HostSystem system = HostSystem.Windows)
    {
        var json = Encoding.UTF8.GetBytes(index.ToJsonString());
        return HostIndex.Read(json, Sign(json), source ?? Source, system, Trusted);
    }

    private IndexProblem ProblemOf(JsonObject index) => Assert.Throws<HostIndexException>(() => Read(index)).Problem;

    private static JsonObject With(Action<JsonObject> change)
    {
        var index = Index();
        change(index);
        return index;
    }

    private static JsonObject Package(int at, string name, JsonNode? value) => With(index =>
    {
        var package = (JsonObject)index["packages"]![at]!;
        if (value is null) package.Remove(name);
        else package[name] = value;
    });

    [Fact]
    public void Read_ReturnsEveryField_WhenATrustedKeySignedIt()
    {
        var index = Read(Index());

        Assert.Equal(1, index.Format);
        Assert.Equal(Source, index.Source);
        Assert.Equal(2, index.Serial);
        Assert.Equal("v0.5.1", index.Tag);
        Assert.Equal(new Version(0, 5, 1), index.Version);
        Assert.Equal(["修正搜尋有時候找不到剛收到的通知"], index.Notes);
        Assert.Equal(new HostPackage(HostPackageKind.Full, null, "MyApp-0.5.1-full.nupkg", 47219000, new string('a', 64)), index.Full);
        Assert.Equal(new HostPackage(HostPackageKind.Delta, new Version(0, 5, 0), "MyApp-0.5.1-delta.nupkg", 3120000, new string('b', 64)), index.Delta);
        Assert.Equal(new HostFile("MyApp-win-Setup.exe", 52000000, new string('c', 64)), index.Setup);
        Assert.Equal(new HostFile("MyApp-win-Portable.zip", 49500000, new string('d', 64)), index.Portable);
    }

    [Fact]
    public void Read_AcceptsOnlyAFullPackage_AndNoNotesOrInstallers()
    {
        var index = Read(With(index =>
        {
            index["packages"] = new JsonArray(Full());
            index.Remove("notes");
            index.Remove("setup");
            index.Remove("portable");
        }));

        Assert.Null(index.Delta);
        Assert.Empty(index.Notes);
        Assert.Null(index.Setup);
        Assert.Null(index.Portable);
    }

    [Fact]
    public void Read_IgnoresFieldsItDoesNotKnow()
    {
        var index = Read(With(index =>
        {
            index["later"] = new JsonObject { ["x"] = 1 };
            ((JsonObject)index["packages"]![0]!)["sha1"] = new string('e', 40);
        }));

        Assert.Equal(new Version(0, 5, 1), index.Version);
    }

    [Fact]
    public void Read_KeepsTwentyCleanNoteLines()
    {
        var notes = new JsonArray([.. Enumerable.Range(1, 25).Select(i => (JsonNode)$"第 {i} 行‮")]);
        notes.Insert(0, "   ");

        var index = Read(With(index => index["notes"] = notes));

        Assert.Equal(20, index.Notes.Count);
        Assert.Equal("第 1 行", index.Notes[0]);
        Assert.All(index.Notes, line => Assert.DoesNotContain('‮', line));
    }

    [Fact]
    public void Read_CutsLongNoteLinesTo200()
    {
        var index = Read(With(index => index["notes"] = new JsonArray(new string('字', 300))));

        Assert.True(index.Notes[0].Length <= 200);
    }

    [Fact]
    public void Read_NewerFormat_SaysSo()
    {
        Assert.Equal(IndexProblem.NewerFormat, ProblemOf(With(index => index["format"] = 2)));
    }

    [Fact]
    public void Read_RejectsAnIndexSignedForAnotherSource()
    {
        var problem = Assert.Throws<HostIndexException>(() => Read(Index(), new Uri("https://github.com/owner/tool-plugins/releases"))).Problem;

        Assert.Equal(IndexProblem.BadSignature, problem);
    }

    [Fact]
    public void Read_RejectsAPluginIndex()
    {
        var plugins = new JsonObject
        {
            ["format"] = 1,
            ["source"] = Source.AbsoluteUri,
            ["serial"] = 3,
            ["tag"] = "release-3",
            ["plugins"] = new JsonArray(),
        };

        Assert.Equal(IndexProblem.BadSignature, ProblemOf(plugins));
    }

    [Fact]
    public void Read_RejectsAChangedByte()
    {
        var json = Encoding.UTF8.GetBytes(Index().ToJsonString());
        var signature = Sign(json);
        json[^2] ^= 1;

        Assert.Equal(IndexProblem.BadSignature, Assert.Throws<HostIndexException>(() => HostIndex.Read(json, signature, Source, HostSystem.Windows, Trusted)).Problem);
    }

    [Fact]
    public void Read_RejectsAnIndexOver64KB()
    {
        var index = With(index => index["padding"] = new string(' ', 70 * 1024));

        Assert.Equal(IndexProblem.BadSignature, ProblemOf(index));
    }

    public static TheoryData<string, string> BadTopFields => new()
    {
        { "format", "0" },
        { "format", "\"1\"" },
        { "serial", "0" },
        { "serial", "\"2\"" },
        { "tag", "\"v0.5.2\"" },
        { "tag", "\"release-2\"" },
        { "tag", "null" },
        { "version", "\"0.5\"" },
        { "version", "\"0.5.1.0\"" },
        { "version", "\"latest\"" },
        { "notes", "\"一行\"" },
        { "notes", "[1]" },
        { "packages", "{}" },
        { "packages", "[]" },
        { "setup", "\"Setup.exe\"" },
    };

    [Theory]
    [MemberData(nameof(BadTopFields))]
    public void Read_RejectsABadTopField(string name, string json)
    {
        Assert.Equal(IndexProblem.BadSignature, ProblemOf(With(index => index[name] = JsonNode.Parse(json))));
    }

    [Fact]
    public void Read_RejectsAnIndexWithoutAVersion()
    {
        Assert.Equal(IndexProblem.BadSignature, ProblemOf(With(index => index.Remove("version"))));
    }

    public static TheoryData<string, string> BadPackageFields => new()
    {
        { "kind", "\"patch\"" },
        { "kind", "null" },
        { "file", "\"../MyApp-0.5.1-full.nupkg\"" },
        { "file", "\"MyApp-0.5.1-full.zip\"" },
        { "file", "\"MyApp..full.nupkg\"" },
        { "file", "\"CON.nupkg\"" },
        { "file", $"\"{new string('a', 95)}.nupkg\"" },
        { "file", "\"a.nupkg\\n\"" },
        { "size", "0" },
        { "size", "314572801" },
        { "size", "\"1\"" },
        { "sha256", $"\"{new string('A', 64)}\"" },
        { "sha256", $"\"{new string('a', 63)}\"" },
    };

    [Theory]
    [MemberData(nameof(BadPackageFields))]
    public void Read_RejectsABadPackageField(string name, string json)
    {
        Assert.Equal(IndexProblem.BadSignature, ProblemOf(Package(0, name, JsonNode.Parse(json))));
    }

    [Fact]
    public void Read_RejectsAFullWithFrom()
    {
        Assert.Equal(IndexProblem.BadSignature, ProblemOf(Package(0, "from", "0.5.0")));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("0.5")]
    [InlineData("old")]
    public void Read_RejectsADeltaWithoutAThreePartFrom(string? from)
    {
        Assert.Equal(IndexProblem.BadSignature, ProblemOf(Package(1, "from", from)));
    }

    [Fact]
    public void Read_RejectsNoFull()
    {
        Assert.Equal(IndexProblem.BadSignature, ProblemOf(With(index => index["packages"] = new JsonArray(Delta()))));
    }

    [Fact]
    public void Read_RejectsTwoFulls()
    {
        Assert.Equal(IndexProblem.BadSignature, ProblemOf(With(index => index["packages"] = new JsonArray(Full(), Full()))));
    }

    [Fact]
    public void Read_RejectsTwoDeltas()
    {
        Assert.Equal(IndexProblem.BadSignature, ProblemOf(With(index => index["packages"] = new JsonArray(Full(), Delta(), Delta()))));
    }

    [Theory]
    [InlineData("setup", "MyApp-win-Setup.zip")]
    [InlineData("portable", "MyApp-win-Portable.exe")]
    [InlineData("setup", "..\\Setup.exe")]
    public void Read_RejectsABadInstallerFile(string name, string file)
    {
        Assert.Equal(IndexProblem.BadSignature, ProblemOf(With(index => ((JsonObject)index[name]!)["file"] = file)));
    }

    [Fact]
    public void Read_RejectsAnInstallerWithABadHash()
    {
        Assert.Equal(IndexProblem.BadSignature, ProblemOf(With(index => ((JsonObject)index["portable"]!)["sha256"] = "x")));
    }

    [Fact]
    public void Read_RejectsDuplicateFields()
    {
        var json = Encoding.UTF8.GetBytes(Index().ToJsonString().Replace("\"serial\":2", "\"serial\":2,\"serial\":9", StringComparison.Ordinal));

        Assert.Equal(IndexProblem.BadSignature, Assert.Throws<HostIndexException>(() => HostIndex.Read(json, Sign(json), Source, HostSystem.Windows, Trusted)).Problem);
    }

    [Fact]
    public void Read_AcceptsAByteOrderMark()
    {
        var json = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(Index().ToJsonString())).ToArray();

        Assert.Equal(2, HostIndex.Read(json, Sign(json), Source, HostSystem.Windows, Trusted).Serial);
    }

    [Theory]
    [InlineData("{\"tag\":\"v0.5.1\"}", "v0.5.1")]
    [InlineData("{\"tag\":\"v10.20.30\"}", "v10.20.30")]
    public void TagOf_ReadsTheTag(string json, string tag)
    {
        Assert.Equal(tag, HostReleases.TagOf(Encoding.UTF8.GetBytes(json)));
    }

    [Theory]
    [InlineData("{\"tag\":\"release-3\"}")]
    [InlineData("{\"tag\":\"v0.5.1\\n\"}")]
    [InlineData("{\"tag\":\"v0.5\"}")]
    [InlineData("{\"tag\":\"../v0.5.1\"}")]
    [InlineData("not json")]
    public void TagOf_RejectsAnythingElse(string json)
    {
        Assert.Throws<HostIndexException>(() => HostReleases.TagOf(Encoding.UTF8.GetBytes(json)));
    }

    private static JsonObject MacIndex() => With(index =>
    {
        index["system"] = "macos";
        index["setup"]!["file"] = "MyApp-osx-Setup.pkg";
        index["portable"]!["file"] = "MyApp-osx-Portable.zip";
    });

    // 兩份索引用同一把金鑰簽。能換掉下載內容的人，把 Windows 的索引當成 macOS 的送過來，簽章也是對的
    [Theory]
    [InlineData(HostSystem.Windows, null, true)]
    [InlineData(HostSystem.Windows, "windows", true)]
    [InlineData(HostSystem.Windows, "macos", false)]
    [InlineData(HostSystem.MacOS, "macos", true)]
    [InlineData(HostSystem.MacOS, "windows", false)]
    [InlineData(HostSystem.MacOS, "macOS", false)]
    [InlineData(HostSystem.MacOS, null, false)]
    public void Index_OfAnotherSystem_IsRejected(HostSystem system, string? written, bool accepted)
    {
        var index = system == HostSystem.MacOS ? MacIndex() : Index();
        index["system"] = written;

        if (accepted) Assert.Equal("v0.5.1", Read(index, system: system).Tag);
        else Assert.Equal(IndexProblem.BadSignature, Assert.Throws<HostIndexException>(() => Read(index, system: system)).Problem);
    }

    [Fact]
    public void MacInstaller_IsAPkg()
    {
        Assert.Equal("MyApp-osx-Setup.pkg", Read(MacIndex(), system: HostSystem.MacOS).Setup!.File);

        var exe = MacIndex();
        exe["setup"]!["file"] = "MyApp-win-Setup.exe";
        Assert.Throws<HostIndexException>(() => Read(exe, system: HostSystem.MacOS));
        Assert.Equal(IndexProblem.BadSignature, ProblemOf(With(index => index["setup"]!["file"] = "MyApp-osx-Setup.pkg")));
    }

    [Fact]
    public void Addresses_StayUnderTheSource()
    {
        Assert.Equal("https://github.com/owner/tool/releases/latest/download/host-index.json", HostReleases.IndexAddress(Source, HostSystem.Windows).AbsoluteUri);
        Assert.Equal("https://github.com/owner/tool/releases/download/v0.5.1/host-index.json.sig", HostReleases.SignatureAddress(Source, "v0.5.1", HostSystem.Windows).AbsoluteUri);
        Assert.Equal("https://github.com/owner/tool/releases/latest/download/host-index-macos.json", HostReleases.IndexAddress(Source, HostSystem.MacOS).AbsoluteUri);
        Assert.Equal("https://github.com/owner/tool/releases/download/v0.5.1/host-index-macos.json.sig", HostReleases.SignatureAddress(Source, "v0.5.1", HostSystem.MacOS).AbsoluteUri);
        Assert.Equal(
            "https://github.com/owner/tool/releases/download/v0.5.1/MyApp-0.5.1-full.nupkg",
            HostReleases.FileAddress(Source, "v0.5.1", "MyApp-0.5.1-full.nupkg").AbsoluteUri);
        Assert.Equal("https://github.com/owner/tool/releases/latest", HostReleases.DownloadPage(Source).AbsoluteUri);
    }
}
