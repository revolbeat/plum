# Plum.Core

Contract markers and AOT-compatible frame transport for the NativeAOT/CoreCLR
boundary. `IPlumHostContractBase` identifies host contracts;
`IPlumClientContractBase<THost>` identifies client contracts and their host role.
The generic client marker inherits the non-generic discovery marker.

`Bridge` contains the native endpoint ABI, copied frame codec, bounded queues,
manifest handshake, and connection shutdown. `Rpc` adds bounded duplex call
correlation, typed faults, payload segmentation, cancellation and tracked
handlers. Assembly loading utilities live in `Plum.PluginLoader`.

See the [milestone](../../docs/milestones/native-bridge.md) and
[typed milestone](../../docs/milestones/typed-rpc.md).
