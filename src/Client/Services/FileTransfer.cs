using CommunityToolkit.Mvvm.ComponentModel;

namespace src.Client.Services;

public enum TransferState
{
    Running,
    Done,
    Failed,
    Cancelled
}

public sealed partial class FileTransfer(Guid messageId, bool isOutgoing, string fileName) : ObservableObject
{
    public Guid MessageId { get; } = messageId;

    public bool IsOutgoing { get; } = isOutgoing;

    public CancellationTokenSource Cts { get; } = new();

    [ObservableProperty] private string _fileName = fileName;

    [ObservableProperty] private long? _size;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    private string _phase = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    private double _percent;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    [NotifyPropertyChangedFor(nameof(IsRunning))]
    [NotifyPropertyChangedFor(nameof(CanSaveCopy))]
    [NotifyPropertyChangedFor(nameof(CanRetry))]
    private TransferState _state = TransferState.Running;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    private string _error = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    [NotifyPropertyChangedFor(nameof(CanSaveCopy))]
    private string? _localPath;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRetry))]
    private string? _sourcePath;

    public bool CanRetry => IsOutgoing
                            && (State is TransferState.Failed or TransferState.Cancelled)
                            && SourcePath is not null && File.Exists(SourcePath);

    public bool IsRunning => State == TransferState.Running;

    public bool CanSaveCopy => State == TransferState.Done && !IsOutgoing && LocalPath is not null;

    public string StatusText => State switch
    {
        TransferState.Running => $"{Phase}… {Percent:0}%",
        TransferState.Done when IsOutgoing => $"Отправлено ({FormatSize(Size)})",
        TransferState.Done when LocalPath is null => "Файл больше не доступен на этом компьютере",
        TransferState.Done => $"Получено ({FormatSize(Size)}): {LocalPath}",
        TransferState.Cancelled => Error.Length > 0 ? Error : "Отменено",
        _ => $"Ошибка: {Error}"
    };

    public void Cancel() => Cts.Cancel();

    public void Complete(string? localPath)
    {
        LocalPath = localPath;
        Percent = 100;
        State = TransferState.Done;
    }

    public void Fail(string error)
    {
        Error = error;
        State = TransferState.Failed;
    }

    public void MarkCancelled(string? reason = null)
    {
        Error = reason ?? "";
        State = TransferState.Cancelled;
    }

    public static FileTransfer Completed(Guid messageId, bool isOutgoing, string fileName, long? size, string? path)
    {
        var exists = path is not null && File.Exists(path);
        return new FileTransfer(messageId, isOutgoing, fileName)
        {
            Size = size,
            LocalPath = exists ? path : null,
            State = TransferState.Done,
            Percent = 100
        };
    }

    public static FileTransfer Interrupted(Guid messageId, bool isOutgoing, string fileName, long? size, string? sourcePath)
        => new(messageId, isOutgoing, fileName)
        {
            Size = size,
            SourcePath = isOutgoing ? sourcePath : null,
            Error = isOutgoing
                ? "Отправка была прервана."
                : "Приём прерван. Попросите собеседника отправить файл снова.",
            State = TransferState.Cancelled
        };

    public static string FormatSize(long? bytes)
    {
        if (bytes is not { } b) return "размер неизвестен";
        string[] units = ["Б", "КБ", "МБ", "ГБ"];
        var value = (double)b;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return unit == 0 ? $"{b} Б" : $"{value:0.#} {units[unit]}";
    }
}
