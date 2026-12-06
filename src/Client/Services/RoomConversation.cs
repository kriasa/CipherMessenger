using System.Text;
using Google.Protobuf;
using Grpc.Core;
using src.Client.Data;
using src.Client.Network;
using src.Contracts;

namespace src.Client.Services;

public sealed record ChatMessage(
    Guid Id, bool IsMine, string Sender, DateTime SentAtLocal, string Text, bool IsSystem = false,
    FileTransfer? Transfer = null);

public sealed class ConversationFactory(
    RoomBook rooms, FragmentTransport transport, KeyExchangeService keys, ChatHistory history, SessionState session)
{
    public RoomConversation Create(Guid roomId, CipherSettings cipher)
        => new(roomId, cipher, rooms, transport, keys, history, session);
}

public sealed partial class RoomConversation : IDisposable
{
    private const int FragmentBytes = 64 * 1024;
    public const int MaxTextBytes = 256 * 1024;

    private readonly Guid _roomId;
    private readonly CipherSettings _cipher;
    private readonly RoomBook _rooms;
    private readonly FragmentTransport _transport;
    private readonly KeyExchangeService _keys;
    private readonly ChatHistory _history;
    private readonly SessionState _session;

    private readonly IncomingAssembler _assembler = new();
    private readonly List<AssembledMessage> _waitingForKey = [];
    private readonly CancellationTokenSource _cts = new();

    public RoomConversation(
        Guid roomId, CipherSettings cipher, RoomBook rooms, FragmentTransport transport,
        KeyExchangeService keys, ChatHistory history, SessionState session)
    {
        _roomId = roomId;
        _cipher = cipher;
        _rooms = rooms;
        _transport = transport;
        _keys = keys;
        _history = history;
        _session = session;
    }

    public event Action<ChatMessage>? MessageAdded;
    public event Action<bool>? LinkChanged;
    public event Action<string>? Closed;

    public async Task<IReadOnlyList<ChatMessage>> LoadHistoryAsync(CancellationToken ct = default)
        => (await _history.LoadAsync(_roomId, ct: ct)).Select(ToChat).ToList();

    public void Start() => _ = ReceiveLoopAsync(_cts.Token);

    public async Task SendTextAsync(uint keyEpoch, string text, CancellationToken ct = default)
    {
        var key = _keys.GetKey(_roomId, keyEpoch)
                  ?? throw new InvalidOperationException("Ключ ещё не согласован.");

        var plain = Encoding.UTF8.GetBytes(text);
        if (plain.Length == 0) return;
        if (plain.Length > MaxTextBytes)
            throw new InvalidOperationException($"Сообщение слишком длинное (не более {MaxTextBytes / 1024} КБ).");

        var iv = RoomCipher.GenerateIv(_cipher);
        var encrypted = await RoomCipher.EncryptAsync(_cipher, key, iv, plain);

        var messageId = Guid.NewGuid();
        var total = (encrypted.Length + FragmentBytes - 1) / FragmentBytes;

        try
        {
            for (var i = 0; i < total; i++)
            {
                var length = Math.Min(FragmentBytes, encrypted.Length - i * FragmentBytes);
                await _transport.SendAsync(new FragmentMessage
                {
                    MessageId = messageId.ToString(),
                    RoomId = _roomId.ToString(),
                    Kind = FragmentKind.Data,
                    Index = (uint)i,
                    Total = (uint)total,
                    ContentType = MessageContentType.Text,
                    Iv = iv is null ? ByteString.Empty : ByteString.CopyFrom(iv),
                    KeyEpoch = keyEpoch,
                    Payload = ByteString.CopyFrom(encrypted.AsSpan(i * FragmentBytes, length))
                }, ct);
            }
        }
        catch
        {
            await TryAbortAsync(messageId);
            throw;
        }

        var stored = new StoredMessage
        {
            Id = messageId,
            RoomId = _roomId,
            IsMine = true,
            SenderLogin = _session.Login ?? "",
            SentAtUtc = DateTime.UtcNow,
            Text = text
        };
        await _history.AddAsync(stored);
        MessageAdded?.Invoke(ToChat(stored));
    }

