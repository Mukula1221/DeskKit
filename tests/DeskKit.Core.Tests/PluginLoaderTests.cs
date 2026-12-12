using System.Globalization;
using System.Reflection;
using System.Resources;
using System.Runtime.Loader;
using Contract;
using DeskKit.Core.Plugins;

namespace DeskKit.Core.Tests;

public sealed class PluginLoaderTests
{
    private const string HostHelper = "Helper 2";

    private readonly PluginSandbox _box = new();

    private IReadOnlyList<LoadedPlugin<IGreeter>> LoadAll() => new PluginLoader<IGreeter>().LoadAll(_box.Plugins);

    private static string? LoadedFrom(object plugin, string library) =>
        AssemblyLoadContext.GetLoadContext(plugin.GetType().Assembly)!.Assemblies.SingleOrDefault(a => a.GetName().Name == library)?.Location;

    // 不管是誰載入的，整個程式裡來自這個資料夾的 DLL
    private static IEnumerable<string> LoadedFromInside(string folder) =>
        AssemblyLoadContext.All.SelectMany(c => c.Assemblies).Where(a => !a.IsDynamic).Select(a => a.Location)
            .Where(f => f.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.Ordinal));

    // 錯誤要說是哪個資料夾、為什麼，而且不能同時給出插件
    private static void AssertReported<T>(LoadedPlugin<T> result, string folder, params string[] reasons) where T : class
    {
        Assert.Equal(folder, result.FolderName);
        Assert.Null(result.Plugin);
        Assert.NotNull(result.Error);
        Assert.All([folder, .. reasons], text => Assert.Contains(text, result.Error.Message));
    }

    private static string Greet(LoadedPlugin<IGreeter> result)
    {
        Assert.Null(result.Error);
        Assert.NotNull(result.Plugin);
        return result.Plugin.Greet();
    }

    [Fact]
    public void LoadsAPlugin_FromItsOwnFolder()
    {
        var folder = _box.Install("Greeter");

        var result = Assert.Single(LoadAll());

        Assert.Equal("Greeter", result.FolderName);
        Assert.Equal("Greeter + Helper 1", Greet(result));
        Assert.Equal(Path.Combine(folder, "Greeter.dll"), result.Plugin!.GetType().Assembly.Location);
    }

    [Fact]
    public void PluginsWithDifferentVersionsOfTheSameLibrary_BothWork()
    {
        var oldFolder = _box.Install("Greeter");
        var newFolder = _box.Install("NewGreeter");

        var results = LoadAll();

        Assert.Equal(["Greeter + Helper 1", "NewGreeter + Helper 2"], results.Select(Greet));
        Assert.Equal(Path.Combine(oldFolder, "Helper.dll"), LoadedFrom(results[0].Plugin!, "Helper"));
        Assert.Equal(Path.Combine(newFolder, "Helper.dll"), LoadedFrom(results[1].Plugin!, "Helper"));
    }

    [Fact]
    public void LibraryThePluginBrings_WinsOverTheHostsNewerCopy()
    {
        Assert.Equal(HostHelper, Helper.Phrase.Text);
        _box.Install("Greeter");

        Assert.Equal("Greeter + Helper 1", Greet(Assert.Single(LoadAll())));
    }

    [Fact]
    public void LibraryThePluginDoesNotBring_ComesFromTheHost()
    {
        File.Delete(Path.Combine(_box.Install("Greeter"), "Helper.dll"));

        Assert.Equal($"Greeter + {HostHelper}", Greet(Assert.Single(LoadAll())));
    }

    [Fact]
    public void PluginWithoutADepsFile_UsesTheLibrariesNextToIt()
    {
        File.Delete(Path.Combine(_box.Install("Greeter"), "Greeter.deps.json"));

        Assert.Equal("Greeter + Helper 1", Greet(Assert.Single(LoadAll())));
    }

    [Fact]
    public void AssemblyOfTheContract_AlwaysComesFromTheHost()
    {
        var folder = _box.Install("Greeter");
        Assert.True(File.Exists(Path.Combine(folder, "Contract.dll")));

        var result = Assert.Single(LoadAll());

        Assert.Equal("Greeter + Helper 1", Greet(result));
        Assert.Null(LoadedFrom(result.Plugin!, "Contract"));
    }

    [Fact]
    public void SharedAssembly_ComesFromTheHost_EvenWhenThePluginBringsItsOwnCopy()
    {
        var folder = _box.Install("Greeter");
        Assert.True(File.Exists(Path.Combine(folder, "Helper.dll")));

        var result = Assert.Single(new PluginLoader<IGreeter>(typeof(Helper.Phrase).Assembly).LoadAll(_box.Plugins));

        Assert.Equal($"Greeter + {HostHelper}", Greet(result));
        Assert.Null(LoadedFrom(result.Plugin!, "Helper"));
    }

    // 把 Greeter 裝好再改資料夾名稱，主檔和 .deps.json 還是叫 Greeter
    private string InstallInFolderNamed(string folderName)
    {
        var target = Path.Combine(_box.Plugins, folderName);
        PluginSandbox.MoveFolder(_box.Install("Greeter"), target);
        return target;
    }

    [Fact]
    public void Load_UsesTheGivenMainFile_WhenTheFolderHasAnotherName()
    {
        var name = Guid.NewGuid().ToString("N");
        var folder = InstallInFolderNamed(name);

        var result = new PluginLoader<IGreeter>().Load(folder, "Greeter");

        Assert.Equal(name, result.FolderName);
        Assert.Equal("Greeter + Helper 1", Greet(result));
        Assert.Equal(Path.Combine(folder, "Greeter.dll"), result.Plugin!.GetType().Assembly.Location);
    }

    [Fact]
    public void Load_FindsLibrariesFromTheMainFilesDepsJson()
    {
        // MoveLibrary 找 .deps.json 是用資料夾名稱，所以要在改名之前搬
        PluginSandbox.MoveLibrary(_box.Install("Greeter"), "Helper", "lib/Helper.dll");
        var folder = Path.Combine(_box.Plugins, Guid.NewGuid().ToString("N"));
        PluginSandbox.MoveFolder(Path.Combine(_box.Plugins, "Greeter"), folder);

        var result = new PluginLoader<IGreeter>().Load(folder, "Greeter");

        Assert.Equal("Greeter + Helper 1", Greet(result));
        Assert.Equal(Path.Combine(folder, "lib", "Helper.dll"), LoadedFrom(result.Plugin!, "Helper"));
    }

    [Fact]
    public void Load_NamesTheMainFile_WhenItIsMissing()
    {
        var name = Guid.NewGuid().ToString("N");
        var folder = InstallInFolderNamed(name);

        var result = new PluginLoader<IGreeter>().Load(folder, "Other");

        AssertReported(result, name, "Other.dll");
        Assert.DoesNotContain(name + ".dll", result.Error!.Message);
    }

    [Theory]
    [InlineData("..\\Greeter")]
    [InlineData("a/b")]
    [InlineData("..")]
    [InlineData("C:evil")]
    [InlineData("a:b")]
    public void Load_RefusesAMainNameWithAPath(string mainName)
    {
        var folder = InstallInFolderNamed(Guid.NewGuid().ToString("N"));

        Assert.Throws<ArgumentException>(() => new PluginLoader<IGreeter>().Load(folder, mainName));
    }

    [Fact]
    public void Load_RefusesAnEmptyMainName()
    {
        var folder = InstallInFolderNamed(Guid.NewGuid().ToString("N"));

        Assert.Throws<ArgumentException>(() => new PluginLoader<IGreeter>().Load(folder, ""));
    }

    [Fact]
    public void Load_RefusesAnEmptyFolder()
    {
        Assert.Throws<ArgumentException>(() => new PluginLoader<IGreeter>().Load("", "Greeter"));
    }

    [Fact]
    public void Load_RejectsLinks_LikeLoadAll()
    {
        var elsewhere = PluginSandbox.InstallTo(_box.Outside, "Greeter");
        var folder = Path.Combine(_box.Plugins, "Greeter");
        PluginSandbox.LinkFolder(folder, elsewhere);

        var viaLoadAll = Assert.Single(LoadAll());
        var viaLoad = new PluginLoader<IGreeter>().Load(folder, "Greeter");

        AssertReported(viaLoad, "Greeter", "連結");
        Assert.Equal(viaLoadAll.Error!.Message, viaLoad.Error!.Message);
        Assert.Empty(LoadedFromInside(_box.Outside));
    }

    [Fact]
    public void ListingTheAssemblyOfTheContract_ChangesNothing()
    {
        _box.Install("Greeter");

        var result = Assert.Single(new PluginLoader<IGreeter>(typeof(IGreeter).Assembly).LoadAll(_box.Plugins));

        Assert.Equal("Greeter + Helper 1", Greet(result));
    }

    [Fact]
    public void TwoSharedAssembliesWithTheSameName_AreRefused()
    {
        var other = new AssemblyLoadContext("other")
            .LoadFromAssemblyPath(Path.Combine(_box.Install("Greeter"), "Helper.dll"));

        Assert.Throws<ArgumentException>(() => new PluginLoader<IGreeter>(typeof(Helper.Phrase).Assembly, other));
    }

    [Fact]
    public void SharedAssembliesThatAreNull_AreRefused()
    {
        Assert.Throws<ArgumentNullException>("sharedAssemblies", () => new PluginLoader<IGreeter>(null!));
        Assert.Throws<ArgumentException>("sharedAssemblies", () => new PluginLoader<IGreeter>(typeof(Helper.Phrase).Assembly, null!));
    }

    [Fact]
    public void BrokenFile_DoesNotStopTheOthers()
    {
        _box.Install("Greeter");
        _box.Install("NewGreeter");
        var bad = Directory.CreateDirectory(Path.Combine(_box.Plugins, "bad")).FullName;
        File.WriteAllText(Path.Combine(bad, "bad.dll"), "這不是 DLL");

        var results = LoadAll();

        Assert.Equal(["Greeter", "NewGreeter", "bad"], results.Select(r => r.FolderName));
        Assert.Equal(["Greeter + Helper 1", "NewGreeter + Helper 2"], results.Take(2).Select(Greet));
        AssertReported(results[2], "bad", "bad.dll", "不是");
        Assert.IsType<BadImageFormatException>(results[2].Error!.InnerException);
    }

    // 主程式要能只顯示中文原因，英文的 .NET 訊息和路徑另外放。插件自己丟的訊息要分得出來
    [Fact]
    public void Error_KeepsTheReason_ApartFromTheDetail()
    {
        _box.Install("Faulty");
        var bad = Directory.CreateDirectory(Path.Combine(_box.Plugins, "bad")).FullName;
        File.WriteAllText(Path.Combine(bad, "bad.dll"), "這不是 DLL");
        Directory.CreateDirectory(Path.Combine(_box.Plugins, "empty"));

        var results = LoadAll();

        Assert.Equal(["Faulty", "bad", "empty"], results.Select(r => r.FolderName));
        var faulty = Assert.IsType<PluginLoadException>(results[0].Error);
        Assert.Equal(("Faulty", "建立 Faulty.ThrowsWhenCreated 的時候丟出例外：", "今天不想打招呼", true),
            (faulty.FolderName, faulty.Reason, faulty.Detail, faulty.ThrownByPlugin));
        var broken = Assert.IsType<PluginLoadException>(results[1].Error);
        Assert.Equal(("bad", "讀不了主檔「bad.dll」，可能不是 .NET 函式庫、檔案壞了，或被別的程式鎖住。", false),
            (broken.FolderName, broken.Reason, broken.ThrownByPlugin));
        Assert.Contains(Path.Combine(bad, "bad.dll"), broken.Detail);
        Assert.Equal($"插件資料夾「bad」沒有載入：{broken.Reason}{broken.Detail}", broken.Message);
        Assert.IsType<BadImageFormatException>(broken.InnerException);
        var empty = Assert.IsType<PluginLoadException>(results[2].Error);
        Assert.Equal(("裡面沒有主檔「empty.dll」。", null, false), (empty.Reason, empty.Detail, empty.ThrownByPlugin));
        Assert.Equal("插件資料夾「empty」沒有載入：裡面沒有主檔「empty.dll」。", empty.Message);
    }

    [Fact]
    public void BrokenDepsFile_IsReported()
    {
        File.WriteAllText(Path.Combine(_box.Install("Greeter"), "Greeter.deps.json"), "{ 壞掉");
        _box.Install("NewGreeter");

        var results = LoadAll();

        AssertReported(results[0], "Greeter", "「Greeter.deps.json」可能壞了");
        Assert.IsType<InvalidOperationException>(results[0].Error!.InnerException);
        Assert.Equal("NewGreeter + Helper 2", Greet(results[1]));
    }

    [Fact]
    public void PluginThatThrowsInItsConstructor_IsReported()
    {
        _box.Install("Faulty");
        _box.Install("Greeter");

        var results = LoadAll();

        AssertReported(results[0], "Faulty", "ThrowsWhenCreated", "今天不想打招呼");
        Assert.Equal("今天不想打招呼", Assert.IsType<TimeoutException>(results[0].Error!.InnerException).Message);
        Assert.Equal("Greeter + Helper 1", Greet(results[1]));
    }

    [Fact]
    public void FolderWithoutAMatchingClass_IsReported()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_box.Plugins, "Helper")).FullName;
        File.Copy(Path.Combine(_box.Install("Greeter"), "Helper.dll"), Path.Combine(folder, "Helper.dll"));

        var results = LoadAll();

        Assert.Equal("Greeter + Helper 1", Greet(results[0]));
        AssertReported(results[1], "Helper", "沒有", "Contract.IGreeter");
    }

    [Fact]
    public void ClassesThatCannotBeCreated_DoNotCount()
    {
        _box.Install("Faulty");

        var none = Assert.Single(new PluginLoader<IHasNoUsableClass>().LoadAll(_box.Plugins));
        var one = Assert.Single(new PluginLoader<IHasOneUsableClass>().LoadAll(_box.Plugins));

        AssertReported(none, "Faulty", "沒有", "Contract.IHasNoUsableClass");
        Assert.Null(one.Error);
        Assert.Equal("Faulty.UsableOne", one.Plugin!.GetType().FullName);
    }

    [Fact]
    public void MoreThanOneMatchingClass_IsReported()
    {
        _box.Install("Faulty");

        var result = Assert.Single(new PluginLoader<IHasTwoClasses>().LoadAll(_box.Plugins));

        AssertReported(result, "Faulty", "Faulty.FirstOfTwo", "Faulty.SecondOfTwo");
    }

    [Fact]
    public void ClassWithoutAParameterlessConstructor_IsReported()
    {
        _box.Install("Faulty");

        var result = Assert.Single(new PluginLoader<INeedsArguments>().LoadAll(_box.Plugins));

        AssertReported(result, "Faulty", "Faulty.NeedsAName", "沒有參數的公開建構式");
    }

    [Fact]
    public void TypesThatCannotBeLoaded_AreReportedWithTheMissingLibrary()
    {
        File.Delete(Path.Combine(_box.Install("NewGreeter"), "GreeterBase.dll"));

        var result = Assert.Single(LoadAll());

        AssertReported(result, "NewGreeter", "GreeterBase");
        var original = Assert.IsType<ReflectionTypeLoadException>(result.Error!.InnerException);
        Assert.Contains(original.LoaderExceptions, e => e is FileNotFoundException f && f.FileName!.StartsWith("GreeterBase,"));
    }

    [Fact]
    public void ConstructorsThatCannotBeRead_AreReported()
    {
        File.Delete(Path.Combine(_box.Install("Faulty"), "GreeterBase.dll"));
        _box.Install("Greeter");

        var results = new PluginLoader<IHasTwoConstructors>().LoadAll(_box.Plugins);

        Assert.Equal(["Faulty", "Greeter"], results.Select(r => r.FolderName));
        AssertReported(results[0], "Faulty", "GreeterBase");
        Assert.IsType<FileNotFoundException>(results[0].Error!.InnerException);
    }

    private LoadedPlugin<T> LoadFaultyBesideAHealthyPlugin<T>() where T : class
    {
        _box.Install("Faulty");
        _box.Install("Greeter");

        var results = new PluginLoader<T>().LoadAll(_box.Plugins);

        Assert.Equal(["Faulty", "Greeter"], results.Select(r => r.FolderName));
        Assert.Null(results[1].Error);
        Assert.NotNull(results[1].Plugin);
        return results[0];
    }

    [Fact]
    public void ExceptionWhoseMessageThrows_DoesNotStopTheOthers()
    {
        var result = LoadFaultyBesideAHealthyPlugin<IThrowsABrokenException>();

        AssertReported(result, "Faulty", "Faulty.ThrowsABrokenException", "Faulty.BrokenException");
        Assert.Equal("Faulty.BrokenException", result.Error!.InnerException!.GetType().FullName);
    }

    [Fact]
    public void ExceptionWithoutAMessage_IsReportedByItsType()
    {
        var result = LoadFaultyBesideAHealthyPlugin<IThrowsWithoutAMessage>();

        AssertReported(result, "Faulty", "Faulty.ThrowsWithoutAMessage", "Faulty.SilentException");
    }

    [Fact]
    public void StaticConstructorThatThrows_IsReportedWithTheRealCause()
    {
        var result = LoadFaultyBesideAHealthyPlugin<IThrowsInAStaticConstructor>();

        AssertReported(result, "Faulty", "Faulty.ThrowsInAStaticConstructor", "設定檔讀不到");
        var outer = Assert.IsType<TypeInitializationException>(result.Error!.InnerException);
        var inner = Assert.IsType<TypeInitializationException>(outer.InnerException);
        Assert.IsType<TimeoutException>(inner.InnerException);
    }

    [Fact]
    public void StaticConstructorThatThrowsAnExceptionWhoseMessageThrows_DoesNotStopTheOthers()
    {
        var result = LoadFaultyBesideAHealthyPlugin<IThrowsABrokenExceptionInAStaticConstructor>();

        AssertReported(result, "Faulty", "Faulty.ThrowsABrokenExceptionInAStaticConstructor", "Faulty.BrokenException");
    }

    // NewGreeter 在列出類別的時候就需要 GreeterBase，Faulty 到找建構式的時候才需要
    [Fact]
    public void BrokenLibrary_IsNamed_WhenTheClassesAreListed()
    {
        File.WriteAllText(Path.Combine(_box.Install("NewGreeter"), "GreeterBase.dll"), "這不是 DLL");

        AssertNamesTheBrokenLibrary(Assert.Single(LoadAll()), "NewGreeter");
    }

    [Fact]
    public void BrokenLibrary_IsNamed_WhenTheConstructorsAreRead()
    {
        File.WriteAllText(Path.Combine(_box.Install("Faulty"), "GreeterBase.dll"), "這不是 DLL");

        AssertNamesTheBrokenLibrary(Assert.Single(new PluginLoader<IHasTwoConstructors>().LoadAll(_box.Plugins)), "Faulty");
    }

    private static void AssertNamesTheBrokenLibrary<T>(LoadedPlugin<T> result, string folder) where T : class
    {
        AssertReported(result, folder, "函式庫", "GreeterBase.dll");
        Assert.DoesNotContain(folder + ".dll", result.Error!.Message);
    }

    [Fact]
    public void LockedMainFile_IsReported()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "只有 Windows 會因為別的程式開著檔案而讀不到。");
        var main = Path.Combine(_box.Install("Greeter"), "Greeter.dll");
        _box.Install("NewGreeter");

        using var locked = File.Open(main, FileMode.Open, FileAccess.Read, FileShare.None);
        var results = LoadAll();

        AssertReported(results[0], "Greeter", "讀不了主檔「Greeter.dll」", results[0].Error!.InnerException!.Message);
        Assert.Equal("NewGreeter + Helper 2", Greet(results[1]));
    }

    [Fact]
    public void FolderWithoutItsMainFile_IsReported()
    {
        Directory.CreateDirectory(Path.Combine(_box.Plugins, "empty"));

        AssertReported(Assert.Single(LoadAll()), "empty", "empty.dll");
    }

    [Fact]
    public void MissingFolder_MeansNoPlugins()
    {
        Assert.Empty(new PluginLoader<IGreeter>().LoadAll(Path.Combine(_box.Plugins, "missing")));
    }

    [Fact]
    public void EmptyPath_IsRefused()
    {
        Assert.Throws<ArgumentException>(() => new PluginLoader<IGreeter>().LoadAll(""));
    }

    [Fact]
    public void Plugins_AreInFolderNameOrder_AndLooseFilesAreIgnored()
    {
        // NTFS 列出來的順序不分大小寫，依 ordinal 排序的話大寫在前面
        foreach (var name in new[] { "alpha", "Zeta", "beta" })
            Directory.CreateDirectory(Path.Combine(_box.Plugins, name));
        File.Copy(Path.Combine(AppContext.BaseDirectory, "TestPlugins", "Greeter", "Greeter.dll"), Path.Combine(_box.Plugins, "Greeter.dll"));

        Assert.Equal(["Zeta", "alpha", "beta"], LoadAll().Select(r => r.FolderName));
    }

    [Fact]
    public void LoadingTwice_GivesASecondIndependentCopy()
    {
        _box.Install("Greeter");
        var loader = new PluginLoader<IGreeter>();

        var first = Assert.Single(loader.LoadAll(_box.Plugins));
        var second = Assert.Single(loader.LoadAll(_box.Plugins));

        Assert.Equal(Greet(first), Greet(second));
        Assert.NotEqual(first.Plugin!.GetType(), second.Plugin!.GetType());
    }

    [Fact]
    public void LinkedFolder_IsNotLoaded()
    {
        var elsewhere = PluginSandbox.InstallTo(_box.Outside, "Greeter");
        PluginSandbox.LinkFolder(Path.Combine(_box.Plugins, "Greeter"), elsewhere);
        _box.Install("NewGreeter");

        var results = LoadAll();

        AssertReported(results[0], "Greeter", "連結");
        Assert.Equal("NewGreeter + Helper 2", Greet(results[1]));
        Assert.Empty(LoadedFromInside(_box.Outside));
        Assert.Empty(LoadedFromInside(Path.Combine(_box.Plugins, "Greeter")));
    }

    [Fact]
    public void MainFileThatIsALink_IsNotLoaded()
    {
        var folder = _box.Install("Greeter");
        PluginSandbox.ReplaceWithLink(Path.Combine(folder, "Greeter.dll"), Path.Combine(_box.Outside, "Greeter.dll"));

        AssertReported(Assert.Single(LoadAll()), "Greeter", "Greeter.dll", "連結");
        Assert.Empty(LoadedFromInside(_box.Path));
    }

    [Fact]
    public void LibraryThatIsALink_IsNotLoaded()
    {
        var folder = _box.Install("Greeter");
        PluginSandbox.ReplaceWithLink(Path.Combine(folder, "Helper.dll"), Path.Combine(_box.Outside, "Helper.dll"));

        AssertReported(Assert.Single(LoadAll()), "Greeter", "Helper.dll", "連結");
        Assert.Empty(LoadedFromInside(_box.Path));
    }

    // 檔案連結在沒有權限的 Windows 建立不了，上面兩個測試會略過。
    // 用 DLL 的名稱建立 junction 不需要權限，檢查的是同一段程式。
    [Theory]
    [InlineData("Greeter.dll")]
    [InlineData("Helper.dll")]
    public void LinkInThePlaceOfADll_IsNotLoaded(string dll)
    {
        var path = Path.Combine(_box.Install("Greeter"), dll);
        File.Delete(path);
        PluginSandbox.LinkFolder(path, _box.Outside);

        AssertReported(Assert.Single(LoadAll()), "Greeter", dll, "連結");
    }

    [Fact]
    public void LibraryInASubfolder_IsLoaded()
    {
        var library = PluginSandbox.MoveLibrary(_box.Install("NewGreeter"), "GreeterBase", "lib/GreeterBase.dll");

        var result = Assert.Single(LoadAll());

        Assert.Equal("NewGreeter + Helper 2", Greet(result));
        Assert.Equal(library, LoadedFrom(result.Plugin!, "GreeterBase"));
    }

    [Fact]
    public void LibraryInALinkedSubfolder_IsNotLoaded()
    {
        var library = PluginSandbox.MoveLibrary(_box.Install("NewGreeter"), "GreeterBase", "lib/GreeterBase.dll");
        ReplaceFolderWithLink(Path.GetDirectoryName(library)!);

        AssertReported(Assert.Single(LoadAll()), "NewGreeter", "lib", "連結");
        Assert.Empty(LoadedFromInside(_box.Path));
    }

    [Fact]
    public void LinkInAHiddenFolder_IsFound()
    {
        var hidden = Directory.CreateDirectory(Path.Combine(_box.Install("Greeter"), ".hidden"));
        if (OperatingSystem.IsWindows()) hidden.Attributes |= FileAttributes.Hidden;
        PluginSandbox.LinkFolder(Path.Combine(hidden.FullName, "lib"), _box.Outside);

        AssertReported(Assert.Single(LoadAll()), "Greeter", ".hidden", "連結");
    }

    [Fact]
    public void FolderThatCannotBeChecked_IsNotLoaded()
    {
        var locked = Directory.CreateDirectory(Path.Combine(_box.Install("Greeter"), "locked"));
        _box.Install("NewGreeter");

        using var access = PluginSandbox.DenyListing(locked);
        var results = LoadAll();

        AssertReported(results[0], "Greeter", "讀不了插件資料夾", "locked", results[0].Error!.InnerException!.Message);
        Assert.IsType<UnauthorizedAccessException>(results[0].Error!.InnerException);
        Assert.Equal("NewGreeter + Helper 2", Greet(results[1]));
    }

    [Fact]
    public void LinkAddedAfterLoading_IsNotFollowedByALibraryThatIsLoadedLater()
    {
        var library = PluginSandbox.MoveLibrary(_box.Install("Greeter"), "Helper", "lib/Helper.dll");
        var result = Assert.Single(LoadAll());
        Assert.Null(LoadedFrom(result.Plugin!, "Helper"));
        ReplaceFolderWithLink(Path.GetDirectoryName(library)!);

        var error = Assert.ThrowsAny<IOException>(() => Greet(result));

        Assert.Contains("連結", error.ToString());
        Assert.Null(LoadedFrom(result.Plugin!, "Helper"));
    }

    public enum DepsFile
    {
        AsBuilt,
        WithoutTranslations,
        Missing,
    }

    private string InstallGreeter(DepsFile depsFile)
    {
        var folder = _box.Install("Greeter");
        if (depsFile == DepsFile.Missing) File.Delete(Path.Combine(folder, "Greeter.deps.json"));
        if (depsFile == DepsFile.WithoutTranslations)
            PluginSandbox.EditDepsFile(folder, libraries => Assert.True(libraries["Greeter/1.0.0"]!.AsObject().Remove("resources")));
        return folder;
    }

    private static string? Translated(LoadedPlugin<IGreeter> result) =>
        new ResourceManager("Greeter.Words", result.Plugin!.GetType().Assembly).GetString("Hello", new CultureInfo("zh-TW"));

    [Theory]
    [InlineData(DepsFile.AsBuilt)]
    [InlineData(DepsFile.WithoutTranslations)]
    [InlineData(DepsFile.Missing)]
    public void TranslatedTexts_ComeFromThePluginsFolder(DepsFile depsFile)
    {
        var folder = InstallGreeter(depsFile);

        var result = Assert.Single(LoadAll());

        Assert.Equal("你好", Translated(result));
        Assert.Equal(Path.Combine(folder, "zh-TW", "Greeter.resources.dll"), LoadedFrom(result.Plugin!, "Greeter.resources"));
    }

    // .deps.json 沒有列出語言資源的時候，是 .NET 自己到 DLL 旁邊的資料夾找，走的路和一般函式庫不同
    [Theory]
    [InlineData(DepsFile.AsBuilt)]
    [InlineData(DepsFile.WithoutTranslations)]
    [InlineData(DepsFile.Missing)]
    public void LinkAddedAfterLoading_IsNotFollowedByTranslatedTexts(DepsFile depsFile)
    {
        var folder = InstallGreeter(depsFile);
        var result = Assert.Single(LoadAll());
        ReplaceFolderWithLink(Path.Combine(folder, "zh-TW"));

        // ResourceManager 載入不了語言資源的時候不會丟例外，會改用預設語言
        Assert.Equal("Hello", Translated(result));
        Assert.Null(LoadedFrom(result.Plugin!, "Greeter.resources"));
    }

    private void ReplaceFolderWithLink(string folder) =>
        PluginSandbox.ReplaceFolderWithLink(folder, Path.Combine(_box.Outside, Path.GetFileName(folder)));

    [Fact]
    public void PluginsFolderThatIsItselfALink_Works()
    {
        PluginSandbox.InstallTo(_box.Outside, "Greeter");
        var link = Path.Combine(_box.Path, "link");
        PluginSandbox.LinkFolder(link, _box.Outside);

        Assert.Equal("Greeter + Helper 1", Greet(Assert.Single(new PluginLoader<IGreeter>().LoadAll(link))));
    }

    [Fact]
    public void FolderNameWithThePathSeparator_IsReported()
    {
        var name = $"a{Path.PathSeparator}b";
        _box.Install("Greeter", name);
        _box.Install("Greeter", "healthy");

        var results = LoadAll();

        AssertReported(results[0], name, $"不能有「{Path.PathSeparator}」");
        Assert.Equal("Greeter + Helper 1", Greet(results[1]));
    }

    [Fact]
    public void FolderNameWithABackslash_IsReported()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows 的資料夾名稱不能有「\\」");
        _box.Install("Greeter", @"a\b");
        _box.Install("Greeter", "healthy");

        var results = LoadAll();

        AssertReported(results[0], @"a\b", @"不能有「\」");
        Assert.Equal("Greeter + Helper 1", Greet(results[1]));
    }

    [Fact]
    public void ParentFolderWithThePathSeparator_IsReported()
    {
        var plugins = Path.Combine(_box.Path, $"x{Path.PathSeparator}y");
        PluginSandbox.InstallTo(plugins, "Greeter");

        var result = Assert.Single(new PluginLoader<IGreeter>().LoadAll(plugins));

        AssertReported(result, "Greeter", $"不能有「{Path.PathSeparator}」", plugins);
    }

    // Windows 用連結的路徑，其他系統會先換成真正的位置
    [Fact]
    public void LinkToAParentFolderWithThePathSeparator_DoesNotSilentlyUseTheHostsLibrary()
    {
        var target = Path.Combine(_box.Path, $"x{Path.PathSeparator}y");
        PluginSandbox.InstallTo(target, "Greeter");
        var link = Path.Combine(_box.Path, "link");
        PluginSandbox.LinkFolder(link, target);

        var result = Assert.Single(new PluginLoader<IGreeter>().LoadAll(link));

        if (OperatingSystem.IsWindows()) Assert.Equal("Greeter + Helper 1", Greet(result));
        else AssertReported(result, "Greeter", $"不能有「{Path.PathSeparator}」");
    }

    // 連結的算法由 RealPathTests 檢查，這裡確認真的連結也一樣
    [Fact]
    public void LinkWhoseTargetGoesUpAcrossAnotherLink_Works()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows 不會先把路徑上的連結換成真正的位置");
        var versions = Path.Combine(_box.Path, "app", "versions");
        PluginSandbox.InstallTo(Path.Combine(versions, "common"), "Greeter");
        Directory.CreateDirectory(Path.Combine(versions, "1"));
        Directory.CreateSymbolicLink(Path.Combine(versions, "1", "plugins"), "../common");
        Directory.CreateSymbolicLink(Path.Combine(_box.Path, "app", "current"), "versions/1");
        var link = Path.Combine(_box.Path, "link");
        Directory.CreateSymbolicLink(link, "app/current/plugins");

        Assert.Equal("Greeter + Helper 1", Greet(Assert.Single(new PluginLoader<IGreeter>().LoadAll(link))));
    }

    [Theory]
    [InlineData("../../outside/GreeterBase.dll")]
    [InlineData("../NewGreeter2/GreeterBase.dll")]
    public void LibraryOutsideThePluginsFolder_IsNotLoaded(string newPath)
    {
        var library = PluginSandbox.MoveLibrary(_box.Install("NewGreeter"), "GreeterBase", newPath);

        var result = LoadAll()[0];

        AssertReported(result, "NewGreeter", "GreeterBase");
        Assert.Empty(LoadedFromInside(Path.GetDirectoryName(library)!));
    }

    [Fact]
    public void LibraryOutsideThePluginsFolder_IsReplacedByTheHostsCopy()
    {
        PluginSandbox.MoveLibrary(_box.Install("Greeter"), "Helper", "../../outside/Helper.dll");

        Assert.Equal($"Greeter + {HostHelper}", Greet(Assert.Single(LoadAll())));
    }

    [Fact]
    public void CleaningUpASandbox_RemovesTheLink_AndNotWhatItPointsTo()
    {
        var kept = Path.Combine(_box.Outside, "keep.txt");
        File.WriteAllText(kept, "x");
        PluginSandbox.LinkFolder(Path.Combine(_box.Plugins, "link"), _box.Outside);

        PluginSandbox.DeleteTree(_box.Plugins);

        Assert.False(Directory.Exists(_box.Plugins));
        Assert.True(File.Exists(kept));
    }
}
