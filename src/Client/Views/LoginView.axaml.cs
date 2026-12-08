using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using src.Client.ViewModels;

namespace src.Client.Views;

public partial class LoginView : UserControl
{
    public LoginView()
    {
        InitializeComponent();

        LoginBox.GotFocus += (_, _) => (DataContext as LoginViewModel)?.OpenSuggestions();
        LoginBox.PointerPressed += (_, _) => (DataContext as LoginViewModel)?.OpenSuggestions();
        LoginBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && DataContext is LoginViewModel vm) vm.IsSuggestOpen = false;
            else if (e.Key == Key.Down && DataContext is LoginViewModel open) open.OpenSuggestions();
        };

        LoginBox.LostFocus += (_, _) =>
        {
            if (DataContext is LoginViewModel vm) vm.IsSuggestOpen = false;
        };

        PasswordBox.GotFocus += (_, _) =>
        {
            if (DataContext is LoginViewModel vm) vm.IsSuggestOpen = false;
        };

        SuggestList.AddHandler(PointerPressedEvent, OnSuggestionPressed, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    private void OnSuggestionPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not LoginViewModel vm) return;

        for (var element = e.Source as StyledElement; element is not null && element != SuggestList; element = element.Parent as StyledElement)
        {
            if (element.DataContext is not string login) continue;

            vm.PickSuggestion(login);
            LoginBox.Text = login;
            PasswordBox.Focus();
            e.Handled = true;
            return;
        }
    }
}