    public async Task NotifyKeyReadyAsync(uint epoch)
    {
        if (_waitingForKey.Count > 0)
        {
            var waiting = _waitingForKey.ToList();
            _waitingForKey.Clear();

            foreach (var message in waiting)
            {
                if (message.KeyEpoch == epoch)
                    await ProcessAsync(message);
                else if (message.KeyEpoch < epoch)
                    Notice($"Сообщение от {message.SenderLogin} не расшифровано: ключ был обновлён раньше, чем оно пришло.");
                else
                    _waitingForKey.Add(message);
            }
        }

        await ResumeIncomingFilesAsync(epoch);
    }

    private async Task ReceiveLoopAsync(CancellationToken ct)
    {
        var delay = TimeSpan.FromSeconds(1);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                await _rooms.JoinAsync(_roomId, ct);

                using var call = _transport.Receive(_roomId, ct);
                LinkChanged?.Invoke(true);

                await foreach (var fragment in call.ResponseStream.ReadAllAsync(ct))
                {
                    delay = TimeSpan.FromSeconds(1);
                    await HandleAsync(fragment);
                }
                var room = await _rooms.GetAsync(_roomId, ct);
                if (room.State != RoomState.Open)
                {
                    Closed?.Invoke("Комната закрыта.");
                    return;
                }
            }
            catch (Exception) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (RpcException ex) when (ex.StatusCode is StatusCode.FailedPrecondition or StatusCode.NotFound)
            {
                Closed?.Invoke("Комната закрыта или недоступна.");
                return;
            }
            catch (RpcException ex) when (ex.StatusCode == StatusCode.Unauthenticated)
            {
                return;
            }
            catch (Exception)
            {
            }

            LinkChanged?.Invoke(false);

            try { await Task.Delay(delay, ct); }
            catch (OperationCanceledException) { return; }

            delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 10));
        }
    }

    private async Task HandleAsync(FragmentMessage fragment)
    {
        try
        {
            if (fragment.RoomId != _roomId.ToString()) return;

            if (IsFileFragment(fragment))
            {
                await HandleFileFragmentAsync(fragment);
                return;
            }

            var message = _assembler.Add(fragment);
            if (message is not null) await ProcessAsync(message);
        }
        catch (Exception ex)
        {
            Notice($"Ошибка обработки входящего сообщения: {ex.Message}");
        }
    }

    private async Task ProcessAsync(AssembledMessage message)
    {
        if (message.ContentType != MessageContentType.Text) return;

        var key = _keys.GetKey(_roomId, message.KeyEpoch);
        if (key is null)
        {
            _waitingForKey.Add(message);
            return;
        }

        string text;
        try
        {
            var iv = message.Iv.Length == 0 ? null : message.Iv;
            var plain = await RoomCipher.DecryptAsync(_cipher, key, iv, message.Ciphertext);
            text = Encoding.UTF8.GetString(plain);
        }
        catch (Exception)
        {
            Notice($"Не удалось расшифровать сообщение от {message.SenderLogin}.");
            return;
        }

        var stored = new StoredMessage
        {
            Id = message.MessageId,
            RoomId = _roomId,
            IsMine = false,
            SenderLogin = message.SenderLogin,
            SentAtUtc = message.SentAtUtc,
            Text = text
        };

        if (await _history.AddAsync(stored)) MessageAdded?.Invoke(ToChat(stored));
    }

    private async Task TryAbortAsync(Guid messageId)
    {
        try
        {
            await _transport.SendAsync(new FragmentMessage
            {
                MessageId = messageId.ToString(),
                RoomId = _roomId.ToString(),
                Kind = FragmentKind.Abort
            });
        }
        catch (Exception)
        {
        }
    }

    private void Notice(string text)
        => MessageAdded?.Invoke(new ChatMessage(Guid.NewGuid(), false, "", DateTime.Now, text, IsSystem: true));

    private static ChatMessage ToChat(StoredMessage m)
    {
        var time = DateTime.SpecifyKind(m.SentAtUtc, DateTimeKind.Utc).ToLocalTime();

        return m.FileName is null
            ? new ChatMessage(m.Id, m.IsMine, m.SenderLogin, time, m.Text)
            : new ChatMessage(m.Id, m.IsMine, m.SenderLogin, time, "",
                Transfer: FileTransfer.Completed(m.Id, m.IsMine, m.FileName, m.FileSize, m.FilePath));
    }

    public void Dispose()
    {
        _cts.Cancel();
        CancelAllTransfers();
    }
}
