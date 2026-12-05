using System.Collections.Concurrent;
using System.Numerics;
using System.Security.Cryptography;
using Grpc.Core;
using src.Client.Network;
using src.Contracts;
using src.Crypto.DH;

namespace src.Client.Services;

public enum KeyStatus
{
    Ready,
    WaitingForPeer,
    Lost,
    Invalid,
    Closed,
    Retry
}

public sealed record KeySyncResult(KeyStatus Status, string Text, RoomInfo Room)
{
    public bool IsReady => Status == KeyStatus.Ready;
}

public sealed class KeyExchangeService : IDisposable
{
    private sealed class RoomKey
    {
        public uint Epoch;
        public DHAlgorithm? Algorithm;
        public byte[]? Key;
        public readonly SemaphoreSlim Gate = new(1, 1);
    }

    private readonly RoomBook _rooms;
    private readonly SessionState _session;
    private readonly ConcurrentDictionary<Guid, RoomKey> _slots = new();
    private readonly ConcurrentDictionary<string, bool> _validParameters = new();

    public KeyExchangeService(RoomBook rooms, SessionState session)
    {
        _rooms = rooms;
        _session = session;
        _session.Changed += OnSessionChanged;
    }

    public byte[]? GetKey(Guid roomId, uint epoch) => _slots.TryGetValue(roomId, out var slot) && slot.Epoch == epoch ? slot.Key : null;

    public void Forget(Guid roomId)
    {
        if (_slots.TryRemove(roomId, out var slot)) Wipe(slot);
    }

    public async Task<KeySyncResult> SyncAsync(RoomInfo room, CancellationToken ct = default)
    {
        var roomId = Guid.Parse(room.RoomId);
        var slot = _slots.GetOrAdd(roomId, _ => new RoomKey());

        await slot.Gate.WaitAsync(ct);
        try
        {
            for (var attempt = 0; attempt < 4; attempt++)
            {
                var (result, current) = await StepAsync(roomId, slot, room, ct);
                if (result is not null) return result;
                room = current;
            }

            return new KeySyncResult(KeyStatus.Retry, "Состояние комнаты постоянно меняется, повторите позже.", room);
        }
        finally
        {
            slot.Gate.Release();
        }
    }

    private async Task<(KeySyncResult? Result, RoomInfo Room)> StepAsync(
        Guid roomId, RoomKey slot, RoomInfo room, CancellationToken ct)
    {
        if (room.State != RoomState.Open)
        {
            Wipe(slot);
            return (Done(KeyStatus.Closed, "Комната закрыта.", room), room);
        }

        var epoch = room.KeyEpoch;
        if (slot.Epoch != epoch)
        {
            Wipe(slot);
            slot.Epoch = epoch;
        }

        if (slot.Key is not null)
            return (Done(KeyStatus.Ready, "Ключ согласован.", room), room);

        if (room.Dh is null)
            return (Done(KeyStatus.Invalid, "В комнате нет параметров DH.", room), room);

        var p = DhValidation.ToBig(room.Dh.P);
        var g = DhValidation.ToBig(room.Dh.G);

        var problem = await ValidateParametersAsync(p, g);
        if (problem is not null)
            return (Done(KeyStatus.Invalid, $"Параметры DH не прошли проверку: {problem}.", room), room);

        if (slot.Algorithm is null)
        {
            if (!room.Me.DhPublic.IsEmpty)
                return (Done(KeyStatus.Lost,
                    "Секрет обмена ключами утерян (например, после перезапуска). Нажмите «Обновить ключ».", room), room);

            slot.Algorithm = new DHAlgorithm(new DHParams(p, g));
        }

        var mine = DhValidation.ToBytes(slot.Algorithm.GetPublicKey());

        if (room.Me.DhPublic.IsEmpty)
        {
            try
            {
                room = await _rooms.SubmitDhPublicAsync(roomId, epoch, mine, ct);
            }
            catch (RpcException ex) when (ex.StatusCode is StatusCode.FailedPrecondition or StatusCode.Aborted or StatusCode.AlreadyExists)
            {
                return (null, await _rooms.GetAsync(roomId, ct));
            }
        }
        else if (!room.Me.DhPublic.Equals(mine))
        {
            return (Done(KeyStatus.Lost,
                "На сервере лежит чужое значение для вашего участника. Нажмите «Обновить ключ».", room), room);
        }

        if (room.Peer.DhPublic.IsEmpty)
            return (Done(KeyStatus.WaitingForPeer, "Ждём открытое значение собеседника…", room), room);

        var peerValue = DhValidation.ToBig(room.Peer.DhPublic);
        var peerProblem = DhValidation.CheckPublicValue(peerValue, p);
        if (peerProblem is not null) return (Done(KeyStatus.Invalid, $"Обмен ключами отклонён: {peerProblem}.", room), room);

        var secret = slot.Algorithm.GetSecretKey(peerValue);
        slot.Key = slot.Algorithm.F(secret, KeySizeBytes(room.Cipher));
        slot.Algorithm = null;

        return (Done(KeyStatus.Ready, "Ключ согласован.", room), room);
    }

    private async Task<string?> ValidateParametersAsync(BigInteger p, BigInteger g)
    {
        var cacheKey = $"{p:X}:{g:X}";
        if (_validParameters.ContainsKey(cacheKey)) return null;

        var problem = await Task.Run(() => DhValidation.CheckParameters(p, g));
        if (problem is null) _validParameters[cacheKey] = true;
        return problem;
    }

    private static int KeySizeBytes(CipherSettings cipher)
        => cipher.Rc5 is { } rc5 ? (int)rc5.KeySizeBytes
            : cipher.Twofish is { } twofish ? (int)twofish.KeySizeBytes
            : throw new InvalidOperationException("Неизвестный алгоритм шифрования комнаты");

    private static KeySyncResult Done(KeyStatus status, string text, RoomInfo room) => new(status, text, room);

    private static void Wipe(RoomKey slot)
    {
        slot.Algorithm = null;
        if (slot.Key is { } key) CryptographicOperations.ZeroMemory(key);
        slot.Key = null;
    }

    private void OnSessionChanged()
    {
        if (!_session.IsAuthenticated) WipeAll();
    }

    private void WipeAll()
    {
        foreach (var slot in _slots.Values) Wipe(slot);
        _slots.Clear();
    }

    public void Dispose()
    {
        _session.Changed -= OnSessionChanged;
        WipeAll();
    }
}
