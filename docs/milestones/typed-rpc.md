# Typed RPC milestone

Implemented on Windows x64 with .NET SDK `11.0.100-rc.3.26522.148`, following the
[native transport milestone](native-bridge.md). The authoring example now runs
through generated bindings and a published NativeAOT host.

## Authoring and generated code

Marker interfaces trigger discovery. Exported protocols add
`[PlumContract(id, version, typeof(Context))]`; their methods add distinct nonzero
`[PlumOperation(id)]`. These attributes define wire identity rather than selecting
an implementation role. Contract methods return Task/ValueTask, optionally with a
result. A single CancellationToken may appear last and is never serialized.

The protocol declares a public source serialization context with explicit
`[MemoryPackSerializable<T>]` roots. Its project references Plum.SourceGenerator
as an analyzer. MemoryPack and Plum generate into the same compilation; Plum
uses typed context metadata and never expects MemoryPack to process Plum output.

For a client interface named `ILoaderContract`, the generator emits
`ILoaderContractBindings.Instance`, client/host proxies and dispatchers, and a
SHA-256 protocol descriptor. The descriptor includes sorted operation IDs,
parameter/result types, token presence, recursively visited DTO members and
MemoryPack order/union metadata, enum values, context roots, formatter schema
versions/dependencies, layout metadata and dependency assembly identities.
Opaque formatter bodies require an author-maintained `[PlumFormatterSchema]`
version; a body change without a version change cannot be detected automatically.

The managed loader project has one concrete top-level partial client class with
an accessible parameterless constructor. Its inherited contract determines its
private Host type. The generator emits the single fixed
`Revolbeat.Plum.Generated.PlumBootstrap.Connect` entry point, creates the client,
and binds Host once. Construction cannot access Host. Activation runs on a
managed worker, with native handshake readiness gated until dispatcher binding
succeeds. Application dependency factories beyond this parameterless activation
model are still future work.

The hosting facade now accepts a caller-owned host, generated binding and loader
options:

```csharp
PlumResult<PlumConnection<ILoaderContract>> result = await new Plum().ConnectAsync(
    (IHostContract)host, ILoaderContractBindings.Instance, options, cancellationToken);
```

Match `Success<PlumConnection<ILoaderContract>>` or `Failure<PlumError>` through
`result.Value`. Dispose the successful connection asynchronously. Plum is a
factory; each connection owns its transport and dispatch lifetime. The old
DllName/Prefix configuration and synchronous creation/disposal stubs were removed.

## Runtime behavior

`PlumRpcEndpoint` correlates monotonic per-direction request IDs, permits
concurrent and reverse calls, tracks incoming handlers and bounds incoming and
outgoing calls (default 128 each). Busy admission returns a typed RPC failure.
Normal business result unions remain payloads. Remote faults are bounded and
sanitized; proxies adapt infrastructure failures to faulted Task/ValueTask
signatures with `PlumInvocationException`. The endpoint exposes its typed
`PlumRpcResult<T>` directly to lower-level callers.

Typed RPC partitions the native receive queue: requests can consume half its
frame/byte capacity, leaving the remainder for completions and cancellation.
It requires at least two queue frames and queue bytes at least twice the frame
limit. A required terminal/control frame that still cannot be accepted fails
the connection; accepted calls are never silently abandoned. Payload segments
carry checked little-endian lengths and reject truncation or trailing data.

Generated proxies in both directions pass their serialized arguments to
`PlumRpcEndpoint.InvokeSegmentsAsync`. This API checks the packed length
against the negotiated frame limit, then writes the segment lengths and bytes
directly into the outgoing request frame. That frame uses the same wire
format as a request submitted through `InvokeAsync` with a packed payload.
The published NativeAOT comparison and opt-in demo invocation are documented
in the [generated RPC request benchmark](rpc-request-benchmark.md).

