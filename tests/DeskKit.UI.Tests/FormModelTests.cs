using System.Collections;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using DeskKit.Forms;
using DeskKit.UI.Forms;

namespace DeskKit.UI.Tests;

/// <summary>表單裡面的規則，不需要畫面。</summary>
public sealed class FormModelTests
{
    [Fact]
    public void Values_HoldEveryFieldExceptSecrets_AlsoHiddenOnes()
    {
        var form = Create(
            [
                new("server", "伺服器", FieldKind.Url) { Default = "https://example.com" },
                new("mode", "登入方式", FieldKind.Choice) { Choices = [new("a", "A"), new("b", "B")] },
                new("hidden", "只有 B 才有", FieldKind.Text) { VisibleWhen = new("mode", "b") },
                new("password", "密碼", FieldKind.Secret) { Default = "不能當成值" },
                new("sound", "音效", FieldKind.Toggle),
                new("rooms", "頻道", FieldKind.MultiChoice),
            ],
            new() { ["mode"] = "a", ["hidden"] = "還在", ["password"] = "不應該在這裡", ["不認識的"] = "x" });

        Assert.Equal(
            new Dictionary<string, string>
            {
                ["server"] = "https://example.com", ["mode"] = "a", ["hidden"] = "還在", ["sound"] = "false", ["rooms"] = "",
            },
            form.Values);
        Assert.Empty(form.TypedSecrets);
        Assert.False(form.HasChanges);

        // 切過去再切回來，什麼都沒有少
        var mode = Field<ChoiceFieldModel>(form, "mode");
        mode.Selected = mode.Options.Single(o => o.Value == "b");
        mode.Selected = mode.Options.Single(o => o.Value == "a");
        Assert.Equal("還在", form.Values["hidden"]);
        Assert.False(form.HasChanges);
    }

    [Fact]
    public void Values_AreASnapshot()
    {
        var form = Create([new("a", "A", FieldKind.Text)], new() { ["a"] = "1" });
        var before = form.Values;

        Field<TextFieldModel>(form, "a").Text = "2";

        Assert.Equal("1", before["a"]);
        Assert.Equal("2", form.Values["a"]);
    }

    [Fact]
    public void HiddenSecret_IsNotInTypedSecrets()
    {
        var form = Create([new("on", "開", FieldKind.Toggle), new("token", "Token", FieldKind.Secret) { VisibleWhen = new("on", "true") }]);
        var on = Field<ToggleFieldModel>(form, "on");
        on.IsOn = true;
        Field<SecretFieldModel>(form, "token").Typed = "秘密";
        Assert.Equal("秘密", form.TypedSecrets["token"]);

        on.IsOn = false;

        Assert.Empty(form.TypedSecrets);
        Assert.False(form.HasChanges); // 看不到的密碼不會被存起來，所以不算有改
        on.IsOn = true;
        Assert.Equal("秘密", form.TypedSecrets["token"]);
    }

    [Fact]
    public void SecretThatIsDeletedAgain_IsNotTyped()
    {
        var form = Create([new("token", "Token", FieldKind.Secret)]);
        var token = Field<SecretFieldModel>(form, "token");

        token.Typed = "a";
        Assert.True(form.HasChanges);
        token.Typed = "";

        Assert.Empty(form.TypedSecrets);
        Assert.False(form.HasChanges);
    }

    [Fact]
    public void ForgetTypedSecrets_ForgetsHiddenOnesToo_AndAsksAgain()
    {
        var saved = new HashSet<string>();
        var form = new FormModel(
            [new("on", "開", FieldKind.Toggle), new("a", "A", FieldKind.Secret), new("b", "B", FieldKind.Secret) { VisibleWhen = new("on", "true") }],
            new Dictionary<string, string> { ["on"] = "true" }, (key, _) => saved.Contains(key), NoChoices);
        var (a, b) = (Field<SecretFieldModel>(form, "a"), Field<SecretFieldModel>(form, "b"));
        Assert.Null(a.Placeholder);
        a.Typed = "1";
        b.Typed = "2";
        Field<ToggleFieldModel>(form, "on").IsOn = false;

        saved.Add("a");
        form.ForgetTypedSecrets();

        Assert.Equal(("", ""), (a.Typed, b.Typed));
        Assert.Equal("已儲存，要換才需要輸入", a.Placeholder);
        Assert.Null(b.Placeholder);
        Field<ToggleFieldModel>(form, "on").IsOn = true;
        Assert.Empty(form.TypedSecrets);
        Assert.False(form.HasChanges);
    }

    [Fact]
    public void ForgetTypedSecrets_ForgetsEverything_EvenWhenAskingFails()
    {
        var fails = false;
        var form = new FormModel(
            [new("a", "A", FieldKind.Secret), new("b", "B", FieldKind.Secret)], new Dictionary<string, string>(),
            (_, _) => fails ? throw new InvalidOperationException("密碼庫壞了") : false, NoChoices);
        Field<SecretFieldModel>(form, "a").Typed = "1";
        Field<SecretFieldModel>(form, "b").Typed = "2";

        fails = true;
        Assert.Throws<InvalidOperationException>(form.ForgetTypedSecrets);

        Assert.Empty(form.TypedSecrets);
    }

