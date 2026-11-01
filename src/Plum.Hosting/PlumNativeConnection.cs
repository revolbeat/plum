using Revolbeat.Plum.Core.Bridge;
using Universe.Hosting.HostFxr;

namespace Revolbeat.Plum.Hosting;

/// <summary>Owns a negotiated native frame connection and its HostFXR context. Typed RPC is layered above this API.</summary>
public sealed class PlumNativeConnection : IAsyncDisposable
{
    private readonly HostFxrHandle _context;
    private readonly Lock _disposeSync = new();
    private Task? _disposeTask;

    public PlumNativePeer Peer { get; }

    internal PlumNativeConnection(PlumNativePeer peer, HostFxrHandle context)
    {
        Peer = peer;
        _context = context;
    }

    public ValueTask DisposeAsync()
    {
        lock (_disposeSync)
            return new(_disposeTask ??= DisposeCoreAsync());
    }

    private async Task DisposeCoreAsync()
    {
        try
        {
            await Peer.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            _context.Dispose();
        }
    }
}
