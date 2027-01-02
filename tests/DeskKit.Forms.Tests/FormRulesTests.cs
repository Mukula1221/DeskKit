namespace DeskKit.Forms.Tests;

public class FormRulesTests
{
    private static readonly FieldChoice[] LoginChoices = [new("password", "密碼"), new("token", "Token")];

    private static readonly SettingField[] Fields =
    [
        new("login", "登入方式", FieldKind.Choice) { Choices = LoginChoices },
        new("account", "帳號", FieldKind.Text) { IsRequired = true, VisibleWhen = new("login", "password") },
        new("token", "Token", FieldKind.Secret) { IsRequired = true, VisibleWhen = new("login", "token") },
        new("server", "伺服器", FieldKind.Url) { IsRequired = true },
    ];

    private static IReadOnlyDictionary<string, string> Dict(params (string Key, string Value)[] pairs) =>
        pairs.ToDictionary(p => p.Key, p => p.Value);

    private static IReadOnlyList<FieldProblem> Check(IReadOnlyDictionary<string, string> values, bool hasSecret = false) =>
        FormRules.Check(Fields, values, _ => hasSecret);

    [Fact]
    public void Check_FindsMissingRequiredFields()
    {
        var problems = Check(Dict(("login", "password"), ("server", "https://example.com")));

        var problem = Assert.Single(problems);
        Assert.Equal("account", problem.FieldKey);
        Assert.Equal("還沒填", problem.Message);
    }

    // 沒有輸入框的欄位說「還沒填」，使用者不知道要填什麼
    [Fact]
    public void Check_SaysToSignIn_WhenThePasswordComesFromTheBrowser()
    {
        SettingField[] fields =
        [
            new("signIn", "範例帳號", FieldKind.Secret)
            {
                IsRequired = true, SignIn = new(new Uri("https://login.example.com/authorize"), new Uri("https://login.example.com/token"), ["mail.read"], "client"),
            },
        ];

        Assert.Equal("還沒登入", Assert.Single(FormRules.Check(fields, Dict(), _ => false)).Message);
        Assert.Empty(FormRules.Check(fields, Dict(), _ => true));
    }

    [Fact]
    public void Check_IgnoresHiddenFields()
    {
        var problems = Check(Dict(("login", "token"), ("server", "https://example.com")), hasSecret: true);

        Assert.Empty(problems);
        Assert.DoesNotContain(problems, p => p.FieldKey == "account");
    }

    [Fact]
    public void Check_AcceptsASecretThatIsAlreadySaved()
    {
        var values = Dict(("login", "token"), ("server", "https://example.com"));

        Assert.Empty(Check(values, hasSecret: true));
        var missing = Assert.Single(Check(values, hasSecret: false));
        Assert.Equal("token", missing.FieldKey);
        Assert.Equal("還沒填", missing.Message);
    }

    [Theory, InlineData("http://example.com"), InlineData("example"), InlineData("ftp://example.com")]
    public void Check_RejectsAddressesThatAreNotHttps(string address)
    {
        var problems = Check(Dict(("login", "token"), ("server", address)), hasSecret: true);

        var problem = Assert.Single(problems);
        Assert.Equal("server", problem.FieldKey);
        Assert.Equal("只接受 https 開頭的網址", problem.Message);
    }

    [Theory]
    [MemberData(nameof(FieldValuesTests.AddressesThatBreakUri), MemberType = typeof(FieldValuesTests))]
    public void Check_ReportsAddressesThatBreakUri(string address)
    {
        // 匯入的設定檔可能被人改過，檢查的時候不能當掉
        var problem = Assert.Single(Check(Dict(("login", "token"), ("server", address)), hasSecret: true));

        Assert.Equal("server", problem.FieldKey);
    }

    [Theory]
    [MemberData(nameof(FieldValuesTests.AddressesWithUserInfo), MemberType = typeof(FieldValuesTests))]
    public void Check_RejectsAddressesWithAUserNameOrPassword(string address)
    {
        var problem = Assert.Single(Check(Dict(("login", "token"), ("server", address)), hasSecret: true));

        Assert.Equal("server", problem.FieldKey);
        Assert.Equal("網址不能包含帳號或密碼", problem.Message);
    }

