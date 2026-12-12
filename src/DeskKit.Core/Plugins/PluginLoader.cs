using System.IO.Enumeration;
using System.Reflection;
using System.Runtime.Loader;

namespace DeskKit.Core.Plugins;

/// <summary>一個插件資料夾的載入結果。<paramref name="Plugin"/> 和 <paramref name="Error"/> 剛好有一個不是 null。</summary>
/// <remarks><c>ToString()</c> 會呼叫插件物件或例外自己的 <c>ToString()</c>，也就是執行插件的程式碼，可能很慢或丟例外。</remarks>
/// <typeparam name="T">主程式和插件之間的約定。</typeparam>
/// <param name="FolderName">插件資料夾的名稱，不含路徑。</param>
/// <param name="Plugin">建立好的插件。載入失敗時是 null。</param>
/// <param name="Error">
/// 載入失敗的原因，<see cref="PluginLoader{T}"/> 給的一定是 <see cref="PluginLoadException"/>。
/// <see cref="Exception.Message"/> 是給人看的，會寫出是哪個資料夾、哪裡有問題。
/// 中文說明後面會接 .NET 或插件自己的錯誤訊息，那一段可能是英文，也可能有換行。
/// 如果是別的例外造成的，原本的例外在 <see cref="Exception.InnerException"/>。載入成功時是 null。
/// </param>
public sealed record LoadedPlugin<T>(string FolderName, T? Plugin, Exception? Error) where T : class;

/// <summary>
/// <see cref="PluginLoader{T}"/> 載入一個插件資料夾失敗的原因。
/// <see cref="Exception.Message"/> 是「插件資料夾「{<paramref name="folderName"/>}」沒有載入：」接上 <paramref name="reason"/> 和 <paramref name="detail"/>。
/// </summary>
/// <param name="folderName">插件資料夾的名稱，不含路徑。</param>
/// <param name="reason">DeskKit 寫的中文原因，例如「讀不了主檔「Hello.dll」…」。說明連結或路徑的問題時會寫出路徑。</param>
/// <param name="detail">
/// 接在 <paramref name="reason"/> 後面的 .NET 或插件自己的錯誤訊息，可能是英文、有換行、有完整路徑。沒有的話是 null。
/// </param>
/// <param name="thrownByPlugin">true 代表插件的建構式丟出例外，<paramref name="detail"/> 是插件的訊息，不是 .NET 的。</param>
/// <param name="innerException">原本的例外。</param>
public sealed class PluginLoadException(string folderName, string reason, string? detail = null, bool thrownByPlugin = false, Exception? innerException = null)
    : InvalidOperationException($"插件資料夾「{folderName}」沒有載入：{reason}{detail}", innerException)
{
    /// <summary>插件資料夾的名稱，不含路徑。</summary>
    public string FolderName { get; } = folderName;

    /// <summary>DeskKit 寫的中文原因。說明連結或路徑的問題時會寫出路徑。</summary>
    public string Reason { get; } = reason;

    /// <summary>接在 <see cref="Reason"/> 後面的 .NET 或插件自己的錯誤訊息，可能是英文、有換行、有完整路徑。沒有的話是 null。</summary>
    public string? Detail { get; } = detail;

    /// <summary>true 代表插件的建構式丟出例外，<see cref="Detail"/> 是插件的訊息，不是 .NET 的。</summary>
    public bool ThrownByPlugin { get; } = thrownByPlugin;
}

