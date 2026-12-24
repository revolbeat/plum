using System.Numerics;
using MemoryPack;
using Revolbeat.Plum.Core.CompilerServices;

namespace Revolbeat.Plum.Core.Serialization;

/// <summary>Corrects the byte slice used by the BigInteger formatter in pinned MemoryPack 1.31.0.</summary>
[PlumFormatterSchema(1)]
public sealed class PlumBigIntegerFormatter : MemoryPackFormatter<BigInteger>
{
    public override void Serialize<TBufferWriter>(
        ref MemoryPackWriter<TBufferWriter> writer,
        scoped ref BigInteger value
    ) => writer.WriteUnmanagedArray(value.ToByteArray());

    public override void Deserialize(ref MemoryPackReader reader, scoped ref BigInteger value)
    {
        byte[]? bytes = reader.ReadUnmanagedArray<byte>();
        value = bytes is null ? default : new BigInteger(bytes);
    }
}
