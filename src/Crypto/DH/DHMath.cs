using System.Numerics;
using System.Security.Cryptography;

namespace src.Crypto.DH;

public static class DHMath
{
    private const double ErrorRateMillerRabinTest = 0.25;
    private const double MinProbabilityMillerRabinTest = 1 - 1e-10;
    private const int SizeSmallPrimes = 2000;
    public static BigInteger Gcd(BigInteger a, BigInteger b)
    {
        a = BigInteger.Abs(a);
        b = BigInteger.Abs(b);
        while (!b.IsZero)
        {
            (a, b) = (b, a % b);
        }
        return a;
    }
    public static BigInteger ModPow(BigInteger bas, BigInteger exp, BigInteger mod)
    {
        if (mod <= BigInteger.Zero) throw new ArgumentOutOfRangeException(nameof(mod), "mod > 0");
        if (exp < BigInteger.Zero) throw new ArgumentOutOfRangeException(nameof(exp), "exp >= 0");

        if (mod.IsOne) return BigInteger.Zero;
        var remainder = bas % mod;
        var power = remainder.Sign < 0 ? remainder + mod : remainder;

        var res = BigInteger.One;
        while (exp > 0)
        {
            if ((exp & 1) == 1) res = (res * power) % mod;
            power = (power * power) % mod;
            exp >>= 1;
        }
        return res;
    }
    public static BigInteger GetRootDH(BigInteger p, BigInteger q)
    {
        var phi = p - 1;
        for (BigInteger u = 2; u < p; ++u)
        {
            if (ModPow(u, phi / 2, p) != 1 && ModPow(u, phi / q, p) != 1) return u;
        }
        return BigInteger.Zero;
    }
    private static readonly int[] SmallPrimes = BuildSmallPrimes(SizeSmallPrimes);
    public static bool IsPrime(BigInteger n)
    {
        if (n == 2 || n == 3) return true;
        if (n < 2 || n.IsEven) return false;

        int itCount = (int)Math.Ceiling(Math.Log(1 - MinProbabilityMillerRabinTest, ErrorRateMillerRabinTest));
        for (int i = 0; i < itCount; ++i)
        {
            var a = RandomA(n.GetByteCount()) % (n - 3) + 2;
            if (!PrimalityTest(a, n)) return false;
        }
        return true;
    }
    private static int[] BuildSmallPrimes(int limit)
    {
        var composite = new bool[limit + 1];
        var list = new List<int> { 2 };
        for (int i = 3; i <= limit; i += 2)
        {
            if (composite[i]) continue;
            list.Add(i);
            for (int j = i * i; j <= limit; j += 2 * i) composite[j] = true;
        }
        return list.ToArray();
    }

    public static bool PassesSieve(BigInteger q, BigInteger p)
    {
        foreach (var r in SmallPrimes)
        {
            if ((q != r && q % r == 0) || (p != r && p % r == 0)) return false;
        }
        return true;
    }
    private static BigInteger RandomA(int len)
    {
        if (len <= 0) len = 1;
        var rez = new byte[len];
        RandomNumberGenerator.Fill(rez);
        return new BigInteger(rez, isUnsigned: true);
    }
    private static bool PrimalityTest(BigInteger a, BigInteger n)
    {
        var test1 = Gcd(a, n);
        if (test1 != 1) return false;

        var (D, S) = DecomposeNumber(n);

        var test2 = ModPow(a, S, n);
        if ((test2 == 1 || test2 == n - 1)) return true;

        for (int r = 0; r < D - 1; ++r)
        {
            test2 = ModPow(test2, 2, n);
            if (test2 == n - 1) return true;
        }

        return false;
    }
    private static (int D, BigInteger S) DecomposeNumber(BigInteger n)
    {
        var num = n - 1;
        var count = 0;
        while (num.IsEven)
        {
            count++;
            num >>= 1;
        }
        return (count, num);
    }
}
