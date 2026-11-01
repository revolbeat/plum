# Plum contract and bridge design

Status: v1 target specification, updated 2026-10-31. This document defines the
intended complete behavior. See the [native bridge milestone](../milestones/native-bridge.md)
for the implemented subset and verification; APIs not listed there remain proposals.

## 1. Decisions on the requirements

Keep the NativeAOT host, managed custom loader, and duplex delegate bridge. Treat
the bridge as an in-process RPC boundary between independent managed heaps.

| Requirement | Decision |
| --- | --- |
| Marker interfaces trigger parameter and return analysis | Keep. Analyze interface symbols, inherited methods, and the complete serialized type graph. Generate bindings separately from diagnostics. |
| Primitive and MemoryPack built-in values work by default | Refine. Support a documented value-data profile of the pinned serializer. A serializer's ability to encode a type is insufficient to make it a useful cross-runtime contract. |
| Custom types must be MemoryPackable | Keep for application DTOs, including custom unmanaged structs. Require statically available formatters for their closed dependency graph. Enums are exempt. |
| CancellationToken terminates handling | Replace with cooperative cancellation: immediately stop the caller's wait when cancellation wins, and request cancellation of the remote handler. Stopping execution or rolling back side effects is not guaranteed. |

Additional v1 requirements are async-only calls, explicit protocol identity,
bounded resource use, deterministic serialization, structured failures, and a
shutdown handshake that preserves callback lifetimes.

## 2. Runtime boundary and ownership

```mermaid
flowchart LR
    subgraph NativeAOT
        H[Host implementation]
        HP[Generated client proxy and host dispatcher]
        HE[Plum endpoint]
        H <--> HP <--> HE
    end
    HE <-->|Native function pointers and borrowed byte buffers| CE
    subgraph CoreCLR
        CE[Plum endpoint]
        CP[Generated host proxy and client dispatcher]
        L[Custom loader]
        P[Managed plugins in load contexts]
        CE <--> CP <--> L
        L <--> P
    end
```

