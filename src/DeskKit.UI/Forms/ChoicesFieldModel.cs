using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using DeskKit.Core.Text;
using DeskKit.Forms;

namespace DeskKit.UI.Forms;

/// <summary>單選或多選的一個選項。</summary>
internal sealed class OptionModel(string value, string label) : ObservableObject
{
    private const int MaxLabel = 200;

    private bool _isChecked;

    /// <summary>勾選狀態變了。只有多選會用到。</summary>
    public event Action<OptionModel>? Toggled;

    public string Value => value;

    /// <summary>名稱通常是伺服器給的，所以要整理過。沒有名稱就顯示值，不然使用者看不到有這一項。<see cref="Value"/> 維持原樣。</summary>
    public string Label { get; } =
        new[] { label, value }.Select(t => DisplayText.Clean(t, MaxLabel)).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t)) ?? "（沒有名稱）";

    /// <summary>上層選項。最上層是 null。只有多選欄位會設。</summary>
    public OptionModel? Parent { get; set; }

    /// <summary>第幾層，最上層是 0。</summary>
    public int Depth { get; set; }

    /// <summary>上層勾了，所以這一項跟著勾、不能單獨改。</summary>
    public bool IsCoveredByParent => CoveringParent is not null;

    public string? CoveringParentLabel => CoveringParent?.Label;

    /// <summary>螢幕報讀程式讀的補充說明。最上層而且沒被蓋住時沒有。被蓋住的一定不是最上層。</summary>
    public string? HelpText => (Depth, CoveringParent) switch
    {
        (0, null) => null,
        (_, null) => $"第 {Depth + 1} 層",
        _ => $"第 {Depth + 1} 層，上層「{CoveringParentLabel}」打開了，不能單獨關掉",
    };

    /// <summary>勾了的上層。有好幾層都勾的時候是最上面那一個。</summary>
    public OptionModel? CoveringParent { get; private set; }

    /// <summary>使用者自己勾的。被蓋住的不算，所以值裡只會有這些。</summary>
    public bool IsOwnChecked => _isChecked;

    // 被蓋住時顯示打勾，但勾選框是 disabled，使用者改不到。Toggled 只在自己的勾變了才觸發
    public bool IsChecked
    {
        get => _isChecked || IsCoveredByParent;
        set
        {
            if (IsCoveredByParent)
                return;
            if (SetProperty(ref _isChecked, value))
                Toggled?.Invoke(this);
        }
    }

    /// <summary>拿掉自己的勾，不觸發 <see cref="Toggled"/>。上層勾起來時，用來拿掉子項目自己的勾。</summary>
    public void ClearOwnCheck()
    {
        if (_isChecked)
        {
            _isChecked = false;
            OnPropertyChanged(nameof(IsChecked));
        }
    }

    public void SetCoveringParent(OptionModel? parent)
    {
        if (CoveringParent == parent)
            return;
        CoveringParent = parent;
        OnPropertyChanged(nameof(IsChecked));
        OnPropertyChanged(nameof(IsCoveredByParent));
        OnPropertyChanged(nameof(CoveringParentLabel));
        OnPropertyChanged(nameof(HelpText));
    }

    // 在選單裡打字跳到某一項，以及螢幕報讀程式讀出選了什麼，用的都是 ToString
    public override string ToString() => Label;
}

