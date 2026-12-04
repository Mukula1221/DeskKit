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

    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (SetProperty(ref _isChecked, value))
                Toggled?.Invoke(this);
        }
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
    private int? _loadedCount;

    public IReadOnlyList<OptionModel> Options
    {
        get => _options;
        protected set => SetProperty(ref _options, value);
    }

    public bool LoadsChoices => Definition.LoadsChoices;

    public bool CanLoad => _loading is null;

    public string LoadText => (_loading, _loadedCount) switch
    {
        (not null, _) => "載入中…",
        (_, { } count) => $"重新載入（共 {count} 個）",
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
                _loadedCount = choices.Count;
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
    protected List<OptionModel> CreateOptions(IReadOnlyList<FieldChoice> loaded, IEnumerable<string> keep)
    {
        if (loaded.Concat(Definition.Choices).Any(c => c.Value is null || c.Label is null))
            throw new InvalidDataException("清單裡有空的選項。");

        var loadedByValue = loaded.DistinctBy(c => c.Value).ToDictionary(c => c.Value);
        var listed = Definition.Choices.Concat(loaded).DistinctBy(c => c.Value).Select(c => loadedByValue.GetValueOrDefault(c.Value, c)).ToList();
        var known = listed.Select(c => c.Value).ToHashSet();
        return
        [
            .. keep.Where(v => !known.Contains(v)).Distinct().Select(v => new OptionModel(v, v)),
            .. listed.Select(c => new OptionModel(c.Value, c.Label)),
        ];
    }

    // 沒有人看的例外會觸發 TaskScheduler.UnobservedTaskException，很多程式會當成錯誤記下來。取消之後的錯誤不用管，讀過就不會觸發
    private static void IgnoreLateError(Task task) => task.ContinueWith(
        static t => t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);

    private static string ReasonOf(Exception error)
    {
        string? message;
        try
        {
            message = error.Message;
        }
        catch (Exception)
        {
            // 例外可能是插件自己寫的，連讀 Message 都可能丟例外
            message = null;
        }

        var reason = Readable(message, whenEmpty: "");
        return reason.Length == 0 ? "載入失敗，沒有說明原因。" : $"載入失敗：{reason}";
    }

    private void SetLoading(CancellationTokenSource? loading)
    {
        _loading = loading;
        OnPropertyChanged(nameof(CanLoad));
        OnPropertyChanged(nameof(LoadText));
        OnPropertyChanged(nameof(LoadName));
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
        _original = value;
        _saved = Parse(value);
        _selected = [.. _saved ?? []];
        ShowOptions([]);
    }

    public string? EmptyText => Options.Count > 0 ? null : LoadsChoices ? "還沒有選項，要先載入清單。" : "沒有選項。";

    protected override void ShowOptions(IReadOnlyList<FieldChoice> loaded)
    {
        var options = CreateOptions(loaded, [.. _saved ?? [], .. _selected]);
        var selected = _selected.ToHashSet();
        foreach (var option in options)
        {
            option.IsChecked = selected.Contains(option.Value);
            option.Toggled += OnToggled;
        }

        foreach (var old in Options)
            old.Toggled -= OnToggled;
        Options = options;
        OnPropertyChanged(nameof(EmptyText));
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
        if (option.IsChecked)
            _selected.Add(option.Value);
        else
            _selected.Remove(option.Value);

        // 選回和以前一樣，就用以前的文字，不然順序或空白不同也會被當成有改。以前的文字讀不懂的話就不能用了
        Edit(_saved is not null && _selected.ToHashSet().SetEquals(_saved) ? _original : JsonSerializer.Serialize(_selected));
    }
}
