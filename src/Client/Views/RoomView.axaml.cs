using Avalonia.Controls;
using Avalonia.Threading;
using src.Client.ViewModels;

namespace src.Client.Views;

public partial class RoomView : UserControl
{
    private bool _stickToBottom = true;

    public RoomView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;

        if (this.FindControl<ScrollViewer>("MessagesScroll") is { } scroll)
            scroll.ScrollChanged += OnScrollChanged;
    }

    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (sender is not ScrollViewer scroll) return;

        if (e.ExtentDelta.Y != 0)
        {
            if (_stickToBottom) scroll.ScrollToEnd();
        }
        else
        {
            _stickToBottom = scroll.Offset.Y + scroll.Viewport.Height >= scroll.Extent.Height - 8;
        }
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (DataContext is not RoomViewModel vm) return;

        vm.Messages.CollectionChanged += (_, e) =>
        {
            if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Add &&
                e.NewStartingIndex < vm.Messages.Count - e.NewItems!.Count)
                return;

            if (vm.Messages.LastOrDefault()?.IsMine == true) _stickToBottom = true;

            if (_stickToBottom)
                Dispatcher.UIThread.Post(
                    () => this.FindControl<ScrollViewer>("MessagesScroll")?.ScrollToEnd(),
                    DispatcherPriority.Loaded);
        };
    }
}
