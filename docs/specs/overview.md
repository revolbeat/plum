# Overview

Plum is a contract for connecting a NativeAOT application to managed plugins
through a custom assembly loader and a delegate-based message bridge.

## Intended runtime architecture

```mermaid
flowchart LR
    Host[NativeAOT host application] --> Hosting[Plum.Hosting]
    Hosting -->|Initialize runtime and obtain entry point| FXR[HostFXR]
    FXR --> CLR[Hosted CoreCLR runtime]
    CLR --> Loader[Custom managed assembly loader]
    Loader -->|Discover and load assemblies| Plugins[Managed plugins]
    Plugins -->|Messages| Loader
    Loader -->|Unmanaged callback contract| Host
```

`Plum.Hosting` supports the NativeAOT side of this design. The custom loader
and plugins execute inside the hosted CoreCLR runtime. Assembly loading and
managed dependency resolution belong to that loader. Host capabilities are
exposed through native-callable delegates/function pointers.

The two runtime environments share a process, but managed object references
are not the communication contract. Messages cross the boundary through an
explicit ABI with defined data layout and lifetime rules.

## Responsibilities

| Component | Responsibility |
| --- | --- |
| Host application | NativeAOT executable; owns application state and host message handling. |
| `Plum.Hosting` | Host-side integration with HostFXR; obtains the managed loader entry point and supplies host callbacks. |
| Custom assembly loader | Runs under CoreCLR; implements plugin discovery, assembly/dependency resolution, and adaptation to the host bridge. |
| `Plum.PluginLoader` | The repository's current managed loader prototype. Applications may provide a loader compatible with the agreed contract. |
| Contract definitions | Describe the bootstrap context, callbacks, and message semantics; current prototypes include `Plum.Core.HostApi` and `PluginLoaderContext`. |

Plugin APIs and discovery policy can be customized by the loader. The common
integration point is the contract between the host and that loader.

## Deployment model

The host is published with NativeAOT. The loader and plugins remain managed
assemblies deployed alongside it, with the runtime configuration and dependency
metadata required by the chosen loader. The framework-dependent managed side
requires a compatible .NET runtime on the deployment machine.

The application owns deployment and app packaging, including the managed
loader, plugin assemblies, runtime configuration, dependency metadata, and
native dependencies. Plum's scope covers the hosting and message contract.

See [usage scenarios](plugin-system.md).

## Implementation status

This document records the intended architecture. `Plum.Hosting/Plum.cs` is
currently a namespace stub. The managed loader prototype accepts a context,
invokes example host callbacks, and attempts to load `MyPlugin.dll` using a
collectible load context. A complete hosting API, message protocol, and loader
lifecycle are still to be implemented.