    [Fact]
    public void SavedSecret_IsAskedForAgain_WhenAnotherFieldChanges()
    {
        // 密碼跟著伺服器存。改了網址還寫「已儲存」的話，使用者會以為不用再輸入
        var asked = new List<string>();
        var form = new FormModel(
            [new("server", "伺服器", FieldKind.Url), new("password", "密碼", FieldKind.Secret), new("note", "備註", FieldKind.Text)],
            new Dictionary<string, string> { ["server"] = "https://a.example" },
            (key, values) =>
            {
                asked.Add($"{key} {values["server"]}");
                return values["server"] == "https://a.example";
            }, NoChoices);
        var (server, password) = (Field<TextFieldModel>(form, "server"), Field<SecretFieldModel>(form, "password"));
        Assert.Equal(["password https://a.example"], asked);
        Assert.Equal("已儲存，要換才需要輸入", password.Placeholder);

        var changed = new List<string?>();
        ((INotifyPropertyChanged)password).PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        server.Text = "https://b.example";
        Assert.Null(password.Placeholder);
        Assert.Equal("", password.Description);
        Assert.Equal(["Description", "Placeholder"], changed.Intersect(["Description", "Placeholder"]).Order());

        server.Text = "https://a.example";
        Assert.Equal("已儲存，要換才需要輸入", password.Placeholder);
        Assert.False(form.HasChanges);

        // 輸入密碼不會改變有沒有存過，不用每個字都去問密碼庫
        asked.Clear();
        password.Typed = "abc";
        Assert.Empty(asked);
    }

    [Fact]
    public void ProblemOfASecret_DisappearsWhenASavedOneIsFoundAgain()
    {
        // 換了伺服器按儲存會說密碼「還沒填」。改回來就找得到存過的密碼，這時候再說「還沒填」會互相矛盾
        var form = new FormModel(
            [new("server", "伺服器", FieldKind.Url), new("password", "密碼", FieldKind.Secret) { IsRequired = true }],
            new Dictionary<string, string> { ["server"] = "https://a.example" }, (_, values) => values["server"] == "https://a.example", NoChoices);
        var (server, password) = (Field<TextFieldModel>(form, "server"), Field<SecretFieldModel>(form, "password"));

        server.Text = "https://b.example";
        form.ShowProblems([new("password", "還沒填")]);
        server.Text = "https://c.example";
        Assert.Equal("還沒填", password.Problem);

        server.Text = "https://a.example";
        Assert.Null(password.Problem);
        Assert.Equal("已儲存，要換才需要輸入", password.Placeholder);
    }

    [Fact]
    public void SavedSecret_ThatCannotBeAskedFor_DoesNotLoseTheEdit()
    {
        var fails = false;
        var form = new FormModel(
            [new("server", "伺服器", FieldKind.Url), new("password", "密碼", FieldKind.Secret), new("shown", "開了才有", FieldKind.Text) { VisibleWhen = new("server", "b") }],
            new Dictionary<string, string> { ["server"] = "a" }, (_, _) => fails ? throw new InvalidOperationException("密碼庫壞了") : true, NoChoices);

        fails = true;
        Assert.Throws<InvalidOperationException>(() => Field<TextFieldModel>(form, "server").Text = "b");

        Assert.Equal("b", form.Values["server"]);
        Assert.True(form.HasChanges);
        Assert.True(Field<TextFieldModel>(form, "shown").IsVisible);
    }

    [Fact]
    public void SameKeyTwice_IsRejected()
    {
        var error = Assert.Throws<ArgumentException>(() => Create([new("same", "A", FieldKind.Text), new("same", "B", FieldKind.Secret)]));

        Assert.Contains("same", error.Message);
    }

    [Fact]
    public void NullArguments_AreRejected()
    {
        var values = new Dictionary<string, string>();
        Assert.Throws<ArgumentNullException>(() => new FormModel(null!, values, (_, _) => false, NoChoices));
        Assert.Throws<ArgumentNullException>(() => new FormModel([], null!, (_, _) => false, NoChoices));
        Assert.Throws<ArgumentNullException>(() => new FormModel([], values, null!, NoChoices));
        Assert.Throws<ArgumentNullException>(() => new FormModel([], values, (_, _) => false, null!));
        Assert.Throws<ArgumentNullException>(() => Create([]).ShowProblems(null!));
    }

    [Fact]
    public void SwitchingAToggleBack_IsNotAChange()
    {
        // 以前沒有存過這個欄位
        var form = Create([new("sound", "音效", FieldKind.Toggle), new("shown", "開了才有", FieldKind.Text) { VisibleWhen = new("sound", "false") }]);
        var sound = Field<ToggleFieldModel>(form, "sound");
        Assert.True(Field<TextFieldModel>(form, "shown").IsVisible);

        sound.IsOn = true;
        Assert.True(form.HasChanges);
        sound.IsOn = false;

        Assert.False(form.HasChanges);
        Assert.Equal("false", form.Values["sound"]);
    }

