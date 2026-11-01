# Contract authoring walkthrough

This example follows the implemented generated path. See the
[typed milestone](milestones/typed-rpc.md) for the runnable NativeAOT demo,
project reference requirements and verified serializer profile.
See the [v1 specification](design-docs/contract-and-bridge.md)
for the normative rules and implementation gates.

## 1. Define the protocol in a shared project

The protocol project references `Plum.Core` and the repository's pinned
`Universe.MemoryPack` package. Both applications compile against it. Neither
application needs a reference to the other's implementation assembly.

```csharp
using MemoryPack;
using Revolbeat.Plum.Core;
using Revolbeat.Plum.Core.CompilerServices;

namespace DemoProtocol;

[MemoryPackable]
public sealed partial record PluginManifest(string Id, string DisplayName);

[MemoryPackable]
public sealed partial record InstalledPlugin(string Id, string Directory);

// Declare this in source so MemoryPack's generator can see it.
[MemoryPackSerializable<string>]
[MemoryPackSerializable<PluginManifest>]
[MemoryPackSerializable<InstalledPlugin>]
public partial class ProtocolSerializationContext : MemoryPackSerializerContext
{
}

[PlumContract("demo.host", 1, typeof(ProtocolSerializationContext))]
public interface IHostContract : IPlumHostContractBase
{
    [PlumOperation(1)]
    Task<string> GetPluginDirectoryAsync(
        string pluginId, CancellationToken cancellationToken = default);
}

[PlumContract("demo.loader", 1, typeof(ProtocolSerializationContext))]
public interface ILoaderContract : IPlumClientContractBase<IHostContract>
{
    [PlumOperation(1)]
    Task<InstalledPlugin> InstallAsync(
        PluginManifest plugin, CancellationToken cancellationToken = default);
}
```

The two operation IDs may both be 1 because they belong to different contracts.
Do not renumber existing operations or reuse their IDs. A future method accepting
`List<PluginManifest>` needs that closed type as an explicit context root too.
The token is absent from serialization roots because it is control metadata.

The Plum generator emits typed client/host proxies, dispatchers, codecs,
and `ILoaderContractBindings` for this pair. It calls the declared serializer
context; it does not emit another MemoryPack context for a second generator to
discover. The actual generated naming convention must be fixed with tooling.

## 2. Implement the managed loader

```csharp
using DemoProtocol;

public sealed partial class DemoLoader : ILoaderContract
{
    public async Task<InstalledPlugin> InstallAsync(
        PluginManifest plugin, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string directory = await Host.GetPluginDirectoryAsync(
            plugin.Id, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return new InstalledPlugin(plugin.Id, directory);
    }
}
```

Implementing the client contract triggers generation and requires a partial class.
Plum's source generator supplies a private,
read-only `IHostContract Host` property in the generated partial declaration.
Its type comes from `ILoaderContract`'s
`IPlumClientContractBase<IHostContract>` relationship. The author does not declare
`Host` or accept the host proxy as a constructor parameter.

The managed factory constructs the loader, and the generated activation adapter
binds its host proxy exactly once before exposing it to dispatch. `Host` is not
available during construction; its getter throws if accessed before binding.
Constructors may still accept application dependencies supplied by the factory.
Rebinding an instance, including reusing it for another connection, fails.

The loader DLL declares exactly one concrete partial client with an accessible
parameterless constructor. The generator emits its fixed
`Revolbeat.Plum.Generated.PlumBootstrap.Connect` entry point.
Each successful connection creates a new loader instance; application code does
not choose or configure the bootstrap name.

This illustrates a nested loader-to-host call while the original host-to-loader
call remains pending. Business logic controls plugin discovery and loading;
this example only returns data and performs no installation.

## 3. Connect from the NativeAOT host

```csharp
using DemoProtocol;
using Revolbeat.Plum.Hosting;
using Revolbeat.Plum.Hosting.Errors;
using Polyester;

var host = new DemoHost(); // Caller-owned, including its dependencies.
var plum = new Plum();

var result = await plum.ConnectAsync<ILoaderContract, IHostContract>(
    host,
    ILoaderContractBindings.Instance,
    new PlumLoaderOptions
    {
        AssemblyPath = Path.GetFullPath("loader/DemoLoader.dll"),
        RuntimeConfigPath = Path.GetFullPath("loader/DemoLoader.runtimeconfig.json")
    });

if (result.Value is not Success<PlumConnection<ILoaderContract>>(var connected))
{
    if (result.Value is Failure<PlumError>(var error)) Console.Error.WriteLine(error);
    return;
}
await using var connection = connected;

using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
InstalledPlugin installed = await connection.Client.InstallAsync(
    new PluginManifest("demo", "Demo plugin"), cancellation.Token);

sealed class DemoHost : IHostContract
{
    public Task<string> GetPluginDirectoryAsync(
        string pluginId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Path.Combine("demo-plugins", pluginId));
    }
}
```

The typed binding and facade illustrate the proposed API. The low-level native
connector already uses these loader options and returns a generated `PlumResult<T>`.
Plum resolves the fixed generated entry point from the configured loader
assembly automatically. The connection owns the session; the caller
owns `host`. `Plum` is a connection factory in this proposal, with hosted-runtime
resources managed at process scope. Dispose each returned connection explicitly.

Cancellation ends the local wait if it wins the completion race and sends a
Cancel frame. The loader's local invocation token is canceled; passing it to the
nested host call propagates that request onward. Already-completed effects are
not undone. Connection disposal requests shutdown and waits for cooperative
handlers; an uncooperative handler produces an incomplete-shutdown error and
retained lifetime roots, not unsafe forced unloading.

## 4. Deployment and verification

Publish the host as NativeAOT. Deploy the loader and protocol assemblies with
the loader's runtime configuration, dependency metadata, and native dependencies.
The loader uses an installed compatible CoreCLR runtime. Do not load its DLL
directly into the NativeAOT runtime or copy a managed object pointer across.

Before calling this usable, complete the native smoke test, generator compilation
checks, serialization round trips, nested-call/cancellation race tests, and
shutdown checks listed in the specification. A managed in-process demo alone
does not establish that the native ABI or callback lifetimes are correct.
