# Plum.Hosting

The host-side adapter for Plum's plugin integration contract. Its intended
consumer is a NativeAOT application that hosts a managed plugin environment
through HostFXR.

The hosting flow initializes CoreCLR, obtains the entry point of a custom
managed assembly loader, and passes the host's native-callable callbacks to
that loader. The loader handles managed plugin loading and adapts plugin
messages to the host callback contract.

This package's publishing targets require `PublishAot=true` on the consuming
host project. The hosted loader and plugins remain managed assemblies with
their own framework-dependent deployment requirements.

The hosting implementation is currently a stub. See the
[architecture overview](../../docs/specs/overview.md) and
[usage scenarios](../../docs/specs/plugin-system.md) for the intended behavior.
