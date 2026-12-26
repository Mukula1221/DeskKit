using System.Runtime.Versioning;
using System.Text;

namespace DeskKit.Platform.Tests;

// 規則的部分用假的鑰匙圈，每個系統都測。名稱開頭是 Real 的會真的寫進登入鑰匙圈：app 名稱是亂數，每筆都在 Dispose 刪掉
[SupportedOSPlatform("macos")]
public sealed class MacSecretStoreTests : IDisposable
{
    private const string Secret = "密碼 p@ss\n123";

    private readonly string _app = $"DeskKitTests-{Guid.NewGuid():N}";
    private readonly FakeKeychain _keychain = new();
    private bool _wroteForReal;

    public void Dispose()
    {
        if (_wroteForReal) new MacSecretStore(_app).DeleteStartingWith("t-");
    }

    [Fact]
    public void Secret_IsStoredAsUtf8_UnderTheAppAndTheName()
    {
        Create().Write("pw", Secret);

        Assert.Equal(Encoding.UTF8.GetBytes(Secret), _keychain.Items[(_app, "pw")]);
        Assert.Equal(Secret, Create().Read("pw"));
    }

    [Fact]
    public void Secret_ThatIsMissing_IsNull_AndDeletingItIsFine()
    {
        Assert.Null(Create().Read("never-written"));
        Create().Delete("never-written");
    }

    [Fact]
    public void DeleteStartingWith_DeletesOnlyThoseOfThisApp_CaseSensitive()
    {
        foreach (var name in new[] { "mail/a", "mail/b", "Mail/c", "chat/a" }) Create().Write(name, "x");
        new MacSecretStore("other", _keychain).Write("mail/a", "x");

        Create().DeleteStartingWith("mail/");

        Assert.Equal([(_app, "Mail/c"), (_app, "chat/a"), ("other", "mail/a")], _keychain.Items.Keys.OrderBy(key => key.Account, StringComparer.Ordinal).ThenBy(key => key.Service == "other"));
        Create().DeleteStartingWith("nothing");
    }

    [Fact]
    public void Buffers_AreClearedAfterUse_AlsoWhenItFails()
    {
        Create().Write("pw", Secret);
        Create().Read("pw");
        _keychain.Status = -25299;
        Assert.Throws<IOException>(() => Create().Write("pw", Secret));

        Assert.Equal(3, _keychain.Buffers.Count);
        Assert.All(_keychain.Buffers, buffer => Assert.All(buffer, value => Assert.Equal(0, value)));
    }

    [Theory]
    [InlineData(-25293, true)]
    [InlineData(-128, true)]
    [InlineData(-25308, true)]
    [InlineData(-25291, false)]
    public void Failures_AreIOExceptions_WithTheRealCode_AndWithoutTheSecret(int status, bool mayBeLocked)
    {
        _keychain.Status = status;

        Action[] actions = [() => Create().Read("pw"), () => Create().Write("pw", Secret), () => Create().Delete("pw"), () => Create().DeleteStartingWith("pw")];

        Assert.All(actions, action =>
        {
            var error = Assert.Throws<IOException>(action);
            Assert.Equal(status, error.HResult);
            Assert.Contains("假的說明", error.Message);
            Assert.Equal(mayBeLocked, error.Message.Contains("解鎖", StringComparison.Ordinal));
            Assert.DoesNotContain("p@ss", error.ToString());
        });
    }

    [Fact]
    public void Secret_ThatIsNotValidText_IsRefused_WithoutShowingAnyOfIt()
    {
        var error = Assert.Throws<ArgumentException>("value", () => Create().Write("pw", "p@ss\uD800"));

        Assert.DoesNotContain("p@ss", error.Message);
        Assert.Empty(_keychain.Items);
    }

    // 和 Windows 一樣的上限，換系統時不會有一邊存得進去、另一邊存不進去
    [Fact]
    public void Secret_ThatIsTooLong_IsRefused_WithoutShowingAnyOfIt()
    {
        Create().Write("pw", new string('a', 2560));

        var tooLong = Assert.Throws<ArgumentException>("value", () => Create().Write("pw", "p@ss" + new string('a', 2557)));
        Assert.Throws<ArgumentException>("value", () => Create().Write("pw", new string('長', 854)));

        Assert.Contains("2560", tooLong.Message);
        Assert.DoesNotContain("p@ss", tooLong.Message);
        Assert.Equal(new string('a', 2560), Create().Read("pw"));
    }

