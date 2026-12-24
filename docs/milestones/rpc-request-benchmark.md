# Generated RPC request benchmark

## Method

The Release win-x64 NativeAOT demo called a separately built managed loader in
hosted CoreCLR over the native bridge. Tests ran on Windows 11 Pro for
Workstations build 26300, with an Intel Core i5-9300H (4 cores, 8 logical
processors) and the High performance power plan. The SDK was 11.0.100, both
runtimes were .NET 11.0.0, and Universe.MemoryPack was pinned to 1.31.0.

Each process ran 64-byte requests at concurrency 1 and 16, 1 MiB requests at
concurrency 1, and 64 KiB probes against the default 128-slot outgoing table.
Every scenario warmed up for 2 seconds, then ran for at least 5 seconds and
1,000 attempts. Each comparison used five pairs of fresh processes with the
order reversed each pair. For saturation, each held request called back into
the host before the next hold was submitted. The harness verified that all 128
calls were still pending, released them in a finally block, and read the
loader's probe-handler count after draining them.

Allocation is the delta of `GC.GetTotalAllocatedBytes(precise: true)` on
the **NativeAOT host only**, divided by attempts. Every measured 1 MiB attempt
succeeded, so bytes per attempt also gives bytes per successful call for that
scenario. Fixture setup, payload and histogram creation, warm-up, release,
and reporting are outside the allocation window. The window includes worker
scheduling and one timeout per measurement. Latency percentiles are nearest
rank from 1 µs buckets. Throughput counts completed successful calls over the
measurement interval. Busy calls have their own counts and percentiles.
Guardrails compare the median of each build's per-run metric. The results
cover this workload and machine.

Both 64-byte scenarios require at least 95% of their baseline throughput and
at most 110% of baseline p99. A failed guardrail triggers a second full set of
five pairs and a decision from the combined measurements.

## First comparison — remove the packed payload allocation

Five pairs passed. Median allocation per successful 1 MiB request fell by
**0.999792 MiB**, clearing the 0.9 MiB gate. Small-call throughput was 106.96%
and 101.68% of baseline at concurrency 1 and 16. Small-call p99 was 77.27% and
96.03% of baseline. The copy-only build became the baseline for early Busy.

| Scenario | Build | Host B/attempt | Success/s | Success p50/p99 (µs) | Busy/run | Busy p50/p99 (µs) |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| 64 B × 1 | Original | 1,144.01 | 29,106.52 | 34 / 88 | 0 | — |
| 64 B × 1 | Copy | 992.00 | 31,131.24 | 33 / 68 | 0 | — |
| 64 B × 16 | Original | 1,027.29 | 394,973.62 | 30 / 302 | 0 | — |
| 64 B × 16 | Copy | 875.06 | 401,613.94 | 30 / 290 | 0 | — |
| 1 MiB × 1 | Original | 3,147,104.81 | 858.55 | 1,071 / 2,535 | 0 | — |
| 1 MiB × 1 | Copy | 2,098,746.62 | 971.81 | 872 / 2,344 | 0 | — |
| 64 KiB saturated | Original | 132,376.00 | 0 | — | 366,448 | 11 / 82 |
| 64 KiB saturated | Copy | 66,725.34 | 0 | — | 604,800 | 7 / 69 |

**Kept the copy removal.** There were zero probe-handler entries
across both builds.

## Second comparison — reject before serialization

Early Busy reduced the median host allocation per rejected 64 KiB probe from
66,725.34 B to 1,009.30 B, a **98.49% reduction** against the 90% gate.
Every saturation run held 128 calls and recorded zero probe-handler entries.
The first series missed both concurrency-16 guardrails, so the same binaries
ran for five more pairs with the starting order reversed.

| Series | 64 B × 1 throughput | 64 B × 1 p99 | 64 B × 16 throughput | 64 B × 16 p99 |
| --- | ---: | ---: | ---: | ---: |
| First five pairs | 95.00% | 101.85% | 86.89% | 131.23% |
| Repeat five pairs | 106.74% | 96.69% | 94.82% | 111.60% |
| Combined ten pairs | 98.73% | 99.56% | 90.72% | 118.44% |

These percentages use the copy-only build as the denominator. The table
below shows the combined run medians.