/// <summary>
/// 從資料夾載入別人寫的插件。每個子資料夾是一個插件，主檔是「{資料夾名稱}.dll」，
/// 裡面要剛好有一個實作 <typeparamref name="T"/>、可以不帶參數建立的公開類別。
/// 資料夾名稱和主檔名稱不同的話，用 <see cref="Load"/> 指定主檔名稱。
/// </summary>
/// <remarks>
/// <para>
/// <b>安全：插件能做主程式能做的任何事，包含讀取密碼、刪除檔案、讓主程式當掉。</b>
/// 每個插件有自己的 <see cref="AssemblyLoadContext"/>，作用只是分開函式庫的版本，不是安全邊界，擋不住惡意的插件。
/// 使用 <see cref="PluginLoader{T}"/> 的程式要自己確認插件來源可信，再交給它載入。
/// </para>
/// <para>
/// 函式庫從哪裡來：<typeparamref name="T"/> 所在的組件，以及建構式列出的組件，一定用主程式的那一份，只看名稱，不看版本。
/// 其他的優先用插件資料夾裡的，所以兩個插件可以用同一個函式庫的不同版本。插件沒有帶的，用主程式或 .NET 的。
/// 插件帶了哪些函式庫，以「{主檔名稱}.deps.json」為準，沒有這個檔案時是主檔旁邊的所有 DLL。
/// <see cref="LoadAll"/> 的主檔名稱是資料夾名稱，<see cref="Load"/> 用呼叫的人給的主檔名稱。
/// 「{主檔名稱}.deps.json」寫到插件資料夾外面的函式庫不會載入，當作插件沒有帶。
/// 有的函式庫到第一次用到才載入，少了這種函式庫時 <see cref="LoadAll"/> 不會發現，用到的時候才會丟 <see cref="FileNotFoundException"/>。
/// </para>
/// <para>
/// 不載入連結：插件資料夾本身是連結，或裡面任何一層有連結，整個插件都不載入。
/// Windows 的 reparse point 都算連結，OneDrive 這類雲端同步資料夾裡的內容也可能是，插件不要放在那裡。
/// 第一次用到才載入的函式庫，載入前會再檢查一次，有連結就丟 <see cref="FileLoadException"/>。
/// 語言資源也會檢查，但 <see cref="System.Resources.ResourceManager"/> 會忽略這個例外，改用預設語言。
/// </para>
/// </remarks>
/// <typeparam name="T">主程式和插件之間的約定，通常是介面。插件要用主程式的這一份來編譯。</typeparam>
/// <param name="sharedAssemblies">
/// 除了 <typeparamref name="T"/> 所在的組件，還有哪些組件要和插件共用。
/// 約定用到別的組件裡的型別時，那些組件也要列出來，不然插件和主程式各有一份，型別會對不起來。
/// </param>
/// <exception cref="ArgumentNullException"><paramref name="sharedAssemblies"/> 是 null。</exception>
/// <exception cref="ArgumentException">要共用的組件裡有 null，或有兩個不同的組件同名。</exception>
public sealed class PluginLoader<T>(params Assembly[] sharedAssemblies) where T : class
{
    private readonly Dictionary<string, Assembly> _shared = ByName(sharedAssemblies);

    /// <summary>載入資料夾裡的所有插件，並各建立一個物件。一個插件失敗不影響其他插件，原因在那個插件的 <see cref="LoadedPlugin{T}.Error"/>。</summary>
    /// <remarks>
    /// <para>
    /// 這個方法會執行插件的程式碼，所以只從一個執行緒呼叫，不要同時呼叫好幾次。
    /// 插件的建構式就在呼叫的那個執行緒上執行。插件會建立畫面物件的話，要在 UI 執行緒呼叫。
    /// 建構式執行多久，那個執行緒就卡住多久。建構式不返回，這個方法就不會返回。
    /// </para>
    /// <para>
    /// 通常程式啟動時呼叫一次就好。再呼叫一次會重新載入一份，得到新的物件，和前一次的插件型別不同、static 欄位也分開。
    /// 載入過的插件不會卸載，包含載入失敗的。Windows 會鎖住載入過的 DLL，到程式結束才能換掉或刪除。
    /// </para>
    /// </remarks>
    /// <param name="pluginsFolder">
    /// 放插件的資料夾。可以是連結。直接放在裡面的檔案會忽略。
    /// 插件的完整路徑不能有 <see cref="Path.PathSeparator"/>（Windows 是「;」，macOS 是「:」），不然那個插件不會載入，原因在 <see cref="LoadedPlugin{T}.Error"/>。
    /// macOS 上如果路徑經過連結，連結指到的真正位置也不能有。
    /// 資料夾名稱就是主檔名稱，所以也不能有「\」，macOS 可以建立這種資料夾。
    /// </param>
    /// <returns>每個子資料夾一筆，依資料夾名稱排序（ordinal，大寫在小寫前面）。資料夾不存在時是空的。</returns>
    /// <exception cref="ArgumentException"><paramref name="pluginsFolder"/> 是空字串。</exception>
    /// <exception cref="ArgumentNullException"><paramref name="pluginsFolder"/> 是 null。</exception>
    /// <exception cref="IOException">列不出子資料夾，例如 <paramref name="pluginsFolder"/> 是一個檔案。</exception>
    /// <exception cref="UnauthorizedAccessException">沒有權限讀取 <paramref name="pluginsFolder"/>。</exception>
    public IReadOnlyList<LoadedPlugin<T>> LoadAll(string pluginsFolder)
    {
        ArgumentException.ThrowIfNullOrEmpty(pluginsFolder);

        string[] folders;
        try
        {
            folders = Directory.GetDirectories(Path.GetFullPath(pluginsFolder));
        }
        catch (DirectoryNotFoundException)
        {
            return [];
        }

        return folders.OrderBy(Path.GetFileName, StringComparer.Ordinal)
            .Select(folder => LoadFolder(folder, Path.GetFileName(folder))).ToList();
    }

