using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace DeskKit.Platform.Sandbox;

/// <summary>
/// 沙箱裡的程式用的桌面，放在使用者看不到的視窗工作站（window station）。AppContainer 不管這一塊：
/// 剪貼簿跟著工作站，畫面、視窗和鍵盤監聽跟著桌面，和使用者共用的話，沙箱裡的程式全部看得到。
/// </summary>
/// <remarks>接不回去：Windows 不讓 AppContainer 裡的程式打開使用者的 <c>WinSta0</c>。</remarks>
[SupportedOSPlatform("windows")]
internal sealed class SandboxDesktop : IDisposable
{
    private const int NameIndex = 2;
    private const int InsufficientBuffer = 122;
    private const uint DaclInformation = 0x4;
    private const uint LabelInformation = 0x10;
    private const uint ReadControl = 0x20000;
    private const uint WriteDac = 0x40000;
    private const uint StationCreateDesktop = 0x8;
    private const uint StationReadAttributes = 0x2;
    private const uint AllDesktopRights = 0xF01FF;

    // 和 Windows 在 WinSta0 上給 AppContainer 的一樣
    private const int StationRightsOfSandbox = 0x20327;

    // S-1-15-2-1，每個 AppContainer 都算在裡面
    private static readonly SecurityIdentifier AllAppContainers = new("S-1-15-2-1");

    // 建立桌面時整支程式要暫時換到別的工作站。兩個同時做的話，會把對方的工作站當成原本的換回來
    private static readonly object Gate = new();

    private readonly SandboxNative.SafeWindowStationHandle _station;
    private readonly SandboxNative.SafeDesktopHandle _desktop;

    private SandboxDesktop(SandboxNative.SafeWindowStationHandle station, SandboxNative.SafeDesktopHandle desktop, string name)
    {
        _station = station;
        _desktop = desktop;
        Name = name;
    }

    /// <summary>「工作站\桌面」，放進 <c>STARTUPINFO.lpDesktop</c>。</summary>
    public string Name { get; }

    /// <summary>建立一個新的桌面，只有目前的使用者和 <paramref name="sandbox"/> 用得了。</summary>
    /// <exception cref="Win32Exception">Windows 沒辦法建立。</exception>
    public static SandboxDesktop Create(SecurityIdentifier sandbox)
    {
        lock (Gate)
        {
            var mine = SandboxNative.GetProcessWindowStation();
            if (mine == 0) throw Failed("讀不到這支程式的視窗工作站");

            var station = OpenStation(mine, sandbox);
            try
            {
                var name = $"DeskKit.{Guid.NewGuid():N}";
                var desktop = CreateDesktop(mine, station, name, sandbox);
                return new SandboxDesktop(station, desktop, $@"{NameOf(station)}\{name}");
            }
            catch
            {
                station.Dispose();
                throw;
            }
        }
    }

    /// <summary>放開桌面。裡面還有程式的話，等程式結束 Windows 才真的刪掉。</summary>
    public void Dispose()
    {
        _desktop.Dispose();
        _station.Dispose();
    }

    // 一般使用者不能替工作站取名，Windows 給的名稱整次登入只有一個，Chrome 這類程式的沙箱也用它。
    // 所以自己先建立的時候要照使用者工作站的權限，不然後來的程式用不了
    private static SandboxNative.SafeWindowStationHandle OpenStation(nint mine, SecurityIdentifier sandbox)
    {
        const uint access = StationCreateDesktop | StationReadAttributes | ReadControl | WriteDac;
        var station = WithAttributes(SecurityOf(mine, DaclInformation | LabelInformation), (ref SandboxNative.SecurityAttributes attributes) =>
            SandboxNative.CreateWindowStationW(null, 0, access, ref attributes));
        if (station.IsInvalid) throw Failed("沒辦法建立沙箱的視窗工作站");

        try
        {
            AllowOnStation(station, sandbox);
            return station;
        }
        catch
        {
            station.Dispose();
            throw;
        }
    }

