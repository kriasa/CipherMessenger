namespace src.Client.ViewModels;

public sealed class OptionItem<T>(string name, T value)
{
    public string Name { get; } = name;

    public T Value { get; } = value;

    public override string ToString() => Name;
}
