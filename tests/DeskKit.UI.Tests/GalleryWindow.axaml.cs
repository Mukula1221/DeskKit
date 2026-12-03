using Avalonia.Controls;
using DeskKit.UI.Look;

namespace DeskKit.UI.Tests;

/// <summary>把 DeskKit.UI 的所有樣式，和會跟著配色的 Fluent 控制項，放在同一個視窗。</summary>
internal sealed partial class GalleryWindow : Window, IDisposable
{
    public GalleryWindow()
    {
        InitializeComponent();
        Look = new LookManager(this);
    }

    public LookManager Look { get; }

    public void Dispose() => Close();
}
