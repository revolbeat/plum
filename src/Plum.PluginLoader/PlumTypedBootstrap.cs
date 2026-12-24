using System.Collections.Concurrent;
using Revolbeat.Plum.Core;
using Revolbeat.Plum.Core.Bridge;
using Revolbeat.Plum.Core.Rpc;

#pragma warning disable IDE0130
namespace Revolbeat.Plum.PluginLoader;

#pragma warning restore IDE0130

/// <summary>Managed activation behind the generated fixed DLL entry point.</summary>
public static class PlumTypedBootstrap
{
    private static readonly ConcurrentDictionary<ulong, PlumRpcEndpoint> Sessions = new();
    private static int s_quarantined;

    public static int Connect<TClient, THost>(
        nint host,
        nint loader,
        IPlumBinding<TClient, THost> binding,
        Func<PlumRpcEndpoint, TClient> factory
    )
        where TClient : class, IPlumClientContractBase<THost>
        where THost : class, IPlumHostContractBase
    {
        try
        {
            if (Volatile.Read(ref s_quarantined) != 0)
                return (int)PlumNativeStatus.Busy;
            TaskCompletionSource activated = new(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            int status = PlumLoaderBootstrap.Connect(
                host,
                loader,
                binding.Manifest,
                out PlumNativePeer? peer,
                activation: activated.Task
            );
            if (status != (int)PlumNativeStatus.Accepted || peer is null)
                return status;
            PlumDispatch? dispatcher = null;
            PlumRpcEndpoint endpoint = new(peer, (operation, payload, cancellation) =>
                (
                    Volatile.Read(ref dispatcher)
                    ?? throw new InvalidOperationException("Unbound loader dispatcher.")
                )(operation, payload, cancellation)
            );
            Sessions.TryAdd(peer.Endpoint.SessionId, endpoint);
            _ = Task.Run(async () =>
            {
                try
                {
                    TClient client = factory(endpoint);
                    Volatile.Write(ref dispatcher, binding.CreateClientDispatcher(client));
                    activated.TrySetResult();
                    await endpoint.Completion.ConfigureAwait(false);
                }
                catch (Exception error)
                {
                    activated.TrySetException(error);
                }
                finally
                {
                    try
                    {
                        await endpoint.DisposeAsync().ConfigureAwait(false);
                        Sessions.TryRemove(peer.Endpoint.SessionId, out _);
                    }
                    catch (TimeoutException)
                    {
                        Interlocked.Increment(ref s_quarantined);
                        // Quarantine keeps thunks/dispatch state alive and bounds further loader admission.
                        _ = Task.Run(async () =>
                        {
                            try
                            {
                                await endpoint.WaitForHandlersAsync().ConfigureAwait(false);
                            }
                            finally
                            {
                                Sessions.TryRemove(peer.Endpoint.SessionId, out _);
                                Interlocked.Decrement(ref s_quarantined);
                            }
                        });
                    }
                }
            });
            return status;
        }
        catch (Exception)
        {
            return (int)PlumNativeStatus.InternalFailure;
        }
    }
}
