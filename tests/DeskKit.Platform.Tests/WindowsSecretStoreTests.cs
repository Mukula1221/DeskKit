using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace DeskKit.Platform.Tests;

// 會真的寫進 Windows 認證管理員：app 名稱是亂數，每筆寫進去的都在 Dispose 刪掉
[SupportedOSPlatform("windows")]
public sealed class WindowsSecretStoreTests : IClassFixture<CredentialManagerTurn>, IDisposable
{
    private const string OnlyOnWindows = "Windows 認證管理員只有 Windows 有";
    private const string Secret = "密碼 p@ss\n123";

    private readonly string _app = NewAppName();
    private readonly List<Action> _cleanup = [];

    public void Dispose() => _cleanup.ForEach(delete => delete());

    [Fact]
    public void Secret_CanBeReadBack()
    {
        var store = CreateStore(_app);

        Write(store, "pw", Secret);

        Assert.Equal(Secret, store.Read("pw"));
        Assert.Equal(Secret, CreateStore(_app).Read("pw"));
    }

    [Fact]
    public void Secret_IsReplaced()
    {
        var store = CreateStore(_app);

        Write(store, "pw", "the first one is longer");
        Write(store, "pw", "second");

        Assert.Equal("second", store.Read("pw"));
    }

    [Fact]
    public void Secret_IsNull_WhenMissing() => Assert.Null(CreateStore(_app).Read("never-written"));

    [Fact]
    public void Secret_DeletedTwice_IsFine()
    {
        var store = CreateStore(_app);
        Write(store, "pw", Secret);

        store.Delete("pw");
        store.Delete("pw");

        Assert.Null(store.Read("pw"));
    }

    [Fact]
    public void Secrets_OfDifferentApps_DoNotMix()
    {
        var store = CreateStore(_app);
        var other = CreateStore(NewAppName());
        Write(store, "pw", "mine");
        Write(other, "pw", "theirs");

        Assert.Equal("mine", store.Read("pw"));
        Assert.Equal("theirs", other.Read("pw"));

        other.Delete("pw");
        Assert.Equal("mine", store.Read("pw"));
    }

    [Theory]
    [InlineData('x', 2560, 2561)]
    [InlineData('密', 853, 854)]
    public void Secret_ThatIsTooLong_IsExplained(char letter, int longest, int tooLong)
    {
        var store = CreateStore(_app);
        Write(store, "pw", new string(letter, longest));

        var ex = Assert.Throws<ArgumentException>(() => Write(store, "pw", new string(letter, tooLong)));

        Assert.Equal("value", ex.ParamName);
        Assert.Contains("2560", ex.Message);
        Assert.DoesNotContain(new string(letter, 3), ex.ToString());
        Assert.Equal(new string(letter, longest), store.Read("pw"));
    }

    [Fact]
    public void Secret_ThatIsTooLong_IsNeverGivenToWindows()
    {
        var windows = new FakeCredentials();

        Assert.Throws<ArgumentException>(() => CreateStore(_app, windows).Write("pw", new string('x', 2561)));

        Assert.Null(windows.Received);
    }

    [Fact]
    public void EmptySecret_IsReadBackAsEmpty_NotAsMissing()
    {
        var store = CreateStore(_app);

        Write(store, "pw", "");

        Assert.Equal("", store.Read("pw"));
    }

    [Fact]
    public void Secret_IsAGenericCredential_OfThisComputer_NamedAppSlashName()
    {
        var store = CreateStore(_app);
        var windows = new CredentialApi();
        Write(store, "mail/pw", Secret);

        Assert.Equal(0, windows.Read($"{_app}/mail/pw", out var pointer));
        try
        {
            var credential = Marshal.PtrToStructure<Credential>(pointer);

            Assert.Equal(1u, credential.Type);
            Assert.Equal(2u, credential.Persist);
            Assert.Equal($"{_app}/mail/pw", Marshal.PtrToStringUni(credential.TargetName));
            Assert.Equal(Secret, Marshal.PtrToStringUTF8(credential.Blob, (int)credential.BlobSize));
        }
        finally
        {
            windows.Free(pointer);
        }
    }

