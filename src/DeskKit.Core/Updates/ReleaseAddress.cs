namespace DeskKit.Core.Updates;

/// <summary>GitHub Releases 底下的網址。</summary>
public static class ReleaseAddress
{
    /// <summary>接在 Releases 網址後面，中間只有一個 <c>/</c>。</summary>
    /// <param name="source">Releases 網址，例如 <c>https://github.com/owner/tool/releases</c>，結尾有沒有 <c>/</c> 都可以。</param>
    /// <param name="path">後面的路徑，例如 <c>latest/download/index.json</c>。</param>
    /// <exception cref="ArgumentNullException">任何參數是 null。</exception>
    public static Uri Under(Uri source, string path)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(path);
        return new Uri(source.AbsoluteUri.TrimEnd('/') + "/" + path);
    }
}
