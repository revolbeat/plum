using Revolbeat.Plum.Core.Rpc;

namespace Revolbeat.Plum.Hosting;

/// <summary>Owns typed RPC and its native connection. The host remains caller-owned.</summary>
public sealed class PlumConnection<TClient> : IAsyncDisposable
    where TClient : class
{
    private readonly PlumNativeConnection _native;
    private readonly PlumRpcEndpoint _endpoint;
    public TClient Client { get; }

    internal PlumConnection(TClient client, PlumRpcEndpoint endpoint, PlumNativeConnection native)
    {
        Client = client;
        _endpoint = endpoint;
        _native = native;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await _endpoint.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            await _native.DisposeAsync().ConfigureAwait(false);
        }
    }
}