/// <summary>單選和多選共用的部分：選項，以及「載入清單」。</summary>
internal abstract class ChoicesFieldModel(
    SettingField field, string value, Func<string, CancellationToken, Task<IReadOnlyList<FieldChoice>>> loadChoices)
    : ValueFieldModel(field, value)
{
    private const int MaxChoices = 10_000;

    private IReadOnlyList<OptionModel> _options = [];
    private CancellationTokenSource? _loading;
    private IReadOnlyList<FieldChoice>? _loaded;

    public IReadOnlyList<OptionModel> Options
    {
        get => _options;
        protected set => SetProperty(ref _options, value);
    }

    public bool LoadsChoices => Definition.LoadsChoices;

    public bool CanLoad => _loading is null;

    protected bool IsLoaded => _loaded is not null;

    public string LoadText => (_loading, _loaded) switch
    {
        (not null, _) => "載入中…",
        (_, { Count: var count }) => $"重新載入（共 {count} 個）",
        _ => "載入清單",
    };

    /// <summary>畫面上可能有好幾個「載入清單」，螢幕報讀程式要聽得出是哪一個。</summary>
    public string LoadName => $"{Definition.Label}：{LoadText}";

    /// <summary>載入選項。失敗時寫在 <see cref="FieldModel.Problem"/>，不會丟例外。已經在載入的話不做任何事。</summary>
    public async Task LoadAsync()
    {
        if (_loading is not null)
            return;

        var loading = new CancellationTokenSource();
        SetLoading(loading);
        Problem = null;
        try
        {
            var load = loadChoices(Key, loading.Token);
            IgnoreLateError(load);

            // 取消就不等了。一直等不管取消的插件，關掉的視窗和打過的密碼會跟著留在記憶體裡
            var choices = await load.WaitAsync(loading.Token);
            if (_loading == loading)
            {
                // 伺服器壞掉或有惡意時，清單可能大到畫面停住，所以先看有幾個
                if (choices.Count > MaxChoices)
                    throw new InvalidDataException(string.Create(CultureInfo.InvariantCulture, $"清單有 {choices.Count:N0} 個，最多只能有 {MaxChoices:N0} 個。"));

                ShowOptions(choices);
                _loaded = choices;
            }
        }
        catch (Exception e) when (_loading == loading)
        {
            Problem = ReasonOf(e);
        }
        catch (Exception)
        {
            // 表單已經不在畫面上，是我們取消的，不算錯誤
        }
        finally
        {
            if (_loading == loading)
                SetLoading(null);
        }
    }

    /// <summary>用另一份表單同一個欄位載入過的選項，不用再載入一次。那一份還沒載入過的話不做任何事。</summary>
    public void TakeLoaded(ChoicesFieldModel other)
    {
        if (other._loaded is not { } choices)
            return;
        ShowOptions(choices);
        _loaded = choices;
        OnLoadStateChanged();
    }

    /// <summary>取消載入。之後才回來的結果和錯誤都不理會，所以就算插件不管取消也沒關係。</summary>
    public void CancelLoading()
    {
        if (_loading is { } loading)
        {
            SetLoading(null);

            // 不用 Cancel：插件可以登記取消時要做的事，那些動作丟的例外會跑進畫面
            IgnoreLateError(loading.CancelAsync());
        }
    }

    /// <summary>換成固定的選項加上 <paramref name="loaded"/>，現在選的值不能變。內容有問題時要丟例外，而且維持原樣。</summary>
    protected abstract void ShowOptions(IReadOnlyList<FieldChoice> loaded);

    /// <summary>
    /// 做出選項。<paramref name="keep"/> 是不能不見的值，不在清單裡的放最上面，清單很長時使用者才看得到。
    /// 欄位給的選項和載入的一樣時，位置照欄位的，名稱用載入的，因為欄位給的可能是程式以前存的舊名稱。
    /// </summary>
    protected List<OptionModel> CreateOptions(IReadOnlyList<FieldChoice> loaded, IEnumerable<string> keep, bool nested = false)
    {
        if (loaded.Concat(Definition.Choices).Any(c => c.Value is null || c.Label is null))
            throw new InvalidDataException("清單裡有空的選項。");

        var loadedByValue = loaded.DistinctBy(c => c.Value).ToDictionary(c => c.Value);
        var listed = Definition.Choices.Concat(loaded).DistinctBy(c => c.Value).Select(c => loadedByValue.GetValueOrDefault(c.Value, c)).ToList();
        var known = listed.Select(c => c.Value).ToHashSet();
        var kept = keep.Where(v => !known.Contains(v)).Distinct().Select(v => new OptionModel(v, v));
        var options = listed.Select(c => new OptionModel(c.Value, c.Label)).ToList();
        return [.. kept, .. nested ? ArrangeAsTree(listed, options) : options];
    }

    /// <summary>
    /// 照樹狀排：上層在子項目前面，同一層照清單給的順序。找不到上層，或上層繞成一圈的，當成最上層。
    /// 一個選項底下的所有子孫會接在它後面，所以子孫就是後面 <see cref="OptionModel.Depth"/> 比它大的那一段。
    /// </summary>
    private static List<OptionModel> ArrangeAsTree(List<FieldChoice> listed, List<OptionModel> options)
    {
        var indexOf = new Dictionary<string, int>(listed.Count);
        for (var i = 0; i < listed.Count; i++)
            indexOf[listed[i].Value] = i;

        var parent = new int[listed.Count];
        for (var i = 0; i < parent.Length; i++)
            parent[i] = listed[i].Parent is { } p && p != listed[i].Value && indexOf.TryGetValue(p, out var at) ? at : -1;

        // 沿著上層一路往上走回到自己，就是繞成一圈。清單最多一萬個，走到一萬步還沒回來表示走進別人的圈了
        // 圈裡的每一個都要找出來才能一起拿掉，所以先找完再改
        var inCycle = new bool[parent.Length];
        for (var i = 0; i < parent.Length; i++)
        {
            var at = parent[i];
            for (var steps = 0; at >= 0 && at != i && steps < parent.Length; steps++)
                at = parent[at];
            inCycle[i] = at == i;
        }

        for (var i = 0; i < parent.Length; i++)
        {
            if (inCycle[i])
                parent[i] = -1;
        }

        if (parent.All(p => p < 0))
            return options;

        var children = new List<int>[listed.Count];
        var roots = new List<int>();
        for (var i = 0; i < parent.Length; i++)
        {
            if (parent[i] < 0)
                roots.Add(i);
            else
                (children[parent[i]] ??= []).Add(i);
        }

        var arranged = new List<OptionModel>(options.Count);
        var pending = new Stack<int>(Enumerable.Reverse(roots));
        while (pending.Count > 0)
        {
            var at = pending.Pop();
            var option = options[at];
            option.Parent = parent[at] < 0 ? null : options[parent[at]];
            option.Depth = option.Parent is null ? 0 : option.Parent.Depth + 1;
            arranged.Add(option);
            foreach (var child in Enumerable.Reverse(children[at] ?? []))
                pending.Push(child);
        }

        return arranged;
    }

    private static string ReasonOf(Exception error)
    {
        var reason = Readable(MessageOf(error), whenEmpty: "");
        return reason.Length == 0 ? "載入失敗，沒有說明原因。" : $"載入失敗：{reason}";
    }

    private void SetLoading(CancellationTokenSource? loading)
    {
        _loading = loading;
        OnLoadStateChanged();
    }

    private void OnLoadStateChanged()
    {
        OnPropertyChanged(nameof(CanLoad));
        OnPropertyChanged(nameof(LoadText));
        OnPropertyChanged(nameof(LoadName));
        OnPropertyChanged(nameof(MultiChoiceFieldModel.EmptyText));
    }
}

