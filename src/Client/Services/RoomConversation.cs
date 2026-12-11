using System.Text;
using Google.Protobuf;
using Grpc.Core;
using src.Client.Data;
using src.Client.Network;
using src.Contracts;

namespace src.Client.Services;

/// <summary>Строка чата для показа: сообщение или служебная запись.</summary>
public sealed record ChatMessage(
    Guid Id, bool IsMine, DateTime SentAtLocal, string Text, bool IsSystem = false,
    FileTransfer? Transfer = null);

/// <summary>Создаёт <see cref="RoomConversation"/> для открытой комнаты.</summary>
public sealed class ConversationFactory(
    RoomBook rooms, FragmentTransport transport, KeyExchangeService keys, ChatHistory history, SessionState session)
{
    public RoomConversation Create(Guid roomId, CipherSettings cipher)
        => new(roomId, cipher, rooms, transport, keys, history, session);
}

/// <summary>
/// Переписка в одной комнате: приём фрагментов (с автопереподключением), сборка и расшифровка сообщений,
/// шифрование и отправка текста, локальная история. События вызываются в потоке интерфейса, потому что цикл приёма
/// запускается из него и продолжается в его контексте.
/// </summary>
public sealed partial class RoomConversation : IDisposable
{
    private const int FragmentBytes = 64 * 1024;
    public const int HistoryPageSize = 100;
    public const int MaxTextBytes = 4 * 1024 * 1024;

    /// <summary>Длинный текст режется на сообщения не длиннее этого числа символов (до 192 КБ в UTF-8).</summary>
    public const int MaxPartChars = 64 * 1024;

    /// <summary>
    /// Режет длинный текст на части для отдельных сообщений, как это делает Telegram: по возможности на границе строки
    /// или слова, не разрывая суррогатные пары. Склейка частей даёт исходный текст без потерь.
    /// </summary>
    public static IReadOnlyList<string> SplitText(string text)
    {
        var parts = new List<string>();
        var start = 0;

        while (start < text.Length)
        {
            var end = Math.Min(start + MaxPartChars, text.Length);

            if (end < text.Length)
            {
                // Ищем место разреза в последней четверти части: сначала перевод строки, затем пробел.
                var from = end - MaxPartChars / 4;
                var cut = text.LastIndexOf('\n', end - 1, end - from);
                if (cut < 0) cut = text.LastIndexOf(' ', end - 1, end - from);
                if (cut >= from) end = cut + 1;
                else if (char.IsHighSurrogate(text[end - 1])) end--;
            }

            parts.Add(text[start..end]);
            start = end;
        }

        return parts;
    }

    private readonly Guid _roomId;
    private readonly CipherSettings _cipher;
    private readonly RoomBook _rooms;
    private readonly FragmentTransport _transport;
    private readonly KeyExchangeService _keys;
    private readonly ChatHistory _history;
    private readonly SessionState _session;

    private readonly IncomingAssembler _assembler = new();
    private readonly SemaphoreSlim _pendingGate = new(1, 1);
    private readonly Dictionary<Guid, AssembledMessage> _waiting = [];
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

    /// <summary>true — поток приёма открыт, false — идёт переподключение.</summary>
    public event Action<bool>? LinkChanged;

    /// <summary>Комната закрыта или недоступна: приём остановлен.</summary>
    public event Action<string>? Closed;

    /// <summary>Страница истории: последние сообщения или, если задано время, предшествующие ему.</summary>
    public async Task<IReadOnlyList<ChatMessage>> LoadHistoryAsync(
        DateTime? beforeLocal = null, int limit = HistoryPageSize, CancellationToken ct = default)
        => (await _history.LoadAsync(_roomId, limit, beforeLocal?.ToUniversalTime(), ct)).Select(ToChat).ToList();

    public void Start()
    {
        CleanTemp();
        _ = ReceiveLoopAsync(_cts.Token);
    }

    public async Task SendTextAsync(uint keyEpoch, string text, CancellationToken ct = default)
    {
        var key = _keys.GetKey(_roomId, keyEpoch)
                  ?? throw new InvalidOperationException("Ключ ещё не согласован.");

        var plain = Encoding.UTF8.GetBytes(text);
        if (plain.Length == 0) return;
        if (plain.Length > MaxTextBytes)
            throw new InvalidOperationException($"Сообщение слишком длинное (не более {MaxTextBytes / 1024 / 1024} МБ; для больших данных отправьте файл).");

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
            SentAtUtc = DateTime.UtcNow,
            Text = text
        };
        await _history.AddAsync(stored);
        MessageAdded?.Invoke(ToChat(stored));
    }

    /// <summary>
    /// Вызывается после каждой синхронизации ключа: расшифровывает ожидавшие в памяти сообщения, для эпохи которых ключ
    /// уже есть, и отбрасывает те, ключ которых уже не появится (эпоха старее текущей, а ключа нет).
    /// </summary>
    public async Task ProcessPendingAsync(uint currentEpoch)
    {
        await _pendingGate.WaitAsync();
        try
        {
            foreach (var message in _waiting.Values.OrderBy(m => m.SentAtUtc).ToList())
            {
                var key = _keys.GetKey(_roomId, message.KeyEpoch);
                if (key is not null)
                {
                    _waiting.Remove(message.MessageId);
                    await DecryptWaitingAsync(message, key);
                }
                else if (message.KeyEpoch < currentEpoch)
                {
                    _waiting.Remove(message.MessageId);
                    Notice($"Сообщение от {message.SenderLogin} не расшифровано: ключ был обновлён раньше, чем оно было прочитано.");
                }
            }

            await ResumeIncomingFilesAsync(currentEpoch);
        }
        finally
        {
            _pendingGate.Release();
        }
    }

    private async Task DecryptWaitingAsync(AssembledMessage message, byte[] key)
    {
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
            SentAtUtc = message.SentAtUtc,
            Text = text
        };
        if (await _history.AddAsync(stored)) MessageAdded?.Invoke(ToChat(stored));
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

        if (await _history.ExistsAsync(message.MessageId)) return;

        await _pendingGate.WaitAsync();
        try { _waiting[message.MessageId] = message; }
        finally { _pendingGate.Release(); }

        if (_keys.GetKey(_roomId, message.KeyEpoch) is not null)
            await ProcessPendingAsync(message.KeyEpoch);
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
        => MessageAdded?.Invoke(new ChatMessage(Guid.NewGuid(), false, DateTime.Now, text, IsSystem: true));

    private static ChatMessage ToChat(StoredMessage m)
    {
        var time = DateTime.SpecifyKind(m.SentAtUtc, DateTimeKind.Utc).ToLocalTime();

        if (m.FileName is null) return new ChatMessage(m.Id, m.IsMine, time, m.Text);

        var transfer = m.FileStatus == "interrupted"
            ? FileTransfer.Interrupted(m.Id, m.IsMine, m.FileName, m.FileSize, m.FilePath)
            : FileTransfer.Completed(m.Id, m.IsMine, m.FileName, m.FileSize, m.FilePath);
        return new ChatMessage(m.Id, m.IsMine, time, "", Transfer: transfer);
    }

    public void Dispose()
    {
        _cts.Cancel();
        CancelAllTransfers();
        _pendingGate.Dispose();
    }
}
