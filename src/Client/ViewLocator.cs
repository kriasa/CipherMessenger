using Avalonia.Controls;
using Avalonia.Controls.Templates;
using src.Client.ViewModels;

namespace src.Client;

public sealed class ViewLocator : IDataTemplate
{
    public Control? Build(object? param)
    {
        if (param is null) return null;

        var name = param.GetType().FullName!.Replace("ViewModel", "View");
        var type = Type.GetType(name);

        return type is not null ? (Control)Activator.CreateInstance(type)! : new TextBlock { Text = "Не найдено представление: " + name };
    }

    public bool Match(object? data) => data is ViewModelBase;
}
