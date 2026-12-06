using System.Text;
using Avalonia.Threading;
using Google.Protobuf;
using src.Client.Data;
using src.Client.Infrastructure;
using src.Client.Network;
using src.Contracts;

namespace src.Client.Services;

public sealed partial class RoomConversation
{
    private const int FileFragmentBytes = 512 * 1024;
    private const int MaxFileFragments = 100_000;
    private const int MaxEarlyFragments = 64;
    private const int MaxFileNameBytes = 128;

    private sealed class IncomingFile(FragmentMessage first, string tempPath, FileTransfer transfer)
    {
        public Guid MessageId { get; } = Guid.Parse(first.MessageId);
        public string Sender { get; } = first.SenderLogin;
        public DateTime SentAtUtc { get; } = first.SentAtUtc.ToDateTime();
        public byte[] Iv { get; } = first.Iv.ToByteArray();
        public uint KeyEpoch { get; } = first.KeyEpoch;
        public string EncryptedName { get; } = first.FileName;
        public uint Total { get; } = first.Total;
        public string TempPath { get; } = tempPath;
        public FileTransfer Transfer { get; } = transfer;
        public uint Next { get; set; }
        public Dictionary<uint, byte[]> Early { get; } = [];
        public FileStream? Stream { get; set; }
        public bool Decrypting { get; set; }
        public bool AllReceived => Next == Total;
    }

    private readonly Dictionary<Guid, IncomingFile> _incoming = [];
    private readonly HashSet<Guid> _finishedFiles = [];
    private readonly List<FileTransfer> _transfers = [];

    private bool IsFileFragment(FragmentMessage fragment)
        => fragment.ContentType == MessageContentType.File
           || (fragment.Kind == FragmentKind.Abort
               && Guid.TryParse(fragment.MessageId, out var id)
               && _incoming.ContainsKey(id));

    public FileTransfer StartSendFile(string path, uint keyEpoch)
    {
        var info = new FileInfo(path);
        if (!info.Exists) throw new FileNotFoundException("Файл не найден: " + path);

        var key = _keys.GetKey(_roomId, keyEpoch)
                  ?? throw new InvalidOperationException("Ключ ещё не согласован.");

        var transfer = new FileTransfer(Guid.NewGuid(), isOutgoing: true, LimitName(info.Name))
        {
            Size = info.Length,
            SourcePath = info.FullName
        };
        _transfers.Add(transfer);
        MessageAdded?.Invoke(new ChatMessage(
            transfer.MessageId, true, _session.Login ?? "", DateTime.Now, "", Transfer: transfer));

        _ = RunSendFileAsync(transfer, info.FullName, info.Length, keyEpoch, key);
        return transfer;
    }

