using System.Numerics;
using System.Security.Cryptography;

namespace src.Crypto.DH;

public sealed class DHAlgorithm
{
    private readonly BigInteger _p;
    private readonly BigInteger _g;
    private readonly BigInteger _a;
    public DHAlgorithm(DHParams param)
    {
        (_p, _g) = param;
        _a = DHParameterGenerator.GenerateRandomA();
    }
    public BigInteger GetPublicKey() => DHMath.ModPow(_g, _a, _p);
    public BigInteger GetSecretKey(BigInteger B) => DHMath.ModPow(B, _a, _p);
    public byte[] F(BigInteger secretKey, int keySize)
    {
        if (secretKey < 0) throw new ArgumentOutOfRangeException(nameof(secretKey));
        if (keySize <= 0) throw new ArgumentOutOfRangeException(nameof(keySize));

        var allBytes = secretKey.ToByteArray(isUnsigned: true, isBigEndian: true);
        return HKDF.DeriveKey(HashAlgorithmName.SHA256, allBytes, keySize);
    }
}