using MemoryPack;
using Revolbeat.Plum.Core.Bridge;

namespace Revolbeat.Plum.Core.Serialization;

/// <summary>Requires each length-delimited segment to contain exactly one complete value.</summary>
public static class PlumMemoryPack
{
    public static T? DeserializeExact<T>(ReadOnlySpan<byte> bytes, MemoryPackTypeInfo<T> metadata)
    {
        T? value = default;
        int consumed = MemoryPackSerializer.Deserialize(bytes, ref value, metadata);
        return consumed != bytes.Length
            ? throw new PlumProtocolException("Unexpected trailing bytes inside a payload segment.")
            : value;
    }
}
