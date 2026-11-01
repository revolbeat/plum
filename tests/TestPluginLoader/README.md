# Plugin loader sample

The protocol derives from the Core markers, declares stable contract/operation
IDs and a source MemoryPack context. The partial loader has a generated private
Host and one generated fixed bootstrap entry point, with no role attribute or
host constructor parameter.

InstallAsync records an in-memory installation and reports progress through
reverse host calls. StartStrategyAsync returns a typed success/failure result;
EchoValuesAsync exercises the documented built-in and collection payloads.
This sample does not install files or prescribe plugin discovery policy.

The NativeAOT host example in TestPluginLoader.Demo references the protocol only.
It checks concurrent calls, callback re-entry, custom result unions, corrected
numeric/nullable formatter mappings and nested remote cancellation. The separate
raw native fixture/smoke checks the ABI independently.

See the [typed milestone](../../docs/milestones/typed-rpc.md) for exact build,
publish and run commands and remaining qualification, and the
[authoring walkthrough](../../docs/TUTORIAL.md).