Pre-canceled calls send no request. A cancellation race completes the local wait
once with the original caller token; accepted requests get a queued Cancel.
Incoming cancellation is coalesced and executes off native callbacks and the
receive pump. Cancellation callbacks are observed and their unexpected exceptions
are retained in `CancellationFailure`. A canceled outgoing record remains bounded
until a remote terminal frame or connection shutdown arrives. A handler that
ignores its token is not forcibly terminated.

Shutdown cancels tracked handlers and waits up to five seconds for cooperative
drain. Timed-out managed loader sessions retain their roots and block new loader
admission until their handlers exit. Strict process-wide quarantine accounting
across several already-active sessions still needs release qualification.
HostFXR and native thunks remain process-rooted/non-collectible.

The application loader owns plugin discovery, install policy, and managed and
native dependency resolution. Share Core and any application protocol
assemblies that need a common identity across the plugin boundary.
The demo records installations in memory; it does not install files.

## Pinned MemoryPack compatibility

The dependency remains `Universe.MemoryPack` 1.31.0. Native validation found:

- Its BigInteger formatter slices the unused stack-buffer tail rather than the
  produced value bytes. `PlumBigIntegerFormatter` provides a static context
  mapping that writes only `ToByteArray()` value bytes. PLUM007 requires an
  explicit safe BigInteger mapping, including when nested in a DTO.
- Nullable context metadata needs an explicit `NullableFormatter<T>` mapping.
  PLUM007 diagnoses missing mappings before compilation proceeds.
- The stress DTO's wide mixed numeric generated codec exhibited a NativeAOT
  access violation. The sample uses a versioned member-wise `ProtocolValuesFormatter`
  and explicitly lists every formatter dependency root. This combination passes
  both local and cross-runtime checks. Arbitrary generated wide numeric DTO
  layouts are not certified by this milestone.

Opaque formatter mappings carry `[PlumFormatterSchema(version, typeof(Dependency),
...)]`. The analyzer checks declared dependencies against explicit context roots.
Their bodies remain author-owned. Broad payload profiles must be qualified on the
published native target; a passing compile or JIT round trip is insufficient.

## Verification

The full solution builds with zero errors, and 126 NUnit tests pass with zero
failures or skips. Both published native suites pass on Windows x64. The JIT
unit test runner emits the existing HostFXR NativeAOT advisory.

From the repository root in PowerShell:

```powershell
dotnet build plum.slnx
dotnet test tests/Plum.UnitTests/Plum.UnitTests.csproj --logger 'trx;LogFileName=plum-typed.trx' --results-directory artifacts/test-results
dotnet build tests/TestPluginLoader/TestPluginLoader.csproj -c Release
dotnet publish tests/TestPluginLoader.Demo/TestPluginLoader.Demo.csproj -c Release -r win-x64
& ./tests/TestPluginLoader.Demo/bin/Release/net11.0/win-x64/publish/TestPluginLoader.Demo.exe (Join-Path $PWD 'tests/TestPluginLoader/bin/Release/net11.0/TestPluginLoader.dll')
```

The generated native demo checks 16 concurrent Unicode installations with nested
host callback re-entry, custom Success/Failure result unions, lists, dictionaries,
DateTime/DateTimeOffset/DateOnly/TimeOnly/TimeSpan, Guid, decimal, Half, Int128,
UInt128, corrected BigInteger, nullable/null data, byte arrays, pre-cancellation
and remote cancellation propagated through a nested host invocation.

The original published Plum.NativeSmoke suite remains required for raw ABI,
manifest mismatch, runtime failure, GC pressure, renamed loader identity, repeated
sessions and late callbacks. Follow its build/publish/run commands in the previous
milestone. Native trimming and AOT diagnostics stay enabled as errors.

## Remaining qualification

The working generated path covers the demonstrated profile. Release work includes
all remaining built-in/container families and layout combinations, opaque callback
and formatter dependency edge cases, referenced DTO schema interoperability,
queue/cancellation saturation stress and quarantine concurrency, configurable
activation factories/drain policy, packaging, and native validation on other RIDs.
Only Windows x64 has been exercised. The design document remains the complete
v1 target rather than a claim that every qualification gate has passed.
