# Repository guidance

## Project overview

Plum connects a NativeAOT host to managed plugins running in a hosted CoreCLR
runtime. HostFXR starts the runtime; a custom loader discovers plugins, and an
explicit native ABI carries byte messages between the two runtimes.

- `src/Plum.Core`: contract marker interfaces, native frame transport, manifests,
  handshake, queue limits, and peer lifetime.
- `src/Plum.Hosting`: host-side NetHost/HostFXR integration, connection ownership,
  and typed hosting results and errors.
- `src/Plum.PluginLoader`: managed bootstrap and assembly/dependency loading.
- `src/Plum.SourceGenerator`: Roslyn analyzer, client discovery, and generation
  of the private `Host` property.
- `tests/Plum.UnitTests`: NUnit tests for transport, hosting, and source generation.
- `tests/Plum.NativeFixture` and `tests/Plum.NativeSmoke`: managed fixture and
  published NativeAOT integration checks.
- `tests/TestPluginLoader*`: contract, loader, and host authoring examples.

Read `docs/design-docs/index.md` for design documents and
`docs/milestones/native-bridge.md` for implemented behavior and verification.
The typed RPC design and `docs/TUTORIAL.md` include planned functionality;
check the implementation before treating those APIs as operational. The older
`Plum` facade and parts of the demo still contain stubs.

## Error handling

Use `Polyester.Result` and `Failure` whenever possible; reserve `Exception` for scenarios where it is truly necessary.

- Represent expected failures with typed results and Failure-generated errors.
  Follow `docs/design-docs/error-handling.md` and the existing
  `PlumResult<TValue>`, `PlumError`, and connection failure cases.
- Preserve structured context and typed `IError.Source` causes instead of
  flattening errors into strings or copying cause messages into wrapper messages.
- Use generated factories and members. Custom `[ResultImpl]` unions expose
  their cases through `Value`; do not assume they have every built-in Result
  helper. Treat a default, uninitialized result separately from a failure.
- Keep the bundled Polyester and Failure analyzers enabled; do not handwrite
  generated members or add a separate generator package for those libraries.
- Retain required .NET exception semantics for invalid arguments, caller
  cancellation, and invalid internal state. Convert external API faults to typed
  failures at appropriate boundaries. Native callbacks must contain exceptions
  and return ABI status codes.

## Build and validation

The shared settings target `net11.0` with preview C#, nullable references, and
implicit usings. The source generator targets `netstandard2.0`. Use a compatible
.NET 11 preview SDK; the milestone records the verified SDK version.
Package versions belong in `Directory.Packages.props`.

Run from the repository root:

```powershell
dotnet build plum.slnx
dotnet test tests/Plum.UnitTests/Plum.UnitTests.csproj
```

For changes to the native ABI, hosting, bootstrap, or connection lifetime, also
follow the publish-and-run sequence in `docs/milestones/native-bridge.md`.
The native smoke executable requires a published NativeAOT host and a separately
built managed fixture; `dotnet run` cannot replace that check. Windows x64 is
the currently verified native platform. Keep trimming and AOT diagnostics enabled.
Report the checks actually performed and any validation that could not run.

## Implementation conventions

- Follow `.editorconfig`: four spaces for C#, two for project/config XML,
  file-scoped namespaces, explicit local types, and existing naming conventions.
- Preserve NativeAOT compatibility on the host side. Managed object references
  never cross the native ABI; respect buffer ownership, pointer lifetimes,
  calling conventions, descriptor layouts, and session validation.
- Receive callbacks copy and enqueue frames; application handlers run outside
  those callbacks. Preserve queue bounds, deadlines, and shutdown behavior.
- Keep HostFXR rooted for the process lifetime; disposing a connection must not
  unload CoreCLR. Keep Core and native receive thunks non-collectible.
- Update the relevant documentation when public contracts or implementation
  status change. Keep generated output and build artifacts out of source edits.
- Preserve unrelated working-tree changes and keep patches focused on the request.
