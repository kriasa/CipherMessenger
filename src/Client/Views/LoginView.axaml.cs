using Avalonia.Controls;
using Avalonia.Input;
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

        PasswordBox.GotFocus += (_, _) =>
        {
            if (DataContext is LoginViewModel vm) vm.IsSuggestOpen = false;
        };

        SuggestList.SelectionChanged += (_, _) =>
        {
            if (SuggestList.SelectedItem is not string login || DataContext is not LoginViewModel vm) return;

            vm.PickSuggestion(login);
            SuggestList.SelectedItem = null;
            PasswordBox.Focus();
        };
    }
}
