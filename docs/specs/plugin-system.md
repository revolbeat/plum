# Plugin System

## Primary scenario: NativeAOT host with a custom managed loader

An application uses Plum as the contract between its NativeAOT host and a
managed plugin environment. `Plum.Hosting` is the host-side adapter. A custom
assembly loader runs under CoreCLR and determines how plugins are discovered,
loaded, and connected to the application's capabilities.

The intended startup sequence is:

1. Deploy the NativeAOT host, the managed loader, its runtime configuration,
   and the required managed dependencies and plugin files.
2. The host uses `Plum.Hosting` to initialize CoreCLR through HostFXR using
   the managed component's runtime configuration.
3. Obtain the runtime's assembly-loading delegate and use it to resolve the
   custom loader's agreed entry point.
4. Invoke that entry point through a native-callable function pointer, passing
   the bootstrap context and the host callback table.
5. The loader initializes its managed environment and loads plugins using its
   own assembly loading and dependency resolution policy.
6. Plugin messages reach the host through the loader's bridge and the host
   callbacks. Any host-to-plugin operations require corresponding entry points
   in the contract.

NativeAOT does not support dynamic managed assembly loading in its own runtime;
this architecture places that work in hosted CoreCLR.
[NativeAOT limitations](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/)

HostFXR's native hosting APIs provide runtime initialization and access to
managed entry points through function pointers.
[Native hosting documentation](https://learn.microsoft.com/en-us/dotnet/core/tutorials/netcore-hosting)

## Message bridge contract

The host provides native-callable callbacks. The loader adapts managed plugin
messages to those callbacks, allowing plugins to request host services or
publish events without accessing host managed objects directly.

The existing `HostApi` contains example `Add` and `Publish` function pointers;
`PluginLoaderContext` carries the host API and a DLL path. These demonstrate
the boundary but do not yet define a complete message protocol. The current
`Publish(void*)` signature is a prototype.

Before the ABI is treated as stable, specify:

- Entry-point signatures, calling conventions, structure layout, and version
  compatibility checks.
- Message representation, identifiers, lengths, encoding, and result/error
  semantics.
- Buffer ownership and validity periods; each runtime retains ownership of
  its managed objects. Transfer native-compatible data or opaque context
  handles with an explicit lifetime contract.
- Callback lifetime, threading, and reentrancy rules. Keep exported callbacks
  valid while plugins can invoke them, and contain exceptions on their own
  side of the boundary.
- Shutdown ordering: stop new calls, finish in-flight work, unregister
  callbacks, then release plugin/loader resources. Collectible contexts alone
  do not establish safe unloading or guarantee collection.

These are contract requirements to settle, rather than promises of an existing
message bus or a completed hosting API.

## Usage scenarios

### Application-defined plugin system

The application supplies a custom loader that knows its plugin interface,
discovery locations, dependency rules, and message vocabulary. `Plum.Hosting`
boots that loader and passes the host capabilities. Plum's contract permits
the host and loader to agree on these details without requiring one universal
plugin discovery implementation.

### Loader or plugin delivered as a NuGet package

A managed loader or a plugin can arrive through a NuGet package. The
application's build and deployment workflow supplies its managed runtime DLLs
and dependencies. The host supplies the deployed loader's path to the hosting
bootstrap; the loader discovers plugins at its configured locations.

Keep the managed loader/plugin deployment inputs separate from the host's
NativeAOT compilation inputs. A dedicated managed staging project is a useful
way to make that separation explicit. The application and custom loader
determine the final directory structure and required dependency files.

### Plugin-to-host messages

A plugin produces a message using its managed API. The custom loader adapts
it to the agreed native representation and invokes a host callback. The
NativeAOT host handles the message using its own application state. Responses
and asynchronous completion behavior follow the message contract selected by
the application; no transport or serialization format is fixed yet.

## Application-owned deployment

The primary distribution workflow is Visual Studio's Create App Packages for
a WinUI 3 host. The application owns the MSIX payload and uses its normal
build and package content items to include the managed loader, plugins, and
their dependencies. Its NativeAOT packaging workflow must preserve those
managed files for the hosted CoreCLR runtime.

Deploy the loader's required `.runtimeconfig.json` and `.deps.json` files,
satellite resources, and native dependencies alongside the assemblies. Verify
the packaged deployment through the HostFXR bootstrap and the custom loader.
Plum focuses on runtime hosting, loader contracts, and the message bridge;
the application's deployment workflow supplies the files they need.

The [architecture overview](overview.md) records implementation status.
