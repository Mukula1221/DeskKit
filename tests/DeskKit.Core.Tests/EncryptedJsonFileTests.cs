using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DeskKit.Core.Storage;

namespace DeskKit.Core.Tests;

public sealed class EncryptedJsonFileTests : IDisposable
{
    private const string Purpose = "diary";

    private readonly TempFolder _dir = new();
    private readonly byte[] _key = RandomNumberGenerator.GetBytes(32);

    public void Dispose() => _dir.Dispose();

    private string FilePath => _dir.File("x.dat");

    private string BrokenPath => _dir.File("x.broken.dat");

    private EncryptedJsonFile<Journal> Open(int version = 2, byte[]? key = null, JsonSerializerOptions? options = null) =>
        new(FilePath, Purpose, key ?? _key, version, options);

    private void WriteRaw(string json, byte[]? key = null) =>
        new EncryptedFile(FilePath, Purpose, key ?? _key).Write(Encoding.UTF8.GetBytes(json));

    private static Journal Upgrade(int fileVersion, JsonElement root) =>
        throw new InvalidOperationException("不該呼叫 upgrade");

    private sealed record Journal(string[] Lines);

    private sealed record Versioned(int Version, string Text);

    [Fact]
    public void Written_CanBeReadBack()
    {
        Open().Write(new Journal(["a", "b"]));

        var read = Open().Read(Upgrade);

        Assert.NotNull(read);
        Assert.Equal(["a", "b"], read.Lines);
    }

    [Fact]
    public void Write_UsesTheEncoderFromTheOptions()
    {
        var options = new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        Open(options: options).Write(new Journal(["今天很忙"]));

        var json = Encoding.UTF8.GetString(new EncryptedFile(FilePath, Purpose, _key).Read()!);

        Assert.Contains("今天很忙", json);
        Assert.DoesNotContain("\\u", json);
    }

    [Fact]
    public void MissingFile_IsNull_AndNotBroken()
    {
        var file = Open();

        Assert.Null(file.Read(Upgrade));
        Assert.False(file.WasBroken);
    }

    [Fact]
    public void WrittenFile_StartsWithTheVersion()
    {
        Open().Write(new Journal(["a"]));

        var json = Encoding.UTF8.GetString(new EncryptedFile(FilePath, Purpose, _key).Read()!);

        Assert.Equal("""{"Version":2,"Lines":["a"]}""", json);
    }

    [Fact]
    public void OlderVersion_IsGivenToUpgrade_WithTheWholeDocument()
    {
        WriteRaw("""{"Version":1,"Lines":["a"]}""");
        int? seenVersion = null;
        string[]? seenLines = null;
        var upgraded = new Journal(["upgraded"]);

        var read = Open().Read((version, root) =>
        {
            seenVersion = version;
            seenLines = [.. root.GetProperty("Lines").EnumerateArray().Select(l => l.GetString()!)];
            return upgraded;
        });

        Assert.Same(upgraded, read);
        Assert.Equal(1, seenVersion);
        Assert.Equal(["a"], seenLines!);
    }

    [Fact]
    public void UpgradedContent_IsNotWrittenUntilWrite()
    {
        WriteRaw("""{"Version":1,"Lines":["a"]}""");
        var before = File.ReadAllBytes(FilePath);

        Open().Read((_, _) => new Journal(["a"]));

        Assert.Equal(before, File.ReadAllBytes(FilePath));
    }

    [Fact]
    public void NewerVersion_Throws_AndKeepsTheFile()
    {
        WriteRaw("""{"Version":3,"Lines":["a"]}""");
        var before = File.ReadAllBytes(FilePath);
        var file = Open();

        var error = Assert.Throws<NewerFileVersionException>(() => file.Read(Upgrade));

        Assert.Equal(3, error.FileVersion);
        Assert.Equal(2, error.SupportedVersion);
        Assert.Equal(before, File.ReadAllBytes(FilePath));
        Assert.False(File.Exists(BrokenPath));
    }