    private static Dictionary<string, Assembly> ByName(Assembly[] sharedAssemblies)
    {
        ArgumentNullException.ThrowIfNull(sharedAssemblies);
        if (sharedAssemblies.Contains(null)) throw new ArgumentException("要共用的組件裡有 null。", nameof(sharedAssemblies));

        return sharedAssemblies.Append(typeof(T).Assembly).Distinct().ToDictionary(a => a.GetName().Name!, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>載入一個插件資料夾，主檔是「{mainName}.dll」，函式庫清單是「{mainName}.deps.json」。其他規則和 <see cref="LoadAll"/> 一樣。</summary>
    /// <remarks>
    /// 資料夾名稱和主檔名稱可以不同，例如資料夾用隨機的名稱，主檔還是原本的名稱。
    /// 同 <see cref="LoadAll"/>，這個方法會執行插件的程式碼，只從一個執行緒呼叫。
    /// </remarks>
    /// <param name="folder">插件資料夾的完整路徑。</param>
    /// <param name="mainName">主檔名稱，不含 .dll，不能有路徑。</param>
    /// <returns>載入結果，<see cref="LoadedPlugin{T}.FolderName"/> 是資料夾名稱。失敗時原因在 <see cref="LoadedPlugin{T}.Error"/>。</returns>
    /// <exception cref="ArgumentException"><paramref name="folder"/> 或 <paramref name="mainName"/> 是空字串，或 <paramref name="mainName"/> 有路徑字元。</exception>
    /// <exception cref="ArgumentNullException"><paramref name="folder"/> 或 <paramref name="mainName"/> 是 null。</exception>
    public LoadedPlugin<T> Load(string folder, string mainName)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        ArgumentException.ThrowIfNullOrEmpty(mainName);
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (!IsFileIn(folder, mainName))
            throw new ArgumentException("主檔名稱只能是檔名，不能有路徑。", nameof(mainName));

        return LoadFolder(folder, mainName);
    }

    // 兩種分隔字元和「:」都擋，不看目前的系統，這樣同一份插件在哪個系統上的結果都一樣。
    // 「C:evil」會讓 Path.Combine 丟掉資料夾，「a:b」在 NTFS 是 alternate data stream
    private static bool IsFileIn(string folder, string mainName) =>
        !mainName.AsSpan().ContainsAny('/', '\\', ':') && mainName.AsSpan().IndexOfAny(Path.GetInvalidFileNameChars()) < 0
        && mainName == Path.GetFileName(mainName) && mainName is not ("." or "..")
        && Path.GetDirectoryName(Path.GetFullPath(Path.Combine(folder, mainName + ".dll"))) == folder;

    private LoadedPlugin<T> LoadFolder(string folder, string mainName)
    {
        var name = Path.GetFileName(folder);
        var main = Path.Combine(folder, mainName + ".dll");

        // 每一步開始前，先寫好這一步失敗時要說的話，訊息才會指到真正有問題的地方
        var problem = "讀不了插件資料夾，沒辦法確認裡面有沒有連結。";
        var creating = false;
        try
        {
            if (PluginLoadContext.FindLink(folder) is { } link) return Failed(PluginLoadContext.LinkProblem(link));
            var location = PluginLoadContext.PathForResolver(folder);
            if (location.Contains(Path.PathSeparator))
                return Failed($"完整路徑不能有「{Path.PathSeparator}」，不然 .NET 找不到插件帶的函式庫。請改名或換位置：{location}");
            // LoadAll 用資料夾名稱當主檔名稱，在這裡丟例外的話，其他插件也載入不了
            if (!IsFileIn(folder, mainName)) return Failed("資料夾名稱也是主檔名稱，不能有「\\」這種路徑用的字。請改名。");
            if (!File.Exists(main)) return Failed($"裡面沒有主檔「{mainName}.dll」。");

            problem = $"看不出插件帶了哪些函式庫，「{mainName}.deps.json」可能壞了。";
            var context = new PluginLoadContext(folder, main, _shared);

            problem = $"讀不了主檔「{mainName}.dll」，可能不是 .NET 函式庫、檔案壞了，或被別的程式鎖住。";
            var assembly = context.LoadFromAssemblyPath(main);

            problem = "讀不出主檔裡的類別，可能有函式庫少了或壞了，或是用不同版本的約定編譯的。";
            var classes = assembly.GetTypes()
                .Where(t => t.IsClass && t.IsVisible && !t.IsAbstract && !t.ContainsGenericParameters && t.IsAssignableTo(typeof(T)))
                .ToList();
            var usable = classes.Where(t => t.GetConstructor(Type.EmptyTypes) is not null).ToList();
            if (classes.Count == 0) return Failed($"主檔裡沒有實作 {typeof(T)} 的公開類別。");
            if (usable.Count == 0) return Failed($"{Names(classes)} 少了沒有參數的公開建構式，建立不了。");
            if (usable.Count > 1) return Failed($"實作 {typeof(T)} 的公開類別只能有一個，主檔裡有 {usable.Count} 個：{Names(usable)}。");

            problem = $"建立 {usable[0]} 的時候丟出例外：";
            creating = true;
            // DoNotWrapExceptions：建構式丟的例外原樣丟出來，不會包成 TargetInvocationException
            var plugin = Activator.CreateInstance(
                usable[0], BindingFlags.Public | BindingFlags.Instance | BindingFlags.DoNotWrapExceptions, null, null, null);
            return new(name, (T)plugin!, null);
        }
        catch (Exception ex)
        {
            return new(name, null, new PluginLoadException(name, problem, Explain(ex), creating, ex));
        }

        LoadedPlugin<T> Failed(string reason) => new(name, null, new PluginLoadException(name, reason));

        static string Names(IEnumerable<Type> types) => string.Join("、", types);
    }

    private static string Explain(Exception ex)
    {
        if (ex is ReflectionTypeLoadException { LoaderExceptions.Length: > 0 } types)
            return string.Join(" ", types.LoaderExceptions.OfType<Exception>().Select(Explain).Distinct());

        var text = MessageOf(ex);
        // .NET 的這幾種例外只說哪個型別或函式庫失敗，真正的原因在裡面那一層
        while (ex is (TypeInitializationException or BadImageFormatException or FileLoadException) && ex.InnerException is { } cause)
        {
            text += " " + MessageOf(cause);
            ex = cause;
        }
        return text;
    }

    // 在這裡丟例外的話，其他插件的結果就全部沒了
    private static string MessageOf(Exception ex) => ForeignException.TryRead(ex, e => e.Message)?.Trim() ?? ex.GetType().ToString();
}

// 每個插件一個，同名的函式庫才能各用各的版本
file sealed class PluginLoadContext(string folder, string mainFile, IReadOnlyDictionary<string, Assembly> shared)
    : AssemblyLoadContext(Path.GetFileName(folder))
{
    private readonly AssemblyDependencyResolver _resolver = new(mainFile);

    protected override Assembly? Load(AssemblyName name)
    {
        if (shared.TryGetValue(name.Name!, out var hostCopy)) return hostCopy;

        var resolved = _resolver.ResolveAssemblyToPath(name);
        var file = resolved is null ? null : FindOwnFile(resolved);

        // null 代表插件沒有帶，.NET 會改用主程式的那一份
        // 語言資源沒找到也要檢查連結，因為 .NET 接著會自己到 DLL 旁邊的資料夾找
        if (file is null && string.IsNullOrEmpty(name.CultureName)) return null;

        // 第一次用到的時候，離 LoadAll 檢查可能已經很久
        if (FindLink(folder) is { } link) throw new FileLoadException(LinkProblem(link));
        return file is null ? null : LoadFromAssemblyPath(file);
    }

    // .deps.json 可以寫資料夾外面的位置，所以不直接載入解析器給的路徑，只拿插件資料夾名稱後面那段，接回 folder 再找
    // 不比對開頭是不是 folder，因為 macOS 的解析器會先把路徑上的連結換成真正的位置，寫法會不一樣
    private string? FindOwnFile(string resolved)
    {
        var folderName = Path.GetFileName(folder);
        var parts = Path.GetFullPath(resolved).Split(Path.DirectorySeparatorChar);
        for (var i = 0; i < parts.Length - 1; i++)
        {
            if (parts[i] != folderName) continue;
            var own = Path.Join([folder, .. parts[(i + 1)..]]);
            if (File.Exists(own)) return own;
        }
        return null;
    }

    // 解析器看到的路徑。Windows 照原本的寫法，其他系統會把路徑上的連結都換成真正的位置
    public static string PathForResolver(string path) =>
        OperatingSystem.IsWindows() ? path : RealPath.Of(path, part => new FileInfo(part).LinkTarget);

    public static string LinkProblem(string link) => $"「{link}」是連結（reparse point），內容可能在別的地方。請換成真正的檔案或資料夾。";

    public static string? FindLink(string folder)
    {
        if (IsLink(File.GetAttributes(folder))) return folder;

        // 隱藏的也要檢查，讀不到的要丟例外，不能當作沒有連結
        var everything = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.None, IgnoreInaccessible = false };
        return new FileSystemEnumerable<string>(folder, (ref FileSystemEntry e) => e.ToFullPath(), everything)
        {
            ShouldIncludePredicate = (ref FileSystemEntry e) => IsLink(e.Attributes),
            ShouldRecursePredicate = (ref FileSystemEntry e) => !IsLink(e.Attributes),
        }.FirstOrDefault();
    }

    private static bool IsLink(FileAttributes attributes) => attributes.HasFlag(FileAttributes.ReparsePoint);
}
