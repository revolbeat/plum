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
| `Plum.PluginLoader` | Managed bootstrap adapter and loader utilities. Applications supply the loader behavior. |
| Contract definitions | Host and client interfaces derived from the Core markers, DTOs, and proposed identity/serialization metadata. |
| Analyzer and source generator | Interface/contract validation, private Host, generated typed proxies/dispatchers/codecs/descriptors and fixed loader bootstrap. |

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

See the [v1 specification](contract-and-bridge.md) for method and type rules, native ABI,
version compatibility, cancellation, errors, resource limits, and shutdown.
The [proposed walkthrough](../TUTORIAL.md) illustrates the authoring model.

## Implementation status

The [first milestone](../milestones/native-bridge.md) implements a bounded native
frame transport, manifest negotiation, HostFXR integration, and client discovery
with a generated private Host property. Windows x64 has been verified using a
published NativeAOT host and a managed CoreCLR fixture.

The [typed milestone](../milestones/typed-rpc.md) adds generated proxies,
dispatchers, context-based codecs, descriptors and loader bootstrap, correlated
duplex calls and cooperative cancellation. `Plum.ConnectAsync` creates an owned
typed connection. The published authoring demo validates that path on Windows
x64, with documented compatibility formatters for the pinned serializer.
Remaining release qualification is listed in that milestone.
