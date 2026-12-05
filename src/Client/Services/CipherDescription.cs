using src.Contracts;

namespace src.Client.Services;

public static class CipherDescription
{
    public static string Describe(CipherSettings cipher)
    {
        var algorithm = cipher.Rc5 is { } rc5
            ? $"RC5 (w={rc5.WordSizeBits}, r={rc5.Rounds}, b={rc5.KeySizeBytes})"
            : cipher.Twofish is { } twofish
                ? $"Twofish ({twofish.KeySizeBytes * 8} бит)"
                : "неизвестный алгоритм";

        return $"{algorithm}, {ModeName(cipher.Mode)}, {PaddingName(cipher.Padding)}";
    }

    public static string ModeName(RoomCipherMode mode) => mode switch
    {
        RoomCipherMode.Ecb => "ECB",
        RoomCipherMode.Cbc => "CBC",
        RoomCipherMode.Pcbc => "PCBC",
        RoomCipherMode.Cfb => "CFB",
        RoomCipherMode.Ofb => "OFB",
        RoomCipherMode.Ctr => "CTR",
        RoomCipherMode.RandomDelta => "Random Delta",
        _ => "?"
    };

    public static string PaddingName(RoomPaddingMode padding) => padding switch
    {
        RoomPaddingMode.Zeros => "Zeros",
        RoomPaddingMode.AnsiX923 => "ANSI X9.23",
        RoomPaddingMode.Pkcs7 => "PKCS7",
        RoomPaddingMode.Iso10126 => "ISO 10126",
        _ => "?"
    };
}
