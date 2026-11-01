# Validate the consuming application's deployment

Use this procedure from the consumer workspace. Discover its host, managed loader,
shared protocol, tests and deployment configuration. No Plum checkout is needed.
Match commands to actual paths/frameworks and the user's requested validation scope.

## Environment and build

Inspect `global.json`, project/imported build settings, package versions and the
application's scripts. Check `dotnet --info` and `dotnet --list-runtimes` for an
environment qualification task. The documented baseline used net11.0 preview and
Windows x64; record the actual target rather than inheriting that assumption.

Build the consumer's relevant projects/solution. Run its configured test command
with its real runner and scope; do not force NUnit, VSTest or MTP just because
Plum's own baseline used NUnit. A restore/build failure is not a test pass.

## Publish two distinct runtime components

For an illustrative consumer layout with `src/My.Loader/My.Loader.csproj` and
`src/My.Host/My.Host.csproj`, the shape is:

```powershell
dotnet publish src/My.Loader/My.Loader.csproj -c Release --no-self-contained -o artifacts/managed-loader
dotnet publish src/My.Host/My.Host.csproj -c Release -r win-x64 -o artifacts/native-host -p:PublishAot=true -p:IlcTreatWarningsAsErrors=true -p:ILLinkTreatWarningsAsErrors=true
```

Replace those paths and RID with the discovered application configuration; they
are examples, not required filenames. The loader remains managed, with
GenerateRuntimeConfigurationFiles and EnableDynamicLoading enabled. It needs a
compatible installed CoreCLR runtime. The host's publish must actually produce
a native executable with the requested diagnostics enabled.

Execute commands sequentially and inspect each exit code. In PowerShell a native
command failure need not stop a pasted block; check `$LASTEXITCODE` after each
invocation and stop dependent work on failure. Do not use an old published binary
to replace a failed publish.

Stage the managed loader output and plugin dependencies in the directory the
application configures. Include its runtimeconfig/deps/protocol/Core dependencies,
private plugin/native libraries and hosting runtime assets. Point AssemblyPath
and RuntimeConfigPath to those real absolute paths. Preserve package-provided
native assets; copying only the host executable is insufficient evidence.

Run the produced native executable using the application's actual launch/config
interface. A JIT `dotnet run` invocation is not equivalent to the NativeAOT/CoreCLR
boundary, even when unit tests pass.

## Exercise the application's actual protocol

Select scenarios relevant to the integration/change:

- Successful connection and representative typed requests/results in both directions.
- Overlapping requests and a reverse callback that re-enters the loader.
- Unicode, null/defaults, numeric boundaries, nested containers, and each business
  result case actually used; cover custom formatter layouts on the native target.
- Pre-cancellation, cancellation during a nested call, handler cooperation,
  admission saturation and outcome handling for mutating calls.
- Missing runtime/config/dependencies and deliberately mismatched protocol artifacts.
- Repeated connection/disposal, cooperative shutdown, and controlled testing of
  uncooperative handler policy without discarding native callback roots.
- Real plugin discovery/activation, contract assembly sharing, private/native
  dependencies and unload behavior when those are part of the application.

Use disposable test data and the application's existing test harness where
available. When adding coverage is requested or needed, assert observable
application behavior rather than copying internal implementation structure.

The upstream baseline also had independent raw-ABI and generated-RPC native suites.
If an upstream source checkout is intentionally available, those are additional
library-level evidence; they do not replace the consumer's staged application
checks and are not a prerequisite for using this skill.

## Report concrete evidence

Record commands, exit codes, real test counts, native process results, runtime/RID,
artifact identities and representative load/payload conditions. Distinguish old
upstream milestone results from this run. Missing native prerequisites or an
unexercised target/payload family is a validation gap, not a successful fallback.
