using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace DeskKit.Platform;

// 隔開 Windows 的呼叫，測試換成假的才看得到裝過密碼的記憶體有沒有清掉。
// Write、Read、Delete 回傳 Windows 的錯誤碼，0 代表成功。Read 成功之後一定要呼叫 Free
internal interface ICredentialApi
{
    int Write(string target, byte[] secret);

    int Read(string target, out nint credential);

    int Delete(string target);

    // 找不到任何一筆時回傳 1168。成功時 targets 是每一筆的完整名稱，Windows 配的記憶體已經釋放
    int Enumerate(string filter, out string[] targets);

    void Free(nint credential);
}

// wincred.h 的 CREDENTIALW，欄位的順序和型別不能改
[StructLayout(LayoutKind.Sequential)]
internal struct Credential
{
    public uint Flags;
    public uint Type;
    public nint TargetName;
    public nint Comment;
    public long LastWritten;
    public uint BlobSize;
    public nint Blob;
    public uint Persist;
    public uint AttributeCount;
    public nint Attributes;
    public nint TargetAlias;
    public nint UserName;
}

[SupportedOSPlatform("windows")]
internal sealed class CredentialApi : ICredentialApi
{
    private const uint Generic = 1;
    private const uint PersistOnThisComputer = 2;

    public int Write(string target, byte[] secret)
    {
        var targetName = Marshal.StringToHGlobalUni(target);
        // 直接給 Windows 這個陣列的位置，中間不會多出一份要清掉的複本
        var pinned = GCHandle.Alloc(secret, GCHandleType.Pinned);
        try
        {
            var credential = new Credential
            {
                Type = Generic,
                TargetName = targetName,
                BlobSize = (uint)secret.Length,
                Blob = pinned.AddrOfPinnedObject(),
                Persist = PersistOnThisComputer,
            };
            return CredWriteW(in credential, 0) ? 0 : Marshal.GetLastPInvokeError();
        }
        finally
        {
            pinned.Free();
            Marshal.FreeHGlobal(targetName);
        }
    }

    public int Read(string target, out nint credential) =>
        CredReadW(target, Generic, 0, out credential) ? 0 : Marshal.GetLastPInvokeError();

    public int Delete(string target) => CredDeleteW(target, Generic, 0) ? 0 : Marshal.GetLastPInvokeError();

    public int Enumerate(string filter, out string[] targets)
    {
        targets = [];
        if (!CredEnumerateW(filter, 0, out var count, out var credentials)) return Marshal.GetLastPInvokeError();

        try
        {
            targets = new string[count];
            for (var i = 0; i < count; i++)
            {
                var credential = Marshal.PtrToStructure<Credential>(Marshal.ReadIntPtr(credentials, i * nint.Size));
                targets[i] = Marshal.PtrToStringUni(credential.TargetName) ?? "";
            }

            return 0;
        }
        finally
        {
            CredFree(credentials);
        }
    }

    public void Free(nint credential) => CredFree(credential);

    [DllImport("advapi32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool CredWriteW(in Credential credential, uint flags);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool CredReadW(string target, uint type, uint flags, out nint credential);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool CredDeleteW(string target, uint type, uint flags);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool CredEnumerateW(string filter, uint flags, out uint count, out nint credentials);

    [DllImport("advapi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern void CredFree(nint credential);
}