    [Theory]
    [InlineData("""["a","b"]""")]
    [InlineData("""[ "b", "a" ]""")]
    [InlineData("""["a","a","b"]""")]
    public void SelectingTheSameChoicesAgain_IsNotAChange(string saved)
    {
        var form = Create([Rooms], new() { ["rooms"] = saved });
        var rooms = Field<MultiChoiceFieldModel>(form, "rooms");

        Option(rooms, "a").IsChecked = false;
        Assert.Equal("""["b"]""", form.Values["rooms"]);
        Assert.True(form.HasChanges);
        Option(rooms, "a").IsChecked = true;

        Assert.False(form.HasChanges);
        Assert.Equal(saved, form.Values["rooms"]);
    }

    [Theory]
    [InlineData("不是 JSON")]
    [InlineData("{}")]
    [InlineData("""["a", 1]""")]
    [InlineData("""["a", null]""")]
    [InlineData("\"a\"")]
    [InlineData("[")]
    [InlineData("""["{壞掉的字元}"]""")]
    public void BrokenMultiChoice_IsKept_UntilTheUserEdits(string broken)
    {
        // 只有一半的 surrogate 放進 InlineData，執行前就變成別的字，所以在這裡才換
        broken = broken.Replace("{壞掉的字元}", "\uD83D");
        var form = Create([Rooms, new("other", "其他", FieldKind.Text)], new() { ["rooms"] = broken });
        var rooms = Field<MultiChoiceFieldModel>(form, "rooms");
        Assert.DoesNotContain(rooms.Options, o => o.IsChecked);

        Field<TextFieldModel>(form, "other").Text = "改別的欄位";
        Assert.Equal(broken, form.Values["rooms"]);

        Option(rooms, "a").IsChecked = true;
        Assert.Equal("""["a"]""", form.Values["rooms"]);
        Option(rooms, "a").IsChecked = false;
        Assert.Equal("[]", form.Values["rooms"]);
    }

    [Fact]
    public void RequiredMultiChoice_WithNothingSelected_IsFoundByTheRules()
    {
        SettingField[] fields = [Rooms with { IsRequired = true }];
        var form = Create(fields, new() { ["rooms"] = """["a"]""" });
        var rooms = Field<MultiChoiceFieldModel>(form, "rooms");
        Assert.Empty(FormRules.Check(fields, form.Values, _ => false));

        Option(rooms, "a").IsChecked = false;
        form.ShowProblems(FormRules.Check(fields, form.Values, _ => false));
        Assert.Equal("還沒填", rooms.Problem);

        Option(rooms, "b").IsChecked = true;
        Assert.Null(rooms.Problem);
        Assert.Empty(FormRules.Check(fields, form.Values, _ => false));
    }

    [Fact]
    public void BrokenMultiChoice_IsFoundByTheRules_UntilTheUserSelectsAgain()
    {
        SettingField[] fields = [Rooms];
        var form = Create(fields, new() { ["rooms"] = "不是 JSON" });
        var rooms = Field<MultiChoiceFieldModel>(form, "rooms");

        form.ShowProblems(FormRules.Check(fields, form.Values, _ => false));
        Assert.Equal("存的內容讀不出來，請重新選擇", rooms.Problem);

        Option(rooms, "a").IsChecked = true;
        Option(rooms, "a").IsChecked = false;
        Assert.Empty(FormRules.Check(fields, form.Values, _ => false));
    }

    [Fact]
    public async Task SavedChoices_AreKept_BeforeAndAfterLoading()
    {
        IReadOnlyList<FieldChoice> loaded = [new("b", "B 頻道"), new("c", "C 頻道")];
        var form = Create([LoadedRoom, LoadedRooms], new() { ["room"] = "old", ["rooms"] = """["old","b"]""" }, (_, _) => Task.FromResult(loaded));
        var (room, rooms) = (Field<ChoiceFieldModel>(form, "room"), Field<MultiChoiceFieldModel>(form, "rooms"));

        for (var round = 0; round < 3; round++)
        {
            Assert.Equal("old", form.Values["room"]);
            Assert.Equal("old", room.Selected?.Value);
            Assert.Equal("""["old","b"]""", form.Values["rooms"]);
            Assert.Equal(["old", "b"], rooms.Options.Where(o => o.IsChecked).Select(o => o.Value).OrderDescending());
            Assert.False(form.HasChanges);

            // 第二次載入時，以前在清單裡的也不見了
            if (round == 1)
                loaded = [];
            await room.LoadAsync();
            await rooms.LoadAsync();
        }
    }

    [Fact]
    public async Task KnownNames_AreShownBeforeLoading_AndReplacedByTheLoadedOnes()
    {
        // 程式把選過的名稱存起來，下次放進 Choices
        var form = Create(
            [
                LoadedRoom with { Choices = [new("b", "B 的舊名稱"), new("gone", "已經刪掉的頻道")] },
                LoadedRooms with { Choices = [new("b", "B 的舊名稱"), new("gone", "已經刪掉的頻道")] },
            ],
            new() { ["room"] = "b", ["rooms"] = """["gone","b"]""" },
            (_, _) => Task.FromResult<IReadOnlyList<FieldChoice>>([new("a", "A"), new("b", "B 的新名稱"), new("b", "重複的"), new("c", "C")]));
        var (room, rooms) = (Field<ChoiceFieldModel>(form, "room"), Field<MultiChoiceFieldModel>(form, "rooms"));
        Assert.Equal("B 的舊名稱", room.Selected!.Label);
        Assert.Equal(["B 的舊名稱", "已經刪掉的頻道"], rooms.Options.Select(o => o.Label));

        await room.LoadAsync();
        await rooms.LoadAsync();

        // 位置還是 Choices 裡的，使用者才不用重新找
        string[] expected = ["B 的新名稱", "已經刪掉的頻道", "A", "C"];
        Assert.Equal("B 的新名稱", room.Selected!.Label);
        Assert.Equal(["（不選）", .. expected], room.Options.Select(o => o.Label));
        Assert.Equal(expected, rooms.Options.Select(o => o.Label));
        Assert.Equal(["b", "gone"], rooms.Options.Where(o => o.IsChecked).Select(o => o.Value));
        Assert.False(form.HasChanges);
        Assert.Equal(("b", """["gone","b"]"""), (form.Values["room"], form.Values["rooms"]));
    }

