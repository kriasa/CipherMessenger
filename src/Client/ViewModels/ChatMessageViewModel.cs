using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using src.Client.Services;

namespace src.Client.ViewModels;

public sealed partial class ChatMessageViewModel(ChatMessage message, Func<FileTransfer, Task>? saveCopy) : ObservableObject
{
    public string Text { get; } = message.Text;

    public bool IsMine { get; } = message.IsMine;

    public bool IsSystem { get; } = message.IsSystem;
    public FileTransfer? Transfer { get; } = message.Transfer;

    public bool IsFile => Transfer is not null;

    public string Header { get; } = message.IsSystem
        ? ""
        : $"{(message.IsMine ? "Вы" : message.Sender)}, " +
          (message.SentAtLocal.Date == DateTime.Today
              ? message.SentAtLocal.ToString("HH:mm")
              : message.SentAtLocal.ToString("dd.MM HH:mm"));

    [RelayCommand]
    private void Cancel() => Transfer?.Cancel();

    [RelayCommand]
    private Task SaveCopyAsync()
        => Transfer is not null && saveCopy is not null ? saveCopy(Transfer) : Task.CompletedTask;
}
