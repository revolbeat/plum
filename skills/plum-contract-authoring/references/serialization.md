# Serializer mappings and domain results

This reference describes the Universe.MemoryPack 1.31.0 baseline. Check the
consuming application's actual serializer before applying compatibility mappings.
No source or examples from Plum's repository are required.

## Explicit mappings and formatter dependencies

Add mappings like these to the application's partial source context when the
types are reachable, even only inside a DTO or container:

```csharp
[MemoryPackSerializable<System.Numerics.BigInteger>(
    FormatterType = typeof(Revolbeat.Plum.Core.Serialization.PlumBigIntegerFormatter))]
[MemoryPackSerializable<int?>(
    FormatterType = typeof(MemoryPack.Formatters.NullableFormatter<int>))]
```

Use the corresponding underlying value type for each nullable root. The pinned
built-in BigInteger formatter writes the wrong byte range; a compile does not
establish correct round trips.

Method values need their closed roots, such as `List<PluginManifest>`,
`Dictionary<string, List<int>>`, or `DomainResult<string>`. Opaque formatters must
also declare closed dependency types with
`[PlumFormatterSchema(version, typeof(Dependency), ...)]`; register each declared
dependency as an explicit context root. The analyzer checks declarations, not
arbitrary formatter bodies.

Member-wise formatters must preserve null handling, member counts, deterministic
order, and symmetric reads/writes. A wide mixed numeric generated batching layout
failed under NativeAOT in this baseline. An explicit member-wise layout must
still be verified with the application's actual values on a published native host.

## Expected domain failures as wire data

Here is a closed error shape and serializable Polyester result pattern. The
protocol compilation needs Polyester and its bundled generator, MemoryPack,
and Core. This is application-owned code:

```csharp
using MemoryPack;
using Polyester;
using Polyester.CompilerServices;
using Polyester.Error;
using Revolbeat.Plum.Core.CompilerServices;

namespace ApplicationProtocol;

[MemoryPackable]
public readonly partial record struct DomainError(string Code, string Detail) : IError
{
    public override string ToString() => $"{Code}: {Detail}";
}

[MemoryPackable]
[MemoryPackUnion(0, typeof(Success<>), FormatterType = typeof(SuccessFormatter<>))]
[MemoryPackUnion(1, typeof(Failure<>), FormatterType = typeof(FailureFormatter<>))]
[ResultImpl]
public readonly partial union DomainResult<TValue>(Success<TValue>, Failure<DomainError>);

[PlumFormatterSchema(1)]
public sealed class SuccessFormatter<T> : MemoryPackFormatter<Success<T>>
{
    public override void Serialize<TBufferWriter>(
        ref MemoryPackWriter<TBufferWriter> writer, scoped ref Success<T> value)
        => writer.WriteValue<T>(value.Value);

    public override void Deserialize(ref MemoryPackReader reader, scoped ref Success<T> value)
        => value = new(reader.ReadValue<T>()!);
}

[PlumFormatterSchema(1)]
public sealed class FailureFormatter<T> : MemoryPackFormatter<Failure<T>>
{
    public override void Serialize<TBufferWriter>(
        ref MemoryPackWriter<TBufferWriter> writer, scoped ref Failure<T> value)
        => writer.WriteValue<T>(value.Error);

    public override void Deserialize(ref MemoryPackReader reader, scoped ref Failure<T> value)
        => value = new(reader.ReadValue<T>()!);
}
```

Register each used closed result type and error shape in the source context,
for example `DomainResult<string>`, `DomainError` and `string`. Keep union tags
stable; advance formatter schema versions if their wire encoding changes. Use
generated factories and inspect `Value`; handle a default result distinctly.
The example error remains simple value data. Local hosting errors may have
Failure-generated typed cause chains, but arbitrary Exception/IError object
graphs are not automatically wire DTOs.

## Compatibility and validation

The manifest fingerprints operations, types, token presence, DTO members,
MemoryPack ordering/unions, enums, context roots, formatter schemas/dependencies,
layout and dependency assembly identities. Opaque body edits need explicit schema
version changes because they cannot be inferred automatically.

Test the application's null/default values, Unicode, numeric extremes, nested
containers, and every declared result case. Generated codecs reject truncated
segments and trailing bytes using exact consumption checks. Then exercise the
same values through the published NativeAOT/CoreCLR boundary. Other payload
families, referenced DTO interoperability, custom formatter dependency graphs,
and numeric layout combinations need their own qualification.
