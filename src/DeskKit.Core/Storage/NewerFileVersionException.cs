namespace DeskKit.Core.Storage;

/// <summary>
/// 檔案是比較新的程式存的，這一版的程式讀不懂。檔案沒有被改動，換新版程式就讀得了。
/// </summary>
public sealed class NewerFileVersionException : Exception
{
    /// <summary>建立例外。</summary>
    /// <param name="fileVersion">檔案裡記的版本。</param>
    /// <param name="supportedVersion">這一版程式認得的最新版本。</param>
    public NewerFileVersionException(int fileVersion, int supportedVersion)
        : base($"檔案的格式是第 {fileVersion} 版，這一版程式只認得到第 {supportedVersion} 版。")
    {
        FileVersion = fileVersion;
        SupportedVersion = supportedVersion;
    }

    /// <summary>檔案裡記的版本。</summary>
    public int FileVersion { get; }

    /// <summary>這一版程式認得的最新版本。</summary>
    public int SupportedVersion { get; }
}
