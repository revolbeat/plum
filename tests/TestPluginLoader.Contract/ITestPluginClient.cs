using Revolbeat.Plum.Core;
using Revolbeat.Plum.Core.CompilerServices;
using TestPluginLoader.Contract.Models;

namespace TestPluginLoader.Contract;

/// <summary>Services implemented by the loader and called by the host.</summary>
[PlumContract("plum.demo.loader", version: 1, typeof(ProtocolSerializationContext))]
public interface ITestPluginClient : IPlumClientContractBase<ITestPluginHost>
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

    [PlumOperation(4)]
    ValueTask<int> BenchmarkLengthAsync(
        byte[] payload,
        CancellationToken cancellationToken = default
    );

    [PlumOperation(5)]
    ValueTask<int> GetBenchmarkProbeEntriesAsync();
}
