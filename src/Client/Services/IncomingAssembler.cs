using src.Contracts;

namespace src.Client.Services;

public sealed record AssembledMessage(
    Guid MessageId,
    string SenderLogin,
    DateTime SentAtUtc,
    MessageContentType ContentType,
    string FileName,
    byte[] Iv,
    uint KeyEpoch,
    byte[] Ciphertext);

public sealed class IncomingAssembler
{
    private const int MaxFragmentsPerMessage = 4096;
    private const int RememberedCompleted = 2000;

    private sealed class Partial(FragmentMessage first)
    {
        public readonly uint Total = first.Total;
        public readonly string Sender = first.SenderLogin;
        public readonly DateTime SentAtUtc = first.SentAtUtc.ToDateTime();
        public readonly MessageContentType ContentType = first.ContentType;
        public readonly string FileName = first.FileName;
        public readonly byte[] Iv = first.Iv.ToByteArray();
        public readonly uint KeyEpoch = first.KeyEpoch;
        public readonly byte[]?[] Parts = new byte[first.Total][];
        public int Count;
    }

    private readonly Dictionary<Guid, Partial> _partial = [];
    private readonly HashSet<Guid> _completed = [];
    private readonly Queue<Guid> _completedOrder = new();

    public AssembledMessage? Add(FragmentMessage fragment)
    {
        if (!Guid.TryParse(fragment.MessageId, out var id)) return null;

        if (fragment.Kind == FragmentKind.Abort)
        {
            _partial.Remove(id);
            return null;
        }

        if (fragment.Kind != FragmentKind.Data || _completed.Contains(id)) return null;
        if (fragment.Total == 0 || fragment.Total > MaxFragmentsPerMessage || fragment.Index >= fragment.Total) return null;

        if (!_partial.TryGetValue(id, out var entry))
        {
            entry = new Partial(fragment);
            _partial[id] = entry;
        }
        else if (entry.Total != fragment.Total)
        {
            return null;
        }

        if (entry.Parts[fragment.Index] is not null) return null;

        entry.Parts[fragment.Index] = fragment.Payload.ToByteArray();
        entry.Count++;
        if (entry.Count < entry.Total) return null;

        _partial.Remove(id);
        Remember(id);

        var length = entry.Parts.Sum(p => p!.Length);
        var ciphertext = new byte[length];
        var offset = 0;
        foreach (var part in entry.Parts)
        {
            Buffer.BlockCopy(part!, 0, ciphertext, offset, part!.Length);
            offset += part.Length;
        }

        return new AssembledMessage(
            id, entry.Sender, entry.SentAtUtc, entry.ContentType, entry.FileName,
            entry.Iv, entry.KeyEpoch, ciphertext);
    }

    private void Remember(Guid id)
    {
        _completed.Add(id);
        _completedOrder.Enqueue(id);
        while (_completedOrder.Count > RememberedCompleted)
            _completed.Remove(_completedOrder.Dequeue());
    }
}
