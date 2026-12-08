using System.Security.Cryptography;

namespace DeskKit.Core.Updates;

/// <summary>確認一份資料是信任的人簽的。只接受 ECDSA P-256 加 SHA-256，簽章是 IEEE P1363 格式（r 和 s 直接接起來，64 bytes）。</summary>
/// <remarks>
/// 用 .NET 內建的 <see cref="ECDsa"/>，Windows 10 以上和 macOS 都由作業系統支援。可以從多個執行緒同時呼叫。
/// 產生簽章：<c>key.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation)</c>。
/// 公鑰：<c>key.ExportSubjectPublicKeyInfo()</c>。
/// </remarks>
public static class SignatureCheck
{
    private const int SignatureLength = 64;
    private const string P256 = "1.2.840.10045.3.1.7";

    /// <summary>
    /// <paramref name="trustedKeys"/> 裡有一把公鑰驗得過就是 true。不是 P-256 或讀不了的公鑰略過，不丟例外。
    /// </summary>
    /// <param name="data">被簽的原始 bytes，不先整理。</param>
    /// <param name="signature">IEEE P1363 格式的簽章，64 bytes。長度不對就是 false。</param>
    /// <param name="trustedKeys">信任的公鑰，SubjectPublicKeyInfo 的 DER。</param>
    /// <exception cref="ArgumentNullException"><paramref name="trustedKeys"/> 是 null。</exception>
    public static bool IsValid(ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature, IEnumerable<ReadOnlyMemory<byte>> trustedKeys)
    {
        ArgumentNullException.ThrowIfNull(trustedKeys);
        if (signature.Length != SignatureLength) return false;

        foreach (var trusted in trustedKeys)
        {
            using var key = ECDsa.Create();
            try
            {
                key.ImportSubjectPublicKeyInfo(trusted.Span, out var read);
                if (read != trusted.Length || key.ExportParameters(false).Curve.Oid.Value != P256) continue;
            }
            catch (CryptographicException)
            {
                continue;
            }

            if (key.VerifyData(data, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation)) return true;
        }

        return false;
    }
}
