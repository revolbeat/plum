# Standalone connection example

These are application-owned definitions, not types from Plum's test projects.
Put the protocol in its own shared project with Core, Universe.MemoryPack 1.31.0,
and the matching Plum analyzer. Build the host with Hosting and this protocol.
The managed loader implements the client contract in a separate managed project.
Use a compatible net11.0 preview SDK and the dependencies supplied for the
application's chosen Plum version.

## Shared protocol

```csharp
using MemoryPack;
using Revolbeat.Plum.Core;
using Revolbeat.Plum.Core.CompilerServices;

namespace PlumConnectionExample.Protocol;

[MemoryPackSerializable<string>]
public partial class ProtocolSerializationContext : MemoryPackSerializerContext;

[PlumContract("example.host", 1, typeof(ProtocolSerializationContext))]
public interface IHostContract : IPlumHostContractBase
{
    [PlumOperation(1)]
    Task ReportAsync(string message, CancellationToken cancellationToken = default);
}

[PlumContract("example.loader", 1, typeof(ProtocolSerializationContext))]
public interface ILoaderContract : IPlumClientContractBase<IHostContract>
{
    [PlumOperation(1)]
    Task<string> EchoAsync(string value, CancellationToken cancellationToken = default);
}
```

## Host-side session scope

The caller supplies its own `IHostContract` implementation. `deploymentDirectory`
contains the application's managed loader files; choose filenames to match those
artifacts. A service can retain a connection in its service lifetime instead of
creating one per operation.

```csharp
using Polyester;
using PlumConnectionExample.Protocol;
using Revolbeat.Plum.Hosting;
using Revolbeat.Plum.Hosting.Errors;

namespace PlumConnectionExample.Host;

internal static class LoaderSession
{
    public static async ValueTask<PlumResult<string>> EchoAsync(
        IHostContract host,
        string deploymentDirectory,
        string value,
        CancellationToken cancellationToken = default)
    {
        string loaderDirectory = Path.GetFullPath(deploymentDirectory);
        PlumLoaderOptions options = new()
        {
            AssemblyPath = Path.Combine(loaderDirectory, "Application.Loader.dll"),
            RuntimeConfigPath = Path.Combine(
                loaderDirectory, "Application.Loader.runtimeconfig.json"),
        };

        Plum plum = new();
        PlumResult<PlumConnection<ILoaderContract>> result =
            await plum.ConnectAsync<ILoaderContract, IHostContract>(
                host, ILoaderContractBindings.Instance, options,
                cancellationToken).ConfigureAwait(false);

        if (result.Value is Failure<PlumError>(var error))
            return PlumResult<string>.Failure(error);
        if (result.Value is not Success<PlumConnection<ILoaderContract>>(
            PlumConnection<ILoaderContract> connected))
            throw new InvalidOperationException("Uninitialized connection result.");

        await using PlumConnection<ILoaderContract> connection = connected;
        string echoed = await connection.Client.EchoAsync(
            value, cancellationToken).ConfigureAwait(false);
        return PlumResult<string>.Success(echoed);
    }
}
```

This returns typed connection failures; invocation, cancellation, and disposal
retain their existing async exception contracts. Adapt those at the application's
boundary if it needs a broader result type. To present a hosting error chain,
walk `Polyester.Error.IError.Source`; transparent wrappers need not have a
`Message` property, so use `ToString()` through `IError` for mixed causes.

The host is published with `PublishAot=true`, `IlcTreatWarningsAsErrors=true`, and
`ILLinkTreatWarningsAsErrors=true`. Deploy the managed loader and matching
protocol/Core dependencies with its runtime configuration and dependency graph.
A compatible installed CoreCLR runtime is required independently of the native
host. Never pass managed references between the two runtimes.