    [Fact]
    public void WrongKey_IsBroken_AndRenamed()
    {
        Open().Write(new Journal(["a"]));
        var before = File.ReadAllBytes(FilePath);
        var file = Open(key: RandomNumberGenerator.GetBytes(32));

        Assert.Null(file.Read(Upgrade));

        Assert.True(file.WasBroken);
        Assert.Equal(before, File.ReadAllBytes(BrokenPath));
        Assert.False(File.Exists(FilePath));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("""{"Lines":[]}""")]
    [InlineData("""{"Version":"2"}""")]
    [InlineData("""{"Version":0}""")]
    [InlineData("not json")]
    public void NotADocumentWithAVersion_IsBroken(string json)
    {
        WriteRaw(json);
        var file = Open();

        Assert.Null(file.Read(Upgrade));

        Assert.True(file.WasBroken);
        Assert.True(File.Exists(BrokenPath));
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void ContentThatDoesNotFit_IsBroken()
    {
        WriteRaw("""{"Version":2,"Lines":null}""");
        var file = Open(options: new JsonSerializerOptions { RespectNullableAnnotations = true });

        Assert.Null(file.Read(Upgrade));

        Assert.True(file.WasBroken);
        Assert.True(File.Exists(BrokenPath));
    }

    [Fact]
    public void UpgradeThrowingJsonException_IsBroken()
    {
        WriteRaw("""{"Version":1,"Lines":["a"]}""");
        var file = Open();

        Assert.Null(file.Read((_, _) => throw new JsonException("舊格式讀不懂")));

        Assert.True(file.WasBroken);
        Assert.True(File.Exists(BrokenPath));
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void UpgradeThrowingSomethingElse_PassesThrough_AndKeepsTheFile()
    {
        WriteRaw("""{"Version":1,"Lines":["a"]}""");
        var before = File.ReadAllBytes(FilePath);
        var file = Open();

        Assert.Throws<InvalidOperationException>(() => file.Read((_, _) => throw new InvalidOperationException("程式的問題")));

        Assert.Equal(before, File.ReadAllBytes(FilePath));
        Assert.False(File.Exists(BrokenPath));
    }

    [Fact]
    public void ValueWithItsOwnVersion_IsRejected()
    {
        var file = new EncryptedJsonFile<Versioned>(FilePath, Purpose, _key, 2);

        Assert.Throws<ArgumentException>(() => file.Write(new Versioned(5, "a")));

        Assert.False(File.Exists(FilePath));
    }

    private sealed record Empty;

    private sealed record Nested(Versioned Inner);

    [Fact]
    public void EmptyObject_IsWrittenWithOnlyTheVersion()
    {
        new EncryptedJsonFile<Empty>(FilePath, Purpose, _key, 2).Write(new Empty());

        Assert.Equal("""{"Version":2}""", Encoding.UTF8.GetString(new EncryptedFile(FilePath, Purpose, _key).Read()!));
    }

    [Fact]
    public void NestedVersion_IsAllowed()
    {
        new EncryptedJsonFile<Nested>(FilePath, Purpose, _key, 2).Write(new Nested(new Versioned(5, "a")));

        Assert.Equal("""{"Version":2,"Inner":{"Version":5,"Text":"a"}}""", Encoding.UTF8.GetString(new EncryptedFile(FilePath, Purpose, _key).Read()!));
    }

    [Fact]
    public void Write_IgnoresIndentation()
    {
        Open(options: new JsonSerializerOptions { WriteIndented = true }).Write(new Journal(["a"]));

        Assert.Equal("""{"Version":2,"Lines":["a"]}""", Encoding.UTF8.GetString(new EncryptedFile(FilePath, Purpose, _key).Read()!));
    }

    [Fact]
    public void ValueThatIsNotAnObject_IsRejected()
    {
        var file = new EncryptedJsonFile<string[]>(FilePath, Purpose, _key, 2);

        Assert.Throws<ArgumentException>(() => file.Write(["a"]));

        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void SecondBrokenFile_ReplacesTheFirst()
    {
        WriteRaw("not json");
        Assert.Null(Open().Read(Upgrade));
        WriteRaw("[]");
        var second = File.ReadAllBytes(FilePath);

        Assert.Null(Open().Read(Upgrade));

        Assert.Equal(second, File.ReadAllBytes(BrokenPath));
        Assert.False(File.Exists(FilePath));
    }
}
