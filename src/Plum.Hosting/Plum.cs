using Polyester;
using Revolbeat.Plum.Core;
using Revolbeat.Plum.Core.Rpc;
using Revolbeat.Plum.Hosting.Errors;

namespace Revolbeat.Plum.Hosting;

/// <summary>Creates explicitly bound typed connections to managed loader DLLs.</summary>
public sealed class Plum
{
    public async ValueTask<PlumResult<PlumConnection<TClient>>> ConnectAsync<TClient, THost>(
        THost host, IPlumBinding<TClient, THost> binding, PlumLoaderOptions options,
        CancellationToken cancellationToken = default)
        where TClient : class, IPlumClientContractBase<THost>
        where THost : class, IPlumHostContractBase
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(binding);
        PlumResult<PlumNativeConnection> result = await PlumNativeHost.ConnectAsync(
            binding.Manifest, options, cancellationToken).ConfigureAwait(false);
        if (result.Value is Failure<PlumError>(var error))
            return PlumResult<PlumConnection<TClient>>.Failure(error);
        if (result.Value is not Success<PlumNativeConnection>(PlumNativeConnection native))
            throw new InvalidOperationException("Uninitialized native connection result.");
        PlumRpcEndpoint? endpoint = null;
        try
        {
            endpoint = new(native.Peer, binding.CreateHostDispatcher(host));
            TClient client = binding.CreateClientProxy(endpoint);
            return PlumResult<PlumConnection<TClient>>.Success(new(client, endpoint, native));
        }
        catch
        {
            if (endpoint is not null) await endpoint.DisposeAsync().ConfigureAwait(false);
            await native.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}