    [Fact]
    public async Task TooManyChoices_AreAProblem_AndChangeNothing()
    {
        IReadOnlyList<FieldChoice> loaded = [new("a", "A"), new("b", "B")];
        var form = Create([LoadedRoom, LoadedRooms], new() { ["room"] = "a", ["rooms"] = """["a"]""" }, (_, _) => Task.FromResult(loaded));
        var fields = new ChoicesFieldModel[] { Field<ChoiceFieldModel>(form, "room"), Field<MultiChoiceFieldModel>(form, "rooms") };
        foreach (var field in fields)
            await field.LoadAsync();
        var before = fields.Select(f => f.Options).ToList();

        loaded = new ManyChoices(1_000_000);
        foreach (var field in fields)
        {
            // 伺服器壞掉或有惡意的時候會這樣。ManyChoices 只能問有幾個，一個一個看就會丟例外
            await field.LoadAsync();
            Assert.Equal("載入失敗：清單有 1,000,000 個，最多只能有 10,000 個。", field.Problem);
            Assert.True(field.CanLoad);
            Assert.Equal("重新載入（共 2 個）", field.LoadText);
        }

        Assert.Equal(before, fields.Select(f => f.Options));
        Assert.False(form.HasChanges);

        loaded = new ManyChoices(10_001);
        await fields[0].LoadAsync();
        Assert.StartsWith("載入失敗", fields[0].Problem);

        loaded = [.. Enumerable.Range(0, 10_000).Select(i => new FieldChoice($"{i}", $"頻道 {i}"))];
        await fields[0].LoadAsync();
        Assert.Null(fields[0].Problem);
        Assert.Equal(10_002, fields[0].Options.Count); // 加上（不選）和以前選的
    }

    [Fact]
    public async Task SavedChoices_CanBeRemoved_BeforeAndAfterLoading()
    {
        foreach (var isRequired in new[] { false, true })
        {
            foreach (var loadFirst in new[] { false, true })
            {
                var form = Create(
                    [LoadedRoom with { IsRequired = isRequired }, LoadedRooms with { IsRequired = isRequired }],
                    new() { ["room"] = "old", ["rooms"] = """["old"]""" }, (_, _) => Task.FromResult<IReadOnlyList<FieldChoice>>([new("b", "B")]));
                var (room, rooms) = (Field<ChoiceFieldModel>(form, "room"), Field<MultiChoiceFieldModel>(form, "rooms"));
                if (loadFirst)
                {
                    await room.LoadAsync();
                    await rooms.LoadAsync();
                }

                room.Selected = room.Options.Single(o => o.Value == "");
                Option(rooms, "old").IsChecked = false;
                Assert.Equal(("", "[]"), (form.Values["room"], form.Values["rooms"]));

                // 還沒存之前可以後悔，重新載入之後也一樣
                await room.LoadAsync();
                await rooms.LoadAsync();
                Assert.Equal(("", "[]"), (form.Values["room"], form.Values["rooms"]));
                room.Selected = room.Options.Single(o => o.Value == "old");
                Option(rooms, "old").IsChecked = true;
                Assert.False(form.HasChanges);
            }
        }
    }

    [Fact]
    public async Task ChoicesSelectedNow_SurviveAnotherLoad()
    {
        IReadOnlyList<FieldChoice> loaded = [new("a", "A"), new("b", "B")];
        var form = Create([LoadedRoom, LoadedRooms], [], (_, _) => Task.FromResult(loaded));
        var (room, rooms) = (Field<ChoiceFieldModel>(form, "room"), Field<MultiChoiceFieldModel>(form, "rooms"));
        await room.LoadAsync();
        await rooms.LoadAsync();
        room.Selected = room.Options.Single(o => o.Value == "a");
        Option(rooms, "b").IsChecked = true;

        loaded = [];
        await room.LoadAsync();
        await rooms.LoadAsync();

        Assert.Equal(("a", """["b"]"""), (form.Values["room"], form.Values["rooms"]));
        Assert.Equal("a", room.Selected?.Value);
        Assert.True(Option(rooms, "b").IsChecked);
    }

