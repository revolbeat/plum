# Plum

Plum is a plugin integration contract designed by
[Revolbeat](https://github.com/revolbeat).

Its primary scenario connects a NativeAOT host application to managed plugins.
`Plum.Hosting` uses HostFXR to start CoreCLR and obtain an entry point in a
custom managed assembly loader. That loader discovers and loads plugins;
delegates exposed as unmanaged function pointers provide the message bridge
back to the host application.

The loader and plugins use framework-dependent deployment. The NativeAOT host
and the hosted managed runtime share a process and communicate through the
contract. The hosting implementation and message ABI are still being developed.

- [Architecture and responsibilities](docs/design-docs/overview.md)
- [V1 contract, serialization, cancellation, and bridge specification](docs/design-docs/contract-and-bridge.md)
- [Proposed authoring walkthrough](docs/TUTORIAL.md)
- [Implemented native bridge milestone and verification](docs/milestones/native-bridge.md)
- [Generated typed RPC and native demo](docs/milestones/typed-rpc.md)
- [Installable AI agent skills for consuming applications](skills/README.md)
- [NuGet publishing workflow and setup](docs/nuget-publishing.md)

The v1 proposal uses marker interfaces for contract discovery, statically typed
MemoryPack payloads, generated async proxies and dispatchers, and cooperative
cancellation messages. The host and loader exchange bytes rather than managed
objects. The design defines a supported data profile instead of promising that
every serializable CLR type is a suitable cross-runtime value.

The first milestone implements the native frame transport, HostFXR connector,
manifest compatibility handshake, and interface-driven client discovery with a
generated private `Host` property. A published Windows x64 NativeAOT smoke host
exercises the managed loader under CoreCLR. The typed milestone adds contract
diagnostics, generated MemoryPack codecs/proxies/dispatchers/bootstrap, correlated
duplex calls, cooperative remote cancellation and the owned `Plum.ConnectAsync`
API. The published authoring demo exercises these together. See the typed
milestone for the verified payload profile, pinned serializer mappings and
remaining release qualification.
