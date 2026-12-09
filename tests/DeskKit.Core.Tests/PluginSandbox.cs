using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json.Nodes;

namespace DeskKit.Core.Tests;

/// <summary>
/// 每個測試自己的插件資料夾，裡面的假插件是從編譯好的 TestPlugins 複製來的。
/// 載入過的 DLL 在 Windows 會鎖到測試程式結束，測試做完的當下刪不掉，所以不放在系統的暫存資料夾，
/// 而是放在測試的輸出資料夾，每次執行的一開始把上一次留下的整個刪掉。
/// 最多只會留下一次執行的量。刪不掉就讓測試失敗，不會藏起來。
/// </summary>
internal sealed class PluginSandbox
{
    private static readonly Lazy<string> Root = new(CreateRoot);
    private static int _count;

    public PluginSandbox()
    {
        // 用流水號，不用 GUID：路徑太長的話 mklink 會失敗
        Path = System.IO.Path.Combine(Root.Value, Interlocked.Increment(ref _count).ToString());
        Plugins = Directory.CreateDirectory(System.IO.Path.Combine(Path, "plugins")).FullName;
        Outside = Directory.CreateDirectory(System.IO.Path.Combine(Path, "outside")).FullName;
    }

    public string Path { get; }

    /// <summary>交給 PluginLoader 的資料夾。</summary>
    public string Plugins { get; }

    /// <summary>插件資料夾外面的地方。</summary>
    public string Outside { get; }

    /// <summary>複製一個編譯好的假插件，回傳插件的資料夾。<paramref name="name"/> 是資料夾和主檔要改用的名稱。</summary>
    public string Install(string plugin, string? name = null) => InstallTo(Plugins, plugin, name);

    public static string InstallTo(string folder, string plugin, string? name = null)
    {
        name ??= plugin;
        var target = System.IO.Path.Combine(folder, name);
        CopyTree(System.IO.Path.Combine(AppContext.BaseDirectory, "TestPlugins", plugin), target,
            file => file == plugin + ".dll" || file == plugin + ".deps.json" ? name + file[plugin.Length..] : file);
        return target;
    }

