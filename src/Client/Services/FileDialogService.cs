using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;

namespace src.Client.Services;

public sealed class FileDialogService
{
    private static TopLevel? Owner
        => (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;

    public async Task<string?> PickFileAsync()
    {
        var owner = Owner ?? throw new InvalidOperationException("Нет окна для диалога");

        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Выберите файл для отправки",
            AllowMultiple = false
        });

        return files.Count == 0 ? null : files[0].TryGetLocalPath();
    }

    public async Task<string?> PickSavePathAsync(string suggestedName)
    {
        var owner = Owner ?? throw new InvalidOperationException("Нет окна для диалога");

        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Сохранить копию файла",
            SuggestedFileName = suggestedName
        });

        return file?.TryGetLocalPath();
    }
}
