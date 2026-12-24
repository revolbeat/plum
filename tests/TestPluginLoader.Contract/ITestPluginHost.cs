using Revolbeat.Plum.Core;
using Revolbeat.Plum.Core.CompilerServices;
using TestPluginLoader.Contract.Models;

namespace TestPluginLoader.Contract;

/// <summary>Services implemented by the host and called by the loader.</summary>
[PlumContract("plum.demo.host", version: 1, typeof(ProtocolSerializationContext))]
public interface ITestPluginHost : IPlumHostContractBase
{
    [PlumOperation(1)]
    Task<string> GetPluginDirectoryAsync(
        string pluginId,
        CancellationToken cancellationToken = default
    );

    [PlumOperation(2)]
    Task ReportProgressAsync(
        InstallProgress progress,
        CancellationToken cancellationToken = default
    );

    [PlumOperation(3)]
    Task HoldBenchmarkCallAsync(CancellationToken cancellationToken = default);
}
