using src.Contracts;
using src.Server.Data.Entities;

namespace src.Server.Application;

public static class CipherSpecValidator
{
    public static void Validate(CipherSpec s)
    {
        if (!IsSet(s.Mode)) throw AppException.InvalidArgument("Не выбран режим шифрования");
        if (!IsSet(s.Padding)) throw AppException.InvalidArgument("Не выбран режим набивки");

        switch (s.Algorithm)
        {
            case RoomAlgorithm.Rc5:
                if (s.Rc5WordBits is not (16 or 32 or 64))
                    throw AppException.InvalidArgument("RC5: длина слова 16, 32, 64");
                if (s.Rc5Rounds is not (>= 1 and <= 255))
                    throw AppException.InvalidArgument("RC5: кол-во раундов [1, 255]");
                if (s.KeySizeBytes is < 1 or > 255)
                    throw AppException.InvalidArgument("RC5: длина ключа [1, 255]");
                break;

            case RoomAlgorithm.Twofish:
                if (s.KeySizeBytes is not (16 or 24 or 32))
                    throw AppException.InvalidArgument("Twofish:  длина ключа 16, 24 or 32");
                break;

            default:
                throw AppException.InvalidArgument("Не выбран алгоритм шифрования");
        }
    }
    private static bool IsSet<T>(T value) where T : struct, Enum
        => Enum.IsDefined(value) && Convert.ToInt32(value) != 0;
}
