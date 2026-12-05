using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using src.Client.Navigation;
using src.Client.Network;
using src.Client.Services;
using src.Contracts;
using src.Crypto.DH;

namespace src.Client.ViewModels;

public enum CipherAlgorithm
{
    Rc5,
    Twofish
}

public sealed partial class CreateRoomViewModel : ViewModelBase, IDisposable
{
    private readonly Guid _peerId;
    private readonly RoomBook _rooms;
    private readonly NavigationService _navigation;
    private bool _disposed;

    public CreateRoomViewModel(Guid peerId, string peerLogin, RoomBook rooms, NavigationService navigation)
    {
        _peerId = peerId;
        _rooms = rooms;
        _navigation = navigation;
        PeerLogin = peerLogin;

        Algorithms =
        [
            new("RC5", CipherAlgorithm.Rc5),
            new("Twofish", CipherAlgorithm.Twofish)
        ];
        Modes =
        [
            new("ECB", RoomCipherMode.Ecb),
            new("CBC", RoomCipherMode.Cbc),
            new("PCBC", RoomCipherMode.Pcbc),
            new("CFB", RoomCipherMode.Cfb),
            new("OFB", RoomCipherMode.Ofb),
            new("CTR", RoomCipherMode.Ctr),
            new("Random Delta", RoomCipherMode.RandomDelta)
        ];
        Paddings =
        [
            new("PKCS7", RoomPaddingMode.Pkcs7),
            new("ANSI X9.23", RoomPaddingMode.AnsiX923),
            new("ISO 10126", RoomPaddingMode.Iso10126),
            new("Zeros", RoomPaddingMode.Zeros)
        ];
        WordSizes = [new("16 бит", 16), new("32 бита", 32), new("64 бита", 64)];
        TwofishKeySizes = [new("128 бит (16 байт)", 16), new("192 бита (24 байта)", 24), new("256 бит (32 байта)", 32)];

        _selectedAlgorithm = Algorithms[0];
        _selectedMode = Modes[1];
        _selectedPadding = Paddings[0];
        _selectedWordSize = WordSizes[1];
        _selectedTwofishKeySize = TwofishKeySizes[0];
    }

    public string PeerLogin { get; }

    public IReadOnlyList<OptionItem<CipherAlgorithm>> Algorithms { get; }
    public IReadOnlyList<OptionItem<RoomCipherMode>> Modes { get; }
    public IReadOnlyList<OptionItem<RoomPaddingMode>> Paddings { get; }
    public IReadOnlyList<OptionItem<int>> WordSizes { get; }
    public IReadOnlyList<OptionItem<int>> TwofishKeySizes { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRc5))]
    [NotifyPropertyChangedFor(nameof(IsTwofish))]
    private OptionItem<CipherAlgorithm> _selectedAlgorithm;

    [ObservableProperty] private OptionItem<RoomCipherMode> _selectedMode;
    [ObservableProperty] private OptionItem<RoomPaddingMode> _selectedPadding;
    [ObservableProperty] private OptionItem<int> _selectedWordSize;
    [ObservableProperty] private OptionItem<int> _selectedTwofishKeySize;

    [ObservableProperty] private string _roundsText = "12";
    [ObservableProperty] private string _rc5KeySizeText = "16";

    public bool IsRc5 => SelectedAlgorithm.Value == CipherAlgorithm.Rc5;
    public bool IsTwofish => SelectedAlgorithm.Value == CipherAlgorithm.Twofish;

    [ObservableProperty] private string _message = "";
    [ObservableProperty] private bool _isError;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    private bool _isBusy;

    private bool CanCreate() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private async Task CreateAsync()
    {
        var settings = BuildSettings(out var problem);
        if (settings is null)
        {
            Show(problem!, isError: true);
            return;
        }

        IsBusy = true;
        try
        {
            Show("Подбор параметров DH (простое число 1024 бита). Это может занять до минуты…", isError: false);

            var parameters = await Task.Run(() => DHParameterGenerator.GetParams());
            if (_disposed) return;

            var dh = new RoomDhParameters
            {
                P = DhValidation.ToBytes(parameters.P),
                G = DhValidation.ToBytes(parameters.G)
            };

            var room = await _rooms.CreateAsync(_peerId, settings, dh);
            if (_disposed) return;

            _navigation.NavigateWith<RoomViewModel>(Guid.Parse(room.RoomId));
        }
        catch (Exception ex)
        {
            if (!_disposed) Show(GrpcErrorText.Describe(ex), isError: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Back() => _navigation.NavigateTo<MainViewModel>();

    private CipherSettings? BuildSettings(out string? problem)
    {
        problem = null;
        var settings = new CipherSettings { Mode = SelectedMode.Value, Padding = SelectedPadding.Value };

        if (IsRc5)
        {
            if (!int.TryParse(RoundsText.Trim(), out var rounds) || rounds is < 1 or > 255)
            {
                problem = "Число раундов RC5: целое от 1 до 255.";
                return null;
            }
            if (!int.TryParse(Rc5KeySizeText.Trim(), out var keySize) || keySize is < 1 or > 255)
            {
                problem = "Длина ключа RC5: целое от 1 до 255 байт.";
                return null;
            }

            settings.Rc5 = new Rc5Settings
            {
                WordSizeBits = (uint)SelectedWordSize.Value,
                Rounds = (uint)rounds,
                KeySizeBytes = (uint)keySize
            };
        }
        else
        {
            settings.Twofish = new TwofishSettings { KeySizeBytes = (uint)SelectedTwofishKeySize.Value };
        }

        return settings;
    }

    private void Show(string text, bool isError)
    {
        Message = text;
        IsError = isError;
    }

    public void Dispose() => _disposed = true;
}