    [Fact]
    public void BadArguments_Throw()
    {
        var store = Create();

        Assert.Throws<ArgumentNullException>("name", () => store.Read(null!));
        Assert.Throws<ArgumentNullException>("name", () => store.Write(null!, "x"));
        Assert.Throws<ArgumentNullException>("value", () => store.Write("pw", null!));
        Assert.Throws<ArgumentNullException>("name", () => store.Delete(null!));
        Assert.Throws<ArgumentNullException>("prefix", () => store.DeleteStartingWith(null!));
        Assert.Throws<ArgumentException>("name", () => store.Read("a\0b"));
        Assert.Throws<ArgumentException>("name", () => store.Write("two\nlines", "x"));
        Assert.Throws<ArgumentException>("prefix", () => store.DeleteStartingWith(""));
        Assert.Throws<ArgumentException>("prefix", () => store.DeleteStartingWith("a*"));
        Assert.Throws<ArgumentException>("appName", () => new MacSecretStore("", _keychain));
        Assert.Throws<ArgumentException>("appName", () => new MacSecretStore("a\0b", _keychain));
        Assert.Throws<ArgumentException>("appName", () => new MacSecretStore("two\nlines", _keychain));
    }

    [Fact]
    public void ToString_DoesNotShowTheSecrets()
    {
        Create().Write("pw", Secret);

        Assert.DoesNotContain("p@ss", Create().ToString());
    }

    [Fact]
    public void OtherSystems_AreNotSupported()
    {
        Assert.SkipWhen(OperatingSystem.IsMacOS(), "這裡檢查的是 macOS 以外的系統");

        Assert.Throws<PlatformNotSupportedException>(() => new MacSecretStore("app"));
    }

    [Theory]
    [InlineData(Secret)]
    [InlineData("")]
    [InlineData("emoji 🔑 and \u0001 control")]
    public void RealSecret_CanBeReadBack_AndReplaced(string secret)
    {
        var store = CreateReal();
        store.Write("t-pw", "the first one is longer than the second");

        store.Write("t-pw", secret);

        Assert.Equal(secret, new MacSecretStore(_app).Read("t-pw"));
    }

    [Fact]
    public void RealSecret_CanBeLong()
    {
        var secret = new string('長', 853);
        var store = CreateReal();

        store.Write("t-long", secret);

        Assert.Equal(secret, store.Read("t-long"));
    }

    [Fact]
    public void RealSecrets_AreDeletedOneByOne_AndByPrefix()
    {
        var store = CreateReal();
        Assert.Null(store.Read("t-a"));
        store.DeleteStartingWith("t-");
        foreach (var name in new[] { "t-a", "t-b", "t-名稱/有 空白" }) store.Write(name, name);

        store.Delete("t-a");
        store.Delete("t-a");
        Assert.Null(store.Read("t-a"));
        Assert.Equal("t-名稱/有 空白", store.Read("t-名稱/有 空白"));

        store.DeleteStartingWith("t-");
        Assert.Null(store.Read("t-b"));
        Assert.Null(store.Read("t-名稱/有 空白"));
    }

    [Fact]
    public async Task RealStore_CanBeUsedFromManyThreads()
    {
        var store = CreateReal();

        await Task.WhenAll(Enumerable.Range(0, 8).Select(i => Task.Run(
            () =>
            {
                for (var round = 0; round < 5; round++)
                {
                    store.Write($"t-{i}", $"{i}-{round}");
                    Assert.Equal($"{i}-{round}", store.Read($"t-{i}"));
                }
            },
            TestContext.Current.CancellationToken)));
    }

    // 說明由 macOS 提供，語言跟著系統，只確認真的有
    [Fact]
    public void RealErrors_AreDescribedByMacOS()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "鑰匙圈只有 macOS 有");

        Assert.NotEqual("沒有說明", new Keychain().Describe(-25293));
    }

    private MacSecretStore Create() => new(_app, _keychain);

    private MacSecretStore CreateReal()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "鑰匙圈只有 macOS 有");
        _wroteForReal = true;
        return new MacSecretStore(_app);
    }

    private sealed class FakeKeychain : IKeychain
    {
        public Dictionary<(string Service, string Account), byte[]> Items { get; } = [];

        // MacSecretStore 用過的緩衝區，看有沒有清掉
        public List<byte[]> Buffers { get; } = [];

        public int Status { get; set; }

        public int Read(string service, string account, out byte[] secret)
        {
            secret = [];
            if (Status != 0) return Status;
            if (!Items.TryGetValue((service, account), out var stored)) return Keychain.NotFound;
            secret = [.. stored];
            Buffers.Add(secret);
            return 0;
        }

        public int Write(string service, string account, byte[] secret)
        {
            Buffers.Add(secret);
            if (Status == 0) Items[(service, account)] = [.. secret];
            return Status;
        }

        public int Delete(string service, string account) =>
            Status != 0 ? Status : Items.Remove((service, account)) ? 0 : Keychain.NotFound;

        public int List(string service, out IReadOnlyList<string> accounts)
        {
            accounts = [.. Items.Keys.Where(key => key.Service == service).Select(key => key.Account)];
            return Status != 0 ? Status : accounts.Count == 0 ? Keychain.NotFound : 0;
        }

        public string Describe(int status) => "假的說明";
    }
}
