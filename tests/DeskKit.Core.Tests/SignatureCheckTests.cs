using System.Security.Cryptography;
using DeskKit.Core.Updates;

namespace DeskKit.Core.Tests;

public sealed class SignatureCheckTests
{
    private static readonly byte[] Data = "{\"serial\":5}"u8.ToArray();

    [Fact]
    public void RightSignature_IsValid()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        Assert.True(SignatureCheck.IsValid(Data, Sign(key, Data), [PublicKey(key)]));
    }

    [Fact]
    public void ChangedData_IsNotValid()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signature = Sign(key, Data);
        var changed = Data.ToArray();
        changed[0] ^= 1;

        Assert.False(SignatureCheck.IsValid(changed, signature, [PublicKey(key)]));
    }

    [Fact]
    public void ChangedSignature_IsNotValid()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signature = Sign(key, Data);
        signature[10] ^= 1;

        Assert.False(SignatureCheck.IsValid(Data, signature, [PublicKey(key)]));
    }

    [Fact]
    public void OtherKey_IsNotValid()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        Assert.False(SignatureCheck.IsValid(Data, Sign(other, Data), [PublicKey(key)]));
    }

    [Fact]
    public void P384Key_IsNotAccepted()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        var signature = key.SignData(Data, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

        Assert.False(SignatureCheck.IsValid(Data, signature, [PublicKey(key)]));
    }

    [Fact]
    public void SecondTrustedKey_IsValid()
    {
        using var first = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var second = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        Assert.True(SignatureCheck.IsValid(Data, Sign(second, Data), [PublicKey(first), PublicKey(second)]));
    }

    [Fact]
    public void BrokenKey_IsSkipped()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        Assert.True(SignatureCheck.IsValid(Data, Sign(key, Data), [new byte[] { 1, 2, 3 }, PublicKey(key)]));
    }

    [Fact]
    public void NoTrustedKeys_IsNotValid()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        Assert.False(SignatureCheck.IsValid(Data, Sign(key, Data), []));
    }

    [Fact]
    public void DerSignature_IsNotAccepted()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var der = key.SignData(Data, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);

        Assert.False(SignatureCheck.IsValid(Data, der, [PublicKey(key)]));
    }

    private static byte[] Sign(ECDsa key, byte[] data) =>
        key.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

    private static ReadOnlyMemory<byte> PublicKey(ECDsa key) => key.ExportSubjectPublicKeyInfo();
}
