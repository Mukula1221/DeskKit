using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace DeskKit.Platform;

/// <summary>
/// Windows「設定 &gt; 協助工具 &gt; 視覺效果 &gt; 動畫效果」的開關。關掉時程式裡的轉場動畫都要停。
/// 建立之後就開始聽設定改變，用完一定要 <see cref="Dispose"/>。可以從任何執行緒呼叫。
/// </summary>
/// <remarks>
/// 改變的通知來自 <see cref="SystemEvents.UserPreferenceChanged"/>。Windows 改任何使用者偏好都會通知，
/// 這裡只在開關真的變了才觸發 <see cref="Changed"/>。
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class ClientAreaAnimation : IDisposable
{
    private const uint SpiGetClientAreaAnimation = 0x1042;

    private readonly Lock _gate = new();
    private bool _isOn;
    private bool _disposed;

    /// <summary>讀一次現在的設定，開始聽改變。</summary>
    /// <exception cref="PlatformNotSupportedException">作業系統不是 Windows。</exception>
    public ClientAreaAnimation()
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("ClientAreaAnimation 目前只支援 Windows。");

        _isOn = Read();
        // 理由同 WakeMonitor：不要讓 UI 執行緒的 context 卡住整個程式的系統事件
        WakeMonitor.WithoutCallersContext(() => SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged);
    }

    /// <summary>動畫效果開著是 true。讀不到設定時當成開著，跟 Windows 的預設一樣。</summary>
    public bool IsOn
    {
        get
        {
            lock (_gate)
                return _isOn;
        }
    }

    /// <summary>
    /// 開關改變時觸發，參數是新的值。在系統事件的背景執行緒呼叫，要動畫面的話自己切換到 UI 執行緒。
    /// </summary>
    public event Action<bool>? Changed;

    /// <summary>停止聽。系統事件是 static 的，沒有呼叫的話，這個物件到程式結束前都不會被回收。可以重複呼叫。</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
        }

        WakeMonitor.WithoutCallersContext(() => SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged);
    }

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        var now = Read();
        lock (_gate)
        {
            if (_disposed || now == _isOn)
                return;
            _isOn = now;
        }

        Changed?.Invoke(now);
    }

    private static bool Read()
    {
        if (SystemParametersInfo(SpiGetClientAreaAnimation, 0, out var on, 0))
            return on;

        // 讀不到不影響使用，照 Windows 的預設當成開著
        System.Diagnostics.Trace.WriteLine($"DeskKit 讀不到動畫效果的設定，當成開著：{new Win32Exception(Marshal.GetLastWin32Error()).Message}");
        return true;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint param, [MarshalAs(UnmanagedType.Bool)] out bool value, uint winIni);
}
