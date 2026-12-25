using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace DeskKit.Platform.Sandbox;

/// <summary>沙箱裡的程式額外可以做的事。沒給的話連不了網路。</summary>
public enum SandboxCapability
{
    /// <summary>連外面的網路（internetClient）。</summary>
    InternetClient,

    /// <summary>連公司或家裡的內部網路（privateNetworkClientServer）。</summary>
    PrivateNetwork,
}

/// <summary>沙箱裡的程式能用的資源上限。</summary>
/// <param name="MemoryBytes">一支程式最多用多少記憶體。超過時配置記憶體會失敗。</param>
[SupportedOSPlatform("windows")]
public sealed record SandboxLimits(ulong MemoryBytes);

/// <summary>
/// Windows 的 AppContainer：關在裡面的程式讀不到使用者的檔案、認證管理員和登錄，也打不開別的程式的記憶體。
/// 程式另外放在自己的桌面，看不到使用者的畫面、視窗、剪貼簿和按鍵。一般使用者就能建立，不用系統管理員權限。
/// </summary>
/// <remarks>
/// <para>AppContainer 建立之後會一直留在這個使用者底下，不用了要呼叫 <see cref="Delete"/>。</para>
/// <para>程式本身所在的資料夾要先用 <see cref="AllowRead"/> 開放，不然程式跑不起來。</para>
/// <para>只適合沒有畫面的程式。裡面的程式可以開視窗，但是開在自己的桌面，使用者看不到。</para>
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class AppContainerSandbox
{
    private const int ErrorFileNotFound = 2;
    private const int ErrorPathNotFound = 3;
    private const int ErrorNotFound = 1168;
    private const int PipeBufferBytes = 64 * 1024;

    // 只列這些：使用者的環境變數常常有 API key 或 token，整份帶過去等於交給沙箱裡的程式
    private static readonly string[] InheritedVariables =
    [
        "SystemRoot", "windir", "SystemDrive", "ComSpec", "PATH", "PATHEXT", "OS",
        "NUMBER_OF_PROCESSORS", "PROCESSOR_ARCHITECTURE", "PROCESSOR_IDENTIFIER", "PROCESSOR_LEVEL", "PROCESSOR_REVISION",
        "ProgramData", "ALLUSERSPROFILE", "PUBLIC", "ProgramFiles", "ProgramFiles(x86)", "ProgramW6432",
        "CommonProgramFiles", "CommonProgramFiles(x86)", "CommonProgramW6432",
        "USERPROFILE", "HOMEDRIVE", "HOMEPATH", "APPDATA", "LOCALAPPDATA", "TEMP", "TMP",
        // .NET 裝在別的地方時，靠這些找到 runtime
        "DOTNET_ROOT", "DOTNET_ROOT_X64", "DOTNET_ROOT_ARM64", "DOTNET_ROOT_X86",
        "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY", "NO_PROXY",
    ];

    // 讀出權限、加一筆、寫回去是分開的幾步。同時開放同一個資料夾的話會互相蓋掉，裡面的檔案各自只留下其中一個 AppContainer
    private static readonly object AllowReadGate = new();

    private readonly SecurityIdentifier[] _capabilities;

    private AppContainerSandbox(string name, SecurityIdentifier sid, string folder, SecurityIdentifier[] capabilities)
    {
        Name = name;
        Sid = sid;
        Folder = folder;
        _capabilities = capabilities;
    }

    /// <summary>建立時給的名稱。</summary>
    public string Name { get; }

    /// <summary>Windows 給這個 AppContainer 的 SID，開放資料夾或 named pipe 時用。</summary>
    public SecurityIdentifier Sid { get; }

    /// <summary>這個 AppContainer 自己的資料夾，裡面的程式讀寫得到。適合當它的暫存資料夾。</summary>
    public string Folder { get; }

    /// <summary>建立 AppContainer。已經有同名的就沿用，SID 和資料夾不變。</summary>
    /// <param name="name">AppContainer 的名稱，最多 64 個字，同一個使用者底下不能重複。</param>
    /// <param name="displayName">給人看的名稱。</param>
    /// <param name="capabilities">之後 <see cref="Start"/> 開的程式額外可以做的事。</param>
    /// <exception cref="Win32Exception">Windows 沒辦法建立，例如名稱有不允許的字。</exception>
    public static AppContainerSandbox CreateOrOpen(string name, string displayName, IReadOnlyList<SandboxCapability> capabilities)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentException.ThrowIfNullOrEmpty(displayName);
        ArgumentNullException.ThrowIfNull(capabilities);

        var result = SandboxNative.CreateAppContainerProfile(name, displayName, displayName, 0, 0, out var sid);
        if (result == SandboxNative.AlreadyExists)
            result = SandboxNative.DeriveAppContainerSidFromAppContainerName(name, out sid);
        ThrowIfFailed(result, $"沒辦法建立 AppContainer「{name}」");

        SecurityIdentifier id;
        try
        {
            id = new SecurityIdentifier(sid);
        }
        finally
        {
            SandboxNative.FreeSid(sid);
        }

        return new AppContainerSandbox(name, id, FolderOf(id), [.. capabilities.Select(SidOf)]);
    }

    /// <summary>刪掉 AppContainer 和它自己的資料夾。沒有這個名稱時什麼都不做。</summary>
    /// <exception cref="Win32Exception">Windows 沒辦法刪除。</exception>
    public static void Delete(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);

        var result = SandboxNative.DeleteAppContainerProfile(name);
        if (result >= 0 || Win32Code(result) is ErrorFileNotFound or ErrorPathNotFound or ErrorNotFound) return;
        ThrowIfFailed(result, $"沒辦法刪除 AppContainer「{name}」");
    }

    /// <summary>讓這個 AppContainer 讀得到資料夾和裡面所有的檔案，也能執行裡面的程式。</summary>
    /// <remarks>同一支程式裡同時呼叫會一個一個來。不同的程式不能同時開放同一個資料夾。</remarks>
    /// <returns>這次有加上權限就是 true。原本就讀得到，包含從上層資料夾繼承來的，是 false。</returns>
    /// <exception cref="UnauthorizedAccessException">目前的使用者不能改這個資料夾的權限。</exception>
    /// <exception cref="IOException">資料夾不存在或讀不到。</exception>
    public bool AllowRead(string folder)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);

        var directory = new DirectoryInfo(folder);
        const InheritanceFlags everything = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        lock (AllowReadGate)
        {
            var security = directory.GetAccessControl();
            var allowed = security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
                .Cast<FileSystemAccessRule>()
                .Any(rule => rule.AccessControlType == AccessControlType.Allow
                    && rule.IdentityReference.Equals(Sid)
                    && (rule.FileSystemRights & FileSystemRights.ReadAndExecute) == FileSystemRights.ReadAndExecute
                    && (rule.InheritanceFlags & everything) == everything);
            if (allowed) return false;

            security.AddAccessRule(new FileSystemAccessRule(Sid, FileSystemRights.ReadAndExecute, everything, PropagationFlags.None, AccessControlType.Allow));
            directory.SetAccessControl(security);
            return true;
        }
    }

    /// <summary>
    /// 在這個 AppContainer 裡開程式，放進一個 job：裡面只能有這一支程式，記憶體有上限，
    /// 沒處理的例外直接結束、不跳錯誤視窗，job 關掉時程式跟著結束。每次都給一個新的桌面，和使用者、其他沙箱的都分開。
    /// </summary>
    /// <param name="executable">程式的完整路徑。工作資料夾是它所在的資料夾。</param>
    /// <param name="arguments">參數，一個一個傳，有空白或引號會自動加上引號。</param>
    /// <param name="environment">
    /// 要蓋掉或加上的環境變數。沒寫在這裡的，只會帶過去 Windows 和 .NET 執行需要的，以及 proxy 設定。
    /// 其他的可能有密碼或 token，沙箱裡的程式拿不到。
    /// </param>
    /// <param name="limits">資源上限。</param>
    /// <exception cref="Win32Exception">Windows 沒辦法開程式、建立 job 或桌面。</exception>
    public SandboxedProcess Start(string executable, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string> environment, SandboxLimits limits)
    {
        ArgumentException.ThrowIfNullOrEmpty(executable);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentOutOfRangeException.ThrowIfZero(limits.MemoryBytes);

        var commandLine = new StringBuilder(CommandLine(executable, arguments));
        var block = EnvironmentBlock(environment);
        var allocated = new List<nint>();
        var list = nint.Zero;
        var job = CreateJob(limits);
        SandboxDesktop? desktop = null;
        try
        {
            desktop = SandboxDesktop.Create(Sid);
            var desktopName = Marshal.StringToHGlobalUni(desktop.Name);
            allocated.Add(desktopName);
            list = AttributeList(allocated);
            var startup = new SandboxNative.StartupInfoEx
            {
                Cb = Marshal.SizeOf<SandboxNative.StartupInfoEx>(), Desktop = desktopName, AttributeList = list,
            };
            var environmentMemory = Marshal.StringToHGlobalUni(block);
            allocated.Add(environmentMemory);
            const uint flags = SandboxNative.CreateSuspended | SandboxNative.ExtendedStartupInfoPresent
                | SandboxNative.CreateUnicodeEnvironment | SandboxNative.CreateNoWindow;

            if (!SandboxNative.CreateProcessW(executable, commandLine, 0, 0, false, flags, environmentMemory,
                    Path.GetDirectoryName(executable)!, ref startup, out var info))
                throw new Win32Exception(Marshal.GetLastWin32Error(), $"沒辦法在 AppContainer「{Name}」裡開「{executable}」。");

            var process = new SafeProcessHandle(info.Process, ownsHandle: true);
            try
            {
                // 先暫停建立、放進 job 再繼續，程式才沒有機會在 job 外面多開別的程式
                if (!SandboxNative.AssignProcessToJobObject(job, process))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "沒辦法把沙箱裡的程式放進 job。");
                if (SandboxNative.ResumeThread(info.Thread) == uint.MaxValue)
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "沒辦法讓沙箱裡的程式開始執行。");
            }
            catch
            {
                SandboxNative.TerminateProcess(process, 1);
                process.Dispose();
                throw;
            }
            finally
            {
                SandboxNative.CloseHandle(info.Thread);
            }

            return new SandboxedProcess(process, job, desktop, info.ProcessId);
        }
        catch
        {
            desktop?.Dispose();
            job.Dispose();
            throw;
        }
        finally
        {
            if (list != 0)
            {
                SandboxNative.DeleteProcThreadAttributeList(list);
                Marshal.FreeHGlobal(list);
            }
            foreach (var memory in allocated) Marshal.FreeHGlobal(memory);
        }
    }

    /// <summary>
    /// 建一條 named pipe，只有目前的使用者和這個 AppContainer 裡的程式連得進來，別的 AppContainer 連不進來。
    /// 雙向、byte 模式、非同步，只准一個連線。
    /// </summary>
    /// <remarks>沙箱裡的程式連不了本機的 TCP，跟它溝通要用這條 pipe。名稱用亂數，別的程式才猜不到。</remarks>
    /// <param name="pipeName">pipe 的名稱，不含 <c>\\.\pipe\</c>。</param>
    /// <exception cref="UnauthorizedAccessException">同名的 pipe 已經存在，可能是別的程式先建了。</exception>
    /// <exception cref="IOException">Windows 沒辦法建立 pipe。</exception>
    public NamedPipeServerStream CreatePipe(string pipeName)
    {
        ArgumentException.ThrowIfNullOrEmpty(pipeName);

        var user = WindowsIdentity.GetCurrent().User
            ?? throw new InvalidOperationException("讀不到目前使用者的 SID。");
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(Sid, PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize, AccessControlType.Allow));

        // FirstPipeInstance：同名的 pipe 已經在的話失敗，別人才沒辦法先建一條假的等我們的程式連
        // 緩衝給 64 KB，寫的一方不用每一則都等對方讀走
        return NamedPipeServerStreamAcl.Create(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, PipeBufferBytes, PipeBufferBytes, security);
    }

    /// <summary>照 Windows 的命令列規則組出命令列，程式那邊的 <c>args</c> 會拿到一模一樣的參數。</summary>
    internal static string CommandLine(string executable, IReadOnlyList<string> arguments)
    {
        var line = new StringBuilder();
        line.Append('"').Append(executable).Append('"');
        foreach (var argument in arguments)
        {
            ArgumentNullException.ThrowIfNull(argument, nameof(arguments));
            line.Append(' ');
            AppendQuoted(line, argument);
        }
        return line.ToString();
    }

    // 規則：引號前的反斜線要加倍再加一個，結尾的反斜線要加倍，其他反斜線照抄
    private static void AppendQuoted(StringBuilder line, string argument)
    {
        if (argument.Length > 0 && argument.IndexOfAny([' ', '\t', '\n', '\v', '"']) < 0)
        {
            line.Append(argument);
            return;
        }

        line.Append('"');
        for (var i = 0; i < argument.Length; i++)
        {
            var backslashes = 0;
            while (i < argument.Length && argument[i] == '\\')
            {
                backslashes++;
                i++;
            }

            if (i == argument.Length)
            {
                line.Append('\\', backslashes * 2);
                break;
            }

            if (argument[i] == '"')
                line.Append('\\', backslashes * 2 + 1).Append('"');
            else
                line.Append('\\', backslashes).Append(argument[i]);
        }
        line.Append('"');
    }

    private static string EnvironmentBlock(IReadOnlyDictionary<string, string> overrides)
    {
        // CreateProcess 要求環境變數依名稱排序，不分大小寫
        var variables = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in InheritedVariables)
        {
            if (Environment.GetEnvironmentVariable(name) is { } value) variables[name] = value;
        }

        foreach (var (name, value) in overrides)
        {
            if (name.Length == 0 || name.Contains('=') || name.Contains('\0'))
                throw new ArgumentException($"環境變數的名稱「{name}」不能是空的，也不能有「=」或 NUL 字元。", nameof(overrides));
            if (value.Contains('\0'))
                throw new ArgumentException($"環境變數「{name}」的值不能有 NUL 字元。", nameof(overrides));
            variables[name] = value;
        }

        var block = new StringBuilder();
        foreach (var (name, value) in variables)
            block.Append(name).Append('=').Append(value).Append('\0');
        // StringToHGlobalUni 會再補一個 NUL，最後就是 Windows 要的兩個 NUL
        return block.ToString();
    }

    private nint AttributeList(List<nint> allocated)
    {
        var size = nint.Zero;
        SandboxNative.InitializeProcThreadAttributeList(0, 1, 0, ref size);
        var list = Marshal.AllocHGlobal(size);
        if (!SandboxNative.InitializeProcThreadAttributeList(list, 1, 0, ref size))
        {
            var error = Marshal.GetLastWin32Error();
            Marshal.FreeHGlobal(list);
            throw new Win32Exception(error, "沒辦法準備沙箱程式的啟動設定。");
        }

        try
        {
            var capabilities = _capabilities
                .Select(sid => new SandboxNative.SidAndAttributes { Sid = Copy(sid, allocated), Attributes = SandboxNative.SeGroupEnabled })
                .ToArray();
            var capabilityMemory = nint.Zero;
            if (capabilities.Length > 0)
            {
                var entrySize = Marshal.SizeOf<SandboxNative.SidAndAttributes>();
                capabilityMemory = Marshal.AllocHGlobal(entrySize * capabilities.Length);
                allocated.Add(capabilityMemory);
                for (var i = 0; i < capabilities.Length; i++)
                    Marshal.StructureToPtr(capabilities[i], capabilityMemory + i * entrySize, false);
            }

            var security = new SandboxNative.SecurityCapabilities
            {
                AppContainerSid = Copy(Sid, allocated),
                Capabilities = capabilityMemory,
                CapabilityCount = (uint)capabilities.Length,
            };
            var securitySize = Marshal.SizeOf<SandboxNative.SecurityCapabilities>();
            var securityMemory = Marshal.AllocHGlobal(securitySize);
            allocated.Add(securityMemory);
            Marshal.StructureToPtr(security, securityMemory, false);

            if (!SandboxNative.UpdateProcThreadAttribute(list, 0, SandboxNative.SecurityCapabilitiesAttribute, securityMemory, securitySize, 0, 0))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "沒辦法設定沙箱程式的 AppContainer。");
            return list;
        }
        catch
        {
            SandboxNative.DeleteProcThreadAttributeList(list);
            Marshal.FreeHGlobal(list);
            throw;
        }
    }

    private static nint Copy(SecurityIdentifier sid, List<nint> allocated)
    {
        var bytes = new byte[sid.BinaryLength];
        sid.GetBinaryForm(bytes, 0);
        var memory = Marshal.AllocHGlobal(bytes.Length);
        allocated.Add(memory);
        Marshal.Copy(bytes, 0, memory, bytes.Length);
        return memory;
    }

    private static SandboxNative.SafeJobHandle CreateJob(SandboxLimits limits)
    {
        var job = SandboxNative.CreateJobObjectW(0, null);
        if (job.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            job.Dispose();
            throw new Win32Exception(error, "沒辦法建立 job。");
        }

        var info = new SandboxNative.JobExtendedLimit();
        info.Basic.LimitFlags = SandboxNative.JobKillOnClose | SandboxNative.JobActiveProcess
            | SandboxNative.JobProcessMemory | SandboxNative.JobDieOnUnhandledException;
        info.Basic.ActiveProcessLimit = 1;
        info.ProcessMemoryLimit = (nuint)limits.MemoryBytes;
        if (!SandboxNative.SetInformationJobObject(job, SandboxNative.JobExtendedLimitInformationClass, ref info, Marshal.SizeOf<SandboxNative.JobExtendedLimit>()))
        {
            var error = Marshal.GetLastWin32Error();
            job.Dispose();
            throw new Win32Exception(error, "沒辦法設定 job 的限制。");
        }
        return job;
    }

    private static string FolderOf(SecurityIdentifier sid)
    {
        ThrowIfFailed(SandboxNative.GetAppContainerFolderPath(sid.Value, out var path), "找不到 AppContainer 的資料夾");
        try
        {
            return Marshal.PtrToStringUni(path)!;
        }
        finally
        {
            Marshal.FreeCoTaskMem(path);
        }
    }

    private static SecurityIdentifier SidOf(SandboxCapability capability) => capability switch
    {
        SandboxCapability.InternetClient => new SecurityIdentifier("S-1-15-3-1"),
        SandboxCapability.PrivateNetwork => new SecurityIdentifier("S-1-15-3-3"),
        _ => throw new ArgumentOutOfRangeException(nameof(capability), capability, "不認得的沙箱能力。"),
    };

    private static int Win32Code(int result) => (result & 0xFFFF0000) == 0x80070000 ? result & 0xFFFF : result;

    private static void ThrowIfFailed(int result, string action)
    {
        if (result >= 0) return;
        var code = Win32Code(result);
        throw new Win32Exception(code, $"{action}：{new Win32Exception(code).Message}");
    }
}
