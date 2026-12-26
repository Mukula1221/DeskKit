using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading.Channels;

namespace DeskKit.Platform.Tests;

// 同一個程序裡呼叫兩次 TryStart，和開兩個程式一樣：Windows 只看名稱，macOS 的鎖跟著打開的檔案，都不看是哪個程序
[SupportedOSPlatform("windows")]
[SupportedOSPlatform("macos")]
public sealed class SingleInstanceTests : IDisposable
{
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(10);

    private readonly string _app = NewAppName();
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("dk-");
    private readonly List<IDisposable> _cleanup = [];

    private static CancellationToken TestToken => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _cleanup.ForEach(item => item.Dispose());
        _folder.Delete(recursive: true);
    }

    [Fact]
    public async Task StartingAgain_TellsTheRunningOne()
    {
        var told = Channel.CreateUnbounded<int>();
        var first = TryStart(_app, () => told.Writer.TryWrite(1));
        Assert.NotNull(first);

        Assert.Null(TryStart(_app, () => Assert.Fail("第二個沒有在執行，不該收到通知")));
        await NextAsync(told);
        Assert.Null(TryStart(_app));
        await NextAsync(told);
        Assert.False(told.Reader.TryRead(out _), "啟動兩次，通知了超過兩次");

        first.Dispose();
        var next = TryStart(_app, () => told.Writer.TryWrite(2));
        Assert.NotNull(next);
        Assert.Null(TryStart(_app));
        Assert.Equal(2, await NextAsync(told));
    }

    // 第一個收到通知的時候正在關閉：只檢查一次的話，第二個以為有人在執行而結束，結果兩個都沒有了
    [Fact]
    public async Task StartingWhileTheRunningOneIsClosing_TakesOver()
    {
        var told = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = TryStart(_app, told.SetResult);
        Assert.NotNull(first);

        // 平常等 1 秒。電腦很忙時第一個可能超過 1 秒才關，這裡只看它關了之後有沒有接手
        var starting = Task.Run(() => TryStart(_app, checks: 200), TestToken);
        await told.Task.WaitAsync(Soon, TestToken);
        first.Dispose();

        Assert.NotNull(await starting.WaitAsync(Soon, TestToken));
    }

    [Fact]
    public async Task ManyStartingAtOnce_ExactlyOneRuns()
    {
        var told = Channel.CreateUnbounded<int>();

        var started = await Task.WhenAll(Enumerable.Range(0, 8).Select(
            i => Task.Factory.StartNew(() => TryStart(_app, () => told.Writer.TryWrite(i)), TestToken, TaskCreationOptions.LongRunning, TaskScheduler.Default)));

        var running = Assert.Single(started, instance => instance is not null);
        // 同時來的通知可能合成一次，但至少有一次，而且都是通知在執行的那一個
        Assert.Equal(Array.IndexOf(started, running), await NextAsync(told));
    }

    [Fact]
    public void DifferentApps_DoNotSeeEachOther()
    {
        Assert.NotNull(TryStart(_app));
        Assert.NotNull(TryStart(NewAppName()));
        Assert.NotNull(TryStart(_app.ToUpperInvariant()));
    }

    // 反斜線在 Windows 的名稱裡有特別的意思，Global\ 還會變成所有登入的人共用
    [Theory]
    [InlineData(@"\app")]
    [InlineData(@"Global\")]
    [InlineData(@"Local\")]
    [InlineData(@"C:\folder\app.exe")]
    [InlineData("名稱 有空白 / 和中文")]
    public void AppName_CanBeAnyText(string text)
    {
        var app = text + _app;

        Assert.NotNull(TryStart(app));
        Assert.Null(TryStart(app));
    }

    [Fact]
    public void LongAppNames_AreComparedCompletely()
    {
        var app = new string('x', 1000);

        Assert.NotNull(TryStart(app + _app + "1"));
        Assert.NotNull(TryStart(app + _app + "2"));
        Assert.Null(TryStart(app + _app + "1"));
    }

    // 上次當掉時沒有刪掉的檔案
    [SupportedOSPlatform("macos")]
    [Fact]
    public async Task FilesLeftByACrash_DoNotBlockTheNextStart()
    {
        SkipUnlessMac();
        TryStart(_app)!.Dispose();
        foreach (var file in _folder.GetFiles("*.lock")) File.WriteAllText(Path.ChangeExtension(file.FullName, ".s"), "");
        var told = Channel.CreateUnbounded<int>();

        Assert.NotNull(TryStart(_app, () => told.Writer.TryWrite(1)));
        Assert.Null(TryStart(_app));

        Assert.Equal(1, await NextAsync(told));
    }

    // macOS 的 socket 路徑最多 104 個字
    [SupportedOSPlatform("macos")]
    [Fact]
    public async Task FolderTooLongForASocket_StillTellsTheRunningOne()
    {
        SkipUnlessMac();
        var folder = Path.Combine(_folder.FullName, new string('x', 120));
        var told = Channel.CreateUnbounded<int>();

        using var first = SingleInstance.TryStartWithLockFile(folder, _app, () => told.Writer.TryWrite(1));
        Assert.NotNull(first);
        Assert.Null(SingleInstance.TryStartWithLockFile(folder, _app, () => { }));

        Assert.Equal(1, await NextAsync(told));
    }

    // 別的帳號看不到，也叫不醒
    [SupportedOSPlatform("macos")]
    [Fact]
    public void Folder_IsForThisUserOnly()
    {
        SkipUnlessMac();
        var folder = Path.Combine(_folder.FullName, "new");
        using var first = SingleInstance.TryStartWithLockFile(folder, _app, () => { });

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(folder));
    }

    // 程式自己常會用 app 名稱建立別的東西。不同種類不能同名，撞到的話 TryStart 會失敗
    [SupportedOSPlatform("windows")]
    [Fact]
    public void OtherKindsOfObjects_WithTheAppName_DoNotClash()
    {
        SkipUnlessWindows();
        using var mutex = new Mutex(false, _app);

        Assert.NotNull(TryStart(_app));
        using var semaphore = new Semaphore(0, 1, $"{_app}2");
        Assert.NotNull(TryStart($"{_app}2"));
    }

    // 沒有指定權限的話，用的是程序的預設權限。以系統管理員身分執行時，預設權限可能不包含一般身分的自己，就會打不開。
    // 所以權限要明確寫成「這個使用者，而且只有這個使用者」，不管是哪一種身分執行都一樣
    [SupportedOSPlatform("windows")]
    [Fact]
    public void TheNameIsForThisUserOnly_ElevatedOrNot()
    {
        SkipUnlessWindows();
        Assert.NotNull(TryStart(_app));
        using var identity = WindowsIdentity.GetCurrent();

        using var opened = EventWaitHandleAcl.OpenExisting($@"Local\{SingleInstance.NameFor(_app)}", EventWaitHandleRights.ReadPermissions);
        var security = opened.GetAccessControl();

        Assert.Equal(identity.User, security.GetOwner(typeof(SecurityIdentifier)));
        const EventWaitHandleRights needed = EventWaitHandleRights.Modify | EventWaitHandleRights.Synchronize;
        var mayUseIt = security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<EventWaitHandleAccessRule>()
            .Where(rule => rule.AccessControlType == AccessControlType.Allow && (rule.EventWaitHandleRights & needed) != 0);
        var rule = Assert.Single(mayUseIt);
        Assert.Equal(identity.User, rule.IdentityReference);
        Assert.Equal(needed, rule.EventWaitHandleRights & needed);
    }

    [SupportedOSPlatform("windows")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NameHeldBySomeoneElse_IsExplained(bool sameKind)
    {
        SkipUnlessWindows();
        var name = SingleInstance.NameFor(_app);
        // 沒有限定只給這個使用者，所以看起來和別的帳號建立的一樣
        using WaitHandle held = sameKind ? new EventWaitHandle(false, EventResetMode.AutoReset, name) : new Mutex(false, name);

        var ex = Assert.Throws<UnauthorizedAccessException>(() => TryStart(_app));

        Assert.Contains(_app, ex.Message);
        Assert.Contains("帳號", ex.Message);
        Assert.NotNull(ex.InnerException);
    }

    [SupportedOSPlatform("windows")]
    [Fact]
    public void NameThatMayNotBeOpened_IsExplained()
    {
        SkipUnlessWindows();
        var security = new EventWaitHandleSecurity();
        security.AddAccessRule(new EventWaitHandleAccessRule(
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), EventWaitHandleRights.FullControl, AccessControlType.Allow));
        using var held = EventWaitHandleAcl.Create(false, EventResetMode.AutoReset, SingleInstance.NameFor(_app), out _, security);

        var ex = Assert.Throws<UnauthorizedAccessException>(() => TryStart(_app));

        Assert.Contains("帳號", ex.Message);
    }

    [Fact]
    public async Task Dispose_WhileTheCallbackIsRunning_DoesNotWait_AndFreesTheName()
    {
        var running = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var finish = new ManualResetEventSlim();
        var first = TryStart(_app, () =>
        {
            running.SetResult();
            finish.Wait(Soon);
        });
        Assert.NotNull(first);

        try
        {
            Assert.Null(TryStart(_app));
            await running.Task.WaitAsync(Soon, TestToken);

            await Task.Run(first.Dispose, TestToken).WaitAsync(TimeSpan.FromSeconds(5), TestToken);

            Assert.NotNull(TryStart(_app));
        }
        finally
        {
            finish.Set();
        }
    }

    [Fact]
    public async Task Dispose_InsideTheCallback_Works()
    {
        var disposed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        SingleInstance? first = null;
        first = TryStart(_app, () =>
        {
            first!.Dispose();
            disposed.SetResult();
        });

        // 第一個在收到通知後馬上關掉，所以由第二個接手
        Assert.NotNull(TryStart(_app));
        await disposed.Task.WaitAsync(Soon, TestToken);
    }

    [Fact]
    public void Dispose_Twice_IsFine_AndDoesNotFreeTheNameOfTheNextOne()
    {
        var first = TryStart(_app);
        first!.Dispose();
        Assert.NotNull(TryStart(_app));

        first.Dispose();

        Assert.Null(TryStart(_app));
    }

    [Fact]
    public async Task CallbackThatThrows_IsNotHidden_AndLaterStartsAreStillTold()
    {
        var error = new MarkedException("broken callback");
        var told = Channel.CreateUnbounded<int>();
        var count = 0;
        TryStart(_app, () =>
        {
            if (Interlocked.Increment(ref count) == 1) throw error;
            told.Writer.TryWrite(count);
        });
        var unhandled = UnhandledExceptions.Expect(error);

        Assert.Null(TryStart(_app));
        await unhandled.WaitAsync(Soon, TestToken);

        Assert.Null(TryStart(_app));
        Assert.Equal(2, await NextAsync(told));
    }

    [Fact]
    public void BadArguments_Throw()
    {
        SkipUnlessSupported();

        Assert.Throws<ArgumentNullException>("appName", () => SingleInstance.TryStart(null!, () => { }));
        Assert.Throws<ArgumentException>("appName", () => SingleInstance.TryStart("", () => { }));
        Assert.Throws<ArgumentNullException>("onStartedAgain", () => SingleInstance.TryStart(_app, null!));
    }

    [Fact]
    public void OtherSystems_AreNotSupported()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS(), "這裡檢查的是 Windows 和 macOS 以外的系統");

        Assert.Throws<PlatformNotSupportedException>(() => SingleInstance.TryStart("app", () => { }));
    }

    private static string NewAppName() => $"DeskKitTests-{Guid.NewGuid():N}";

    private static void SkipUnlessWindows() =>
        Assert.SkipUnless(OperatingSystem.IsWindows(), "有名稱的 event 只有 Windows 有");

    private static void SkipUnlessMac() =>
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "鎖檔和 socket 只有 macOS 用");

    private static void SkipUnlessSupported() =>
        Assert.SkipUnless(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS(), "SingleInstance 只支援 Windows 和 macOS");

    private static async Task<int> NextAsync(Channel<int> told) =>
        await told.Reader.ReadAsync(TestToken).AsTask().WaitAsync(Soon, TestToken);

    private SingleInstance? TryStart(string app, Action? onStartedAgain = null, int checks = 20)
    {
        SkipUnlessSupported();
        onStartedAgain ??= () => { };
        var instance = OperatingSystem.IsMacOS()
            ? SingleInstance.TryStartWithLockFile(_folder.FullName, app, onStartedAgain, checks)
            : SingleInstance.TryStartWithin(checks, app, onStartedAgain);
        if (instance is not null)
        {
            lock (_cleanup) _cleanup.Add(instance);
        }

        return instance;
    }
}