/// <summary>單選。</summary>
internal sealed class ChoiceFieldModel : ChoicesFieldModel
{
    private readonly string _saved;
    private readonly bool _canBeEmpty;
    private bool _isReplacingOptions;

    public ChoiceFieldModel(
        SettingField field, string value, Func<string, CancellationToken, Task<IReadOnlyList<FieldChoice>>> loadChoices)
        : base(field, value, loadChoices)
    {
        _saved = value;

        // 必填的欄位通常沒有「不選」。以前選的已經不在清單裡的話，使用者要有辦法拿掉
        _canBeEmpty = !field.IsRequired || (value.Length > 0 && field.Choices.All(c => c.Value != value));
        ShowOptions([]);
    }

    public override string Placeholder => "請選擇";

    /// <summary>現在選的選項，還沒選的時候是 null。</summary>
    public OptionModel? Selected
    {
        get => _isReplacingOptions ? null : Options.FirstOrDefault(o => o.Value == Value);
        set
        {
            // 換選項的時候，選單會先清掉選取，送一個 null 回來。使用者沒辦法選 null，所以不理會，以前選的才不會不見
            if (value is null)
                return;
            Edit(value.Value);
            OnPropertyChanged();
        }
    }

    protected override void ShowOptions(IReadOnlyList<FieldChoice> loaded)
    {
        var options = CreateOptions(loaded, new[] { _saved, Value }.Where(v => v.Length > 0));
        if (_canBeEmpty && options.All(o => o.Value.Length > 0))
            options.Insert(0, new OptionModel("", "（不選）"));
        // 選單會先清掉選取。Selected 在這段時間也要是 null，之後才看得出變了，選單才會重新選起來
        _isReplacingOptions = true;
        Options = options;
        _isReplacingOptions = false;
        OnPropertyChanged(nameof(Selected));
    }
}

