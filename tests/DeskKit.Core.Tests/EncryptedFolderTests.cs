using System.Security.Cryptography;
using System.Text;
using DeskKit.Core.Storage;

namespace DeskKit.Core.Tests;

public sealed class EncryptedFolderTests : IDisposable
{
    private readonly TempFolder _dir = new();
    private readonly byte[] _key = RandomNumberGenerator.GetBytes(32);

    public void Dispose() => _dir.Dispose();

    private EncryptedFolder Folder(string purpose = "drafts|work") => new(_dir.File("drafts"), purpose, _key);

    [Fact]
    public void Written_CanBeReadBack_AndMissingIsNull()
    {
        var folder = Folder();
        folder.Write("草稿 1", Encoding.UTF8.GetBytes("內容"));

        Assert.Equal("內容", Encoding.UTF8.GetString(folder.Read("草稿 1")!));
        Assert.Null(folder.Read("草稿 2"));
    }

    [Fact]
    public void FileName_IsTheSha256OfTheName()
    {
        var folder = Folder();
        folder.Write("../../evil", [1]);

        var file = Assert.Single(Directory.GetFiles(folder.Path));
        Assert.Equal(EncryptedFolder.FileNameOf("../../evil"), Path.GetFileName(file));
        Assert.Matches("^[0-9a-f]{64}\\.dat$", Path.GetFileName(file));
    }

    [Fact]
    public void RenamedFile_CannotBeRead()
    {
        var folder = Folder();
        folder.Write("A", [1, 2, 3]);
        File.Move(Path.Combine(folder.Path, EncryptedFolder.FileNameOf("A")), Path.Combine(folder.Path, EncryptedFolder.FileNameOf("B")));

        Assert.ThrowsAny<CryptographicException>(() => folder.Read("B"));
    }

    [Fact]
    public void OtherPurpose_CannotRead()
    {
        Folder("drafts|work").Write("A", [1]);

        Assert.ThrowsAny<CryptographicException>(() => Folder("drafts|home").Read("A"));
    }

    [Fact]
    public void Delete_RemovesOneFile()
    {
        var folder = Folder();
        folder.Write("A", [1]);
        folder.Write("B", [2]);

        Assert.True(folder.Delete("A"));
        Assert.False(folder.Delete("A"));
        Assert.Null(folder.Read("A"));
        Assert.NotNull(folder.Read("B"));
    }

    [Fact]
    public void DeleteAll_RemovesTheFolder_AndIsFineWhenMissing()
    {
        var folder = Folder();
        folder.DeleteAll();
        folder.Write("A", [1]);

        folder.DeleteAll();

        Assert.False(Directory.Exists(folder.Path));
    }

    [Fact]
    public void DeleteAllExcept_KeepsTheNamed_AndRemovesTheRest()
    {
        var folder = Folder();
        folder.Write("A", [1]);
        folder.Write("B", [2]);
        File.WriteAllText(Path.Combine(folder.Path, ".x.dat.123.tmp"), "半個檔");
        Directory.CreateDirectory(Path.Combine(folder.Path, "sub"));

        var failed = folder.DeleteAllExcept(["A", "C"]);

        Assert.Equal(0, failed);
        Assert.Equal([EncryptedFolder.FileNameOf("A")], Directory.GetFileSystemEntries(folder.Path).Select(Path.GetFileName));
    }

    [Fact]
    public void DeleteAllExcept_CountsWhatCouldNotBeDeleted()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "只有 Windows 會因為檔案被別人開著而刪不掉");
        var folder = Folder();
        folder.Write("A", [1]);
        using var open = new FileStream(Path.Combine(folder.Path, EncryptedFolder.FileNameOf("A")), FileMode.Open, FileAccess.Read, FileShare.None);

        Assert.Equal(1, folder.DeleteAllExcept([]));
    }

    [Fact]
    public void DeleteAllExcept_MissingFolder_DoesNothing() => Assert.Equal(0, Folder().DeleteAllExcept([]));
}
