# Native bridge and interface discovery milestone

This records the original foundation milestone. The implemented typed layer and
current public API are documented in [typed RPC](typed-rpc.md).

Implemented and verified on Windows x64, 2026-10-31, with .NET SDK
`11.0.100-rc.3.26522.148`. This is the native feasibility milestone plus the first
part of contract tooling, not the complete typed RPC design.

## Implemented behavior

- The generic client marker derives from the non-generic marker. A concrete
  implementation is discovered through its inherited contract interfaces;
  `[Client]` and `[Host]` attributes are unnecessary.
- The analyzer and generator report PLUM008 for multiple concrete clients in one
  assembly, ambiguous host/client contracts, non-partial or unsupported class
  shapes, constructor host injection, and reserved member/bootstrap collisions.
  A valid client is a top-level, non-generic partial class with one exported
  client contract and one host interface. Abstract bases are not entry points.
- The generator emits a private read-only `Host` of the inferred interface type
  and an internal binding hook. Early access, null binding, and repeat binding
  fail; a rejected repeat preserves the original host. Generated members are
  recognized by the analyzer when it analyzes the generated compilation.
- `PlumNativeHost.ConnectAsync` resolves the fixed
  `Revolbeat.Plum.Generated.PlumBootstrap.Connect` entry point using the loader's
  assembly metadata, so renaming the DLL does not change type lookup. Options
  configure paths, limits, and deadlines, without bootstrap name overrides.
- Connection creation returns the generated `PlumResult<PlumNativeConnection>`
  union for expected loader, runtime, manifest, transport, and timeout failures.
  Its `PlumError` cases use Failure generation for formatting and source chains.
  HostFXR and NetHost failures retain their typed cause.
  Invalid arguments and caller cancellation keep standard .NET exceptions;
  the transport's task/channel failure signals are converted at the connector.
- Native descriptors and copied byte frames connect NativeAOT to CoreCLR.
  Callback pointers and cookies are the ABI; managed objects never cross it.
  Receive callbacks enqueue data; they do not execute application handlers.
- Before exposing a connection, Hello/HelloAck compares host/client IDs and
  versions, the supplied schema SHA-256, serializer profile, and architecture.
  Compatible peers negotiate the minimum offered frame/queue limits. Manifest
  mismatch fails connection creation.
- Count/byte bounds cover queued application frames; control frames have a
  separate bounded reserve. Queue saturation rejects admission. Close/CloseAck,
  handshake/shutdown deadlines, and stale-cookie rejection govern peer lifetime.
- Each session owns its peer and HostFXR context. HostFXR stays rooted for the
  process lifetime: unloading/reloading it after a failed connection previously
  broke subsequent runtime initialization. Disposing a session does not unload
  CoreCLR. Core and native receive thunks must remain non-collectible.
- `PluginLoadContext` resides in PluginLoader, shares the actual Core assembly,
  and resolves native dependencies. Application protocol assembly sharing is
  not yet implemented.

To opt a client project into generation during this milestone:

```xml
<ProjectReference Include="../../src/Plum.SourceGenerator/Revolbeat.Plum.SourceGenerator.csproj"
                  OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
```

The project includes both the diagnostic analyzer and incremental source generator
in one tooling assembly, sharing the same client discovery implementation.
The single analyzer reference enables both. It is not packaged for distribution yet.

## Fixed control layout

All integer fields are little endian; the initial ABI supports 64-bit processes.
Only `win-x64` has been exercised with the published native host.

The endpoint descriptor is 32 bytes: size (uint32 at 0), ABI major/minor
(uint16 at 4/6), session (uint64 at 8), opaque cookie (native uint at 16), and
Cdecl receive function pointer (at 24). Connect takes pointers to the host and
output loader descriptors and returns an integer transport status.

The frame header is 40 bytes: `PLUM` magic, version, kind, flags, total length,
operation ID, session, request ID, status, and reserved field. Receive copies
the borrowed payload before returning. Header fields, length, direction/state,
and session are checked before application consumption.

The Hello payload uses a fixed control codec independent of application
MemoryPack formatters: control schema uint32 at 0; architecture/reserved uint16
at 4/6; host/client versions uint32 at 8/12; frame bytes, queue bytes, and queue
count int32 at 16/20/24; SHA-256 bytes at 28; then host ID, client ID, and
serializer profile as uint16-length-prefixed UTF-8 strings starting at 60.
Invalid UTF-8, malformed lengths, reserved values, and trailing bytes fail.

## Verification

Latest results: 87 NUnit tests passed, zero failed/skipped; the full solution
build passed with zero errors; NativeAOT publishing and all five smoke checks
passed (96 round trips across three successful sessions).

Run from the repository root in PowerShell:

```powershell
dotnet test plum.slnx --logger 'trx;LogFileName=plum-solution.trx' --results-directory artifacts/test-results --nologo
dotnet build plum.slnx --no-incremental --nologo
dotnet build tests/Plum.NativeFixture/Plum.NativeFixture.csproj -c Release --nologo
dotnet publish tests/Plum.NativeSmoke/Plum.NativeSmoke.csproj -c Release -r win-x64 --nologo
& ./tests/Plum.NativeSmoke/bin/Release/net11.0/win-x64/publish/Plum.NativeSmoke.exe (Join-Path $PWD 'tests/Plum.NativeFixture/bin/Release/net11.0/Plum.NativeFixture.dll')
```

The native smoke executable requires NativeAOT; running it via `dotnet run` is
rejected. Its handwritten managed fixture proves CoreCLR execution. It returns
typed failures for an invalid runtime configuration and an incompatible manifest
before opening three successful sessions, exercises
reverse calls and 96 Unicode byte round trips with GC on both sides, negotiates
limits, closes connections, and invokes stale callbacks safely. It copies the
loader DLL to a different filename to test metadata-based identity resolution.
Native publishing treats trimming/AOT diagnostics as errors.

The NUnit suite covers wire layouts and invalid frames/manifests, compatibility,
queue saturation, handshake ordering, disposal races/deadlines, bootstrap
descriptors, metadata lookup, and Roslyn generation/diagnostics. Generated client
output is compiled and executed to verify its binding behavior. The regular
solution build produces the HostFXR package's NativeAOT advisory for the JIT
unit-test runner and the still-stubbed demo.

## Work after this foundation

The [typed milestone](typed-rpc.md) now implements method/data validation,
generated schema descriptors, proxies/dispatchers/bootstrap, request correlation,
remote cooperative cancellation and a working owned-connection API. The raw
fixture intentionally keeps its handwritten byte protocol for independent ABI
checks. Remaining release qualification is tracked in that milestone.
The complete target remains in the [design](../design-docs/contract-and-bridge.md).
