using Avalonia.Threading;
using Grpc.Core;
using src.Client.Network;
using src.Contracts;

namespace src.Client.Services;

public sealed class EventStreamService : IDisposable
{
    private static readonly TimeSpan MaxDelay = TimeSpan.FromSeconds(10);

    private readonly ServerConnection _connection;
    private readonly SessionState _session;
    private CancellationTokenSource? _cts;

    public EventStreamService(ServerConnection connection, SessionState session)
    {
        _connection = connection;
        _session = session;
        _session.Changed += OnSessionChanged;
    }

    public bool IsConnected { get; private set; }

    public event Action<ServerEvent>? EventReceived;
    public event Action? ConnectionChanged;
    public event Action? SessionExpired;

    private void OnSessionChanged()
    {
        Stop();
        if (!_session.IsAuthenticated) return;

        _cts = new CancellationTokenSource();
        _ = RunAsync(_cts.Token);
    }

    private void Stop()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;

        if (IsConnected)
        {
            IsConnected = false;
            ConnectionChanged?.Invoke();
        }
    }

    private async Task RunAsync(CancellationToken ct)
    {
        var delay = TimeSpan.FromSeconds(1);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var call = _connection.Client<EventService.EventServiceClient>()
                    .Subscribe(new SubscribeRequest(), cancellationToken: ct);

                await foreach (var e in call.ResponseStream.ReadAllAsync(ct))
                {
                    if (e.Type == EventType.Subscribed)
                    {
                        delay = TimeSpan.FromSeconds(1);
                        Post(ct, () => SetConnected(true));
                    }
                    Post(ct, () => EventReceived?.Invoke(e));
                }
            }
            catch (Exception) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (RpcException ex) when (ex.StatusCode == StatusCode.Unauthenticated)
            {
                Post(ct, () =>
                {
                    SetConnected(false);
                    SessionExpired?.Invoke();
                });
                return;
            }
            catch (Exception)
            {
            }

            Post(ct, () => SetConnected(false));

            try { await Task.Delay(delay, ct); }
            catch (OperationCanceledException) { break; }

            delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, MaxDelay.TotalSeconds));
        }
    }
    
    private static void Post(CancellationToken ct, Action action)
        => Dispatcher.UIThread.Post(() =>
        {
            if (!ct.IsCancellationRequested) action();
        });

    private void SetConnected(bool value)
    {
        if (IsConnected == value) return;
        IsConnected = value;
        ConnectionChanged?.Invoke();
    }

    public void Dispose()
    {
        _session.Changed -= OnSessionChanged;
        _cts?.Cancel();
        _cts?.Dispose();
    }
}