| Scenario | Build | Host B/attempt | Success/s | Success p50/p99 (µs) | Busy/run | Busy p50/p99 (µs) |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| 64 B × 1 | Copy | 992.00 | 25,357.65 | 35.5 / 114 | 0 | — |
| 64 B × 1 | Early | 992.00 | 25,036.55 | 36 / 113.5 | 0 | — |
| 64 B × 16 | Copy | 874.80 | 320,897.60 | 32.5 / 385 | 0 | — |
| 64 B × 16 | Early | 877.31 | 291,103.50 | 32.5 / 456 | 0 | — |
| 1 MiB × 1 | Copy | 2,098,685.65 | 887.44 | 980.5 / 2,769 | 0 | — |
| 1 MiB × 1 | Early | 2,098,586.27 | 795.52 | 1,068 / 3,227 | 0 | — |
| 64 KiB saturated | Copy | 66,725.34 | 0 | — | 500,355.5 | 7 / 75.5 |
| 64 KiB saturated | Early | 1,009.30 | 0 | — | 2,177,588 | 2 / 6 |

**Dropped early Busy.** After the full repeat, concurrency-16
throughput remained below 95% and p99 exceeded 110%. The delivered generated
proxy serializes before authoritative submission.

## Reproduce

The original build uses the dirty checkout at
`f42b3900ecd792e92ec39fc6f33ac5674de19894` plus the benchmark harness. The input
manifest covers tracked and untracked files, including the untracked
`tests/TestPluginLoader.Contract` move. In `artifacts/rpc-request-benchmark`,
`starting-status.txt`, `starting-tracked.patch`, and `starting-inputs.sha256`
record the pre-harness checkout. The latter two files have SHA-256
`8817e430191a2d5c1f2042e462128836bbd1eb4751b9ac4e2337d50681ff3976` and
`752fd2febce143d8360225b60eccfefa517a32da6a6563c3e434229cd681dcc`,
respectively. Each build directory contains its full input manifest, runnable
host and loader, build and smoke logs, and `binaries.sha256`. The
`pre-copy-source` snapshot contains the original runtime and generator files.
`early-source` contains the complete runtime and generator changes, and
overlaying the two files from `pre-early-source` on it gives the copy-only
build. The benchmark contract, formatter, harness, and build settings were
identical across the three builds. `hosted-runtime.txt` records the loaded
CoreCLR and HostFXR modules. All three builds carry the same fixture manifest
fingerprint recorded in `fixture-fingerprints.txt`.

| Build directory | Input manifest SHA-256 | Native host SHA-256 | Managed loader SHA-256 |
| --- | --- | --- | --- |
| `baseline` | `348392b2f3d38640945175e985a56c97006d3ee84735182c00e2f3fc9690e0ec` | `3108e4818232b689070195f0cb58ecb088075c8bfa1e0c00598c7cc45c83f3ae` | `fef436fe3f7ad3660d4393159e628d6f89d357ed70e953d7b08b7014652f9eec` |
| `copy` | `153b8581d4ccf21580944c33e23105e32d9ff2e4b1c8aa0d4f0f4435fbef64cd` | `a7f8aa23d89faf273a204a88c9789c718e848c5ad0d86ac45e05bcf8b7fdf7d2` | `872548502c63c5611aca6447c3fcea51877ab6f2baf06e7512aef28574c954b3` |
| `early` | `018bde5923d11a85c9b9e0e89f12730032c42a4a52206a47daec08cafee7d96f` | `b436ab57ac8237cdb5f1d9531ebd9f420ce4ebe7780cdb9cc6e39d6a0c0c96c4` | `fe4444572ea423621056faba5bd9b5c6873394de3e52d8f8a8d3a01514a767b9` |

From the repository root, use the source for each variant and set `$build` to
`baseline`, `copy`, or `early`. The local SDK's automatic Visual Studio
discovery produced a malformed linker path. Loading the installed x64
developer environment and selecting its tools fixed native publishing.
Both NativeAOT projects treat trimming and AOT diagnostics as errors.

```powershell
$root = 'artifacts/rpc-request-benchmark'
$vs = 'C:/Program Files/Microsoft Visual Studio/18/Community'
Import-Module "$vs/Common7/Tools/Microsoft.VisualStudio.DevShell.dll"
Enter-VsDevShell -VsInstallPath $vs -SkipAutomaticLocation -DevCmdArguments '-arch=x64 -host_arch=x64'

$build = 'baseline'
$variant = Join-Path $root $build
dotnet build tests/TestPluginLoader/TestPluginLoader.csproj -c Release -o "$variant/loader"
dotnet publish tests/TestPluginLoader.Demo/TestPluginLoader.Demo.csproj -c Release -r win-x64 -p:IlcUseEnvironmentalTools=true -o "$variant/host"
$loader = (Resolve-Path "$variant/loader/TestPluginLoader.dll").Path
& "$variant/host/TestPluginLoader.Demo.exe" $loader
& "$variant/host/TestPluginLoader.Demo.exe" $loader --benchmark
```

