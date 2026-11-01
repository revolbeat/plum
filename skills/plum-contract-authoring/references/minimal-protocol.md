# Minimal application protocol

Place this source in the consumer's shared protocol project. It needs Core,
Universe.MemoryPack 1.31.0 and matching Plum analyzer tooling. For this baseline
use net11.0 with a compatible preview compiler, implicit usings and nullable
references. Do not rely on inherited settings from Plum's own repository.

```csharp
using MemoryPack;
using Revolbeat.Plum.Core;
using Revolbeat.Plum.Core.CompilerServices;

namespace ApplicationProtocol;

[MemoryPackable]
public sealed partial record PluginManifest(string Id, string DisplayName);

[MemoryPackable]
public sealed partial record InstalledPlugin(string Id, string Directory);

[MemoryPackSerializable<string>]
[MemoryPackSerializable<PluginManifest>]
[MemoryPackSerializable<InstalledPlugin>]
public partial class ProtocolSerializationContext : MemoryPackSerializerContext;

[PlumContract("application.host", 1, typeof(ProtocolSerializationContext))]
public interface IHostContract : IPlumHostContractBase
{
    [PlumOperation(1)]
    Task<string> GetPluginDirectoryAsync(
        string pluginId, CancellationToken cancellationToken = default);
}

[PlumContract("application.loader", 1, typeof(ProtocolSerializationContext))]
public interface ILoaderContract : IPlumClientContractBase<IHostContract>
{
    [PlumOperation(1)]
    Task<InstalledPlugin> InstallAsync(
        PluginManifest plugin, CancellationToken cancellationToken = default);
}
```

Both operation numbers are valid because uniqueness is per contract. Declare the
context in source so MemoryPack and Plum generators can both see it. The emitted
binding is `ApplicationProtocol.ILoaderContractBindings.Instance`.

A separate framework-dependent loader project references this protocol,
`Revolbeat.Plum.PluginLoader`, and the Plum analyzer. Enable dynamic loading and
runtime configuration generation there. Its single top-level partial client can
look like this:

```csharp
using ApplicationProtocol;

namespace ApplicationLoader;

public sealed partial class Loader : ILoaderContract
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

This demonstrates a nested callback and returns data; it performs no installation.
Define expected domain rejections as serializable result values when needed.

The generator supplies the private read-only `Host`, binds it once after
construction, and emits `Revolbeat.Plum.Generated.PlumBootstrap.Connect`. The
current activation model needs an accessible parameterless constructor. Do not
declare Host, inject it through a constructor, access it during construction, or
reuse/rebind a client instance across sessions.
