// Весь код, который знает про классы библиотеки шифров, собран в этом файле.
using System.Text;
using src.Contracts;
using src.Crypto.Symmetric;
using src.Crypto.Symmetric.Abstractions;
using src.Crypto.Symmetric.Algorithms.RC5;
using src.Crypto.Symmetric.Algorithms.Twofish;
using src.Crypto.Symmetric.Modes;
using src.Crypto.Symmetric.Padding;

namespace src.Client.Services;

public static class RoomCipher
{
    public static bool RequiresIv(CipherSettings settings) => StrategyFactory.RequiresIv(MapMode(settings.Mode));
    public static byte[]? GenerateIv(CipherSettings settings)
    {
        if (!RequiresIv(settings)) return null;

        var iv = System.Security.Cryptography.RandomNumberGenerator.GetBytes(CreateCipher(settings).BlockSize);

        if (settings.Mode == RoomCipherMode.RandomDelta) iv[^1] |= 1;

        return iv;
    }

    public static Task<byte[]> EncryptAsync(CipherSettings settings, byte[] key, byte[]? iv, byte[] plain)
        => CreateContext(settings, key, iv).EncryptAsync(plain);

    public static Task<byte[]> DecryptAsync(CipherSettings settings, byte[] key, byte[]? iv, byte[] encrypted)
        => CreateContext(settings, key, iv).DecryptAsync(encrypted);

    public static Task EncryptFileAsync(
        CipherSettings settings, byte[] key, byte[]? iv, string inputPath, string outputPath,
        IProgress<long>? progress, CancellationToken ct)
        => CreateContext(settings, key, iv).EncryptFileAsync(inputPath, outputPath, progress, ct);

    public static Task DecryptFileAsync(
        CipherSettings settings, byte[] key, byte[]? iv, string inputPath, string outputPath,
        IProgress<long>? progress, CancellationToken ct)
        => CreateContext(settings, key, iv).DecryptFileAsync(inputPath, outputPath, progress, ct);
    public static async Task<string> EncryptFileNameAsync(CipherSettings settings, byte[] key, byte[]? iv, string name)
    {
        var encrypted = await CreateContext(settings, DeriveNameKey(key), iv).EncryptAsync(Encoding.UTF8.GetBytes(name));
        return Convert.ToBase64String(encrypted);
    }

    public static async Task<string> DecryptFileNameAsync(CipherSettings settings, byte[] key, byte[]? iv, string encodedName)
    {
        var decrypted = await CreateContext(settings, DeriveNameKey(key), iv).DecryptAsync(Convert.FromBase64String(encodedName));
        return Encoding.UTF8.GetString(decrypted);
    }

    private static byte[] DeriveNameKey(byte[] key)
        => System.Security.Cryptography.HKDF.DeriveKey(
            System.Security.Cryptography.HashAlgorithmName.SHA256, key, key.Length,
            salt: null, info: Encoding.UTF8.GetBytes("chat-file-name"));

    private static SymmetricCryptoContext<ISymmetricCipher> CreateContext(CipherSettings settings, byte[] key, byte[]? iv)
        => new(() => CreateCipher(settings), key, MapMode(settings.Mode), MapPadding(settings.Padding), iv);

    private static ISymmetricCipher CreateCipher(CipherSettings settings)
    {
        if (settings.Rc5 is { } rc5)
            return new RC5Cipher((int)rc5.WordSizeBits, (int)rc5.Rounds, (int)rc5.KeySizeBytes);

        if (settings.Twofish is not null)
            return new TwofishCipher();

        throw new InvalidOperationException("Неизвестный алгоритм шифрования комнаты");
    }

    private static CipherMode MapMode(RoomCipherMode mode) => mode switch
    {
        RoomCipherMode.Ecb => CipherMode.ECB,
        RoomCipherMode.Cbc => CipherMode.CBC,
        RoomCipherMode.Pcbc => CipherMode.PCBC,
        RoomCipherMode.Cfb => CipherMode.CFB,
        RoomCipherMode.Ofb => CipherMode.OFB,
        RoomCipherMode.Ctr => CipherMode.CTR,
        RoomCipherMode.RandomDelta => CipherMode.RandomDelta,
        _ => throw new InvalidOperationException("Неизвестный режим шифрования комнаты")
    };

    private static PaddingMode MapPadding(RoomPaddingMode padding) => padding switch
    {
        RoomPaddingMode.Zeros => PaddingMode.Zeros,
        RoomPaddingMode.AnsiX923 => PaddingMode.AnsiX,
        RoomPaddingMode.Pkcs7 => PaddingMode.Pkcs,
        RoomPaddingMode.Iso10126 => PaddingMode.Iso,
        _ => throw new InvalidOperationException("Неизвестный режим набивки комнаты")
    };
}
