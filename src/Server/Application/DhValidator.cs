using System.Numerics;

namespace src.Server.Application;

public static class DhValidator
{
    private const int MinPrimeBits = 256;
    private const int MaxPrimeBits = 8192;
    private const int MaxRawBytes = MaxPrimeBits / 8 + 64; 
    public static DhSpec ValidateParameters(DhSpec? dh)
    {
        if (dh is null) throw AppException.InvalidArgument("Не заданы параметры DH (p, g)");

        var p = Parse(dh.P, "p");
        var g = Parse(dh.G, "g");

        var bits = p.GetBitLength();
        if (bits is < MinPrimeBits or > MaxPrimeBits)
            throw AppException.InvalidArgument($"DH: размер p должен быть от {MinPrimeBits} до {MaxPrimeBits} бит");
        if (p.IsEven) throw AppException.InvalidArgument("DH: p должно быть нечётным");
        if (g <= BigInteger.One || g >= p - BigInteger.One) throw AppException.InvalidArgument("DH: g должно удовлетворять 1 < g < p-1");

        return new DhSpec(ToBytes(p), ToBytes(g));
    }

    public static byte[] ValidatePublicValue(byte[] value, byte[] primeBytes)
    {
        var a = Parse(value, "public_value");
        var p = new BigInteger(primeBytes, isUnsigned: true, isBigEndian: true);

        if (a <= BigInteger.One || a >= p - BigInteger.One)
            throw AppException.InvalidArgument("DH: открытое значение должно удовлетворять 1 < A < p-1");
        return ToBytes(a);
    }

    private static BigInteger Parse(byte[] bytes, string name)
    {
        if (bytes.Length == 0) throw AppException.InvalidArgument($"DH: не задано значение {name}");
        if (bytes.Length > MaxRawBytes) throw AppException.InvalidArgument($"DH: значение {name} слишком длинное");
        return new BigInteger(bytes, isUnsigned: true, isBigEndian: true);
    }

    private static byte[] ToBytes(BigInteger value) => value.ToByteArray(isUnsigned: true, isBigEndian: true);
}
