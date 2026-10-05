# Plum.PluginLoader

The current managed loader prototype for Plum's host/loader contract. The
intended execution environment is CoreCLR initialized by `Plum.Hosting`
through HostFXR from a NativeAOT host application.

An application can supply a custom loader with its own plugin discovery,
dependency resolution, and managed plugin API. The agreed bootstrap entry
point and host callback contract connect that loader to the host application.

The prototype accepts `PluginLoaderContext`, invokes example `HostApi`
callbacks, and attempts to load `MyPlugin.dll` through a collectible
`AssemblyLoadContext`. Discovery, the message protocol, and lifecycle handling
are still incomplete; this is not yet an end-to-end hosting implementation.

See [usage scenarios](../../docs/specs/plugin-system.md) for the intended
bootstrap and delegate-based message bridge.
