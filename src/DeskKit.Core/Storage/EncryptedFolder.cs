using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace DeskKit.Core.Storage;

/// <summary>
/// 一個資料夾裡的加密小檔，用字串當名稱存取，例如私人草稿、每封信的內文。每個檔案是一個 <see cref="EncryptedFile"/>。
/// </summary>
/// <remarks>
/// <para>
/// 檔名是名稱的 SHA-256（小寫 16 進位）加上 <c>.dat</c>，所以名稱裡有 <c>../</c> 或檔名不能用的字也沒關係，看檔名也看不出名稱。
/// 每個檔案的用途是「<c>purpose|檔名</c>」，把 A 的檔案改名成 B 的檔名，讀 B 時會丟 <see cref="CryptographicException"/>。
/// </para>
/// <para>寫入走 <see cref="AtomicFile"/>，寫到一半當機的話舊檔還在，可能留下點開頭、<c>.tmp</c> 結尾的暫存檔，<see cref="DeleteAllExcept"/> 會清掉。</para>
/// <para>可以從多個執行緒使用。同一個名稱同時讀寫的話，讀到的是寫之前或寫之後的完整內容。</para>
/// </remarks>
public sealed class EncryptedFolder
{
    private const string Extension = ".dat";

    private readonly string _purpose;
    private readonly byte[] _key;

    /// <summary>建立存取物件，不會讀寫檔案，資料夾要等第一次寫入才建立。</summary>
    /// <param name="path">資料夾的路徑。</param>
    /// <param name="purpose">這個資料夾放什麼，例如 <c>drafts|work</c>。和 <see cref="EncryptedFile"/> 的用途一樣，之後不能改。</param>
    /// <param name="key">金鑰，剛好 32 bytes。</param>
    /// <exception cref="ArgumentNullException">任何參數是 null。</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> 或 <paramref name="purpose"/> 是空字串，或 <paramref name="key"/> 不是 32 bytes。</exception>
    public EncryptedFolder(string path, string purpose, byte[] key)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentException.ThrowIfNullOrEmpty(purpose);
        ArgumentNullException.ThrowIfNull(key);

        // 先建一個檔案物件，金鑰和用途不對的話現在就丟例外
        _ = new EncryptedFile(System.IO.Path.Combine(path, "check"), purpose, key);
        Path = path;
        _purpose = purpose;
        _key = (byte[])key.Clone();
    }

    /// <summary>資料夾的路徑。</summary>
    public string Path { get; }

    /// <summary>名稱對到的檔名，不含資料夾。</summary>
    /// <param name="name">名稱。</param>
    /// <returns>SHA-256 的小寫 16 進位加上 <c>.dat</c>。</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> 是 null。</exception>
    public static string FileNameOf(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return Convert.ToHexStringLower(SHA256.HashData(MemoryMarshal.AsBytes(name.AsSpan()))) + Extension;
    }

    /// <summary>讀出一個名稱的內容。</summary>
    /// <param name="name">名稱。</param>
    /// <returns>內容。沒有這個檔案就是 null。</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> 是 null。</exception>
    /// <exception cref="CryptographicException">檔案被改過、金鑰不對，或檔案是別的名稱改名過來的。</exception>
    /// <exception cref="IOException">讀檔失敗。</exception>
    /// <exception cref="UnauthorizedAccessException">沒有權限讀取。</exception>
    public byte[]? Read(string name) => FileOf(name).Read();

    /// <summary>寫入一個名稱的內容，取代原本的。資料夾不存在就建立。</summary>
    /// <param name="name">名稱。</param>
    /// <param name="content">內容。</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> 是 null。</exception>
    /// <exception cref="IOException">寫檔失敗，舊檔不變。</exception>
    /// <exception cref="UnauthorizedAccessException">沒有權限寫入。</exception>
    public void Write(string name, ReadOnlySpan<byte> content) => FileOf(name).Write(content);

    /// <summary>刪掉一個名稱的檔案。</summary>
    /// <param name="name">名稱。</param>
    /// <returns>真的刪了就是 true。本來就沒有是 false。</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> 是 null。</exception>
    /// <exception cref="IOException">刪不掉，例如別的程式開著。</exception>
    /// <exception cref="UnauthorizedAccessException">沒有權限刪除。</exception>
    public bool Delete(string name)
    {
        var path = System.IO.Path.Combine(Path, FileNameOf(name));
        if (!File.Exists(path)) return false;
        File.Delete(path);
        return true;
    }

    /// <summary>刪掉整個資料夾，裡面不是這裡寫的東西也一起刪。資料夾不存在就什麼都不做。</summary>
    /// <exception cref="IOException">有東西刪不掉，例如別的程式開著。可能已經刪了一部分。</exception>
    /// <exception cref="UnauthorizedAccessException">沒有權限刪除。可能已經刪了一部分。</exception>
    public void DeleteAll()
    {
        if (Directory.Exists(Path)) Directory.Delete(Path, recursive: true);
    }

    /// <summary>刪掉不在名單上的所有東西：別的名稱的檔案、暫存檔、子資料夾。名單上的留著。</summary>
    /// <param name="names">要留下的名稱。</param>
    /// <returns>刪不掉的有幾個，例如別的程式開著。刪不掉的不重試，也不丟例外。</returns>
    /// <exception cref="ArgumentNullException"><paramref name="names"/> 是 null。</exception>
    public int DeleteAllExcept(IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (!Directory.Exists(Path)) return 0;

        var keep = names.Select(FileNameOf).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var failed = 0;
        foreach (var entry in new DirectoryInfo(Path).EnumerateFileSystemInfos())
        {
            if (entry is FileInfo && keep.Contains(entry.Name)) continue;
            try
            {
                if (entry is DirectoryInfo folder) folder.Delete(recursive: true);
                else entry.Delete();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed++;
            }
        }

        return failed;
    }

    private EncryptedFile FileOf(string name)
    {
        var fileName = FileNameOf(name);
        return new EncryptedFile(System.IO.Path.Combine(Path, fileName), $"{_purpose}|{fileName}", _key);
    }
}
