---
name: plum-host-integration
description: "Integrate Plum into a consuming NativeAOT application using generated typed bindings, connection results, caller-owned host services, cancellation, and async disposal. Use when adding Plum to an application or handling session failures."
metadata:
  portability: portable
  api-baseline: "2026-10-31"
---

# Plum host integration

Use this skill in the application consuming Plum. Everything required by this
skill is bundled here; a Plum source checkout and its test projects are optional.
API baseline: the typed net11.0 preview implementation with Universe.MemoryPack
1.31.0. Inspect the application's resolved versions and generated API before
applying this baseline to another version.

## Resolve application dependencies

The application protocol references `Revolbeat.Plum.Core` and
`Universe.MemoryPack`; the host references `Revolbeat.Plum.Hosting` and the
protocol. The protocol and managed loader also need Plum's Roslyn analyzer and
source generator. The host consumes bindings generated into the protocol assembly.

Use the consumer's existing package feeds, central version management, project
references, or supplied build artifacts. At this baseline SourceGenerator is not
a published NuGet distribution: obtain the matching analyzer from supplied source
or tooling artifacts, rather than inventing a `Revolbeat.Plum.SourceGenerator`
package. Installing this skill installs instructions, not the Plum runtime or SDK.

## Connect and own the session

- Supply a caller-owned instance of the exact host interface and
  `<ClientInterfaceName>Bindings.Instance` from the application's protocol.
- Call `new Plum().ConnectAsync<TClient, THost>(host, binding, options, token)`.
  It returns `ValueTask<PlumResult<PlumConnection<TClient>>>`. `Plum` is a factory;
  a connection owns a session, and `connection.Client` is its typed client proxy.
- `PlumLoaderOptions` requires absolute `AssemblyPath` and `RuntimeConfigPath`.
  Anchor both to the deployment directory. The config belongs to the managed
  loader. Public options also include `Limits`, `HandshakeTimeout`, and
  `ShutdownTimeout`; bootstrap-name and activation-factory options do not exist.
- Inspect `result.Value` for `Success<PlumConnection<TClient>>` or
  `Failure<PlumError>`. A default/uninitialized union is a distinct invalid state.
  Do not assume custom ResultImpl unions have all built-in Result helper methods.
- Use `await using` or await `DisposeAsync`. Keep the caller-owned host and its
  dependencies alive through session disposal; disposing a connection does not
  dispose the host.

Read [the standalone connection example](references/connection-pattern.md) when
writing connection code. It includes its own protocol and has no sample-project
dependency.

## Preserve failure semantics

| Boundary | Actual behavior |
| --- | --- |
| Connect | Expected loader/runtime/manifest/transport/deadline failures are typed `PlumError` cases in `PlumResult<T>`. |
| Business response | A declared domain result union is serialized data; inspect its cases. |
| RPC infrastructure | Generated Task/ValueTask proxies fault with `PlumInvocationException`, whose `Error` is a `PlumRpcError`. |
| Caller cancellation | Standard canceled-task semantics preserve the original caller token. |
| Disposal | Async disposal can fault, including on incomplete handler drain. |

Use Polyester and Failure for expected application failures and preserve
structured context and typed `Polyester.Error.IError.Source` chains. The hosting
cases are `LoaderFailure`, `RuntimeFailure`, `ProtocolMismatchFailure`,
`ProtocolFailure`, `TransportFailure`, and `ConnectionTimeout`. Do not flatten
causes into wrapper strings. Exceptions remain appropriate for invalid arguments,
invalid internal state, and the existing public async contracts. Keep bundled
Polyester/Failure analyzers enabled.

## Respect concurrency and lifetime

Callbacks can overlap and re-enter the loader during a pending call. Avoid locks
held across remote awaits when reverse calls need them. Pass invocation tokens
through nested calls and cooperative work. Cancellation ends the local wait when
it wins; it does not forcibly stop remote code or roll back side effects. Retry
mutating work only with an application idempotency/outcome policy.

Default transport limits are 4 MiB per frame, 16 MiB queued bytes, and 128 queued
frames. Typed RPC requires at least two queued frames and queued bytes at least
twice the frame limit. Default call admission is 128 per direction; the facade
does not expose the lower-level endpoint's `maxCalls` argument. Queue limits do
not bound deserializer allocations or application work.

Native handshake/shutdown defaults are ten/five seconds. Managed RPC handler
drain has a separate fixed five-second limit at this baseline. Uncooperative
loader sessions can remain rooted and quarantined until handlers exit. CoreCLR,
HostFXR, Core, and native receive thunks must retain their required process or
non-collectible lifetimes; never add forced runtime unload as session cleanup.

Verify with the consuming application's own published NativeAOT executable and
managed loader: connect, typed calls, reverse reentry, failure handling,
cancellation, and disposal. Report the actual target/runtime and checks run;
compilation alone does not establish native compatibility.
