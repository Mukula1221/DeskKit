namespace DeskKit.Core.Plugins;

/// <summary>把路徑上的連結都換成真正的位置，規則和 macOS、Linux 的 <c>realpath</c> 一樣。不能用在 Windows 的路徑。</summary>
internal static class RealPath
{
    // 和 Linux 的上限一樣。兩個連結互相指的話，沒有上限會跑不完
    private const int MaxLinks = 40;

    /// <summary>算出真正的位置。</summary>
    /// <param name="path"><c>/</c> 開頭的完整路徑。</param>
    /// <param name="readLink">讀出一個連結寫的目標，只讀一層，原文照給。不是連結就回傳 null。</param>
    /// <exception cref="IOException">經過的連結超過 40 個。</exception>
    public static string Of(string path, Func<string, string?> readLink)
    {
        var resolved = new List<string>();
        var waiting = new Stack<string>();
        Push(path);

        var links = 0;
        while (waiting.TryPop(out var part))
        {
            if (part == ".") continue;
            if (part == "..")
            {
                // 到這裡 resolved 已經是真正的位置，所以往上一層不會算錯
                if (resolved.Count > 0) resolved.RemoveAt(resolved.Count - 1);
                continue;
            }

            resolved.Add(part);
            if (readLink("/" + string.Join('/', resolved)) is not { } target) continue;

            if (++links > MaxLinks) throw new IOException($"路徑經過太多連結，可能是連結互相指：{path}");
            if (target.StartsWith('/')) resolved.Clear();
            else resolved.RemoveAt(resolved.Count - 1);
            Push(target);
        }

        return "/" + string.Join('/', resolved);

        void Push(string text)
        {
            foreach (var part in text.Split('/', StringSplitOptions.RemoveEmptyEntries).Reverse()) waiting.Push(part);
        }
    }
}
