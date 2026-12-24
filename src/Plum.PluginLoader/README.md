# Plum.PluginLoader

Managed CoreCLR support for Plum's loader contract. `PlumLoaderBootstrap.Connect`
validates endpoint descriptors and creates a native frame peer. Applications
supply discovery policy and plugin behavior.

Client implementations are discovered through their contract interfaces, without
role attributes. A loader DLL has one concrete, top-level, non-generic partial
client class. The source generator supplies its private read-only `Host` property
and guards binding against null, early access, and reuse.

The fixed loader ABI is `Revolbeat.Plum.Generated.PlumBootstrap.Connect`. The
raw native fixture provides it by hand; the typed authoring demo uses the generated
adapter and binds the host proxy before handshake readiness. `PluginClientBase`
is optional and empty. Internally loaded plugins need no Plum connection entry
point. The application loader supplies its own plugin dependency resolution.

See the [milestone](../../docs/milestones/native-bridge.md),
[typed milestone](../../docs/milestones/typed-rpc.md), and [walkthrough](../../docs/TUTORIAL.md).