    [Fact]
    public void EmptyChoice_IsOffered_OnlyWhenItMakesSense()
    {
        Assert.Equal(["", "a"], OptionsOf(new("x", "X", FieldKind.Choice) { Choices = [new("a", "A")] }, "a"));
        Assert.Equal(["a"], OptionsOf(new("x", "X", FieldKind.Choice) { Choices = [new("a", "A")], IsRequired = true }, "a"));
        Assert.Equal(["", "old", "a"], OptionsOf(new("x", "X", FieldKind.Choice) { Choices = [new("a", "A")], IsRequired = true }, "old"));
        Assert.Equal(["a"], OptionsOf(new("x", "X", FieldKind.Choice) { Choices = [new("a", "A")], IsRequired = true }, "")); // 還沒選過，顯示「請選擇」

        // 欄位自己就有空的選項
        Assert.Equal(["a", ""], OptionsOf(new("x", "X", FieldKind.Choice) { Choices = [new("a", "A"), new("", "跟著系統")] }, ""));

        static IEnumerable<string> OptionsOf(SettingField field, string saved) =>
            Field<ChoiceFieldModel>(Create([field], new() { ["x"] = saved }), "x").Options.Select(o => o.Value);
    }

    [Fact]
    public async Task TextFromOutside_IsCleaned_ButValuesAreNot()
    {
        const string evil = "a\u202Eb\u0007\nc";
        var form = Create(
            [LoadedRoom, LoadedRooms, new("text", "文字", FieldKind.Text)], new() { ["room"] = evil, ["rooms"] = """["old\u202E"]""", ["text"] = evil },
            (_, _) => Task.FromResult<IReadOnlyList<FieldChoice>>([new("\u202Ev", evil), new("long", new string('長', 1000))]));
        var (room, rooms) = (Field<ChoiceFieldModel>(form, "room"), Field<MultiChoiceFieldModel>(form, "rooms"));

        // 還沒載入，畫面上是以前存的值
        Assert.Equal(evil, room.Selected!.Value);
        Assert.Equal("ab c", room.Selected.Label);
        Assert.Equal("old", rooms.Options.Single().Label);

        await room.LoadAsync();
        await rooms.LoadAsync();
        foreach (var options in new[] { room.Options, rooms.Options })
        {
            Assert.Equal("ab c", options.Single(o => o.Value == "\u202Ev").Label);
            Assert.InRange(options.Single(o => o.Value == "long").Label.Length, 1, 200);
        }

        room.Selected = room.Options.Single(o => o.Value == "\u202Ev");
        Assert.Equal("\u202Ev", form.Values["room"]);
        Assert.Equal(evil, form.Values["text"]);

        form.ShowProblems([new("text", evil), new("不認識的", evil)]);
        Assert.Equal("ab c", Field<TextFieldModel>(form, "text").Problem);
        Assert.Equal("ab c", form.OtherProblems);
    }

    [Fact]
    public void OptionWhoseNameIsInvisible_IsStillShown()
    {
        // 名稱和值都只有看不見的字元
        const string invisible = "\u200B\u2800\u3164\u00AD ";
        Assert.Equal("（沒有名稱）", new OptionModel(invisible, invisible).Label);
        Assert.Equal("a", new OptionModel("a", invisible).Label);
    }

    [Fact]
    public async Task OptionsWithoutAName_CanStillBeSeenAndRemoved()
    {
        var form = Create([LoadedRooms], new() { ["rooms"] = """["","a"]""" }, (_, _) => Task.FromResult<IReadOnlyList<FieldChoice>>([new("a", "\u202E"), new("b", " ")]));
        var rooms = Field<MultiChoiceFieldModel>(form, "rooms");
        Assert.Equal(["（沒有名稱）", "a"], rooms.Options.Select(o => o.Label));

        await rooms.LoadAsync();
        Assert.Equal(["（沒有名稱）", "a", "b"], rooms.Options.Select(o => o.Label));
        Option(rooms, "").IsChecked = false;

        Assert.Equal("""["a"]""", form.Values["rooms"]);
    }

    [Fact]
    public async Task FailedLoad_ShowsTheMessage()
    {
        Assert.Equal("載入失敗：ab c", await ProblemAfter((_, _) => throw new InvalidOperationException("a\u202Eb\u0007\nc")));
        Assert.Equal("載入失敗：伺服器沒有回應", await ProblemAfter((_, _) => Task.FromException<IReadOnlyList<FieldChoice>>(new IOException("伺服器沒有回應"))));
        Assert.InRange((await ProblemAfter((_, _) => throw new IOException(new string('長', 100_000))))!.Length, 1, 510);

        // 逾時也是 OperationCanceledException，但不是我們取消的，使用者要知道
        Assert.Equal("載入失敗：逾時", await ProblemAfter((_, _) => throw new TaskCanceledException("逾時")));
    }

    [Fact]
    public async Task FailedLoad_WithoutAUsableMessage_ShowsAGeneralExplanation()
    {
        const string general = "載入失敗，沒有說明原因。";
        Assert.Equal(general, await ProblemAfter((_, _) => throw new FaultyException(() => throw new InvalidOperationException("連說明都壞了"))));
        Assert.Equal(general, await ProblemAfter((_, _) => throw new FaultyException(() => null!)));
        Assert.Equal(general, await ProblemAfter((_, _) => throw new FaultyException(() => "\u202E\u0007\n ")));
    }

