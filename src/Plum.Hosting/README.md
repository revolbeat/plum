# Plum.Hosting

`PlumNativeHost.ConnectAsync(manifest, options, cancellationToken)` initializes
CoreCLR through HostFXR, resolves the fixed loader entry point from the DLL's
assembly metadata, and returns a `PlumResult<PlumNativeConnection>` after manifest
negotiation. Success owns an async-disposable
connection. Loader options contain absolute DLL/runtimeconfig paths, queue
limits, and timeouts; bootstrap type and method names are fixed by Plum.

`PlumResult<T>` is a `[ResultImpl]` union of `Success<T>` and `Failure<PlumError>`.
Match its `Value` to extract either case. `PlumError` is a transparent
`[FailureImpl]` union; its generated error cases retain operation/path/status
context and typed HostFXR/NetHost causes through `IError.Source`. Missing files,
invalid metadata, and rejected bootstraps return failures directly.
Invalid arguments and caller cancellation use standard .NET exception semantics.
See [error handling](../../docs/design-docs/error-handling.md) for case matching
and the transport exception boundary.

The hostfxr library remains rooted for the process lifetime because CoreCLR
cannot be unloaded. Each connection owns a separate hosting context and peer.
Disposing a connection closes its transport and context, not the runtime.

The consuming host must publish with NativeAOT. The managed loader requires a
compatible installed .NET runtime. `Plum.ConnectAsync(host, binding, options,
cancellationToken)` creates a typed `PlumConnection<TClient>` using generated
bindings. Dispose that connection asynchronously; the host stays caller-owned.
See the [typed milestone](../../docs/milestones/typed-rpc.md) for the working demo.

See the [verified milestone](../../docs/milestones/native-bridge.md),
[architecture](../../docs/design-docs/OVERVIEW.md), and [target API](../../docs/design-docs/TUTORIAL.md).
