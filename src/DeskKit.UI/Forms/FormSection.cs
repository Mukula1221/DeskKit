using CommunityToolkit.Mvvm.ComponentModel;

namespace DeskKit.UI.Forms;

/// <summary>表單的一張卡片：標題和裡面的欄位。</summary>
internal sealed class FormSection(string? title, IReadOnlyList<FieldModel> fields) : ObservableObject
{
    private bool _hasFooter;
    private bool _isVisible;

    /// <summary>卡片上面的標題，沒有分組的表單是 null。</summary>
    public string? Title => title;

    public IReadOnlyList<FieldModel> Fields => fields;

    /// <summary>卡片最下面有 <see cref="FormView.Footer"/>。</summary>
    public bool HasFooter
    {
        get => _hasFooter;
        set
        {
            if (SetProperty(ref _hasFooter, value))
                Refresh();
        }
    }

    /// <summary>有看得到的欄位，或有 <see cref="HasFooter"/>。不然會畫出空的卡片。</summary>
    public bool IsVisible
    {
        get => _isVisible;
        private set => SetProperty(ref _isVisible, value);
    }

    /// <summary>欄位出現或消失之後，重新決定哪一列上面沒有線。</summary>
    public void Refresh()
    {
        var first = fields.FirstOrDefault(f => f.IsVisible);
        foreach (var field in fields)
            field.IsFirst = field == first;
        IsVisible = HasFooter || first is not null;
        OnPropertyChanged(nameof(HasLineAboveFooter));
    }

    public bool HasLineAboveFooter => fields.Any(f => f.IsVisible);
}