    [Fact]
    public async Task LoadThatReturnsGarbage_IsAFailure_AndChangesNothing()
    {
        foreach (var garbage in new IReadOnlyList<FieldChoice>?[] { null, [new("a", "A"), null!], [new("a", "A"), new(null!, "B")], [new("a", null!)] })
        {
            var form = Create([LoadedRooms], new() { ["rooms"] = """["old"]""" }, (_, _) => Task.FromResult(garbage!));
            var rooms = Field<MultiChoiceFieldModel>(form, "rooms");

            await rooms.LoadAsync();

            Assert.StartsWith("載入失敗", rooms.Problem);
            Assert.Equal(["old"], rooms.Options.Select(o => o.Value));
            Assert.True(rooms.CanLoad);
        }

        Assert.StartsWith("載入失敗", await ProblemAfter((_, _) => null!));
    }

    [Fact]
    public async Task NextLoad_ClearsTheOldProblem()
    {
        var fails = true;
        var form = Create([LoadedRoom], [], (_, _) => fails ? throw new IOException("斷線") : Task.FromResult<IReadOnlyList<FieldChoice>>([new("a", "A")]));
        var room = Field<ChoiceFieldModel>(form, "room");
        await room.LoadAsync();
        Assert.NotNull(room.Problem);

        fails = false;
        await room.LoadAsync();

        Assert.Null(room.Problem);
        Assert.Contains(room.Options, o => o.Value == "a");
    }

    [Fact]
    public async Task CancelledLoad_IsNotAProblem_AndItsResultIsIgnored()
    {
        var loads = new List<(TaskCompletionSource<IReadOnlyList<FieldChoice>> Result, CancellationToken Token)>();
        var form = Create([LoadedRoom], [], (key, token) =>
        {
            Assert.Equal("room", key);
            loads.Add((new(), token));
            return loads[^1].Result.Task;
        });
        var room = Field<ChoiceFieldModel>(form, "room");

        var first = room.LoadAsync();
        Assert.False(room.CanLoad);
        await room.LoadAsync(); // 正在載入，不會再載入一次
        Assert.Single(loads);

        form.CancelLoading();
        Assert.True(loads[0].Token.IsCancellationRequested);
        Assert.True(room.CanLoad);

        // 第一次的還沒結束，就開始第二次
        var second = room.LoadAsync();
        loads[0].Result.SetException(new IOException("因為取消才斷線"));
        await first;
        Assert.Null(room.Problem);
        Assert.False(room.CanLoad);
        Assert.False(loads[1].Token.IsCancellationRequested);

        form.CancelLoading();
        loads[1].Result.SetResult([new("late", "太晚了")]);
        await second;
        Assert.DoesNotContain(room.Options, o => o.Value == "late");
        Assert.Null(room.Problem);
    }

    [Fact]
    public void CancelCallbackThatThrows_DoesNotReachTheForm()
    {
        var form = Create([LoadedRoom], [], (_, token) =>
        {
            token.Register(() => throw new InvalidOperationException("插件的錯誤"));
            return new TaskCompletionSource<IReadOnlyList<FieldChoice>>().Task;
        });
        _ = Field<ChoiceFieldModel>(form, "room").LoadAsync();

        form.CancelLoading();
    }

    [Fact]
    public async Task ErrorsAfterCancelling_AreNotReportedAsUnobserved()
    {
        // 很多程式會訂閱這個事件寫 log。取消不是錯誤，不能出現在那裡
        var unobserved = new ConcurrentQueue<string>();
        void Remember(object? sender, UnobservedTaskExceptionEventArgs e) => unobserved.Enqueue(e.Exception.ToString());
        TaskScheduler.UnobservedTaskException += Remember;
        try
        {
            CancelAndFailLater();

            // 等對照組出現，才知道垃圾回收已經處理到這些工作
            for (var i = 0; i < 3000 && !unobserved.Any(e => e.Contains("對照組")); i++)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(10), TimeProvider.System, TestContext.Current.CancellationToken);
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= Remember;
        }

