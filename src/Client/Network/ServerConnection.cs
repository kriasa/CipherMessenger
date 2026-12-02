using Grpc.Core;
using Grpc.Core.Interceptors;
using Grpc.Net.Client;

namespace src.Client.Network;

public sealed class ServerConnection(SessionState session) : IDisposable
{
    public const string DefaultAddress = "http://127.0.0.1:5000";

    private readonly object _gate = new();
    private GrpcChannel? _channel;
    private CallInvoker? _invoker;

    public string Address { get; private set; } = DefaultAddress;

    public event Action? Changed;

    public static bool TryNormalize(string? text, out string address)
    {
        address = "";
        if (!Uri.TryCreate(text?.Trim(), UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return false;

        address = uri.GetLeftPart(UriPartial.Authority);
        return true;
    }

    public void Reconfigure(string address)
    {
        lock (_gate)
        {
            _channel?.Dispose();
            _channel = null;
            _invoker = null;
            Address = address;
        }
        Changed?.Invoke();
    }

    public TClient Client<TClient>() where TClient : ClientBase<TClient> => (TClient)Activator.CreateInstance(typeof(TClient), GetInvoker())!;

    private CallInvoker GetInvoker()
    {
        lock (_gate)
        {
            if (_invoker is not null) return _invoker;

            var handler = new SocketsHttpHandler
            {
                EnableMultipleHttp2Connections = true,
                KeepAlivePingDelay = TimeSpan.FromSeconds(30),
                KeepAlivePingTimeout = TimeSpan.FromSeconds(15),
                KeepAlivePingPolicy = HttpKeepAlivePingPolicy.Always,
                PooledConnectionIdleTimeout = Timeout.InfiniteTimeSpan,
                ConnectTimeout = TimeSpan.FromSeconds(5)
            };

            _channel = GrpcChannel.ForAddress(Address, new GrpcChannelOptions { HttpHandler = handler });
            _invoker = _channel.Intercept(new AuthHeaderInterceptor(session));
            return _invoker;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _channel?.Dispose();
            _channel = null;
            _invoker = null;
        }
    }
}