    [Theory]
    [InlineData("https://example.com/@user")]
    [InlineData("https://example.com/?mail=a@example.com")]
    [InlineData("https://example.com#a@b")]
    [InlineData("https://example.com:8443/path")]
    public void Check_AcceptsAtSignsAfterTheServer(string address)
    {
        Assert.Empty(Check(Dict(("login", "token"), ("server", address)), hasSecret: true));
        Assert.Equal("example.com", new FieldValues(Dict(("server", address)), _ => null).Url("server").Host);
    }

    [Theory]
    [InlineData("imap.example.com", true)]
    [InlineData("imap.example.com:1993", true)]
    [InlineData("", true)]
    [InlineData("https://imap.example.com", false)]
    [InlineData("imap.example.com:abc", false)]
    public void Check_LooksAtTheHost_OnlyWhenTheFieldSaysSo(string text, bool isGood)
    {
        var host = new SettingField("host", "收信主機", FieldKind.Text) { IsHost = true };

        Assert.Equal(isGood ? [] : [new FieldProblem("host", "主機的格式不對，例如 mail.example.com")], FormRules.Check([host], Dict(("host", text)), _ => false));
        Assert.Empty(FormRules.Check([host with { IsHost = false }], Dict(("host", text)), _ => false));
    }

    [Fact]
    public void Check_RejectsAChoiceThatDoesNotExist()
    {
        var problems = Check(Dict(("login", "fax"), ("server", "https://example.com")));

        Assert.Contains(problems, p => p.FieldKey == "login");
    }

    [Fact]
    public void Check_DoesNotCheckChoices_WhenTheyAreLoadedAtRunTime()
    {
        SettingField[] fields = [new("room", "房間", FieldKind.Choice) { LoadsChoices = true }];

        var problems = FormRules.Check(fields, Dict(("room", "anything")), _ => false);

        Assert.Empty(problems);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData(" [ ] ")]
    [InlineData("null")]
    [InlineData("")]
    [InlineData("  ")]
    public void Check_FindsARequiredMultiChoice_WithNothingSelected(string nothing)
    {
        var problem = Assert.Single(CheckRooms(nothing, isRequired: true));

        Assert.Equal("rooms", problem.FieldKey);
        Assert.Equal("還沒填", problem.Message);
        Assert.Empty(CheckRooms(nothing, isRequired: false));
    }

    [Theory]
    [InlineData("""["a"]""")]
    [InlineData("""["a","不在選項裡的"]""")]
    [InlineData("""[""]""")]
    public void Check_AcceptsAMultiChoice_WithSomethingSelected(string selected) => Assert.Empty(CheckRooms(selected, isRequired: true));

    [Theory]
    [MemberData(nameof(FieldValuesTests.BrokenLists), MemberType = typeof(FieldValuesTests))]
    public void Check_RejectsAMultiChoice_ThatCannotBeRead(string name)
    {
        // 不管是不是必填都要說。不說的話畫面上什麼都看不出來，之後 FieldValues.List 才丟例外
        foreach (var isRequired in new[] { true, false })
        {
            var problem = Assert.Single(CheckRooms(FieldValuesTests.BrokenList(name), isRequired));

            Assert.Equal("rooms", problem.FieldKey);
            Assert.Equal("存的內容讀不出來，請重新選擇", problem.Message);
        }
    }

    [Fact]
    public void Check_IgnoresAHiddenMultiChoice()
    {
        SettingField[] fields = [new("rooms", "頻道", FieldKind.MultiChoice) { IsRequired = true, VisibleWhen = new("on", "true") }];

        Assert.Empty(FormRules.Check(fields, Dict(("rooms", "讀不懂")), _ => false));
    }

    private static IReadOnlyList<FieldProblem> CheckRooms(string value, bool isRequired) => FormRules.Check(
        [new("rooms", "頻道", FieldKind.MultiChoice) { IsRequired = isRequired, Choices = [new("a", "A")] }], Dict(("rooms", value)), _ => false);

    [Fact]
    public void IsVisible_FollowsTheConditionField()
    {
        var account = Fields[1];

        Assert.True(account.IsVisible(Dict(("login", "password"))));
        Assert.False(account.IsVisible(Dict(("login", "token"))));
        Assert.False(account.IsVisible(Dict()));
        Assert.True(Fields[3].IsVisible(Dict()));
    }
}
