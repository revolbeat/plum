using Revolbeat.Plum.Core;
using Revolbeat.Plum.Core.CompilerServices;
using TestPluginLoader.Protocol.Models;

namespace TestPluginLoader.Protocol;

/// <summary>Services implemented by the loader and called by the host.</summary>
[PlumContract("plum.demo.loader", 1, typeof(ProtocolSerializationContext))]
public interface ITestPluginLoaderProtocol : IPlumClientContractBase<ITestPluginHostProtocol>
{
    [PlumOperation(1)]
    Task<InstalledPlugin> InstallAsync(
        PluginManifest plugin,
        CancellationToken cancellationToken = default
    );

    [PlumOperation(2)]
    Task<LoaderResult<StrategyStarted>> StartStrategyAsync(
        StrategyRequest request,
        CancellationToken cancellationToken = default
    );

    [PlumOperation(3)]
    ValueTask<ProtocolValues> EchoValuesAsync(
        ProtocolValues values,
        CancellationToken cancellationToken = default
    );
}
