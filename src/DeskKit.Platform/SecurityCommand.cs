using System.Buffers.Text;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace DeskKit.Platform;

/// <summary>用 macOS 內建的 <c>security</c> 指令存取登入鑰匙圈，回傳值是 macOS 的 <c>OSStatus</c>，0 是成功。</summary>
/// <remarks>
/// 不直接呼叫 Security.framework 存。登入鑰匙圈記得是哪個程式存的，沒有 Apple 發的憑證時，每一版都算不同的程式。
/// 更新之後讀每一筆密碼，macOS 都會跳視窗要使用者輸入登入的密碼。由 <c>security</c> 存的都算 <c>security</c> 的，哪一版來讀都一樣。
/// </remarks>
/// <param name="run">執行 <c>security</c>。參數、從標準輸入給的內容、放結果的地方，回傳結束代碼和結果的長度。測試換成假的。</param>
internal sealed class SecurityCommand(Func<string[], byte[], byte[], (int ExitCode, int Length)> run)
{
    /// <summary><c>security</c> 的位置。寫完整的路徑，不會執行到別人放的同名檔案。</summary>
    public const string Tool = "/usr/bin/security";

    private const int Duplicate = -25299;
    private const int UserCanceled = -128;
    private const int CannotDecode = -26275;

    // security 一行最多讀 4095 個字，剛好讀滿的話換行會變成下一行，前一行的結果就不見了。這裡包含換行
    private const int MaxLine = 4095;

    public int Read(string service, string account, out byte[] secret)
    {
        secret = [];
        var output = GC.AllocateUninitializedArray<byte>(MaxLine, pinned: true);
        try
        {
            var (exitCode, length) = run(["find-generic-password", "-s", service, "-a", account, "-w"], [], output);
            if (exitCode != 0) return StatusOf(exitCode);

            var text = output.AsSpan(0, length);
            if (!Base64.IsValid(text, out var size)) return CannotDecode;

            secret = GC.AllocateUninitializedArray<byte>(size, pinned: true);
            Base64.DecodeFromUtf8(text, secret, out _, out _);
            return 0;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(output);
        }
    }

    /// <exception cref="ArgumentException">名稱有換行，或名稱加上密碼超過 <c>security</c> 一行的上限。</exception>
    public int Write(string service, string account, byte[] secret)
    {
        // 參數在程式清單裡看得到，所以整個指令從標準輸入給。用 Base64 存，因為有特別的字時 security 會改印十六進位，分不出來
        var line = LineOf(service, account, secret);
        try
        {
            var status = StatusOf(run(["-i"], line, []).ExitCode);

            // 同時有別人存了同一筆
            return status == Duplicate ? StatusOf(run(["-i"], line, []).ExitCode) : status;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(line);
        }
    }

    public int Delete(string service, string account) => StatusOf(run(["delete-generic-password", "-s", service, "-a", account], [], []).ExitCode);

    /// <summary>執行一個指令，等它結束。</summary>
    /// <exception cref="IOException">沒辦法執行。</exception>
    [SupportedOSPlatform("macos")]
    internal static (int ExitCode, int Length) Run(string tool, string[] arguments, byte[] input, byte[] output)
    {
        using var process = Start(tool, arguments);

        // 用 BaseStream，StreamWriter 和 StreamReader 會在記憶體裡留一份清不掉的密碼
        process.StandardInput.BaseStream.Write(input);
        process.StandardInput.Close();
        var result = process.StandardOutput.BaseStream;
        var length = result.ReadAtLeast(output, output.Length, throwOnEndOfStream: false);
        result.CopyTo(Stream.Null);
        process.StandardError.BaseStream.CopyTo(Stream.Null);
        process.WaitForExit();
        return (process.ExitCode, length);
    }

    private static Process Start(string tool, string[] arguments)
    {
        try
        {
            return Process.Start(new ProcessStartInfo(tool, arguments)
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            })!;
        }
        catch (Win32Exception error)
        {
            throw new IOException($"沒辦法執行 {tool}：{error.Message}", error);
        }
    }

    private static byte[] LineOf(string service, string account, byte[] secret)
    {
        if (service.Contains('\n') || account.Contains('\n')) throw new ArgumentException("名稱不能換行。", nameof(account));

        var before = Encoding.UTF8.GetBytes($"add-generic-password -U -s {Quoted(service)} -a {Quoted(account)} -w \"");
        var size = before.Length + Base64.GetMaxEncodedToUtf8Length(secret.Length) + 2;
        if (size > MaxLine) throw new ArgumentException($"名稱太長，加上密碼之後超過 security 指令一行的上限 {MaxLine} bytes。", nameof(account));

        var line = GC.AllocateUninitializedArray<byte>(size, pinned: true);
        before.CopyTo(line, 0);
        Base64.EncodeToUtf8(secret, line.AsSpan(before.Length), out _, out var written);
        "\"\n"u8.CopyTo(line.AsSpan(before.Length + written));
        return line;
    }

    // security 讀標準輸入時，引號裡只有反斜線和同一種引號有特別的意思
    private static string Quoted(string text) => $"\"{text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)}\"";

    // 結束代碼只有錯誤碼的末 8 個位元。鑰匙圈的錯誤碼都在 -25320 到 -25240 之間，還原得回來。其他的照原樣
    private static int StatusOf(int exitCode) => exitCode switch
    {
        >= 24 and <= 104 => exitCode - 25344,
        128 => UserCanceled,
        _ => exitCode,
    };
}
