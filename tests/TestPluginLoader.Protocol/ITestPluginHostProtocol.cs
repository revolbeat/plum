using Revolbeat.Plum.Core;
using Revolbeat.Plum.Core.CompilerServices;
using TestPluginLoader.Protocol.Models;

namespace TestPluginLoader.Protocol;

/// <summary>Services implemented by the host and called by the loader.</summary>
[PlumContract("plum.demo.host", 1, typeof(ProtocolSerializationContext))]
public interface ITestPluginHostProtocol : IPlumHostContractBase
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
}
