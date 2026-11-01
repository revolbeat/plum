---
name: plum-plugin-loading
description: "Implement a consuming application's managed Plum loader, generated Host binding, shared plugin assembly identity, dependency resolution, and cooperative unload. Use for loader authoring, PLUM008, or plugin cast/load failures under CoreCLR."
metadata:
  portability: portable
  api-baseline: "2026-10-31"
---

# Plum plugin loading

Work in the application's managed loader. This independently installable skill
requires no Plum test projects or source checkout. Baseline: the typed net11.0
preview API, Universe.MemoryPack 1.31.0. Check the consumer's resolved artifacts
and generated signatures before applying it to another version.

## Configure managed activation

The framework-dependent loader references `Revolbeat.Plum.PluginLoader`, its
application protocol, and the matching Plum analyzer/source generator. Enable
`EnableDynamicLoading` and `GenerateRuntimeConfigurationFiles`. The protocol
references Core and the serializer and has its own analyzer reference. Use the
consumer's feeds/artifacts; the baseline SourceGenerator has no published NuGet
distribution. A supplied analyzer DLL uses an `Analyzer` item; a source project
uses `OutputItemType="Analyzer"` and `ReferenceOutputAssembly="false"`.

The shared protocol declares a host interface derived from
`IPlumHostContractBase` and a client interface derived from
`IPlumClientContractBase<THostContract>`, with PlumContract/PlumOperation identities
and an explicit source MemoryPack context. Methods are Task/ValueTask-based;
CancellationToken is optional invocation metadata in the final parameter only.
Both runtimes compile against the same protocol vocabulary.

Declare exactly one concrete top-level non-generic partial client class in the
loader assembly, exporting one client contract and one exact host relationship.
The generated activation model requires an accessible parameterless constructor;
configurable dependency-injection factories remain future work at this baseline.

Generation supplies a private read-only `Host` of the inferred host interface.
Use it in handlers after binding. Do not declare it, inject it into construction,
access it during construction, collide with reserved generated members, or reuse
a client instance between connections. Activation creates and binds a fresh
instance once before handshake readiness.

The fixed generated entry point is
`Revolbeat.Plum.Generated.PlumBootstrap.Connect`. Assembly metadata controls type
lookup even if the loader DLL filename changes. Internally managed plugin DLLs
do not each need a bootstrap. For PLUM008 inspect client count, class/partial
shape, constructor, ambiguous marker relationships, and reserved member/bootstrap
collisions in the consuming compilation.

## Resolve plugins without duplicating contracts

Only the managed CoreCLR loader dynamically loads plugins. NativeAOT talks to it
through byte RPC; managed references never cross that boundary.

`PluginLoadContext` is collectible and automatically shares the actual Core
assembly. Explicitly supply the application's actual default-context protocol
and plugin API assemblies too. The following helper has no application-specific
type dependencies:

```csharp
using System.Reflection;
using Revolbeat.Plum.PluginLoader;

namespace ApplicationPluginLoading;

internal static class PluginLoading
{
    public static (PluginLoadContext Context, Assembly Assembly) Load(
        string pluginPath, IEnumerable<Assembly> sharedContracts)
    {
        string absolutePath = Path.GetFullPath(pluginPath);
        PluginLoadContext context = new(absolutePath, sharedContracts);
        try
        {
            Assembly assembly = context.LoadFromAssemblyPath(absolutePath);
            return (context, assembly);
        }
        catch
        {
            context.Unload();
            throw;
        }
    }
}
```

The caller owns activation and lifetime, and translates expected external load
faults to its typed domain failures at the application boundary. The helper's
catch releases its failed context before preserving the original exception.

Shared assemblies must be in `AssemblyLoadContext.Default`; use the real
assemblies containing the consumer's interfaces. The context rejects conflicting
shared identities and incompatible requested full identities. Same-named types
from different assembly instances are different CLR types. Inspect assembly full
names/load contexts for failed casts; do not load private protocol/Core copies or
share every dependency indiscriminately.

`AssemblyDependencyResolver` handles plugin-private managed/native dependencies.
Deploy their files and resolver metadata. Plum does not discover/install files,
download dependencies, or adapt incompatible protocols; those are application
policies. A later plugin can implement known contracts, not add arbitrary payload
types to an already-published NativeAOT host.

## Drain before cooperative unload

Handlers can overlap and make reverse calls through Host. Forward tokens into
nested calls/work and avoid locks across reentrant awaits. Cancellation requests
cooperation; it does not terminate plugin execution or reverse side effects.

Stop plugin admission, cancel/drain its work, unsubscribe callbacks/events,
release instances and other roots, then request context `Unload()`. Completion is
cooperative, not immediate. Core, native receive thunks and the loader bootstrap
must remain non-collectible. Do not unload HostFXR/CoreCLR as plugin/session cleanup.

Managed RPC drain currently waits five seconds independently of native shutdown
options. An uncooperative loader session can retain roots and block admission
until handlers exit. Never discard those roots to force cleanup. Strict
process-wide quarantine accounting across multiple active sessions still needs
qualification. Load contexts isolate dependencies; plugin code still executes
in the host process, so admission policy belongs to the application.

Verify the consumer's real discovery/activation, shared/private and native
dependencies, identity rejection, nested calls, cancellation, and cleanup with
its published NativeAOT host. Compilation or an in-memory install demo alone
does not validate real plugin installation.
