using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using DeskKit.Core.Storage;
using DeskKit.Core.Work;
using DeskKit.Forms;
using DeskKit.UI;
using DeskKit.UI.Forms;
using DeskKit.UI.Look;

namespace DeskKitSample;

internal sealed partial class MainWindow : Window
{
    private readonly JsonStore<SampleSettings> _settings;
    private readonly Supervisor _supervisor;
    private readonly LookManager _look;

    public MainWindow(JsonStore<SampleSettings> settings, ToastService toasts, DiskCheck check, Supervisor supervisor)
    {
        InitializeComponent();
        _settings = settings;
        _supervisor = supervisor;

        // 一定要在 InitializeComponent 之後。載入 XAML 可能會換掉視窗的資源，先建立的話顏色會跟著不見
        _look = new LookManager(this);
        ShowSettings();

        // 這兩個都在背景執行緒觸發。用 Post，不要用會等的 Invoke，不然關閉程式時會和畫面執行緒互等
        check.Checked += result => Dispatcher.UIThread.Post(() => Status.Text = result);
        supervisor.StateChanged += state => Dispatcher.UIThread.Post(() => ShowProblem(state));

        // 通知跳不出來的時候，使用者要在別的地方看得到
        toasts.Failed += error => ShowNotice($"系統通知跳不出來：{error.Message}");
        toasts.Clicked += _ => BringToFront();

        if (!toasts.IsAvailable)
            ShowNotice("這台電腦不能跳系統通知，請看這個視窗。");
        if (settings.WasBroken)
            ShowNotice("設定檔壞了，先改用預設值。舊的檔案改名成 settings.broken.json。");
    }

    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
    }

    private void ShowSettings()
    {
        _look.Apply(_settings.Current.Look);
        DataContext = new FormModel(SampleSettings.Fields, _settings.Current.ToForm(), hasSavedSecret: _ => false, LoadDisksAsync);
    }

    // 查網路磁碟可能要等很久，不能在畫面執行緒上做
    private static Task<IReadOnlyList<FieldChoice>> LoadDisksAsync(string field, CancellationToken cancelled) =>
        Task.Run<IReadOnlyList<FieldChoice>>(
            () => [.. DriveInfo.GetDrives().Where(d => d.IsReady).Select(d => new FieldChoice(d.Name, $"{d.Name} {d.VolumeLabel}"))], cancelled);

    private void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        var form = (FormModel)DataContext!;
        var problems = SampleSettings.Check(form.Values);
        form.ShowProblems(problems);
        if (problems.Count > 0)
            return;

        try
        {
            _settings.Update(_ => SampleSettings.FromForm(form.Values));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            form.ShowProblems([new FieldProblem("", $"設定沒有存起來：{error.Message}")]);
            return;
        }

        // 用存好的值建立新的表單，儲存按鈕才會變回不能按
        ShowSettings();

        // 正在等重試就馬上試，已經放棄的話重新開始，正常執行中的話兩個都沒有作用
        _supervisor.RetryNow();
        _supervisor.Start();
    }

    private void ShowProblem(WorkState state)
    {
        if (state.Condition == WorkCondition.Waiting)
            Status.Text = $"檢查失敗，等一下會再試：{state.Error!.Message}";
        else if (state.Condition is WorkCondition.GaveUp or WorkCondition.Crashed)
            Status.Text = $"不再檢查了，改好設定再按儲存：{state.Error!.Message}";
    }

    private void ShowNotice(string text)
    {
        Notice.Text = text;
        Notice.IsVisible = true;
    }
}
