using System.Numerics;
using Google.Protobuf;
using src.Crypto.DH;

namespace src.Client.Services;

public static class DhValidation
{
    public const int MinPrimeBits = 256;
    public const int MaxPrimeBits = 8192;

    public static BigInteger ToBig(ByteString bytes) => new(bytes.Span, isUnsigned: true, isBigEndian: true);

    public static ByteString ToBytes(BigInteger value) => ByteString.CopyFrom(value.ToByteArray(isUnsigned: true, isBigEndian: true));

    public static string? CheckParameters(BigInteger p, BigInteger g)
    {
        var bits = p.GetBitLength();
        if (bits < MinPrimeBits || bits > MaxPrimeBits) return $"размер p должен быть {MinPrimeBits}–{MaxPrimeBits} бит";
        if (p.IsEven) return "p чётное";
        if (g <= 1 || g >= p - 1) return "g должно быть в диапазоне 1 < g < p-1";
        if (!DHMath.IsPrime(p)) return "p не является простым числом";
        return null;
    }

    public static string? CheckPublicValue(BigInteger value, BigInteger p) => value <= 1 || value >= p - 1 ? "открытое значение собеседника вне допустимого диапазона" : null;
}
