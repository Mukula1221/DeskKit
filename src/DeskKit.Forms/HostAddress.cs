using System.Globalization;

namespace DeskKit.Forms;

internal static class HostAddress
{
    public static string? FindProblem(string value, out string name, out int? port)
    {
        (name, port) = ("", null);
        const string problem = "主機的格式不對，例如 mail.example.com";
        if (value.Trim().Split(':') is not [var host, .. { Length: <= 1 } rest] || Uri.CheckHostName(host) is not (UriHostNameType.Dns or UriHostNameType.IPv4)) return problem;
        if (rest is [var written])
        {
            if (!int.TryParse(written, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number is < 1 or > 65535) return problem;
            port = number;
        }

        // 有些名稱 CheckHostName 收得下，轉成連線用的 IdnHost 時才知道不能用
        if (HttpsAddress.FindProblem($"https://{host}", out var address) is not null) return problem;
        name = address!.IdnHost;
        return null;
    }
}
