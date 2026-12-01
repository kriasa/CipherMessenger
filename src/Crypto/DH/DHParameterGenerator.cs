using System.Numerics;
using System.Security.Cryptography;

namespace src.Crypto.DH;

public readonly record struct DHParams(BigInteger P, BigInteger G);
public static class DHParameterGenerator
{
    private const int BL = 1024;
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
    public static async Task<DHParams> GetParamsAsync(CancellationToken cancellationToken = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var tcs = new TaskCompletionSource<DHParams>(TaskCreationOptions.RunContinuationsAsynchronously);
        var workers = Enumerable.Range(0, Math.Max(1, Environment.ProcessorCount))
            .Select(_ => Task.Factory.StartNew(
                () => Worker(tcs, cts),
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default))
            .ToArray();

        using var registration = cancellationToken.Register(() => tcs.TrySetCanceled(cancellationToken));
        try
        {
            return await tcs.Task.ConfigureAwait(false);
        }
        finally
        {
            cts.Cancel();
            await Task.WhenAll(workers).ConfigureAwait(false);
        }
    }
    public static DHParams GetParams(CancellationToken cancellationToken = default) => Task.Run(() => GetParamsAsync(cancellationToken)).GetAwaiter().GetResult();

    private static void Worker(TaskCompletionSource<DHParams> tcs, CancellationTokenSource cts)
    {
        try
        {
            var result = FindParams(cts.Token);
            if (tcs.TrySetResult(result)) cts.Cancel();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (tcs.TrySetException(ex)) cts.Cancel();
        }
    }
}