    // 工作站可能是別的程式先建的，或這支程式的工作站本來就沒開放給 AppContainer，例如 Windows service
    private static void AllowOnStation(SandboxNative.SafeWindowStationHandle station, SecurityIdentifier sandbox)
    {
        var security = new RawSecurityDescriptor(SecurityOf(station.DangerousGetHandle(), DaclInformation), 0);
        if (security.DiscretionaryAcl is not { } rules) return;

        var allowed = rules.OfType<CommonAce>().Any(rule =>
            rule.AceQualifier == AceQualifier.AccessAllowed
            && !rule.AceFlags.HasFlag(AceFlags.InheritOnly)
            && (rule.SecurityIdentifier == sandbox || rule.SecurityIdentifier == AllAppContainers)
            && (rule.AccessMask & StationRightsOfSandbox) == StationRightsOfSandbox);
        if (allowed) return;

        rules.InsertAce(rules.Count, new CommonAce(AceFlags.None, AceQualifier.AccessAllowed, StationRightsOfSandbox, sandbox, false, null));
        var what = DaclInformation;
        if (!SandboxNative.SetUserObjectSecurity(station, ref what, Bytes(security))) throw Failed("沒辦法把視窗工作站開放給沙箱");
    }

    private static SandboxNative.SafeDesktopHandle CreateDesktop(
        nint mine, SandboxNative.SafeWindowStationHandle station, string name, SecurityIdentifier sandbox)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new InvalidOperationException("讀不到目前使用者的 SID。");

        // 最後的 ML 是 integrity level：AppContainer 裡的程式是 low，桌面不標成 low 的話寫不進去，程式開不起來
        var security = new RawSecurityDescriptor($"D:P(A;;GA;;;{user})(A;;GA;;;SY)(A;;0x201ff;;;{sandbox})S:(ML;;NW;;;LW)");

        // 桌面只能建在這支程式目前的工作站裡
        if (!SandboxNative.SetProcessWindowStation(station.DangerousGetHandle())) throw Failed("沒辦法換到沙箱的視窗工作站");
        SandboxNative.SafeDesktopHandle desktop;
        int error;
        try
        {
            desktop = WithAttributes(Bytes(security), (ref SandboxNative.SecurityAttributes attributes) =>
                SandboxNative.CreateDesktopW(name, 0, 0, 0, AllDesktopRights, ref attributes));
            error = Marshal.GetLastWin32Error();
        }
        finally
        {
            if (!SandboxNative.SetProcessWindowStation(mine)) throw Failed("沒辦法換回這支程式原本的視窗工作站");
        }

        return desktop.IsInvalid ? throw new Win32Exception(error, $"沒辦法建立沙箱的桌面：{new Win32Exception(error).Message}") : desktop;
    }

    private delegate T Creation<out T>(ref SandboxNative.SecurityAttributes attributes);

    private static T WithAttributes<T>(byte[] security, Creation<T> create)
    {
        var pinned = GCHandle.Alloc(security, GCHandleType.Pinned);
        try
        {
            var attributes = new SandboxNative.SecurityAttributes
            {
                Length = Marshal.SizeOf<SandboxNative.SecurityAttributes>(),
                SecurityDescriptor = pinned.AddrOfPinnedObject(),
            };
            return create(ref attributes);
        }
        finally
        {
            pinned.Free();
        }
    }

    private static byte[] SecurityOf(nint handle, uint what)
    {
        if (SandboxNative.GetUserObjectSecurity(handle, ref what, [], 0, out var needed) || Marshal.GetLastWin32Error() != InsufficientBuffer)
            throw Failed("讀不到視窗工作站的權限");
        var security = new byte[needed];
        if (!SandboxNative.GetUserObjectSecurity(handle, ref what, security, security.Length, out _)) throw Failed("讀不到視窗工作站的權限");
        return security;
    }

    private static string NameOf(SandboxNative.SafeWindowStationHandle station)
    {
        var name = new StringBuilder(256);
        return SandboxNative.GetUserObjectInformationW(station, NameIndex, name, name.Capacity * sizeof(char), out _)
            ? name.ToString()
            : throw Failed("讀不到視窗工作站的名稱");
    }

    private static byte[] Bytes(RawSecurityDescriptor security)
    {
        var bytes = new byte[security.BinaryLength];
        security.GetBinaryForm(bytes, 0);
        return bytes;
    }

    private static Win32Exception Failed(string action)
    {
        var error = Marshal.GetLastWin32Error();
        return new Win32Exception(error, $"{action}：{new Win32Exception(error).Message}");
    }
}
