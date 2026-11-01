---
name: plum-contract-authoring
description: "Define and evolve Plum protocols in consuming applications: marker interfaces, stable operation IDs, MemoryPack contexts, DTOs, result payloads, and formatter schemas. Use for typed RPC contract changes or PLUM001 through PLUM007 diagnostics."
metadata:
  portability: portable
  api-baseline: "2026-10-31"
---

# Plum contract authoring

Author application protocols shared by a NativeAOT host and its managed loader.
This skill is self-contained and does not require Plum's source/test checkout.
Baseline: the typed net11.0 preview API with Universe.MemoryPack 1.31.0. Inspect
the consumer's resolved dependencies before adapting instructions to another API.

## Set up the protocol compilation

Reference `Revolbeat.Plum.Core`, the matching serializer, and Plum's combined
analyzer/source generator in the protocol project. Both host and loader reference
that protocol; the loader also needs the Plum analyzer. Use the consumer's chosen
package management and supplied artifacts, not Plum repository-relative paths.

The baseline SourceGenerator is not packaged for public NuGet consumption. If
analyzer tooling is supplied as a DLL, use an MSBuild `Analyzer` item; for supplied
source, use a project reference with `OutputItemType="Analyzer"` and
`ReferenceOutputAssembly="false"`. Do not invent a generator package or runtime
reflection fallback. Keep Polyester/Failure bundled analyzers enabled when used.

Read [the complete minimal protocol](references/minimal-protocol.md) when defining
a pair. Read [serialization guidance](references/serialization.md) when adding
payload types, business results, or opaque formatters. Both references travel
with this skill.

## Declare roles and signatures

- Host interfaces derive from `IPlumHostContractBase`; client interfaces derive
  from `IPlumClientContractBase<THostContract>`. The exact host interface defines
  wire identity; a legal CLR variance conversion must not select another protocol.
- Use public non-generic interfaces with public abstract instance methods.
  Inherited methods and overloads need unambiguous operation identities. Static
  members, properties/events, default implementations, generic methods,
  ref/out/in parameters, pointers and ref-like payloads are unsupported.
- Return only `Task`, `Task<T>`, `ValueTask`, or `ValueTask<T>`. Serialize the
  unwrapped value, never the awaitable. Synchronous returns, nested awaitables,
  async void, and streaming interfaces are outside this profile. Void results
  still acknowledge completion.
- At most one `CancellationToken` appears last, optionally `= default`. It is
  control metadata and must not occur in serialized fields, collections or returns.
- Each exported interface has `[PlumContract(id, nonzeroVersion, typeof(Context))]`.
  Each method has a stable nonzero `[PlumOperation(id)]`, unique within its contract
  including inherited methods. Opposite contracts may reuse the same number.

## Close the serialization graph

Declare a public non-generic partial `MemoryPackSerializerContext` in source,
with explicit `[MemoryPackSerializable<T>]` roots for method parameter/result
values and their closed container/result types. Mark custom DTOs, including
custom unmanaged structs, `[MemoryPackable]` and partial; enums are exempt.
Resolve reachable members, union cases, type arguments and formatter dependencies
with statically available serializers.

Use explicit value data. Arbitrary object/capability references, managed pointers,
delegates, awaitables, streams and resource handles do not cross this boundary.
Later plugins may implement the host's known vocabulary, but cannot introduce
arbitrary CLR payload types into an already-published NativeAOT executable.

For serializer 1.31.0, explicitly map reachable `BigInteger` to
`PlumBigIntegerFormatter` and nullable value types to `NullableFormatter<T>`, even
when nested. The documented wide mixed numeric generated codec failed under
NativeAOT; choose an explicit member-wise formatter or qualify the exact layout
on a published native target. A successful JIT round trip is insufficient.

## Evolve the wire contract

The generator emits `<ClientInterfaceName>Bindings.Instance` with the manifest
and schema fingerprint. Handshake compares host/client identities and versions,
schema, serializer profile and architecture. Changing context roots, serialized
members, dependency identities, or even adding an optional parameter can change
compatibility. Coordinate the actual host/loader artifacts; a version increment
does not make different schemas interoperable.

Never renumber/reuse operation IDs or union tags. Advance
`[PlumFormatterSchema(version, typeof(Dependency), ...)]` when an opaque formatter's
wire behavior changes, and register its declared dependencies as context roots.
The generator fingerprints declarations, not formatter bodies. Do not bypass
manifest mismatches with handwritten hashes.

## Diagnose the authoring error

| Diagnostic | Inspect in the application's source/generated output |
| --- | --- |
| PLUM001 | Marker role, public/non-generic interface shape, exact host relationship. |
| PLUM002 | Member kind, parameters, supported outer awaitable. |
| PLUM003 | Token count, position, or token inside a payload graph. |
| PLUM004 | Unsupported payload dependency, graph expansion, serialization mode. |
| PLUM005 | Missing MemoryPackable on a custom payload. |
| PLUM006 | Missing/zero/duplicate/conflicting contract or operation identity. |
| PLUM007 | Source context, explicit roots, special formatter mappings, schema/dependencies. |

PLUM008 concerns the managed client's partial/class/constructor shape, competing
concrete clients, or reserved Host/bootstrap members. Keep diagnostics enabled.
Validate the consumer's generator compilation, changed result cases, schema
compatibility, and representative exact round trips, then exercise new layouts
through the consumer's published NativeAOT/CoreCLR boundary. Report the tested
profile and any native validation gaps.
