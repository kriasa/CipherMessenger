using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using src.Contracts;

namespace src.Client.ViewModels;

/// <summary>Строка списка контактов или запросов; действия передаются странице-владельцу.</summary>
public sealed partial class ContactRowViewModel(ContactInfo info, MainViewModel owner) : ObservableObject
{
    public Guid UserId { get; } = Guid.Parse(info.UserId);

    public string Login { get; } = info.Login;

    public string Since { get; } = info.SinceUtc.ToDateTime().ToLocalTime().ToString("g");

    [RelayCommand]
    private Task AcceptAsync() => owner.RespondAsync(UserId, accept: true);

    [RelayCommand]
    private Task DeclineAsync() => owner.RespondAsync(UserId, accept: false);

    /// <summary>Удаляет контакт или отменяет свой исходящий запрос.</summary>
    [RelayCommand]
    private Task RemoveAsync() => owner.RemoveAsync(UserId);
}