    [Fact]
    public void Names_IgnoreCase_LikeWindowsDoes()
    {
        var store = CreateStore(_app);
        Write(store, "Password", Secret);

        Assert.Equal(Secret, store.Read("pASSWORD"));
        Assert.Equal(Secret, CreateStore(_app.ToUpperInvariant()).Read("password"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("a/b")]
    [InlineData("a\0b")]
    public void AppName_ThatCouldMixUpEntries_IsRefused(string appName)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), OnlyOnWindows);

        Assert.Equal("appName", Assert.Throws<ArgumentException>(() => new WindowsSecretStore(appName)).ParamName);
    }

    [Fact]
    public void Name_WithANulCharacter_IsRefused()
    {
        var windows = new FakeCredentials();
        var store = CreateStore(_app, windows);

        Assert.Throws<ArgumentException>("name", () => store.Read("a\0b"));
        Assert.Throws<ArgumentException>("name", () => store.Write("a\0b", Secret));
        Assert.Throws<ArgumentException>("name", () => store.Delete("a\0b"));
        Assert.Equal(0, windows.Calls);
    }

    [Fact]
    public void NullArguments_Throw()
    {
        var store = CreateStore(_app, new FakeCredentials());

        Assert.Throws<ArgumentNullException>("appName", () => new WindowsSecretStore(null!));
        Assert.Throws<ArgumentNullException>("name", () => store.Read(null!));
        Assert.Throws<ArgumentNullException>("name", () => store.Write(null!, "v"));
        Assert.Throws<ArgumentNullException>("value", () => store.Write("n", null!));
        Assert.Throws<ArgumentNullException>("name", () => store.Delete(null!));
    }

    [Fact]
    public void Secret_ThatIsNotValidText_IsRefused_WithoutShowingAnyOfIt()
    {
        var windows = new FakeCredentials();
        var store = CreateStore(_app, windows);

        // 落單的 surrogate。一般的編碼例外會寫出是哪個字元、在第幾個位置
        var ex = Assert.Throws<ArgumentException>("value", () => store.Write("pw", "hunter2-\uD83Drest"));

        Assert.Null(ex.InnerException);
        Assert.DoesNotContain("hunter2", ex.ToString());
        Assert.DoesNotContain("rest", ex.Message);
        Assert.DoesNotContain("D83D", ex.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain('\uD83D', ex.ToString());
        Assert.Null(windows.Received);
    }

    [Fact]
    public void OtherErrors_AreWin32Exceptions_WithTheRealCode_AndWithoutTheSecret()
    {
        const int accessDenied = 5;
        var store = CreateStore(_app, new FakeCredentials { Error = accessDenied });

        Exception[] errors =
        [
            Assert.Throws<Win32Exception>(() => store.Write("pw", "hunter2")),
            Assert.Throws<Win32Exception>(() => store.Read("pw")),
            Assert.Throws<Win32Exception>(() => store.Delete("pw")),
        ];

        Assert.All(errors, error =>
        {
            Assert.Equal(accessDenied, ((Win32Exception)error).NativeErrorCode);
            Assert.Contains($"{_app}/pw", error.Message);
            Assert.DoesNotContain("hunter2", error.ToString());
        });
    }

    [Fact]
    public void DeleteStartingWith_EnumeratesWithAppNamePrefixAndDeletesEach()
    {
        var windows = new FakeCredentials
        {
            Listed = [$"{_app}/connection/demo/password@x", $"{_app}/connection/demo/token@y"],
        };

        CreateStore(_app, windows).DeleteStartingWith("connection/demo/");

        Assert.Equal($"{_app}/connection/demo/*", windows.Filter);
        Assert.Equal(windows.Listed, windows.Deleted);
    }

    // Windows 列出名稱的時候，會把每一筆的密碼一起放進記憶體
    [Fact]
    public void DeleteStartingWith_ClearsThePasswordsWindowsReturned_ThenFreesThem()
    {
        var windows = new FakeCredentials
        {
            Stored = Encoding.UTF8.GetBytes(Secret),
            Listed = [$"{_app}/connection/demo/password@x", $"{_app}/connection/demo/token@y"],
        };

        CreateStore(_app, windows).DeleteStartingWith("connection/demo/");

        Assert.Equal(windows.Listed, windows.Deleted);
        Assert.Equal(2, windows.Freed.Count);
        Assert.All(windows.Freed, content => Assert.Equal(new byte[windows.Stored.Length], content));
    }

    [Fact]
    public void DeleteStartingWith_NotFound_DoesNothing()
    {
        var windows = new FakeCredentials { Error = 1168 };

        CreateStore(_app, windows).DeleteStartingWith("connection/demo/");

        Assert.Empty(windows.Deleted);
    }

    [Fact]
    public void DeleteStartingWith_EnumerateFails_ThrowsWin32Exception()
    {
        const int accessDenied = 5;
        var windows = new FakeCredentials { Error = accessDenied, Listed = [$"{_app}/connection/demo/hunter2"] };

        var ex = Assert.Throws<Win32Exception>(() => CreateStore(_app, windows).DeleteStartingWith("connection/demo/"));

        Assert.Equal(accessDenied, ex.NativeErrorCode);
        Assert.DoesNotContain("hunter2", ex.ToString());
        Assert.Empty(windows.Deleted);
    }

    [Fact]
    public void RealErrors_KeepTheCodeFromWindows()
    {
        var store = CreateStore(_app);
        // Windows 規定名稱最多 32767 個字元
        var tooLongForWindows = new string('n', 33000);

        var ex = Assert.Throws<Win32Exception>(() => Write(store, tooLongForWindows, "hunter2"));

        Assert.NotEqual(0, ex.NativeErrorCode);
        Assert.NotEqual(1168, ex.NativeErrorCode);
        Assert.DoesNotContain("hunter2", ex.ToString());
    }

    [Fact]
    public void ToString_DoesNotShowTheSecrets()
    {
        var store = CreateStore(_app);
        Write(store, "pw", "hunter2");

        Assert.DoesNotContain("hunter2", store.ToString());
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(5, false)]
    [InlineData(0, true)]
    public void Write_LeavesNoCopyOfTheSecretInMemory(int error, bool throws)
    {
        var windows = new FakeCredentials { Error = error, Throws = throws };

        var ex = Record.Exception(() => CreateStore(_app, windows).Write("pw", Secret));

        Assert.Equal(error != 0 || throws, ex is not null);
        Assert.Equal(Encoding.UTF8.GetBytes(Secret), windows.CopyOfReceived);
        Assert.All(windows.Received!, b => Assert.Equal(0, b));
    }

    [Fact]
    public void Read_ClearsWhatWindowsReturned_ThenFreesItOnce()
    {
        var windows = new FakeCredentials { Stored = Encoding.UTF8.GetBytes(Secret) };

        Assert.Equal(Secret, CreateStore(_app, windows).Read("pw"));

        Assert.Equal(new byte[windows.Stored.Length], Assert.Single(windows.Freed));
    }

    [Theory]
    [InlineData(5)]
    [InlineData(1168)]
    public void Read_ThatFailed_FreesNothing(int error)
    {
        var windows = new FakeCredentials { Error = error };

        Record.Exception(() => CreateStore(_app, windows).Read("pw"));

        Assert.Equal(1, windows.Calls);
        Assert.Empty(windows.Freed);
    }

    [Fact]
    public async Task ManyThreads_CanUseTheSameStore()
    {
        var store = CreateStore(_app);
        // 先登記要刪的名稱，執行緒裡失敗也會清掉
        for (var i = 0; i < 20; i++)
        {
            var name = $"n{i}";
            _cleanup.Add(() => store.Delete(name));
        }

        await Task.WhenAll(Enumerable.Range(0, 20).Select(i => Task.Run(() =>
        {
            store.Write($"n{i}", $"{Secret}{i}");
            Assert.Equal($"{Secret}{i}", store.Read($"n{i}"));
            store.Delete($"n{i}");
            Assert.Null(store.Read($"n{i}"));
        })));
    }

    // 實際試過：Windows 同時收到好幾個寫入和刪除時，會回報成功但是密碼沒有存進去
    [Fact]
    public async Task CallsToWindows_NeverOverlap_EvenFromDifferentStores()
    {
        var windows = new FakeCredentials { Pause = TimeSpan.FromMilliseconds(5) };

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Factory.StartNew(
            () =>
            {
                var store = CreateStore(NewAppName(), windows);
                for (var i = 0; i < 5; i++)
                {
                    store.Write("pw", Secret);
                    store.Read("pw");
                    store.Delete("pw");
                }
            },
            TestContext.Current.CancellationToken,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default)));

        Assert.Equal(1, windows.MostAtOnce);
        Assert.Equal(8 * 5 * 3, windows.Calls);
    }

    [Fact]
    public void OtherSystems_AreNotSupported()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "這裡檢查的是 Windows 以外的系統");

        Assert.Throws<PlatformNotSupportedException>(() => new WindowsSecretStore("app"));
    }

    private static string NewAppName() => $"DeskKitTests-{Guid.NewGuid():N}";

    private static WindowsSecretStore CreateStore(string app)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), OnlyOnWindows);
        return new WindowsSecretStore(app);
    }

    private static WindowsSecretStore CreateStore(string app, FakeCredentials windows)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), OnlyOnWindows);
        return new WindowsSecretStore(app, windows);
    }

    private void Write(WindowsSecretStore store, string name, string value)
    {
        if (name.Length < 100) _cleanup.Add(() => store.Delete(name));
        store.Write(name, value);
    }

    // 假的 Windows，看得到密碼放在哪塊記憶體，以及之後有沒有清掉
    private sealed class FakeCredentials : ICredentialApi
    {
        private int _inside;

        // Enumerate 給出去的位置，Free 才分得出要釋放的是一筆還是一整份
        private nint _list = -1;

        public int Error { get; init; }

        public bool Throws { get; init; }

        public byte[] Stored { get; init; } = [];

        // 每次呼叫要花的時間，讓同時呼叫的人有機會重疊
        public TimeSpan Pause { get; init; }

        public int Calls { get; private set; }

        public int MostAtOnce { get; private set; }

        public byte[]? Received { get; private set; }

        public byte[]? CopyOfReceived { get; private set; }

        // 每次釋放的當下，裝密碼的那塊記憶體的內容
        public List<byte[]> Freed { get; } = [];

        public int Write(string target, byte[] secret)
        {
            Count();
            Received = secret;
            CopyOfReceived = [.. secret];
            return Throws ? throw new InvalidOperationException("broken") : Error;
        }

        public int Read(string target, out nint credential)
        {
            Count();
            credential = 0;
            if (Error != 0) return Error;

            credential = Allocate(0);
            return 0;
        }

        public int Delete(string target)
        {
            Count();
            Deleted.Add(target);
            return Error;
        }

        public string[] Listed { get; init; } = [];

        public string? Filter { get; private set; }

        public List<string> Deleted { get; } = [];

        public int Enumerate(string filter, out uint count, out nint credentials)
        {
            Count();
            Filter = filter;
            (count, credentials) = (0, 0);
            if (Error != 0) return Error;

            count = (uint)Listed.Length;
            credentials = _list = Marshal.AllocHGlobal(nint.Size * Math.Max(Listed.Length, 1));
            for (var i = 0; i < Listed.Length; i++)
                Marshal.WriteIntPtr(credentials, i * nint.Size, Allocate(Marshal.StringToHGlobalUni(Listed[i])));
            return 0;
        }

        public void Free(nint credentials)
        {
            if (credentials != _list)
            {
                FreeOne(credentials);
                return;
            }

            for (var i = 0; i < Listed.Length; i++) FreeOne(Marshal.ReadIntPtr(credentials, i * nint.Size));
            Marshal.FreeHGlobal(credentials);
            _list = 0;
        }

        private nint Allocate(nint name)
        {
            var blob = Marshal.AllocHGlobal(Stored.Length);
            Marshal.Copy(Stored, 0, blob, Stored.Length);
            var credential = Marshal.AllocHGlobal(Marshal.SizeOf<Credential>());
            Marshal.StructureToPtr(new Credential { TargetName = name, Blob = blob, BlobSize = (uint)Stored.Length }, credential, false);
            return credential;
        }

        private void FreeOne(nint credential)
        {
            Marshal.FreeHGlobal(Marshal.PtrToStructure<Credential>(credential).TargetName);
            var blob = Marshal.PtrToStructure<Credential>(credential).Blob;
            var content = new byte[Stored.Length];
            Marshal.Copy(blob, content, 0, content.Length);
            Freed.Add(content);
            Marshal.FreeHGlobal(blob);
            Marshal.FreeHGlobal(credential);
        }

        private void Count()
        {
            var inside = Interlocked.Increment(ref _inside);
            MostAtOnce = Math.Max(MostAtOnce, inside);
            Calls++;
            if (Pause > TimeSpan.Zero) Thread.Sleep(Pause);
            Interlocked.Decrement(ref _inside);
        }
    }
}