/// <summary>多選，值是 JSON 字串陣列。</summary>
internal sealed class MultiChoiceFieldModel : ChoicesFieldModel
{
    private readonly string _original;
    private readonly IReadOnlyList<string>? _saved;
    private readonly List<string> _selected;

    public MultiChoiceFieldModel(
        SettingField field, string value, Func<string, CancellationToken, Task<IReadOnlyList<FieldChoice>>> loadChoices)
        : base(field, value, loadChoices)
    {
        ShowsGrid = !field.LoadsChoices && field.Choices.Count > 0 && field.Choices.All(c => c.Parent is null);
        _original = value;
        _saved = Parse(value);
        _selected = [.. _saved ?? []];
        ShowOptions([]);
    }

    /// <summary>欄位自己給的選項都不多，排成兩欄開關，全部列出來。要載入的可能有幾千個，有上下層的要縮排，用 <see cref="ShowsList"/>。</summary>
    public bool ShowsGrid { get; }

    /// <summary>一列一個開關的清單。還沒載入、也沒有選過的時候沒有東西可以列。</summary>
    public bool ShowsList => !ShowsGrid && Options.Count > 0;

    public override bool StaysOnTheRight => true;

    public override MultiChoiceFieldModel List => this;

    /// <summary>還沒載入的不用說，名稱旁邊就是「載入清單」。</summary>
    public string? EmptyText => Options.Count > 0 || !CanLoad || (LoadsChoices && !IsLoaded) ? null : "沒有選項。";

    protected override void ShowOptions(IReadOnlyList<FieldChoice> loaded)
    {
        var options = CreateOptions(loaded, [.. _saved ?? [], .. _selected], nested: true);
        var selected = _selected.ToHashSet();
        foreach (var option in options)
        {
            option.IsChecked = selected.Contains(option.Value);
            option.Toggled += OnToggled;
        }

        UpdateCovered(options);

        // 存的值同時有上層和子項目時，子項目自己的勾也要拿掉，上層取消後它才會是沒勾。值的文字不動，所以不算有改
        foreach (var covered in options.Where(o => o.IsCoveredByParent))
        {
            _selected.Remove(covered.Value);
            covered.ClearOwnCheck();
        }

        foreach (var old in Options)
            old.Toggled -= OnToggled;
        Options = options;
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(ShowsList));
    }

    // 上層一定排在子項目前面，所以由上往下算一遍就夠了
    private static void UpdateCovered(IReadOnlyList<OptionModel> options)
    {
        foreach (var option in options)
        {
            var parent = option.Parent;
            option.SetCoveringParent(parent is null ? null : parent.CoveringParent ?? (parent.IsOwnChecked ? parent : null));
        }
    }

    // 讀不出來時回傳 null。和 FormRules、使用的程式用同一個方法讀，三邊才會一致
    private static List<string>? Parse(string value)
    {
        try
        {
            return [.. new FieldValues(new Dictionary<string, string> { [""] = value }, _ => null).List("").Distinct()];
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private void OnToggled(OptionModel option)
    {
        if (option.IsOwnChecked)
            _selected.Add(option.Value);
        else
            _selected.Remove(option.Value);

        // 值裡只留最上面勾的那一個，被蓋住的子孫自己的勾要拿掉，上層取消時它們才會是沒勾
        UpdateCovered(Options);
        foreach (var covered in Options.Where(o => o.IsCoveredByParent))
        {
            _selected.Remove(covered.Value);
            covered.ClearOwnCheck();
        }

        // 選回和以前一樣，就用以前的文字，不然順序或空白不同也會被當成有改。以前的文字讀不懂的話就不能用了
        Edit(_saved is not null && _selected.ToHashSet().SetEquals(_saved) ? _original : JsonSerializer.Serialize(_selected));
    }
}