    private async Task RunSendFileAsync(FileTransfer transfer, string path, long size, uint epoch, byte[] key)
    {
        var ct = transfer.Cts.Token;
        var temp = TempFilePath(transfer.MessageId);
        var anySent = false;

        try
        {
            var iv = RoomCipher.GenerateIv(_cipher);
            var encryptedName = await RoomCipher.EncryptFileNameAsync(_cipher, key, iv, transfer.FileName);

            transfer.Phase = "Шифрование";
            var encryptProgress = new Progress<long>(bytes => transfer.Percent = size == 0 ? 100 : bytes * 100.0 / size);
            await RoomCipher.EncryptFileAsync(_cipher, key, iv, path, temp, encryptProgress, ct);

            var encryptedLength = new FileInfo(temp).Length;
            var total = Math.Max(1, (int)((encryptedLength + FileFragmentBytes - 1) / FileFragmentBytes));
            if (total > MaxFileFragments) throw new InvalidOperationException("Файл слишком большой.");

            transfer.Phase = "Отправка";
            transfer.Percent = 0;

            await using var input = new FileStream(
                temp, FileMode.Open, FileAccess.Read, FileShare.Read, 81920,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            var buffer = new byte[FileFragmentBytes];

            for (var i = 0; i < total; i++)
            {
                ct.ThrowIfCancellationRequested();

                var length = (int)Math.Min(FileFragmentBytes, encryptedLength - (long)i * FileFragmentBytes);
                await input.ReadExactlyAsync(buffer.AsMemory(0, length), ct);

                await _transport.SendAsync(new FragmentMessage
                {
                    MessageId = transfer.MessageId.ToString(),
                    RoomId = _roomId.ToString(),
                    Kind = FragmentKind.Data,
                    Index = (uint)i,
                    Total = (uint)total,
                    ContentType = MessageContentType.File,
                    FileName = encryptedName,
                    Iv = iv is null ? ByteString.Empty : ByteString.CopyFrom(iv),
                    KeyEpoch = epoch,
                    Payload = ByteString.CopyFrom(buffer, 0, length)
                }, ct);

                anySent = true;
                transfer.Percent = (i + 1) * 100.0 / total;
            }

            await _history.AddAsync(new StoredMessage
            {
                Id = transfer.MessageId,
                RoomId = _roomId,
                IsMine = true,
                SenderLogin = _session.Login ?? "",
                SentAtUtc = DateTime.UtcNow,
                FileName = transfer.FileName,
                FilePath = path,
                FileSize = size
            });
            transfer.Complete(path);
        }
        catch (OperationCanceledException)
        {
            if (anySent) await TryAbortAsync(transfer.MessageId);
            transfer.MarkCancelled("Отправка прервана. Её можно повторить.");
            await RecordInterruptedAsync(transfer, path);
        }
        catch (Exception ex)
        {
            if (anySent) await TryAbortAsync(transfer.MessageId);
            transfer.Fail(GrpcErrorText.Describe(ex) + " Отправку можно повторить.");
            await RecordInterruptedAsync(transfer, path);
        }
        finally
        {
            TryDelete(temp);
        }
    }

    private async Task HandleFileFragmentAsync(FragmentMessage fragment)
    {
        if (!Guid.TryParse(fragment.MessageId, out var id)) return;

        if (fragment.Kind == FragmentKind.Abort)
        {
            if (_incoming.TryGetValue(id, out var aborted))
                await DiscardIncomingAsync(aborted, "Отправитель отменил передачу.");
            return;
        }

        if (fragment.Kind != FragmentKind.Data || _finishedFiles.Contains(id)) return;
        if (fragment.Total == 0 || fragment.Total > MaxFileFragments || fragment.Index >= fragment.Total) return;

        if (!_incoming.TryGetValue(id, out var incoming))
        {
            if (await _history.ExistsAsync(id))
            {
                _finishedFiles.Add(id);
                return;
            }

            if (fragment.Index != 0)
            {
                _finishedFiles.Add(id);
                Notice($"Часть файла от {fragment.SenderLogin} потеряна: комната была закрыта на вашей стороне во время передачи.");
                return;
            }

            incoming = CreateIncoming(fragment);
            _incoming[id] = incoming;
        }
        else if (incoming.Total != fragment.Total)
        {
            return;
        }

        if (fragment.Index < incoming.Next) return;

        if (fragment.Index > incoming.Next)
        {
            if (incoming.Early.Count >= MaxEarlyFragments)
            {
                await FailIncomingAsync(incoming, "Нарушен порядок фрагментов файла.");
                return;
            }
            incoming.Early[fragment.Index] = fragment.Payload.ToByteArray();
            return;
        }

        try
        {
            await AppendAsync(incoming, fragment.Payload.ToByteArray());
            while (incoming.Early.Remove(incoming.Next, out var next))
                await AppendAsync(incoming, next);
        }
        catch (Exception ex)
        {
            await FailIncomingAsync(incoming, $"Не удалось записать принимаемый файл: {ex.Message}");
            return;
        }

        if (incoming.AllReceived) await FinishReceivingAsync(incoming);
    }

    private IncomingFile CreateIncoming(FragmentMessage first)
    {
        var id = Guid.Parse(first.MessageId);
        var transfer = new FileTransfer(id, isOutgoing: false, "Входящий файл") { Phase = "Приём" };
        var incoming = new IncomingFile(first, TempFilePath(id), transfer);

        _transfers.Add(transfer);
        transfer.Cts.Token.Register(() => Dispatcher.UIThread.Post(
            () => _ = DiscardIncomingAsync(incoming, "Приём отменён.")));

        MessageAdded?.Invoke(new ChatMessage(id, false, incoming.Sender, DateTime.Now, "", Transfer: transfer));
        return incoming;
    }

    private async Task AppendAsync(IncomingFile incoming, byte[] payload)
    {
        incoming.Stream ??= new FileStream(
            incoming.TempPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous);

        await incoming.Stream.WriteAsync(payload);
        incoming.Next++;
        incoming.Transfer.Percent = incoming.Next * 100.0 / incoming.Total;
    }

    private async Task FinishReceivingAsync(IncomingFile incoming)
    {
        if (incoming.Stream is not null)
        {
            await incoming.Stream.DisposeAsync();
            incoming.Stream = null;
        }

        await DecryptIncomingAsync(incoming);
    }
    private async Task DecryptIncomingAsync(IncomingFile incoming)
    {
        if (incoming.Decrypting) return;

        var transfer = incoming.Transfer;
        var key = _keys.GetKey(_roomId, incoming.KeyEpoch);
        if (key is null)
        {
            transfer.Phase = "Ожидание ключа";
            return;
        }

        incoming.Decrypting = true;
        var ct = transfer.Cts.Token;
        string? destination = null;

        try
        {
            var iv = incoming.Iv.Length == 0 ? null : incoming.Iv;

            string name;
            try
            {
                name = SafeFileName(await RoomCipher.DecryptFileNameAsync(_cipher, key, iv, incoming.EncryptedName));
            }
            catch (Exception)
            {
                name = "file";
            }
            transfer.FileName = name;

            destination = ReceivedFilePath(incoming.MessageId, name);
            var encryptedLength = new FileInfo(incoming.TempPath).Length;

            transfer.Phase = "Расшифровка";
            transfer.Percent = 0;
            var progress = new Progress<long>(bytes => transfer.Percent = encryptedLength == 0 ? 100 : bytes * 100.0 / encryptedLength);
            await RoomCipher.DecryptFileAsync(_cipher, key, iv, incoming.TempPath, destination, progress, ct);

            var size = new FileInfo(destination).Length;
            transfer.Size = size;

            _incoming.Remove(incoming.MessageId);
            _finishedFiles.Add(incoming.MessageId);
            TryDelete(incoming.TempPath);

            await _history.AddAsync(new StoredMessage
            {
                Id = incoming.MessageId,
                RoomId = _roomId,
                IsMine = false,
                SenderLogin = incoming.Sender,
                SentAtUtc = incoming.SentAtUtc,
                FileName = name,
                FilePath = destination,
                FileSize = size
            });
            transfer.Complete(destination);
        }
        catch (OperationCanceledException)
        {
            if (destination is not null) TryDelete(destination);
            await DiscardIncomingAsync(incoming, "Приём отменён.");
        }
        catch (Exception)
        {
            if (destination is not null) TryDelete(destination);
            await FailIncomingAsync(incoming, "Не удалось расшифровать файл (неверный ключ или повреждённые данные).");
        }
    }

    private async Task ResumeIncomingFilesAsync(uint epoch)
    {
        foreach (var incoming in _incoming.Values.Where(i => i.AllReceived && !i.Decrypting).ToList())
        {
            if (incoming.KeyEpoch == epoch)
                await DecryptIncomingAsync(incoming);
            else if (incoming.KeyEpoch < epoch)
                await FailIncomingAsync(incoming, "Ключ был обновлён раньше, чем файл удалось расшифровать.");
        }
    }

    private async Task DiscardIncomingAsync(IncomingFile incoming, string reason)
    {
        if (!_incoming.Remove(incoming.MessageId)) return;

        _finishedFiles.Add(incoming.MessageId);
        await CloseIncomingAsync(incoming);
        incoming.Transfer.MarkCancelled(reason + " Попросите собеседника отправить файл снова.");
        await RecordInterruptedAsync(incoming.Transfer, null, incoming.Sender, incoming.SentAtUtc);
    }

    private async Task FailIncomingAsync(IncomingFile incoming, string error)
    {
        _incoming.Remove(incoming.MessageId);
        _finishedFiles.Add(incoming.MessageId);
        await CloseIncomingAsync(incoming);
        incoming.Transfer.Fail(error + " Попросите собеседника отправить файл снова.");
        await RecordInterruptedAsync(incoming.Transfer, null, incoming.Sender, incoming.SentAtUtc);
    }

    private static async Task CloseIncomingAsync(IncomingFile incoming)
    {
        if (incoming.Stream is not null)
        {
            try { await incoming.Stream.DisposeAsync(); }
            catch (Exception) { }
            incoming.Stream = null;
        }
        TryDelete(incoming.TempPath);
    }

    private void CancelAllTransfers()
    {
        foreach (var transfer in _transfers.Where(t => t.IsRunning)) transfer.Cancel();
    }
    private async Task RecordInterruptedAsync(
        FileTransfer transfer, string? sourcePath, string? sender = null, DateTime? sentAtUtc = null)
    {
        try
        {
            await _history.AddAsync(new StoredMessage
            {
                Id = transfer.MessageId,
                RoomId = _roomId,
                IsMine = transfer.IsOutgoing,
                SenderLogin = sender ?? _session.Login ?? "",
                SentAtUtc = sentAtUtc ?? DateTime.UtcNow,
                FileName = transfer.FileName,
                FilePath = sourcePath,
                FileSize = transfer.Size,
                FileStatus = "interrupted"
            });
        }
        catch (Exception)
        {
        }
    }

    public async Task ForgetInterruptedAsync(Guid messageId)
    {
        try { await _history.DeleteAsync(messageId); }
        catch (Exception) {  }
    }
    private void CleanTemp()
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(AccountFolder("tmp"), "*.part")) TryDelete(file);
        }
        catch (Exception)
        {
        }
    }

    private string AccountFolder(string name)
    {
        var userId = _session.UserId ?? throw new InvalidOperationException("Нет открытого аккаунта.");
        var folder = Path.Combine(ClientPaths.AccountDirectory(userId), name);
        Directory.CreateDirectory(folder);
        return folder;
    }

    private string TempFilePath(Guid messageId) => Path.Combine(AccountFolder("tmp"), $"{messageId:N}.part");

    private string ReceivedFilePath(Guid messageId, string name)
        => Path.Combine(AccountFolder("received"), $"{messageId.ToString("N")[..8]}_{name}");

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception) { }
    }

    private static string SafeFileName(string? name)
    {
        var text = (name ?? "").Replace('\\', '/');
        text = text[(text.LastIndexOf('/') + 1)..];

        foreach (var invalid in Path.GetInvalidFileNameChars()) text = text.Replace(invalid, '_');
        text = text.Trim().Trim('.');
        if (text.Length == 0) return "file";

        if (text.Length > 100)
        {
            var extension = Path.GetExtension(text);
            if (extension.Length > 20) extension = "";
            text = text[..(100 - extension.Length)] + extension;
        }
        return text;
    }

    private static string LimitName(string name)
    {
        if (Encoding.UTF8.GetByteCount(name) <= MaxFileNameBytes) return name;

        var extension = Path.GetExtension(name);
        if (Encoding.UTF8.GetByteCount(extension) > 32) extension = "";

        var stem = Path.GetFileNameWithoutExtension(name);
        while (stem.Length > 1 && Encoding.UTF8.GetByteCount(stem + extension) > MaxFileNameBytes)
            stem = stem[..^1];

        return stem + extension;
    }
}