    private static void CopyTree(string source, string target, Func<string, string> rename)
    {
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var copy = System.IO.Path.Combine(target, rename(System.IO.Path.GetRelativePath(source, file)));
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }
    }

    /// <summary>把插件的函式庫搬到別的位置，並改寫 .deps.json 指過去。<paramref name="newPath"/> 是相對於插件資料夾的路徑。</summary>
    public static string MoveLibrary(string pluginFolder, string library, string newPath)
    {
        EditDepsFile(pluginFolder, libraries =>
            libraries.Single(l => l.Key.StartsWith(library + "/", StringComparison.Ordinal))
                .Value!["runtime"]![library + ".dll"]!["localPath"] = newPath);

        var target = System.IO.Path.GetFullPath(System.IO.Path.Combine(pluginFolder, newPath));
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
        File.Move(System.IO.Path.Combine(pluginFolder, library + ".dll"), target);
        return target;
    }

    /// <summary>改寫 .deps.json 裡的函式庫清單。</summary>
    public static void EditDepsFile(string pluginFolder, Action<JsonObject> edit)
    {
        var file = System.IO.Path.Combine(pluginFolder, System.IO.Path.GetFileName(pluginFolder) + ".deps.json");
        var deps = JsonNode.Parse(File.ReadAllText(file))!;
        edit(deps["targets"]!.AsObject().Single().Value!.AsObject());
        File.WriteAllText(file, deps.ToJsonString());
    }

    /// <summary>建立指到資料夾的連結。Windows 用 junction，不需要特別的權限。</summary>
    public static void LinkFolder(string link, string target)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(link, target);
            return;
        }

        using var mklink = Process.Start(new ProcessStartInfo
        {
            FileName = System.IO.Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            Arguments = $"/d /c mklink /J \"{link}\" \"{target}\"",
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        })!;
        mklink.StandardOutput.ReadToEnd();
        var error = mklink.StandardError.ReadToEnd();
        mklink.WaitForExit();
        Assert.True(mklink.ExitCode == 0 && IsLink(link), $"建立不了 junction {link}：{error}");
    }

    /// <summary>把資料夾換成連結，指到複製去 <paramref name="target"/> 的內容。</summary>
    public static void ReplaceFolderWithLink(string folder, string target)
    {
        MoveFolder(folder, target);
        LinkFolder(folder, target);
    }

    /// <summary>把資料夾的內容搬到 <paramref name="target"/>。</summary>
    public static void MoveFolder(string folder, string target)
    {
        // 不用 Directory.Move：防毒軟體還開著剛複製好的 DLL 時，Windows 不讓搬資料夾
        CopyTree(folder, target, file => file);
        DeleteTree(folder);
    }

    /// <summary>
    /// 把檔案換成連結，指到搬去 <paramref name="target"/> 的原檔。沒有建立檔案連結的權限時，略過這個測試。
    /// CI 上不會略過，會讓測試失敗，不然這項安全規則可能從來沒有檢查過。
    /// </summary>
    public static void ReplaceWithLink(string file, string target)
    {
        File.Move(file, target);
        try
        {
            File.CreateSymbolicLink(file, target);
        }
        catch (IOException ex) when (OperatingSystem.IsWindows() && (ex.HResult & 0xFFFF) == 1314 && Environment.GetEnvironmentVariable("CI") is null)
        {
            Assert.Skip("這台 Windows 的帳號沒有建立檔案連結的權限（要開啟開發人員模式或用系統管理員執行）。");
        }
        Assert.True(IsLink(file));
    }

    /// <summary>讓目前的使用者列不出資料夾的內容，Dispose 的時候恢復。擋不住目前的程序時，略過這個測試。</summary>
    public static IDisposable DenyListing(DirectoryInfo folder)
    {
        var undo = new Undo(OperatingSystem.IsWindows() ? DenyOnWindows(folder) : DenyOnUnix(folder));
        try
        {
            folder.GetFileSystemInfos();
        }
        catch (UnauthorizedAccessException)
        {
            return undo;
        }

        undo.Dispose();
        Assert.Skip("這個程序不受檔案權限限制，例如 root，或是從 Git Bash 啟動、開著備份權限的系統管理員。");
        return undo;
    }

    [SupportedOSPlatform("windows")]
    private static Action DenyOnWindows(DirectoryInfo folder)
    {
        var access = folder.GetAccessControl();
        var deny = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ListDirectory, AccessControlType.Deny);
        access.AddAccessRule(deny);
        folder.SetAccessControl(access);
        return () =>
        {
            access.RemoveAccessRule(deny);
            folder.SetAccessControl(access);
        };
    }

    [UnsupportedOSPlatform("windows")]
    private static Action DenyOnUnix(DirectoryInfo folder)
    {
        var mode = folder.UnixFileMode;
        folder.UnixFileMode = UnixFileMode.None;
        return () => folder.UnixFileMode = mode;
    }

    private sealed class Undo(Action action) : IDisposable
    {
        public void Dispose() => action();
    }

    /// <summary>刪掉整個資料夾。碰到連結只刪連結本身，不會動到連結指到的內容。</summary>
    public static void DeleteTree(string folder)
    {
        // Directory.Delete(recursive: true) 在 Windows 碰到 junction 會丟「參數錯誤」，所以自己一層一層刪
        foreach (var entry in new DirectoryInfo(folder).GetFileSystemInfos())
        {
            if (entry is DirectoryInfo && !IsLink(entry.FullName)) DeleteTree(entry.FullName);
            else entry.Delete();
        }
        Directory.Delete(folder);
    }

    private static bool IsLink(string path) => File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);

    private static string CreateRoot()
    {
        var root = System.IO.Path.Combine(AppContext.BaseDirectory, "PluginRuns");
        if (Directory.Exists(root)) DeleteTree(root);
        return root;
    }
}
