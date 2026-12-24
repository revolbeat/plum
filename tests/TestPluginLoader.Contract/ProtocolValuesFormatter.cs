using MemoryPack;
using Revolbeat.Plum.Core.CompilerServices;
using TestPluginLoader.Contract.Models;

namespace TestPluginLoader.Contract;

/// <summary>Static member-wise codec avoiding the pinned generator's wide unmanaged-member batching.</summary>
[PlumFormatterSchema(
    1,
    typeof(List<PluginManifest>),
    typeof(Dictionary<string, List<int>>),
    typeof(DateTime),
    typeof(DateTimeOffset),
    typeof(DateOnly),
    typeof(TimeOnly),
    typeof(TimeSpan),
    typeof(Guid),
    typeof(decimal),
    typeof(Half),
    typeof(Int128),
    typeof(UInt128),
    typeof(System.Numerics.BigInteger),
    typeof(int?),
    typeof(string),
    typeof(byte[])
)]
public sealed class ProtocolValuesFormatter : MemoryPackFormatter<ProtocolValues>
{
    public override void Serialize<TBufferWriter>(
        ref MemoryPackWriter<TBufferWriter> writer,
        scoped ref ProtocolValues? value
    )
    {
        if (value is null)
        {
            writer.WriteNullObjectHeader();
            return;
        }
        writer.WriteObjectHeader(16);
        writer.WriteValue(value.Plugins);
        writer.WriteValue(value.Counts);
        writer.WriteValue(value.Timestamp);
        writer.WriteValue(value.Instant);
        writer.WriteValue(value.Date);
        writer.WriteValue(value.Time);
        writer.WriteValue(value.Duration);
        writer.WriteValue(value.Id);
        writer.WriteValue(value.Amount);
        writer.WriteValue(value.Fraction);
        writer.WriteValue(value.Signed);
        writer.WriteValue(value.Unsigned);
        writer.WriteValue(value.Large);
        writer.WriteValue(value.Optional);
        writer.WriteValue(value.Text);
        writer.WriteValue(value.Bytes);
    }

    public override void Deserialize(ref MemoryPackReader reader, scoped ref ProtocolValues? value)
    {
        if (!reader.TryReadObjectHeader(out byte count))
        {
            value = null;
            return;
        }
        if (count != 16)
            throw new MemoryPackSerializationException("Invalid ProtocolValues member count.");
        value = new()
        {
            Plugins = reader.ReadValue<List<PluginManifest>>()!,
            Counts = reader.ReadValue<Dictionary<string, List<int>>>()!,
            Timestamp = reader.ReadValue<DateTime>(),
            Instant = reader.ReadValue<DateTimeOffset>(),
            Date = reader.ReadValue<DateOnly>(),
            Time = reader.ReadValue<TimeOnly>(),
            Duration = reader.ReadValue<TimeSpan>(),
            Id = reader.ReadValue<Guid>(),
            Amount = reader.ReadValue<decimal>(),
            Fraction = reader.ReadValue<Half>(),
            Signed = reader.ReadValue<Int128>(),
            Unsigned = reader.ReadValue<UInt128>(),
            Large = reader.ReadValue<System.Numerics.BigInteger>(),
            Optional = reader.ReadValue<int?>(),
            Text = reader.ReadValue<string>(),
            Bytes = reader.ReadValue<byte[]>()!,
        };
    }
}
