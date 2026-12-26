using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text;

namespace DeskKit.Platform.Tests;

/// <summary>交給 macOS 的 <c>security</c> 的指令。平常用假的，名稱開頭是 Real 的只在 macOS 跑。</summary>
public sealed class SecurityCommandTests
{
    private readonly List<(string Arguments, string Input)> _runs = [];
    private readonly List<byte[]> _inputs = [];
    private readonly Queue<(int ExitCode, string Output)> _results = [];

    // 參數在程式清單裡看得到，密碼只能從標準輸入給
    [Fact]
    public void Write_PutsTheSecretInTheInput_NotInTheArguments()
    {
        Assert.Equal(0, Create().Write("app", "mail/pw", Encoding.UTF8.GetBytes("p@ss 密碼")));

        Assert.Equal([("-i", "add-generic-password -U -s \"app\" -a \"mail/pw\" -w \"cEBzcyDlr4bnorw=\"\n")], _runs);
    }

    [Fact]
    public void Names_CannotAddOtherArguments()
    {
        Create().Write("my app", "a\" -A \\\" 名稱\t'", []);

        Assert.Equal("add-generic-password -U -s \"my app\" -a \"a\\\" -A \\\\\\\" 名稱\t'\" -w \"\"\n", Assert.Single(_runs).Input);
    }

    [Fact]
    public void Read_And_Delete_NameTheItem()
    {
        _results.Enqueue((0, "cEBzcyDlr4bnorw=\n"));

        Assert.Equal(0, Create().Read("app", "mail/pw", out var secret));
        Assert.Equal(0, Create().Delete("app", "mail/pw"));

        Assert.Equal("p@ss 密碼", Encoding.UTF8.GetString(secret));
        Assert.Equal([("find-generic-password -s app -a mail/pw -w", ""), ("delete-generic-password -s app -a mail/pw", "")], _runs);
    }

    [Theory]
    [InlineData("")]
    [InlineData("a")]
    [InlineData("ab")]
    [InlineData("abc")]
    public void Read_GivesExactlyWhatWasStored(string secret)
    {
        _results.Enqueue((0, Convert.ToBase64String(Encoding.UTF8.GetBytes(secret)) + "\n"));

        Assert.Equal(0, Create().Read("app", "pw", out var read));

        Assert.Equal(secret, Encoding.UTF8.GetString(read));
    }

    // 使用者或別的程式用同樣的名稱存的。errSecDecode：解不開
    [Theory]
    [InlineData("not base64!\n")]
    [InlineData("YWJ\n")]
    public void Read_OfSomethingElse_Fails(string output)
    {
        _results.Enqueue((0, output));

        Assert.Equal(-26275, Create().Read("app", "pw", out var secret));
        Assert.Empty(secret);
    }

    // 結束代碼只有 macOS 錯誤碼的末 8 個位元
    [Theory]
    [InlineData(44, -25300)]
    [InlineData(51, -25293)]
    [InlineData(36, -25308)]
    [InlineData(37, -25307)]
    [InlineData(128, -128)]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(137, 137)]
    public void ExitCodes_BecomeTheErrorCodesOfMacOS(int exitCode, int status)
    {
        for (var i = 0; i < 3; i++) _results.Enqueue((exitCode, ""));

        Assert.Equal(status, Create().Read("app", "pw", out _));
        Assert.Equal(status, Create().Write("app", "pw", []));
        Assert.Equal(status, Create().Delete("app", "pw"));
    }

    // 找不到所以新增，同時有別人先新增了同一筆
    [Fact]
    public void Write_WhenSomeoneElseAddedItFirst_TriesOnceMore()
    {
        _results.Enqueue((45, ""));

        Assert.Equal(0, Create().Write("app", "pw", [1]));

        Assert.Equal(2, _runs.Count);
        Assert.Equal(_runs[0], _runs[1]);
    }

    // security 一行最多讀 4095 個字，剛好 4095 的話換行會變成下一行，前一行的結果就不見了
    [Fact]
    public void Write_FitsInOneLine()
    {
        var longest = new byte[2560];
        var name = new string('n', 4094 - "add-generic-password -U -s \"app\" -a \"\" -w \"\"".Length - Convert.ToBase64String(longest).Length);

        Assert.Equal(0, Create().Write("app", name, longest));
        Assert.Equal(4095, Assert.Single(_runs).Input.Length);
        Assert.Throws<ArgumentException>(() => Create().Write("app", name + "n", longest));
        Assert.Throws<ArgumentException>(() => Create().Write("app", "two\nlines", []));
        Assert.Single(_runs);
    }

    [Fact]
    public void Input_IsClearedAfterUse()
    {
        Create().Write("app", "pw", [1, 2, 3]);

        Assert.All(Assert.Single(_inputs), value => Assert.Equal(0, value));
    }

    [Fact]
    [SupportedOSPlatform("macos")]
    public void RealCommand_ThatIsMissing_IsAnIOException()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "security 只有 macOS 有");

        var error = Assert.Throws<IOException>(() => SecurityCommand.Run("/usr/bin/there-is-no-such-tool", ["-i"], [], []));

        Assert.IsType<System.ComponentModel.Win32Exception>(error.InnerException);
    }

    // 程式更新之後簽章不一樣，macOS 當成另一個程式。用系統的 security 讀得到，就表示不看是哪個程式存的
    [Fact]
    [SupportedOSPlatform("macos")]
    public async Task RealSecret_CanBeReadByAnotherProgram_WithoutAsking()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "鑰匙圈只有 macOS 有");
        var app = $"DeskKitTests-{Guid.NewGuid():N}";
        var store = new MacSecretStore(app);
        store.Write("t-pw", "p@ss");
        try
        {
            using var other = Process.Start(new ProcessStartInfo("/usr/bin/security", ["find-generic-password", "-s", app, "-a", "t-pw", "-w"]) { RedirectStandardOutput = true })!;
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            try
            {
                await other.WaitForExitAsync(limit.Token);
            }
            catch (OperationCanceledException)
            {
                other.Kill();
                Assert.Fail("macOS 跳視窗問使用者能不能讀");
            }

            Assert.Equal(0, other.ExitCode);
        }
        finally
        {
            store.Delete("t-pw");
        }
    }

    private SecurityCommand Create() => new((arguments, input, output) =>
    {
        _runs.Add((string.Join(' ', arguments), Encoding.UTF8.GetString(input)));
        if (input.Length > 0) _inputs.Add(input);
        if (!_results.TryDequeue(out var result)) return (0, 0);
        return (result.ExitCode, Encoding.UTF8.GetBytes(result.Output, output));
    });
}
