# NuGet publishing

[The publish workflow](../.github/workflows/publish-nuget.yml) builds the solution,
runs the NUnit suite, and packs these libraries on Windows with the .NET 11 SDK
verified in the native bridge milestone:

- `Revolbeat.Plum.Core`
- `Revolbeat.Plum.Hosting`
- `Revolbeat.Plum.PluginLoader`

The source generator has `IsPackable=false` and is excluded, as are all test and
example projects. Packaging the generator remains separate work.

A pushed `v<version>` tag supplies the shared build and package version, including
project-reference dependencies. For example, `v0.0.1-alpha.1.2` produces version
`0.0.1-alpha.1.2`. The tag overrides `VersionPrefix` without editing project files.
A manual workflow dispatch builds, tests, and uploads packages without publishing;
branch dispatches use the evaluated project version, and tag dispatches use the
tag version. Packages and TRX results are available as workflow artifacts.

## Dependencies

CI restores using [`.github/nuget.config`](../.github/nuget.config), which selects
only nuget.org and clears local package source mappings. The root `nuget.config`
continues to support local development feeds.

Before CI can restore successfully, `Universe.Hosting.Common`,
`Universe.Hosting.HostFxr`, and `Universe.Hosting.NetHost` version `0.1.0` must be
available on nuget.org. At workflow creation, these versions exist only in the
local Hosting feed; nuget.org has only `0.0.1-alpha.1.0`. CI does not fall back to
a different dependency version or access sibling repositories.

## Trusted publishing setup

The publish job uses `NuGet/login@v1`, pinned to a commit, with `id-token: write`
to obtain a short-lived API key. See the
[NuGet trusted publishing documentation](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing).

1. Create a GitHub environment named `release` in this repository. Add an
   environment secret named `NUGET_USER` containing the nuget.org profile username,
   not an email address. Environment protection rules can restrict publishing.
2. Add a policy for each package at [nuget.org trusted publishing](https://www.nuget.org/account/trustedpublishing)
   with these exact values for the current origin:

   | Field | Value |
   | --- | --- |
   | Repository owner | `universehq` |
   | Repository | `plum` |
   | Workflow file | `publish-nuget.yml` |
   | Environment | `release` |

   The workflow file value is the filename, without `.github/workflows/`, and
   must match this file if it is renamed. The policy's account or organization
   must own the packages being published. Forks need a policy for their own origin.
3. Verify that the policy is active before the first publishing run. For private
   repositories, a new policy is temporarily active for seven days until its first
   successful publish.

Before your first publish, run `dotnet pack -c Release -o ./artifacts` to verify
package creation. That solution-wide command also packs any example projects
that are packable by default. The workflow packs the three libraries listed above.
Inspect their `.nupkg` archives and dependencies locally.

Only a tag push can enter the publish job, after the build job succeeds and any
`release` environment rules are satisfied. Publishing uses `--skip-duplicate` so
a rerun can finish after a partial upload. No package is published by a manual
dispatch.