        Assert.Contains(unobserved, e => e.Contains("對照組"));
        Assert.DoesNotContain(unobserved, e => e.Contains("插件"));

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void CancelAndFailLater()
        {
            var late = new TaskCompletionSource<IReadOnlyList<FieldChoice>>();
            var cancelled = new ManualResetEventSlim();
            var form = Create([LoadedRoom], [], (_, token) =>
            {
                token.Register(() =>
                {
                    cancelled.Set();
                    throw new InvalidOperationException("插件取消時的錯誤");
                });
                return late.Task;
            });
            _ = Field<ChoiceFieldModel>(form, "room").LoadAsync();
            form.CancelLoading();
            Assert.True(cancelled.Wait(TimeSpan.FromSeconds(30)));
            late.SetException(new IOException("插件很久以後的錯誤"));
            _ = Task.FromException(new InvalidOperationException("對照組"));
        }
    }

    [Fact]
    public void ProblemOfAHiddenField_MovesToTheField_AndIsClearedOnEdit()
    {
        var form = Create(
            [new("on", "開", FieldKind.Toggle), new("hidden", "隱藏", FieldKind.Text) { VisibleWhen = new("on", "true") }, new("text", "文字", FieldKind.Text)]);
        var (on, hidden, text) = (Field<ToggleFieldModel>(form, "on"), Field<TextFieldModel>(form, "hidden"), Field<TextFieldModel>(form, "text"));
        form.ShowProblems([new("hidden", "一"), new("hidden", "二"), new("不認識的", "三")]);
        Assert.Equal("一\n二\n三", form.OtherProblems);

        text.Text = "改別的欄位";
        Assert.Equal("一\n二\n三", form.OtherProblems);

        on.IsOn = true;
        Assert.Equal("一\n二", hidden.Problem);
        Assert.Equal("三", form.OtherProblems);

        hidden.Text = "改好了";
        Assert.Null(hidden.Problem);

        // 再藏起來也不會回到上面
        on.IsOn = false;
        Assert.Equal("三", form.OtherProblems);
        on.IsOn = true;
        Assert.Null(hidden.Problem);
    }

    [Fact]
    public void Problems_ThatHaveNoVisibleField_AreShownSomewhere()
    {
        var form = Create([new("on", "開", FieldKind.Toggle), new("hidden", "隱藏", FieldKind.Text) { VisibleWhen = new("on", "true") }, new("text", "文字", FieldKind.Text)]);

        form.ShowProblems([new("text", "一"), new("text", "二"), new("hidden", "三"), new("", "四"), new("text", "")]);

        Assert.Equal("一\n二\n沒有說明原因。", Field<TextFieldModel>(form, "text").Problem);
        Assert.Equal("三\n四", form.OtherProblems);
        Assert.Null(Field<TextFieldModel>(form, "hidden").Problem);

        form.ShowProblems([]);
        Assert.Null(Field<TextFieldModel>(form, "text").Problem);
        Assert.Null(form.OtherProblems);
    }

    [Fact]
    public void Changes_AreAnnounced()
    {
        var form = Create([new("a", "A", FieldKind.Text), new("s", "S", FieldKind.Secret)], new() { ["a"] = "1" });
        var changed = new List<string?>();
        ((INotifyPropertyChanged)form).PropertyChanged += (_, e) => changed.Add($"{e.PropertyName} {form.HasChanges}");

        Field<TextFieldModel>(form, "a").Text = "2";
        Assert.Equal(["HasChanges True", "TypedSecrets True", "Values True"], changed.Order());

        // 儲存按鈕可以直接綁 HasChanges，沒變就不用再通知
        changed.Clear();
        Field<TextFieldModel>(form, "a").Text = "3";
        Assert.DoesNotContain(changed, c => c!.StartsWith("HasChanges"));

        changed.Clear();
        Field<TextFieldModel>(form, "a").Text = "1";
        Assert.Contains("HasChanges False", changed);

        changed.Clear();
        Field<SecretFieldModel>(form, "s").Typed = "x";
        form.ForgetTypedSecrets();
        Assert.Equal("HasChanges False", changed.Last(c => c!.StartsWith("HasChanges")));
    }

    [Fact]
    public void ToString_DoesNotContainTheSecret()
    {
        var form = Create([new("s", "S", FieldKind.Secret), new("a", "A", FieldKind.Text)]);
        Field<SecretFieldModel>(form, "s").Typed = "我的密碼";

        Assert.All(form.Fields.Cast<object>().Append(form), o => Assert.DoesNotContain("我的密碼", o.ToString()));
    }

    [Fact]
    public async Task NestedChoices_AreOrderedAsATree_WithDepth()
    {
        var (_, folders) = await LoadFolders();

        Assert.Equal(["p", "p/a", "p/a/x", "n", "n/b", "orphan"], folders.Options.Select(o => o.Value));
        Assert.Equal([0, 1, 2, 0, 1, 0], folders.Options.Select(o => o.Depth));
    }

    [Fact]
    public async Task CheckingAParent_CoversAllDescendants_AndStoresOnlyTheParent()
    {
        var (form, folders) = await LoadFolders();

        Option(folders, "p/a").IsChecked = true;
        Option(folders, "p").IsChecked = true;

        Assert.Equal("""["p"]""", form.Values["folders"]);
        Assert.All(["p/a", "p/a/x"], v => Assert.True(Option(folders, v) is { IsChecked: true, IsCoveredByParent: true }));
        Assert.Equal("專案", Option(folders, "p/a/x").CoveringParentLabel);
        Assert.True(Option(folders, "n/b") is { IsChecked: false, IsCoveredByParent: false });
        Assert.False(Option(folders, "p").IsCoveredByParent);
    }

    [Fact]
    public async Task UncheckingAParent_LeavesDescendantsUnchecked()
    {
        // 存的是 [] 不是空字串：選回和以前一樣時，值會用以前的文字
        var (form, folders) = await LoadFolders("[]");

        Option(folders, "p").IsChecked = true;
        Option(folders, "p").IsChecked = false;

        Assert.Equal("[]", form.Values["folders"]);
        Assert.All(["p/a", "p/a/x"], v => Assert.True(Option(folders, v) is { IsChecked: false, IsCoveredByParent: false, CoveringParentLabel: null }));
    }

    [Fact]
    public async Task SavedNestedValue_IsCoveredBeforeAndAfterLoading()
    {
        SettingField field = new("folders", "資料夾", FieldKind.MultiChoice)
        {
            Choices = [new("n", "電子報"), new("n/b", "廠商B") { Parent = "n" }],
        };
        var form = Create([field], new() { ["folders"] = """["n"]""" }, (_, _) => Task.FromResult<IReadOnlyList<FieldChoice>>([new("n", "電子報"), new("n/b", "廠商B") { Parent = "n" }]));
        var folders = Field<MultiChoiceFieldModel>(form, "folders");
        Assert.True(Option(folders, "n/b") is { IsChecked: true, IsCoveredByParent: true });

        await folders.LoadAsync();

        Assert.True(Option(folders, "n/b") is { IsChecked: true, IsCoveredByParent: true });
        Assert.False(form.HasChanges);
    }

    [Fact]
    public async Task SavedParentAndChild_UncheckingTheParent_LeavesTheChildUnchecked()
    {
        IReadOnlyList<FieldChoice> loaded = [new("n", "電子報"), new("n/b", "廠商B") { Parent = "n" }];
        var form = Create([LoadedFolders], new() { ["folders"] = """["n","n/b"]""" }, (_, _) => Task.FromResult(loaded));
        var folders = Field<MultiChoiceFieldModel>(form, "folders");

        await folders.LoadAsync();
        Assert.True(Option(folders, "n/b") is { IsChecked: true, IsCoveredByParent: true });
        Assert.False(form.HasChanges);

        Option(folders, "n").IsChecked = false;

        Assert.Equal("[]", form.Values["folders"]);
        Assert.True(Option(folders, "n/b") is { IsChecked: false, IsCoveredByParent: false });
    }

    [Fact]
    public void FlatChoices_KeepTheirCurrentOrder()
    {
        var form = Create([Rooms], new() { ["rooms"] = """["old"]""" });
        var rooms = Field<MultiChoiceFieldModel>(form, "rooms");

        Assert.Equal(["old", "a", "b"], rooms.Options.Select(o => o.Value));
        Assert.All(rooms.Options, o => Assert.True(o is { Depth: 0, IsCoveredByParent: false }));
    }

    [Fact]
    public async Task ParentCycle_IsTreatedAsTopLevel()
    {
        IReadOnlyList<FieldChoice> loaded = [new("a", "A") { Parent = "b" }, new("b", "B") { Parent = "a" }];
        var form = Create([LoadedFolders], [], (_, _) => Task.FromResult(loaded));
        var folders = Field<MultiChoiceFieldModel>(form, "folders");

        await folders.LoadAsync();

        Assert.Equal(["a", "b"], folders.Options.Select(o => o.Value));
        Assert.All(folders.Options, o => Assert.Equal(0, o.Depth));
    }

    private static SettingField LoadedFolders => new("folders", "資料夾", FieldKind.MultiChoice) { LoadsChoices = true };

    private static async Task<(FormModel Form, MultiChoiceFieldModel Folders)> LoadFolders(string saved = "")
    {
        IReadOnlyList<FieldChoice> loaded =
        [
            new("p", "專案"),
            new("p/a", "客戶A") { Parent = "p" },
            new("p/a/x", "X") { Parent = "p/a" },
            new("n", "電子報"),
            new("n/b", "廠商B") { Parent = "n" },
            new("orphan", "孤兒") { Parent = "不存在" },
        ];
        var form = Create([LoadedFolders], new() { ["folders"] = saved }, (_, _) => Task.FromResult(loaded));
        var folders = Field<MultiChoiceFieldModel>(form, "folders");
        await folders.LoadAsync();
        return (form, folders);
    }

    private static SettingField Rooms => new("rooms", "頻道", FieldKind.MultiChoice) { Choices = [new("a", "A"), new("b", "B")] };

    private static SettingField LoadedRoom => new("room", "頻道", FieldKind.Choice) { LoadsChoices = true };

    private static SettingField LoadedRooms => new("rooms", "頻道", FieldKind.MultiChoice) { LoadsChoices = true };

    private static FormModel Create(
        SettingField[] fields, Dictionary<string, string>? values = null,
        Func<string, CancellationToken, Task<IReadOnlyList<FieldChoice>>>? loadChoices = null) =>
        new(fields, values ?? [], (_, _) => false, loadChoices ?? NoChoices);

    private static Task<IReadOnlyList<FieldChoice>> NoChoices(string key, CancellationToken cancellation) => throw new NotSupportedException();

    private static T Field<T>(FormModel form, string key) where T : FieldModel => Assert.IsType<T>(form.Fields.Single(f => f.Key == key));

    private static OptionModel Option(ChoicesFieldModel field, string value) => field.Options.Single(o => o.Value == value);

    private static async Task<string?> ProblemAfter(Func<string, CancellationToken, Task<IReadOnlyList<FieldChoice>>> loadChoices)
    {
        var form = Create([LoadedRoom], [], loadChoices);
        var room = Field<ChoiceFieldModel>(form, "room");
        await room.LoadAsync();
        Assert.True(room.CanLoad);
        return room.Problem;
    }

    private sealed class ManyChoices(int count) : IReadOnlyList<FieldChoice>
    {
        public int Count => count;

        public FieldChoice this[int index] => throw new NotSupportedException("太多了，不能一個一個看。");

        public IEnumerator<FieldChoice> GetEnumerator() => throw new NotSupportedException("太多了，不能一個一個看。");

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class FaultyException(Func<string> message) : Exception
    {
        public override string Message => message();
    }
}
