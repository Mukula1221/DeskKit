using CommunityToolkit.Mvvm.ComponentModel;
using DeskKit.Core.Text;
using DeskKit.Forms;

namespace DeskKit.UI.Forms;

/// <summary>填欄位之前要做的一步。</summary>
internal sealed record StepModel(string Number, string Text);

/// <summary>表單的一個欄位：使用者現在填了什麼、看不看得到、有沒有問題。</summary>
internal abstract class FieldModel(SettingField definition) : ObservableObject
{
    private const int MaxProblem = 500;

    private bool _isVisible;
    private bool _isFirst;
    private string? _problem;

    /// <summary>使用者改了這個欄位。載入清單和清掉密碼不算。</summary>
    public event Action? Edited;

    public SettingField Definition => definition;

    public string Key => definition.Key;

    /// <summary>畫面上的名稱。大部分的欄位都必填，所以只標選填的。</summary>
    public virtual string Title => definition.Label;

    /// <summary>螢幕報讀程式念的名稱，必填的會說。</summary>
    public string Label => definition.IsRequired ? $"{definition.Label}（必填）" : definition.Label;

    public string? Help => definition.Help;

    /// <summary>填之前要先做的事，前面有 1.、2.。</summary>
    public IReadOnlyList<StepModel> Steps { get; } = [.. definition.Steps.Select((text, i) => new StepModel($"{i + 1}.", text))];

    /// <summary>控制項固定寬，例如輸入框。看 <see cref="FieldRow.FillsWidth"/>。</summary>
    public virtual bool FillsWidth => false;

    /// <summary>不管多窄，控制項都在名稱右邊，例如開關。看 <see cref="FieldRow.StaysOnTheRight"/>。</summary>
    public virtual bool StaysOnTheRight => false;

    /// <summary>有清單要放在這一列下面的是自己，其他是 null。</summary>
    public virtual MultiChoiceFieldModel? List => null;

    public abstract bool HasChanges { get; }

    /// <summary>還沒填的時候，輸入框裡的提示文字。</summary>
    public virtual string? Placeholder => null;

    /// <summary>不管有沒有填都要讓使用者知道的事。</summary>
    protected virtual string? Note => null;

    public bool IsVisible
    {
        get => _isVisible;
        set => SetProperty(ref _isVisible, value);
    }

    /// <summary>卡片裡看得到的第一列，上面沒有線。</summary>
    public bool IsFirst
    {
        get => _isFirst;
        set => SetProperty(ref _isFirst, value);
    }

    public string? Problem
    {
        get => _problem;
        set
        {
            if (SetProperty(ref _problem, value))
                OnPropertyChanged(nameof(Description));
        }
    }

    /// <summary>螢幕報讀程式讀完名稱之後讀的說明。先讀問題，使用者才不用聽完說明。</summary>
    public string Description => string.Join("\n", new[] { Problem, Note, Help }.Concat(Steps.Select(s => $"{s.Number} {s.Text}")).Where(t => !string.IsNullOrEmpty(t)));

    /// <summary>把外面來的說明整理成可以顯示的文字，沒有內容時換成 <paramref name="whenEmpty"/>。</summary>
    public static string Readable(string? text, string whenEmpty)
    {
        var clean = DisplayText.Clean(text ?? "", MaxProblem);
        return string.IsNullOrWhiteSpace(clean) ? whenEmpty : clean;
    }

    /// <summary>讀例外的說明。例外可能是插件自己寫的，連讀 Message 都可能丟例外，讀不到就是 null。</summary>
    protected static string? MessageOf(Exception error)
    {
        try
        {
            return error.Message;
        }
        catch (Exception)
        {
            return null;
        }
    }

    // 沒有人看的例外會觸發 TaskScheduler.UnobservedTaskException，很多程式會當成錯誤記下來。取消之後的錯誤不用管，讀過就不會觸發
    protected static void IgnoreLateError(Task task) => task.ContinueWith(
        static t => t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);

    /// <summary>要自己打字的欄位：不是必填的標出來。</summary>
    protected string TypedTitle => definition.IsRequired ? definition.Label : $"{definition.Label}（選填）";

    protected void OnEdited()
    {
        Problem = null;
        Edited?.Invoke();
    }
}

/// <summary>密碼以外的欄位，值會放進 <see cref="FormModel.Values"/>。</summary>
internal abstract class ValueFieldModel(SettingField field, string value) : FieldModel(field)
{
    private readonly string _original = value;

    public string Value { get; private set; } = value;

    public sealed override bool HasChanges => Value != _original;

    /// <summary>使用者改成新的值。</summary>
    protected void Edit(string value)
    {
        if (value == Value)
            return;
        Value = value;
        OnEdited();
    }
}

/// <summary>文字和網址。</summary>
internal sealed class TextFieldModel(SettingField field, string value) : ValueFieldModel(field, value)
{
    public override string Title => TypedTitle;

    public override bool FillsWidth => true;

    public override string? Placeholder => Definition.Kind == FieldKind.Url ? "https://" : null;

    public string? Text
    {
        get => Value;
        set
        {
            Edit(value ?? "");
            OnPropertyChanged();
        }
    }
}

/// <summary>
/// 勾選。沒有存過的也當成 "false"，不然勾起來再取消，值會從空的變成 "false"，看起來像有改。
/// </summary>
internal sealed class ToggleFieldModel(SettingField field, string value) : ValueFieldModel(field, value == On ? On : Off)
{
    private const string On = "true";
    private const string Off = "false";

    public override bool StaysOnTheRight => true;

    public bool IsOn
    {
        get => Value == On;
        set
        {
            Edit(value ? On : Off);
            OnPropertyChanged();
        }
    }
}

/// <summary>密碼。只知道有沒有存過，不會拿到存過的密碼。</summary>
internal class SecretFieldModel(SettingField field) : FieldModel(field)
{
    private string _typed = "";
    private bool _isSaved;

    public override string Title => TypedTitle;

    public override bool FillsWidth => true;

    public string? Typed
    {
        get => _typed;
        set
        {
            if (!SetProperty(ref _typed, value ?? ""))
                return;
            OnStateChanged();
            OnEdited();
        }
    }

    public bool IsSaved
    {
        get => _isSaved;
        set
        {
            if (SetProperty(ref _isSaved, value))
            {
                // 找到存過的密碼了，上次按儲存時說的「還沒填」就不對了
                if (value)
                    Problem = null;

                OnStateChanged();
            }
        }
    }

    public override string? Placeholder => IsSaved ? "已儲存，要換才需要輸入" : null;

    protected override string? Note => Placeholder;

    /// <summary>看不到的密碼不會被存起來，所以不算有改。</summary>
    public override bool HasChanges => IsVisible && _typed.Length > 0;

    public void Forget()
    {
        if (SetProperty(ref _typed, "", nameof(Typed)))
            OnStateChanged();
    }

    /// <summary>有沒有打過、有沒有存過變了。</summary>
    protected virtual void OnStateChanged()
    {
        OnPropertyChanged(nameof(Placeholder));
        OnPropertyChanged(nameof(Description));
    }
}
