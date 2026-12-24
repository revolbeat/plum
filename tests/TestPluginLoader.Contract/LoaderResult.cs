using MemoryPack;
using Polyester;
using Polyester.CompilerServices;
using Revolbeat.Plum.Core.CompilerServices;
using TestPluginLoader.Contract.Errors;

namespace TestPluginLoader.Contract;

[MemoryPackable]
[MemoryPackUnion(0, typeof(Success<>), FormatterType = typeof(SuccessFormatter<>))]
[MemoryPackUnion(1, typeof(Failure<>), FormatterType = typeof(FailureFormatter<>))]
[ResultImpl]
public readonly partial union LoaderResult<TValue>(Success<TValue>, Failure<TestPluginLoaderError>);

[PlumFormatterSchema(1)]
public sealed class SuccessFormatter<T> : MemoryPackFormatter<Success<T>>
{
    public override void Serialize<TBufferWriter>(
        ref MemoryPackWriter<TBufferWriter> writer,
        scoped ref Success<T> value
    ) => writer.WriteValue<T>(value.Value);

    public override void Deserialize(ref MemoryPackReader reader, scoped ref Success<T> value) =>
        value = new(reader.ReadValue<T>()!);
}

[PlumFormatterSchema(1)]
public sealed class FailureFormatter<T> : MemoryPackFormatter<Failure<T>>
{
    public override void Serialize<TBufferWriter>(
        ref MemoryPackWriter<TBufferWriter> writer,
        scoped ref Failure<T> value
    ) => writer.WriteValue<T>(value.Error);

    public override void Deserialize(ref MemoryPackReader reader, scoped ref Failure<T> value) =>
        value = new(reader.ReadValue<T>()!);
}
