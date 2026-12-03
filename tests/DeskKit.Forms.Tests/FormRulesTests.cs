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
        Assert.Equal("必填", problem.Message);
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
        Assert.Equal("必填", missing.Message);
    }

    [Theory, InlineData("http://example.com"), InlineData("example"), InlineData("ftp://example.com")]
    public void Check_RejectsAddressesThatAreNotHttps(string address)
    {
        var problems = Check(Dict(("login", "token"), ("server", address)), hasSecret: true);

        var problem = Assert.Single(problems);
        Assert.Equal("server", problem.FieldKey);
        Assert.Equal("只接受 https 開頭的網址", problem.Message);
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
