---
name: plum-production-validation
description: "Prepare and qualify a consuming application's Plum deployment: NativeAOT host, managed loader/runtime dependencies, protocol compatibility, capacity, cancellation, and shutdown. Use for application release checks and deployment troubleshooting."
metadata:
  portability: portable
  api-baseline: "2026-10-31"
---

# Plum production validation

Qualify the consuming application's artifacts and environment. This skill bundles
its operational guidance and does not require Plum's source checkout, fixture
projects, or their historical test counts.

## Establish the actual baseline

Inspect the consumer's Plum/serializer versions, SDK/runtime configuration,
projects and intended RID. These instructions describe the typed net11.0 preview
API with Universe.MemoryPack 1.31.0. The upstream baseline exercised Windows x64
with SDK `11.0.100-rc.3.26522.148`; other targets need independent native evidence.
That historical combination does not certify this consumer or a newer release.

At this baseline, broad serializer layouts/container families, custom formatter
dependencies, referenced DTO interoperability, saturation/quarantine concurrency,
activation/drain configuration and distribution packaging still have qualification
work. SourceGenerator is not a published NuGet distribution. Use the artifacts
actually supplied to the consumer rather than inventing package availability.
Installing this skill does not install Plum, CoreCLR, native dependencies or SDKs.

## Stage the complete application

| Artifact | Required treatment |
| --- | --- |
| Host | Publish the real executable with NativeAOT for the target RID; retain trimming/AOT diagnostics as errors. |
| Loader | Keep it managed/framework-dependent, with its DLL, runtimeconfig, deps metadata and managed dependencies. |
| Protocol/Core | Build matching definitions/bindings and serializer profile into the host and loader. |
| Plugins | Supply resolver metadata, private managed dependencies and native libraries for real plugin loading. |
| Hosting libraries | Verify selected-RID NetHost/HostFXR assets and native dependencies in the staged deployment. |
| Runtime | Supply an installed compatible CoreCLR runtime for the loader config; the native host does not contain it. |

Read [consumer validation procedure](references/validation.md) for adaptable build,
publish and test steps. Discover the application's actual paths and test runner;
never assume `plum.slnx` or Plum's test projects exist in the consumer workspace.
Launch staged files from a different working directory and without relying on
Plum checkout/build-directory files. Loader/config options must be absolute paths.

## Separate fault domains

| Signal | First evidence to inspect |
| --- | --- |
| LoaderFailure | Operation/path/source chain; DLL/config existence, metadata, fixed generated bootstrap, managed dependencies. |
| RuntimeFailure | Typed NetHost/HostFXR cause, installed runtime/config compatibility, process architecture and native hosting assets. |
| ProtocolMismatchFailure | Generated IDs/versions, schema, formatter/context roots, serializer profile and architecture of both artifacts. |
| ProtocolFailure / TransportFailure | Original ABI status, descriptor/session/frame validity, state and negotiated limits. |
| ConnectionTimeout | Handshake/activation versus close phase, configured deadline, blocked handlers and startup faults. |
| PlumInvocationException | Its Error.Code: Busy, Closed, UnknownOperation, InvalidPayload, SerializationFailure or sanitized RemoteFailure. |
| Plugin cast/load fault | Actual shared/default versus private assemblies, full identities, resolver data and native dependencies. |
| Incomplete shutdown | Ignored cancellation, blocked work, retained roots and quarantined loader sessions. |

Connection creation returns expected failures in `PlumResult<T>` with `PlumError`;
ordinary business result unions are payloads. Generated proxies use faulted
Task/ValueTask for RPC infrastructure. Caller cancellation retains its token and
canceled-task semantics. Disposal can fault. Preserve structured context and typed
IError.Source chains; do not flatten causes or expect a remote exception object.

## Qualify load and lifetime policy

Default transport bounds are 4 MiB frames, 16 MiB queued bytes and 128 queued
frames. Typed RPC additionally requires at least two queue frames and queued
bytes at least twice the frame limit. It defaults to 128 calls per direction
and reserves receive capacity for completions/cancellation. These limits do not
bound deserializer allocation or arbitrary application work.

Canceled outgoing entries remain tracked until a remote terminal frame or close.
Repeated cancellation can occupy admission capacity. A required completion/control
frame that cannot be accepted can fail the connection. Test application
backpressure and idempotent retry/outcome handling instead of unbounding queues.

Cancellation is cooperative and does not undo side effects. Host callbacks can
re-enter the loader, so exercise nested call/lock behavior. Native handshake and
close defaults are ten/five seconds; managed handler drain has a separate fixed
five-second limit. Uncooperative loader sessions may remain rooted/quarantined.
Keep CoreCLR/HostFXR process-rooted and Core/receive thunks non-collectible;
connection disposal is not runtime unload. Multi-session quarantine saturation
needs workload-specific evidence.

Report artifact locations/hashes when relevant, resolved versions, SDK/runtime,
RID, actual commands and outcomes, exercised payload/load scenarios, and checks
not run. A clean compile is not native qualification. Preserve diagnostics and
manifest mismatches; do not weaken them to obtain a passing report. Release or
deployment actions remain within the user's requested scope.
