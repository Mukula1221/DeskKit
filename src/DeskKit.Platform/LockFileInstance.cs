using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;

namespace DeskKit.Platform;

/// <summary>
/// <see cref="SingleInstance"/> 在 macOS 的做法：鎖住一個檔案代表「正在執行」，再用一個 Unix domain socket 叫醒正在執行的那一個。
/// 程式當掉時系統會放開鎖，留下的檔案不影響下一次。
/// </summary>
[UnsupportedOSPlatform("windows")]
internal sealed class LockFileInstance : IDisposable
{
    // macOS 的 sockaddr_un 放得下的路徑，包含結尾的 0
    private const int MaxSocketPath = 104;

    // macOS 的 EWOULDBLOCK：別人鎖著
    private const int Locked = 35;

    private readonly FileStream _lock;
    private readonly string _socketPath;
    private readonly Socket _listener;
    private readonly Action _onStartedAgain;
    private bool _disposed;

    private LockFileInstance(FileStream @lock, string socketPath, Action onStartedAgain)
    {
        _lock = @lock;
        _socketPath = socketPath;
        _onStartedAgain = onStartedAgain;
        _listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            // 拿到鎖才會走到這裡，所以留著的一定是上次當掉時沒有刪的
            File.Delete(socketPath);
            _listener.Bind(new UnixDomainSocketEndPoint(socketPath));
            _listener.Listen();
        }
        catch
        {
            _listener.Dispose();
            throw;
        }

        _ = AcceptAsync();
    }

    /// <summary>放鎖檔和 socket 的資料夾。暫存資料夾超過三天沒用的檔案會被 macOS 清掉，所以不能放在那裡。</summary>
    public static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), "DeskKit");

    /// <returns>沒有人在執行時是這一次的，要一直留著。已經有人在執行是 null，而且已經叫醒它。</returns>
    public static LockFileInstance? TryStart(string folder, string appName, Action onStartedAgain, int checks, TimeSpan interval)
    {
        Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        // 名稱換成 hash，什麼字都可以用。只取 16 個字，socket 的路徑才不會太長
        var name = Convert.ToHexStringLower(SHA256.HashData(MemoryMarshal.AsBytes(appName.AsSpan())))[..16];
        var socketPath = Path.Combine(folder, name + ".s");
        if (System.Text.Encoding.UTF8.GetByteCount(socketPath) >= MaxSocketPath) socketPath = Path.Combine(Path.GetTempPath(), $"DeskKit-{name}.s");

        var told = false;
        for (var check = 0; ; check++)
        {
            if (TryLock(Path.Combine(folder, name + ".lock")) is { } file)
            {
                try
                {
                    return new LockFileInstance(file, socketPath, onStartedAgain);
                }
                catch
                {
                    file.Dispose();
                    throw;
                }
            }

            // 對方剛啟動，還沒開始聽的話會連不上，下一輪再試
            told = told || TryTell(socketPath);
            if (check == checks) return null;
            Thread.Sleep(interval);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, true)) return;

        // 先刪 socket 再放開鎖，才不會刪到下一個的。鎖檔留著：刪掉的話，正在等的那一個會鎖到已經不在的檔案
        _listener.Dispose();
        File.Delete(_socketPath);
        _lock.Dispose();
    }

    private static FileStream? TryLock(string path)
    {
        try
        {
            return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException ex) when (ex.HResult == Locked)
        {
            return null;
        }
    }

    private static bool TryTell(string socketPath)
    {
        using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            socket.Connect(new UnixDomainSocketEndPoint(socketPath));
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    private async Task AcceptAsync()
    {
        while (true)
        {
            try
            {
                (await _listener.AcceptAsync().ConfigureAwait(false)).Dispose();
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
            {
                if (Volatile.Read(ref _disposed)) return;

                // 對方連上又馬上斷線，不影響下一個
                await Task.Delay(TimeSpan.FromMilliseconds(50)).ConfigureAwait(false);
                continue;
            }

            // 在別的執行緒呼叫：它跑很久時還是收得到下一次，丟例外時程式會知道
            ThreadPool.UnsafeQueueUserWorkItem(static action => action(), _onStartedAgain, preferLocal: false);
        }
    }
}
