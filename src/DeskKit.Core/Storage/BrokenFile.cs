namespace DeskKit.Core.Storage;

/// <summary>壞掉的檔案改名後放哪裡。<see cref="JsonStore{T}"/> 和 <see cref="EncryptedJsonFile{T}"/> 用同一個規則。</summary>
internal static class BrokenFile
{
    /// <summary><c>a.dat</c> 變成 <c>a.broken.dat</c>，放在同一個資料夾。</summary>
    public static string PathFor(string path) =>
        Path.Combine(Path.GetDirectoryName(path)!, $"{Path.GetFileNameWithoutExtension(path)}.broken{Path.GetExtension(path)}");
}
