using Avalonia.Controls;
using Avalonia.Threading;
using src.Client.ViewModels;

namespace src.Client.Views;

public partial class RoomView : UserControl
{
    public RoomView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (DataContext is not RoomViewModel vm) return;

        vm.Messages.CollectionChanged += (_, _) => Dispatcher.UIThread.Post(
            () => this.FindControl<ScrollViewer>("MessagesScroll")?.ScrollToEnd(),
            DispatcherPriority.Background);
    }
}
