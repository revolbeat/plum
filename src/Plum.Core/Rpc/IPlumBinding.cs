using Revolbeat.Plum.Core.Bridge;

namespace Revolbeat.Plum.Core.Rpc;

/// <summary>Static factories emitted into a protocol assembly, reachable under NativeAOT trimming.</summary>
public interface IPlumBinding<TClient, THost>
    where TClient : class, IPlumClientContractBase<THost>
    where THost : class, IPlumHostContractBase
{
    PlumProtocolManifest Manifest { get; }
    TClient CreateClientProxy(PlumRpcEndpoint endpoint);
    THost CreateHostProxy(PlumRpcEndpoint endpoint);
    PlumDispatch CreateClientDispatcher(TClient client);
    PlumDispatch CreateHostDispatcher(THost host);
}
