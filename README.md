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

- [Architecture and responsibilities](docs/specs/overview.md)
- [Usage scenarios and message bridge](docs/specs/plugin-system.md)
