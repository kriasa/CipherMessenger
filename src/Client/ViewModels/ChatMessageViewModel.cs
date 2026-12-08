using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using src.Client.Services;

namespace src.Client.ViewModels;

public sealed partial class ChatMessageViewModel : ObservableObject
{
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp"
    };

    private const long MaxPreviewBytes = 64L * 1024 * 1024;
    private const int PreviewWidth = 360;

    private readonly Func<FileTransfer, Task>? _saveCopy;
    private readonly Func<ChatMessageViewModel, Task>? _retry;
    private bool _previewTried;

    public ChatMessageViewModel(
        ChatMessage message, Func<FileTransfer, Task>? saveCopy, Func<ChatMessageViewModel, Task>? retry = null)
    {
        _saveCopy = saveCopy;
        _retry = retry;

        Text = message.Text;
        IsMine = message.IsMine;
        IsSystem = message.IsSystem;
        Transfer = message.Transfer;
        Header = message.IsSystem
            ? ""
            : message.SentAtLocal.Date == DateTime.Today
                ? message.SentAtLocal.ToString("HH:mm")
                : message.SentAtLocal.ToString("dd.MM HH:mm");

        if (Transfer is not null)
        {
            Transfer.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(FileTransfer.State) or nameof(FileTransfer.LocalPath)
                    or nameof(FileTransfer.FileName))
                    _ = TryLoadPreviewAsync();
            };
            _ = TryLoadPreviewAsync();
        }
    }

    public string Text { get; }
    public bool IsMine { get; }
    public bool IsSystem { get; }
    public FileTransfer? Transfer { get; }
    public bool IsFile => Transfer is not null;
    public string Header { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPreview))]
    [NotifyPropertyChangedFor(nameof(ShowFileInfo))]
    private Bitmap? _preview;

    public bool HasPreview => Preview is not null;
    public bool ShowFileInfo => !HasPreview;

    private async Task TryLoadPreviewAsync()
    {
        if (_previewTried || Transfer is not { State: TransferState.Done, LocalPath: { } path }) return;
        if (!ImageExtensions.Contains(Path.GetExtension(Transfer.FileName)) &&
            !ImageExtensions.Contains(Path.GetExtension(path))) return;

        _previewTried = true;

        try
        {
            var bitmap = await Task.Run(() =>
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length == 0 || info.Length > MaxPreviewBytes) return null;

                using var stream = File.OpenRead(path);
                return Bitmap.DecodeToWidth(stream, PreviewWidth);
            });

            Preview = bitmap;
        }
        catch (Exception)
        {
        }
    }

    [RelayCommand]
    private void Cancel() => Transfer?.Cancel();

    [RelayCommand]
    private Task RetryAsync() => _retry is not null ? _retry(this) : Task.CompletedTask;

    [RelayCommand]
    private Task SaveCopyAsync()
        => Transfer is not null && _saveCopy is not null ? _saveCopy(Transfer) : Task.CompletedTask;
}