The NativeAOT executable starts CoreCLR through HostFXR and obtains a bootstrap
entry point. Dynamic assembly loading happens in CoreCLR. NativeAOT does not
support loading arbitrary managed assemblies into its own execution environment.
See Microsoft's [Native AOT limitations](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/#limitations-of-native-aot-deployment)
and [native hosting flow](https://learn.microsoft.com/en-us/dotnet/core/tutorials/netcore-hosting).

DTOs, delegates, Tasks, exception objects, GCHandles, and CancellationTokens
never cross as managed references. Each runtime has its own instances and GC.
Only native entry points, opaque numeric endpoint cookies, and serialized bytes
cross the ABI. A shared protocol assembly means shared definitions, not shared
object identity. No transparent object remoting is promised.

One connection binds one client contract to one host contract. A custom loader
can manage many plugins behind that client contract. Multiple loaders use
separate connections. V1 does not add remote object references or target IDs.

The host must know every exposed contract and payload type at publish time.
Later-installed plugins can implement that existing vocabulary; they cannot
introduce arbitrary CLR types into an already-published NativeAOT executable.

## 3. Package responsibilities

| Component | Owns |
| --- | --- |
| `Plum.Core` | Markers, contract metadata attributes, ABI definitions, transport-independent connection state, and public failure/lifetime abstractions. Must remain AOT-compatible. |
| `Plum.Hosting` | HostFXR integration, host bootstrap, generated-binding consumption, and host connection ownership. |
| `Plum.PluginLoader` | CoreCLR bootstrap adapter, loader activation, and optional assembly-load-context utilities. |
| `Plum.SourceGenerator` | Contract, payload, implementation, and serializer-context diagnostics, plus incremental generation of typed proxies, dispatchers, codecs, descriptors, and bootstrap/factory adapters. One tooling assembly; no runtime assembly loading. |
| Application protocol project | Both contract interfaces, DTOs, explicit serialization context, and protocol version. References Core and the pinned MemoryPack package. |
| Application loader | Discovery, dependency resolution policy, plugin APIs, and business behavior. |

`PluginLoadContext` now lives in PluginLoader: it is a CoreCLR-only
responsibility. A loader base class is optional; `PluginClientBase` must not
become necessary for communication. The unused `IPlumServiceBase` was removed.

Within CoreCLR, share the exact Core/protocol assemblies required for interface
identity through an explicit allowlist in the default load context; resolve
plugin-private dependencies inside each plugin's context. Include native
dependency resolution. The implementation shares the actual Core assembly;
an application protocol allowlist is still required for typed plugin loading.

## 4. Contract discovery and method rules

The existing `IPlumHostContractBase` and `IPlumClientContractBase<THostContract>`
are sufficient discovery markers. Match their full symbols and assembly
identity, not a short name or the presence of an implementation attribute.

An interface deriving directly or indirectly from a marker is analyzed even if
it has no implementation in that compilation. Skip the marker definitions
themselves. A client interface must resolve exactly one host interface; that
host interface must derive from the host marker. A contract cannot have both
roles. Reject conflicting inherited identities or signatures.

Prefer making the client marker invariant in the eventual API revision. Its
type parameter identifies an exact host protocol. The current `in THost`
variance can legally satisfy the factory constraint with a concrete host type,
but a variance conversion must not select a different wire contract.

V1 supports public, non-generic contract interfaces with public abstract
instance methods, including inherited methods and overloads with distinct IDs.
Payload DTOs may be closed generic types. Reject generic contract methods,
open generic contracts, default implementations, static members, properties,
indexers, events, `ref`/`out`/`in` parameters, ref returns, pointers, and ref-like
types. Ordinary value parameters and `params T[]` are supported.

Only `Task`, `Task<T>`, `ValueTask`, and `ValueTask<T>` are allowed as method
returns. Unwrap the outer awaitable before validating the result type; an
awaitable is never serialized. Nested awaitables, synchronous returns,
`async void`, and `IAsyncEnumerable<T>` are outside v1. An empty result means
completion is acknowledged, not fire-and-forget execution.

Allow at most one `CancellationToken`, as the final parameter. It may have
`= default`. It is invocation metadata, never a payload member or return value.
Reject it inside collections or DTOs. Other optional arguments are encoded
with their caller-supplied/default values; adding one changes the protocol.

Implementation roles are inferred from their contract interfaces; no `[Host]`
or `[Client]` attribute is required. A concrete client implementation must be a
top-level, non-generic partial class because the source generator adds a private,
read-only `Host` property to it. Infer the property's
exact host interface type from its client contract's marker relationship. The
author neither declares `Host` nor accepts the host proxy as a constructor
parameter. Diagnose a non-partial client, ambiguous host relationship, or a
collision with `Host` or reserved generated binding members.

V1 allows exactly one concrete client implementation exporting one client
contract per loader DLL. Count declarations in that assembly, not clients in
referenced assemblies. The generator emits one fixed `Connect` entry point for
that implementation. Each successful call creates a fresh client instance and
connection; the entry point itself is reusable. Plugin DLLs managed internally
by the loader do not need Plum entry points. Diagnose multiple clients or a
collision with the reserved bootstrap type.

The generated partial declaration owns the property's backing state and a
single-assignment binding method accessible to the generated activation adapter.
After the application factory constructs the loader, the adapter binds the host
proxy before registering its dispatcher or invoking any lifecycle/business
method. Reject null proxies and every repeat binding, including an attempt to
reuse a loader instance for a second connection. The getter throws a clear
`InvalidOperationException` before binding; do not use a null-forgiving default
or expose an application setter. Constructors can receive other application
dependencies, but cannot use `Host`. A directly constructed, unbound loader is
not ready for dispatch.

Host implementation adapters may remain companion classes. Do not require a
public parameterless host constructor or implicitly construct the host. A host
passed as its contract interface through explicit bindings does not require
a partial declaration.

## 5. Value-data serialization profile

The baseline is `Universe.MemoryPack` **1.31.0**, already pinned in
`Directory.Packages.props`; do not silently substitute upstream `MemoryPack`.
The installed package records source commit
`e1eb76bac26b3bb24c246ec1c8ed0829f3b56b64`. Treat package upgrades as protocol
changes until compatibility tests establish otherwise.

The following is Plum's proposed acceptance policy, using the fork's
[built-in types](https://github.com/eqpoqpe/MemoryPack#built-in-supported-types)
as the starting point. Membership must be checked against the pinned package,
not an evolving README.

| Category | V1 policy |
| --- | --- |
| Scalar values | Accept `bool`, fixed-width integers, `char`, floating-point types, `decimal`, `string`, enums, `Half`, `Int128`, `UInt128`, `Guid`, `Rune`, and `BigInteger`. |
| Date/time | Accept `DateTime`, `DateTimeOffset`, `DateOnly`, `TimeOnly`, and `TimeSpan`. Applications should use `DateTimeOffset` for instants; Plum does not change DateTime kind or timezone semantics. |
| Other built-in values | Accept the pinned serializer's numerics, `Uri`, `Version`, `StringBuilder`, `BitArray`, `CultureInfo`, and `TimeZoneInfo`, subject to round-trip tests on supported targets. |
| Containers | Accept supported arrays of rank 1–4, nullable values, tuples, key/value pairs, lists, dictionaries, sets, queues, stacks, and supported immutable, concurrent, observable, and collection-interface families, recursively. |
| Memory-shaped containers | Accept `Memory<T>`, `ReadOnlyMemory<T>`, `ArraySegment<T>`, and `ReadOnlySequence<T>` as copied values; no shared backing storage or ownership transfer. |
| Custom DTOs | Require `[MemoryPackable]`, accessible generated serialization, and recursively permitted serialized members. Classes, records, structs, closed generic DTOs, and explicitly tagged unions are eligible. |
| Runtime identities/capabilities | Reject `object`, `dynamic`, `Type`, delegates, reflection objects, Tasks as data, streams, handles, `IntPtr`/`UIntPtr` (`nint`/`nuint`), and pointers. Use explicit data or an application-defined ID instead. |
| Deferred computation | Reject `Lazy<T>` in v1. Accept collection interfaces only as finite materialized snapshots; infinite/lazy producers are outside the contract. |

An interface-typed collection transmits its elements, not its implementation,
comparer, synchronization state, subscriptions, or live view. Require a stable
snapshot during serialization and default comparison semantics in v1.
`Span<T>`/`ReadOnlySpan<T>` are forbidden as contract values despite being useful
inside local serialization code.

Custom unmanaged structs still require the annotation for consistent authoring.
Because their serializer may use raw layout, validate **all fields**, including
private fields, reject embedded pointers/handles, and include layout and target
architecture in compatibility checks. An ignore attribute does not make an
unmanaged pointer field safe. Prefer records with explicit value members for
long-lived schemas.

Analyze the actual serialized graph: generic arguments, array elements,
inherited serializable members, explicitly included members, and declared
union cases. Respect ignored members for ordinary managed models. Use visited
symbols to handle recursive type definitions; diagnose expanding generic graphs
and unsupported dependencies with a member path. Runtime object cycles are
unsupported in v1; callers must supply acyclic values, and circular-reference
serialization modes are rejected. Static analysis cannot prove that a value
graph is acyclic. Type recursion alone is legal. Shared references are copied
and identity preservation is not promised.

Plum diagnostics supplement MemoryPack diagnostics. `[MemoryPackable]` alone
is not proof of a usable formatter. Do not accept `NoGenerate` or
`MemoryPackAllowSerialize` as an unexplained escape hatch. External custom
formatters are allowed only through an explicit source-declared mapping with
declared payload dependencies, exercised on both sides. This accommodates the
sample's `LoaderResult<T>` and its Polyester case formatters without pretending
arbitrary third-party types are automatically serializable.

## 6. Generation and AOT serialization

Use `IIncrementalGenerator`. The analyzer and generator share one contract
model/validator so a contract rejected by one cannot be emitted by the other.
Diagnostics must also be emitted by generation when required inputs are invalid.
Generated source belongs to its compilation; never write into sibling projects.

There is an important generator-order constraint: Roslyn generators do not see
one another's generated trees. Generating `[MemoryPackable]` request DTOs or a
`[MemoryPackSerializable]` context and expecting MemoryPack to process them in
the same compilation is invalid. See the
[Roslyn generator design](https://github.com/dotnet/roslyn/blob/main/docs/features/source-generators.cookbook.md#proposal).

For v1, the application declares its serialization context **in source** in the
protocol project and associates it with its contracts. It lists every distinct
non-token parameter type and unwrapped result type as an explicit closed root,
plus dependencies hidden inside custom formatters. A code fix can add missing
root attributes to user source; generation alone cannot do so.

MemoryPack generates the context and model formatters. Plum reads the original
contract and root attributes and generates code that uses the context's typed
metadata. Both outputs compile together; Plum does not inspect MemoryPack's
generated trees or register unknown types at runtime. The pinned package's
`MemoryPack.Core.xml` exposes the context and metadata APIs; the fork documents
[AOT context usage](https://github.com/eqpoqpe/MemoryPack#native-aot).

Generate a parameter codec directly rather than a second generated DTO model.
Request payloads are the declaration-ordered sequence of `uint32 byteLength`
plus serialized parameter bytes, excluding the token. The operation descriptor
fixes the count and types. A result has one such segment, or zero bytes for an
empty result. Null is encoded by the type's serializer within its segment.
Reject truncated segments, trailing bytes, and unexpected segments.

Each segment uses the selected context and closed `T` metadata. No non-generic
`Serialize(Type, object)` discovery, runtime generic construction, dynamic
proxy, or global formatter discovery is part of the bridge. Do not turn on
reflection fallbacks to repair a failed publish. Codec buffers never outlive
their owner; data returned to application code must not alias a pooled receive
buffer that has been returned.

Generate public proxy/dispatcher factories and a descriptor in the protocol
assembly. The host and loader compile against that same artifact. Implementer
projects generate only their role-specific bootstrap/activation adapter.
Explicit binding objects keep factories reachable under trimming without an
assembly scan. Context instances and caches containing plugin-local types must
be connection-scoped and released before attempting plugin unload.

## 7. Protocol identity and compatibility

Add proposed `[PlumContract(id, majorVersion, serializerContextType)]` metadata
to each exported interface, and `[PlumOperation(uint id)]` to each method.
Markers remain the discovery trigger; missing identity metadata is a diagnostic.
IDs are explicit, nonzero, unique within a contract's inherited operation set,
and never reused. Method order, metadata tokens, `GetHashCode`, and interface
names are not operation IDs. An inherited method retains its original ID;
conflicting diamonds or redeclarations are rejected.

Before exposing a proxy, exchange a bounded Hello/HelloAck containing the exact
host/client identities, ABI version, serializer profile/version/options,
architecture, limits, and a protocol fingerprint. V1 requires exact equality
of the contract fingerprints and serializer settings; choose the minimum of
compatible resource limits. No partial operation negotiation or automatic
cross-version schema evolution is promised.

The fingerprint is SHA-256 over a canonical UTF-8 manifest: sorted contract and
operation IDs; ordered parameter and result type identities; token presence;
DTO serialized members/order/layout; enum underlying types; union tags/cases;
serializer options; and the versions of explicit formatter mappings. Exclude
source paths and nondeterministic build IDs. Referenced DTO schemas must supply
equivalent metadata or an explicit schema version; do not hash only method
signatures. Custom formatter code is opaque, so its author must advance its
declared version when bytes or meaning change.

Until a canonical schema manifest is implemented, an implementation milestone
may require byte-identical protocol and formatter dependency artifacts on both
sides, with SHA-256 hashes. That conservative gate must not be advertised as
independent contract version compatibility.

## 8. Native ABI and message envelope

V1 targets little-endian 64-bit processes. Initial validation target is win-x64;
linux-x64, osx-x64, and osx-arm64 become supported only after native tests pass.
The managed loader and host must match the process architecture.

The proposed native receive callback is:

```csharp
// Signature sketch; no managed reference types or marshalled bool/string.
delegate* unmanaged[Cdecl]<nuint, byte*, uint, int> receive;
//                         cookie bytes length status
```

The generator emits the public static entry method
`Revolbeat.Plum.Generated.PlumBootstrap.Connect` in the loader DLL. Its fully
qualified type name and method name are fixed Plum ABI conventions, independent
of the application's namespace or client class name. The host obtains that
method through HostFXR using the configured DLL's actual assembly identity;
read the identity from assembly metadata without loading the DLL into NativeAOT.
Do not infer assembly identity from a filename that might have been renamed.
Missing entry points fail connection initialization with an invalid-loader error;
do not scan for alternatives or require caller-supplied entry-point names.

Bootstrap uses `int Connect(EndpointV1* host, EndpointV1* loader)` with Cdecl.
`EndpointV1` has sequential 8-byte alignment and these offsets: `uint Size` at 0,
`ushort AbiMajor` at 4, `ushort AbiMinor` at 6, `ulong SessionId` at 8,
`nuint Cookie` at 16, and the receive pointer at 24 (total 32 bytes).
The caller initializes both size/version fields; the callee validates sizes
before reading/writing and fills the loader endpoint on success. Failure returns
a status and leaves no active loader endpoint. Bootstrap may not call the host
callback before returning. The host initiates Hello after recording the loader
endpoint. Each side is fully initialized before advertising its pointer.

Callbacks should use static non-generic `[UnmanagedCallersOnly]` thunks. If a
delegate thunk is used, root the delegate for the full callback lifetime. The
bootstrap and receive thunks reside outside collectible plugin contexts.
Opaque cookies index an owner-runtime registry; they are never pointers to
managed objects or GCHandles interpreted by the other runtime. Do not reuse
cookies during the process lifetime.

The sender owns the byte buffer and keeps it valid until `receive` returns.
The receiver validates the header and limit, copies accepted bytes into owned
storage, and returns promptly. It must not retain the source pointer, await,
call application code, execute cancellation callbacks, or send a nested message
on the native callback stack. No free operation crosses runtimes.

Native return statuses are `0 Accepted`, `1 Closed`, `2 Busy`, `3 InvalidFrame`,
and `4 InternalFailure`. Nonzero means no frame was accepted. Catch ordinary
managed exceptions at every native entry point and map them to status/fault
handling; exceptions must never unwind across the ABI. Memory corruption or
process termination cannot be converted into an RPC guarantee.

Application frames have a manually encoded 40-byte header, not a raw managed
struct. All multibyte integers use little endian:

| Offset | Field |
| --- | --- |
| 0 | Four magic bytes `PLUM` |
| 4 | `uint16` envelope version, initially 1 |
| 6 | `uint8` kind |
| 7 | `uint8` flags, zero in v1 |
| 8 | `uint32` total frame length, including header |
| 12 | `uint32` operation ID |
| 16 | `uint64` session ID |
| 24 | `uint64` request ID |
| 32 | `int32` result/error code |
| 36 | `uint32` reserved, zero |

Kinds are `1 Hello`, `2 HelloAck`, `3 Request`, `4 Response`, `5 Fault`,
`6 Cancel`, `7 Canceled`, `8 Close`, and `9 CloseAck`. Bootstrap/control payloads
use a fixed bounded encoding independent of the negotiated application
serializer. Hello fields and golden byte fixtures must be frozen in milestone 1.
Request IDs are nonzero for call frames and zero for Hello/Close control frames;
operation IDs are nonzero only for Request. Status is nonzero only for Fault
or an unsuccessful handshake. Cancel/Canceled/CloseAck have no payload.

Each host assigns a monotonically increasing nonzero session ID, never reused
in that process. Each endpoint independently assigns monotonically increasing
request IDs; IDs can overlap between directions because outgoing and incoming
tables are separate. A Cancel targets an incoming request at the receiver;
Response/Fault/Canceled targets an outgoing request. Close before counter wrap.

Validate magic, kind, version, session, reserved bits, exact length, and
kind-specific fields before decoding payloads. Unknown operations return a
structured fault; a malformed frame or wrong session closes the connection.
Never trust a peer length for unchecked allocation or pointer arithmetic.

## 9. Dispatch, concurrency, and resource limits

Both peers can initiate calls. A receive/control pump remains available while
handlers await reverse calls. Track handler tasks explicitly; never await a
handler on the receive pump. Complete awaiters with asynchronous continuations,
and invoke application handlers on an execution queue without a UI-context
assumption. UI applications marshal locally when needed.

Serialize outgoing submissions per direction and assign request IDs in that
submission order; preparing payloads concurrently must not reorder assigned IDs.
Skipped IDs from locally canceled submissions are allowed. On acceptance,
register an incoming Request before processing a later Cancel for that request, even if
its handler has not started. A control path may prioritize Cancel only after
that admission ordering is established. Release send/table locks before running
user code or cancellation callbacks.

Initial configurable defaults: 4 MiB total frame, 16 MiB aggregate queued
receive bytes, 128 outgoing calls and 128 incoming active/queued calls per
connection, 10 seconds handshake deadline, and 5 seconds graceful shutdown.
These are starting values to measure, not performance claims. Use a 64 KiB
handshake limit, an 8 KiB fault-text limit, and a default process-wide limit of
one quarantined connection. No default business-call timeout; callers can
supply a timeout-backed token.

Admission failures reject a new request promptly with Busy; do not wait for a
handler slot while blocking replies. Nested calls also consume capacity and
may fail Busy. They must never wait indefinitely for a parent-held concurrency
permit. Reserve bounded control/completion capacity for admitted calls so new
requests cannot starve replies, cancellation, or close. If a required control
or terminal frame cannot be accepted, fail the session; do not silently drop it.

Frame and queue limits bound transport storage, not every allocation or CPU
cost in a custom formatter. Apply checked segment lengths before decoding and
require finite, trusted payload producers. Collection/depth/allocation budgets
inside MemoryPack need separate verification or formatters; do not claim that
a small frame alone makes deserialization safe for hostile peers.

## 10. Cancellation state machine

Cancellation has two independent effects: the local awaitable can become
canceled, and the remote invocation receives a request to stop. .NET's model
is explicitly [cooperative](https://learn.microsoft.com/en-us/dotnet/standard/threading/cancellation-in-managed-threads).
The same rules apply when the loader calls a host handler.

1. Before submission, check the caller token. A pre-canceled call sends no
   Request and never invokes the remote handler.
2. Allocate an outgoing record and register cancellation before committing the
   Request. A small state machine coordinates registration, send acceptance,
   and cancellation. If cancellation wins before submission, remove the record;
   if it races an accepted send, enqueue exactly one Cancel after Request.
3. The receiver creates a per-invocation CTS linked to connection shutdown and
   stores it before scheduling the handler. The token passed to the handler is
   this local token, not a deserialized token.
4. Caller cancellation competes atomically with Response/Fault/Canceled to
   complete the local awaitable exactly once. If it wins, complete it with the
   original caller token and enqueue Cancel without blocking its callback.
5. A received Cancel marks the invocation and schedules CTS cancellation away
   from the native callback/control pump. Coordinate disposal with cancellation
   execution. Exceptions from user cancellation callbacks are observed and
   recorded without escaping or killing the receive pump.
6. A queued canceled invocation can be completed without invoking user code.
   A running handler is tracked until it actually exits. Emit at most one
   Response/Fault/Canceled terminal frame. Classify an
   `OperationCanceledException` as Canceled only when its invocation token was
   requested; an unrelated cancellation exception is a remote fault.
7. Retain a bounded lightweight outgoing record/admission slot after local
   cancellation until the remote terminal frame or session closure arrives.
   Discard the late result. Do not free capacity while ignored remote work
   continues and allow repeated cancellation to create unlimited handlers.

Duplicate/late Cancel for a completed request is harmless. Duplicate terminal
frames for already-issued/completed outgoing IDs are discarded; a terminal
frame for an ID never issued is a protocol error. Repeated incoming Request
IDs are a protocol error, not a second execution. Maintain incoming monotonic
admission state so rejecting a duplicate does not require an unbounded history.

A handler propagates cancellation to nested calls by passing its received
token. Detached background work is not automatically part of that invocation;
the implementation owns its lifetime. Cancellation does not undo an installation,
stop a strategy already launched, abort a thread, unload a runtime, or prove that
the remote side performed no effects. A connection loss after submission also
leaves the outcome uncertain. Do not automatically retry non-idempotent calls.

## 11. Errors, shutdown, and deployment

Separate three failure classes. Business outcomes remain typed return values
(including the sample's `LoaderResult<T>`). Unexpected handler exceptions become
`PlumRemoteException` with a stable code, bounded safe message, and correlation
ID. Connection creation returns expected loader/runtime/handshake failures through
the generated `PlumResult<T>` union with Failure-generated typed errors.
Transport tasks/channels use local failure
signals, converted to result values at the connector boundary; invocation APIs
must define their failure mapping explicitly. Cancellation completes a canceled
Task/ValueTask. Do not serialize Exception
instances, stack traces, or arbitrary runtime type names.

Reserve stable fault codes for UnknownOperation, InvalidPayload, Busy,
RemoteFailure, and SerializationFailure. A structurally valid frame with an
invalid operation payload faults that invocation; framing corruption closes the
connection. Report detailed exceptions only in the originating application's
local diagnostics. Wire cancellation uses Canceled, not an ordinary fault.

Use an owned `PlumConnection<TClient> : IAsyncDisposable`, exposing `Client`.
States are Created -> Negotiating -> Open -> Closing -> Closed; faults enter
Closing through the same cleanup path. Only Open admits application calls.
Host instances passed by the caller remain caller-owned. Loader instances
created by the loader factory are connection-owned.

Disposal stops new calls, resolves/faults outstanding caller waits, requests
remote close, cancels local handlers, and continues servicing terminal/control
frames. A Close receiver also stops admissions and drains its handlers. CloseAck
means handlers have stopped and no further application frames will be sent.
Simultaneous Close must work. After both sides stop sending, drain native
callback entries before releasing connection-owned resources and registrations.

If the deadline expires because user code ignores cancellation, logical close
still ends caller waits, but active tasks/roots must stay alive. Quarantine the
endpoint until they exit; report incomplete shutdown and refuse new work beyond
a configured quarantine limit. Never unload executing code or free a reachable
delegate merely because a timeout elapsed. Process-lifetime thunks and opaque
registry cookies make late callbacks return Closed without dereferencing freed
state. `DisposeAsync` reports this incomplete shutdown through a dedicated
`PlumShutdownException`; it must not report successful cleanup. The caller must
keep handler dependencies usable while those handlers remain active.

Collectible plugin unload is best-effort after removing handlers, callbacks,
timers, static caches, and references. Calling `Unload()` is not proof of
collection; see [.NET unloadability](https://learn.microsoft.com/en-us/dotnet/standard/assembly/unloadability).
Closing a HostFXR context is not equivalent to unloading CoreCLR. Share one
compatible hosted CoreCLR per process and reject incompatible loader runtime
requirements rather than attempting one CoreCLR per plugin.

Deploy the managed loader framework-dependent with its `.runtimeconfig.json`,
`.deps.json`, dependencies, and compatible installed runtime. The NativeAOT
host's own self-contained deployment does not remove this managed-side
requirement. HostFXR's deployment constraint is documented in Microsoft's
[hosting API guidance](https://learn.microsoft.com/en-us/dotnet/core/tutorials/netcore-hosting#hosting-apis).

This is an in-process trusted-plugin design. AssemblyLoadContext is dependency
and lifetime separation, not a sandbox. A hard requirement to kill hung plugins,
survive native crashes, or execute untrusted code requires an out-of-process
worker and a different transport. Do not promise those properties for v1.

## 12. Proposed host API

Use explicit contract types, an existing host object, and generated bindings:

```csharp
// Implemented typed connection factory signature.
ValueTask<PlumResult<PlumConnection<TClient>>> ConnectAsync<TClient, THostContract>(
    THostContract host,
    IPlumBinding<TClient, THostContract> binding,
    PlumLoaderOptions options,
    CancellationToken cancellationToken = default)
    where TClient : class, IPlumClientContractBase<THostContract>
    where THostContract : class, IPlumHostContractBase;
```

`PlumLoaderOptions` identifies the absolute loader assembly and runtimeconfig
paths and limits. The generated bootstrap type and method are fixed by Plum and
are not configuration options. Validate files, the required entry point, and
compatibility before exposing the connection. Paths replace ambiguous
DllName/Prefix searching.
The generated binding supplies proxy, dispatcher, context, and descriptor
factories. On CoreCLR, an application factory creates the custom loader with
its application dependencies. The generated adapter then binds the private
`Host` property exactly once before publishing the dispatcher. Dependency
injection remains an application choice; proxy injection belongs to generation.

`Plum` becomes a connection factory; runtime initialization is process-scoped,
and the returned connection owns session disposal. This replaces the current
ambiguous `Plum.Dispose` stub. The connection token covers initialization only; each operation has its own
token. Connection disposal controls lifetime. A connected loader may be
re-entered while a prior operation is awaiting a host callback, so its mutable
state must support concurrency or reject conflicting business operations.

See the [proposed authoring walkthrough](../TUTORIAL.md) for one contract pair.

## 13. Diagnostics and delivery gates

Proposed error diagnostic groups:

| ID | Meaning |
| --- | --- |
| PLUM001 | Invalid role, host relationship, or contract/interface shape |
| PLUM002 | Unsupported method/member or return shape |
| PLUM003 | Invalid CancellationToken placement or data usage |
| PLUM004 | Unsupported payload dependency, with a full member path |
| PLUM005 | Custom DTO missing MemoryPackable or a valid formatter strategy |
| PLUM006 | Missing/duplicate/conflicting contract or operation identity |
| PLUM007 | Missing source-declared serializer context/root/dependency |
| PLUM008 | Invalid implementation adapter, multiple clients in a loader DLL, non-partial client, reserved bootstrap/member collision, or inaccessible generated dependency |
| PLUM009 | Unsupported/open/expanding generic serialization graph |

Implement and verify in this order:

1. **Native feasibility and ABI:** publish a tiny NativeAOT executable, bootstrap
   an actual managed loader with HostFXR, exchange bytes in both directions,
   freeze bootstrap/control layouts, and test GC pressure and lifetime handling.
   Do this before promising support on any RID.
2. **Contract tooling:** positive/negative Roslyn fixtures for markers,
   inheritance, every method rule, payload closure, opaque formatter roots,
   invalid identities, required partial clients, generated Host visibility/type,
   member/bootstrap collisions, one client per loader DLL, fixed entry-point
   naming, and deterministic manifests. Verify binding-before-dispatch,
   unbound access, separate instances for repeated Connect calls, and rejection
   of repeated binding. Compile generator output
   with the actual MemoryPack generator; snapshots alone are insufficient.
3. **Endpoint engine:** handwritten typed bindings over a managed byte transport
   to test concurrency, reverse calls, out-of-order completion, admission limits,
   malformed frames, and all cancellation/shutdown races deterministically.
4. **Generated native integration:** replace handwritten bindings and run the
   same behaviors across NativeAOT/CoreCLR. Round-trip every advertised built-in
   family, DTO, and result union, including deserialize-first cases, Unicode,
   nulls, dictionaries, DateTime values, and nested collections.
5. **Release qualification:** publish with trimming/AOT diagnostics enforced;
   exercise incompatible manifests and runtime configs, saturating nested calls,
   send/Cancel races, late callbacks, handlers that ignore cancellation, native
   dependencies, and eventual collectible unload. Document measured limits and
   mark each RID supported only after its native suite passes.

The native foundation and [typed milestone](../milestones/typed-rpc.md) implement
the working generated path and public connection factory. Both the raw ABI smoke
and generated NativeAOT demo are exercised on Windows x64. Release qualification
still needs all remaining type/layout families, saturation/quarantine edge cases,
packaging and other native targets. The typed milestone records the exact
serializer mappings and coverage; this target specification does not imply that
every release gate has passed.
