using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace DeskKit.Platform.Sandbox;

/// <summary>用 <see cref="AppContainerSandbox.Start"/> 開在沙箱和 job 裡的程式。</summary>
[SupportedOSPlatform("windows")]
public sealed class SandboxedProcess : IDisposable
{
    private readonly SafeProcessHandle _process;
    private readonly SandboxNative.SafeJobHandle _job;
    private readonly TaskCompletionSource<int> _exited = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly object _gate = new();

    internal SandboxedProcess(SafeProcessHandle process, SandboxNative.SafeJobHandle job, int id)
    {
        _process = process;
        _job = job;
        Id = id;

        // 等待的執行緒還在用 handle 時，Dispose 不能真的關掉它，所以先加一次參考，等完才放開
        var added = false;
        _process.DangerousAddRef(ref added);
        new Thread(WaitForExit) { IsBackground = true, Name = $"SandboxedProcess {id}" }.Start();
    }

    /// <summary>程式的 process id。</summary>
    public int Id { get; }

    /// <summary>程式結束時完成，結果是結束代碼。</summary>
    public Task<int> Exited => _exited.Task;

    /// <summary>關掉 job，job 裡的程式全部結束。可以呼叫很多次。</summary>
    /// <remarks>不等程式真的結束就回傳。要等的話用 <see cref="Exited"/>。</remarks>
    public void Kill()
    {
        lock (_gate)
        {
            // job 設了 KILL_ON_JOB_CLOSE，最後一個 handle 關掉時，Windows 結束 job 裡所有的程式
            _job.Dispose();
        }
    }

    /// <summary><see cref="Kill"/>，再放開程式的 handle。</summary>
    public void Dispose()
    {
        Kill();
        _process.Dispose();
    }

    private void WaitForExit()
    {
        try
        {
            var handle = _process.DangerousGetHandle();
            if (SandboxNative.WaitForSingleObject(handle, SandboxNative.Infinite) == SandboxNative.WaitFailed)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "等不到沙箱裡的程式結束。");
            if (!SandboxNative.GetExitCodeProcess(handle, out var code))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "讀不到沙箱裡的程式的結束代碼。");
            _exited.TrySetResult(unchecked((int)code));
        }
        catch (Exception e)
        {
            _exited.TrySetException(e);
        }
        finally
        {
            _process.DangerousRelease();
        }
    }
}
