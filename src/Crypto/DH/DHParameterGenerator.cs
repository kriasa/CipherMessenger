using System.Numerics;
using System.Security.Cryptography;

namespace src.Crypto.DH;

public readonly record struct DHParams(BigInteger P, BigInteger G);
public static class DHParameterGenerator
{
    private const int BL = 1024;

    public static DHParams GetParams()
    {
        using var cts = new CancellationTokenSource();
        var token = cts.Token;

        var tasks = Enumerable.Range(0, Environment.ProcessorCount)
            .Select(_ => Task.Run(() => FindParams(token), token))
            .ToArray();

        var result = Task.WhenAny(tasks).Result.Result;
        cts.Cancel();
        return result;
    }

    private static DHParams FindParams(CancellationToken token)
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var q = GenerateRandom(BL - 1);
            var p = (q << 1) + 1;
            if (!DHMath.PassesSieve(q, p)) continue;
            if (!DHMath.IsPrime(q) || !DHMath.IsPrime(p)) continue;
            var g = DHMath.GetRootDH(p, q);
            if (!g.IsZero) return new DHParams(p, g);
        }
    }
    public static BigInteger GenerateRandomA() => GenerateRandom(BL - 1);
    private static BigInteger GenerateRandom(int bitLen)
    {
        var rez = new byte[(bitLen + 7) / 8];
        RandomNumberGenerator.Fill(rez);
        int bitPos = (bitLen - 1) % 8;
        rez[^1] = (byte)((rez[^1] & ((1 << (bitPos + 1)) - 1)) | (1 << bitPos));
        rez[0] |= 1;
        return new BigInteger(rez, isUnsigned: true);
    }
}