After building all variants, run the comparisons serially with no concurrent
builds. Each output directory contains the raw stdout and stderr from each
process and a `combined.csv` with role, pair, and run order.

```powershell
& tests/TestPluginLoader.Demo/Run-RpcRequestComparison.ps1 -Baseline "$root/baseline" -Candidate "$root/copy" -Output "$root/copy-series-1"
& tests/TestPluginLoader.Demo/Run-RpcRequestComparison.ps1 -Baseline "$root/copy" -Candidate "$root/early" -Output "$root/early-series-1" -CandidateFirst
& tests/TestPluginLoader.Demo/Run-RpcRequestComparison.ps1 -Baseline "$root/copy" -Candidate "$root/early" -Output "$root/early-series-2"
python "$root/summarize.py" "$root/copy-series-1/combined.csv"
python "$root/summarize.py" "$root/early-series-1/combined.csv"
python "$root/summarize.py" "$root/early-series-2/combined.csv"
python "$root/summarize.py" "$root/early-series-1/combined.csv" "$root/early-series-2/combined.csv"
```

## Verification

The full solution build passed with zero errors. The unit suite and both
published Release win-x64 native suites passed. The solution build and the
JIT test runner emitted the existing HostFXR NativeAOT advisory. Native
publishes completed with trimming and AOT diagnostics treated as errors.

| Check | Result |
| --- | --- |
| Final NUnit suite | 126 passed, 0 failed, 0 skipped. |
| Early Busy candidate RPC tests | 17 passed, 0 failed, 0 skipped in the scoped `RpcTests` run before removing the candidate. The archived tests include `SaturatedGeneratedCallSkipsFormatterAndRemoteHandler` and `GeneratedCallsThatBothObserveOneFreeSlotStillSubmitOnlyOneRequest`. |
| Raw NativeSmoke | 5 checks passed, including 96 duplex round trips over three successful sessions, typed setup failures, close with a late callback, and renamed loader identity. |
| Generated native demo | 4 checks passed, including 16 concurrent installations, nested reverse re-entry, result unions, MemoryPack payloads, and caller and remote cancellation. |

| Requirement | Final regression coverage |
| --- | --- |
| Zero arguments, empty and multiple arguments, exact negotiated limit | `SegmentedRequestMatchesLegacyWireBytes` |
| Oversize by one byte, no send, capacity and request ID preserved | `SegmentedOversizeSendsNothingAndLeavesCapacity` |
| Failed native send and recovery | `SegmentedNativeBusyReleasesPendingCapacity` |
| Concurrent raw and generated-path requests share ordered IDs | `ConcurrentRawAndSegmentedSubmissionsShareWireOrder` |
| Original caller token, formatter failure, Busy, recovery, and nested reverse generated invocation | `GeneratedFormatterFailureAndBusySendNoRequests` |
| Two generated callers racing for the final slot | `GeneratedCallsCompetingForFinalSlotSendOnlyOneRequest` |
| Caller and remote cancellation after admission | `CancellationStopsLocalWaitAndCancelsRemoteHandler` |

The build logs, smoke output, binary hashes, and final TRX are in
`verification`. The candidate-only source and TRX are in
`early-candidate-tests`. The scoped candidate run used the early source
before the drop.

```powershell
dotnet test tests/Plum.UnitTests/Plum.UnitTests.csproj --filter 'FullyQualifiedName~Plum.UnitTests.RpcTests' --logger 'trx;LogFileName=early-rpc-tests.trx' --results-directory "$root/early-candidate-tests"
```

The NativeSmoke fixture and host have independent Release build outputs.
Run the checks below after loading the same x64 Visual Studio environment.

```powershell
$checks = Join-Path $root 'verification'
dotnet build plum.slnx --no-incremental
dotnet test tests/Plum.UnitTests/Plum.UnitTests.csproj --logger 'trx;LogFileName=plum-rpc-request.trx' --results-directory $checks
dotnet build tests/Plum.NativeFixture/Plum.NativeFixture.csproj -c Release -o "$checks/native-loader"
dotnet publish tests/Plum.NativeSmoke/Plum.NativeSmoke.csproj -c Release -r win-x64 -p:IlcUseEnvironmentalTools=true -o "$checks/native-host"
$fixture = (Resolve-Path "$checks/native-loader/Plum.NativeFixture.dll").Path
& "$checks/native-host/Plum.NativeSmoke.exe" $fixture
& "$root/copy/host/TestPluginLoader.Demo.exe" (Resolve-Path "$root/copy/loader/TestPluginLoader.dll").Path
```
