using src.Client.Services;

namespace src.Client.ViewModels;

public sealed class ChatMessageViewModel(ChatMessage message)
{
    public string Text { get; } = message.Text;

    public bool IsMine { get; } = message.IsMine;

    public bool IsSystem { get; } = message.IsSystem;

    public string Header { get; } = message.IsSystem
        ? ""
        : $"{(message.IsMine ? "Вы" : message.Sender)}, " +
          (message.SentAtLocal.Date == DateTime.Today
              ? message.SentAtLocal.ToString("HH:mm")
              : message.SentAtLocal.ToString("dd.MM HH:mm"));
}
